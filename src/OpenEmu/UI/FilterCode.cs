using System.Text.RegularExpressions;

namespace OpenEmu.UI;

/// <summary>
/// Filtrelerin SkSL kodu ve ayarları. Adlar orijinaldekilerle aynıdır (OpenEmu/Shaders); kod, o görünümlerin tek geçişte
/// çalışan, bu port için yazılmış karşılığıdır. Orijinal .slang dosyaları (GPL) kullanılmaz.
/// </summary>
static partial class FilterCode
{
    // Skia'nın bu sürümü, satır içine alınamayan bir işlevde görüntüden okumayı ekran kartında derleyemiyor. Bu yüzden görüntü okuyan
    // parçalar işlev değil makrodur: "@ad(sonuç, …);" yerine gövdesi yazılır; #x parametre, $x o kullanıma özgü yerel değişkendir.
    static readonly Dictionary<string, (string[] Args, string Body)> Macros = new()
    {
        ["bil"] = (new[] { "uv" }, """
            float2 $p = (#uv) - 0.5; float2 $f = fract($p); float2 $b = floor($p) + 0.5;
            #out = float4(mix(mix(at($b), at($b + float2(1, 0)), half($f.x)), mix(at($b + float2(0, 1)), at($b + float2(1, 1)), half($f.x)), half($f.y))).rgb;
            """),
        ["row"] = (new[] { "x", "y", "sharp" }, """
            float $p = (#x) - 0.5; float $f = fract($p); float $b = floor($p) + 0.5; float $y = #y;
            #out = lin(mix(at(float2($b, $y)).rgb, at(float2($b + 1, $y)).rgb, half(soft(#sharp, 1 - #sharp, $f))));
            """),
        ["beam"] = (new[] { "uv", "sharp", "w" }, """
            float2 $q = #uv; float $w = #w; float $y = floor($q.y - 0.5) + 0.5; float3 $s = float3(0); float3 $c; float3 $g; float $d;
            @row($c, $q.x, $y, #sharp); $d = $q.y - $y; $g = 0.30 + 0.26 * $c; $s += $c * exp(-$d * $d * max($w, 0.02) / ($g * $g));
            @row($c, $q.x, $y + 1, #sharp); $d -= 1; $g = 0.30 + 0.26 * $c; $s += $c * exp(-$d * $d * max($w, 0.02) / ($g * $g));
            @row($c, $q.x, $q.y, #sharp); #out = mix($c, $s * (1 + 0.5 * $w), fade());
            """),
        ["halo"] = (new[] { "uv", "r" }, """
            float2 $q = #uv; float3 $t; @bil($t, $q); float3 $s = pow($t, float3(2.2)) * 0.2;
            for (int $i = 0; $i < 8; $i++) { float $a = float($i) * 0.7853982; float2 $d = float2(cos($a), sin($a)) * (#r); @bil($t, $q + $d); $s += pow($t, float3(2.2)) * 0.065; @bil($t, $q + $d * 2.2); $s += pow($t, float3(2.2)) * 0.035; }
            #out = $s;
            """),
        ["smart"] = (new[] { "uv", "w" }, """
            float2 $u = #uv; float $w = #w; float2 $c = floor($u) + 0.5; float2 $f = fract($u); float3 $E = float3(at($c).rgb); #out = $E;
            float3 $B = float3(at($c + float2(0, -1)).rgb); float3 $D = float3(at($c + float2(-1, 0)).rgb); float3 $F = float3(at($c + float2(1, 0)).rgb); float3 $H = float3(at($c + float2(0, 1)).rgb);
            if (dif($E, $B) + dif($E, $D) + dif($E, $F) + dif($E, $H) >= 0.02) {
              float3 $A = float3(at($c + float2(-1, -1)).rgb); float3 $C = float3(at($c + float2(1, -1)).rgb); float3 $G = float3(at($c + float2(-1, 1)).rgb); float3 $I = float3(at($c + float2(1, 1)).rgb);
              float3 $A1 = float3(at($c + float2(-1, -2)).rgb); float3 $B1 = float3(at($c + float2(0, -2)).rgb); float3 $C1 = float3(at($c + float2(1, -2)).rgb); float3 $A0 = float3(at($c + float2(-2, -1)).rgb); float3 $D0 = float3(at($c + float2(-2, 0)).rgb); float3 $G0 = float3(at($c + float2(-2, 1)).rgb);
              float3 $C4 = float3(at($c + float2(2, -1)).rgb); float3 $F4 = float3(at($c + float2(2, 0)).rgb); float3 $I4 = float3(at($c + float2(2, 1)).rgb); float3 $G5 = float3(at($c + float2(-1, 2)).rgb); float3 $H5 = float3(at($c + float2(0, 2)).rgb); float3 $I5 = float3(at($c + float2(1, 2)).rgb);
              float4 $q = cut($f, $w, $E, $F, $H, $I, $B, $D, $C, $G, $F4, $I4, $H5, $I5); float3 $r = mix($E, $q.rgb, $q.a);
              $q = cut(float2(1 - $f.x, $f.y), $w, $E, $D, $H, $G, $B, $F, $A, $I, $D0, $G0, $H5, $G5); $r = mix($r, $q.rgb, $q.a);
              $q = cut(float2($f.x, 1 - $f.y), $w, $E, $F, $B, $C, $H, $D, $I, $A, $F4, $C4, $B1, $C1); $r = mix($r, $q.rgb, $q.a);
              $q = cut(1 - $f, $w, $E, $D, $B, $A, $H, $F, $G, $C, $D0, $A0, $B1, $A1); #out = mix($r, $q.rgb, $q.a); }
            """),
    };

    /// <summary>Makroları yerine yazar (iç içe olanlar dâhil).</summary>
    public static string Expand(string code)
    {
        for (var n = 0; CallPattern().Match(code) is { Success: true } m; n++)
        {
            int i = m.Index + m.Length, depth = 1, from = i; var args = new List<string>();
            for (; depth > 0; i++) { var ch = code[i]; if (ch == '(') depth++; else if (ch == ')') depth--; if (depth == 0 || ch == ',' && depth == 1) { args.Add(code[from..i].Trim()); from = i + 1; } }
            var (names, body) = Macros[m.Groups[1].Value]; var id = n; body = Regex.Replace(body, @"\$([A-Za-z]\w*)", v => $"{v.Groups[1].Value}_{id}");
            body = Regex.Replace(body, @"#([a-z]\w*)", v => v.Groups[1].Value == "out" ? args[0] : args[Array.IndexOf(names, v.Groups[1].Value) + 1]);
            code = code[..m.Index] + "{ " + body + " }" + code[(code[i] == ';' ? i + 1 : i)..];
        }
        return code;
    }
    [GeneratedRegex(@"@([a-z]+)\(")] private static partial Regex CallPattern();

    static FilterParam P(string n, string d, double v, double lo, double hi, double st) => new(n, d, v, lo, hi, st);
    static readonly FilterParam Curve = P("curve", "Curvature", 1, 0, 3, 0.1), Scan = P("scan", "Scanline Weight", 1, 0, 1.5, 0.05), Corner = P("corner", "Corner Size", 0.03, 0, 0.1, 0.005);
    static FilterParam Mask(double v) => P("mask", "Mask Strength", v, 0, 1, 0.05); static FilterParam Bright(double v) => P("bright", "Brightness", v, 0.6, 2, 0.05); static FilterParam Glow(double v) => P("glow", "Halation", v, 0, 1, 0.05);

    // size: kaynak boyutu, dst: hedef boyutu, px: bir fiziksel ekran pikselinin kaynaktaki karşılığı, time: oyun saati (duraklatınca durur)
    public const string Head = """
        uniform shader src; uniform float2 size; uniform float2 dst; uniform float2 px; uniform float time;
        float soft(float a, float b, float x) { float t = clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }
        half4 at(float2 c) { return TEX(clamp(floor(c), float2(0), size - 1) + 0.5); }
        half4 area(float2 uv) { float2 lo = uv - px * 0.5; float2 hi = uv + px * 0.5; float2 w = clamp((hi - floor(hi)) / px, 0, 1);
          return mix(mix(at(lo), at(float2(hi.x, lo.y)), half(w.x)), mix(at(float2(lo.x, hi.y)), at(hi), half(w.x)), half(w.y)); }
        float rnd(float2 p) { return fract(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }
        float fade() { return clamp(0.5 / px.y - 0.5, 0, 1); }

        """;

    // Tüplü ekran parçaları: eğrilik, köşe, ışın profili, maske, parıltı
    const string Tube = """
        float3 lin(half3 c) { return pow(max(float3(c), 0), float3(2.2)); }
        half4 enc(float3 c) { return half4(half3(pow(clamp(c, 0, 1), float3(1 / 2.2))), 1); }
        float2 tube(float2 t, float k) { float2 q = t * 2 - 1; q *= 1 + float2(q.y * q.y * 0.03, q.x * q.x * 0.045) * k; return q * 0.5 + 0.5; }
        float edge(float2 t, float r) { float2 d = (0.5 - abs(t - 0.5)) * float2(dst.x / dst.y, 1); r = max(r, 0.0005); float2 c = max(r - d, 0); float k = r - length(c); return min(d.x, d.y) < 0 ? 0 : soft(0, 0.006, k); }
        float m3(float v) { return v - 3 * floor(v / 3); }
        float3 rgbm(float i, float k) { return i < 1 ? float3(1, 1 - k, 1 - k) : i < 2 ? float3(1 - k, 1, 1 - k) : float3(1 - k, 1 - k, 1); }
        float3 grille(float2 q, float k) { return mix(float3(1), rgbm(m3(floor(q.x)), k) * (1 + k * 0.9), fade()); }
        float3 slot(float2 q, float k) { float c = floor(q.x / 3); float odd = c - 2 * floor(c / 2); float gap = m3(floor(q.y / 2) + odd * 1.5) < 1 ? 1 - k * 0.6 : 1; return mix(float3(1), rgbm(m3(floor(q.x)), k) * gap * (1 + k * 1.1), fade()); }
        float3 dots(float2 q, float k) { float r = floor(q.y / 2); float odd = r - 2 * floor(r / 2); return mix(float3(1), rgbm(m3(floor(q.x + odd * 1.5)), k) * (1 + k * 0.9), fade()); }
        float3 magenta(float2 q, float k) { float i = floor(q.x); return mix(float3(1), (i - 2 * floor(i / 2) < 1 ? float3(1, 1 - k, 1) : float3(1 - k, 1, 1 - k)) * (1 + k * 0.5), fade()); }

        """;

    // Bileşik video: parlaklık ve renk aynı tele bindirilir, sonra süzülerek ayrılır; renk taşması ve nokta kayması buradan gelir.
    const string Composite = """
        float3 yiq(float3 c) { return float3(dot(c, float3(0.299, 0.587, 0.114)), dot(c, float3(0.596, -0.274, -0.322)), dot(c, float3(0.211, -0.523, 0.312))); }
        float3 rgb(float3 c) { return float3(c.x + 0.956 * c.y + 0.621 * c.z, c.x - 0.272 * c.y - 0.647 * c.z, c.x - 1.106 * c.y + 1.703 * c.z); }
        float3 cable(float2 uv, float art, float bleed, float phase) { float y = 0; float yw = 0; float2 iq = float2(0); float iw = 0;
          for (int i = -10; i <= 10; i++) { float o = float(i) * 0.25; float2 q = uv + float2(o, 0); float3 c = yiq(float3(at(q).rgb)); float a = 6.2831853 * (q.x * 0.6667 + floor(uv.y) * 0.3333 + phase);
            float s = c.x + (c.y * cos(a) + c.z * sin(a)); float clean = c.x; float w = exp(-o * o * 2.6); y += mix(clean, s, art) * w; yw += w;
            float v = exp(-o * o / (0.35 + bleed * 1.9)); float2 dem = 2 * (s - c.x * (1 - art * 0.22)) * float2(cos(a), sin(a)); iq += mix(c.yz, dem, 0.35 + 0.4 * art) * v; iw += v; }
          return rgb(float3(y / yw, iq / iw)); }

        """;

    // Köşegen kenarları bulup yumuşatan büyütme (xBR ailesinin yöntemi): her pikselin dört köşesi ayrı incelenir.
    const string Edges = """
        float dif(float3 a, float3 b) { float3 d = a - b; float y = dot(d, float3(0.299, 0.587, 0.114)); return abs(y) * 3 + abs(d.b - y) * 0.4 + abs(d.r - y) * 0.5; }
        float4 cut(float2 f, float w, float3 E, float3 F, float3 H, float3 I, float3 B, float3 D, float3 C, float3 G, float3 F4, float3 I4, float3 H5, float3 I5) {
          if (dif(E, F) < 0.02 || dif(E, H) < 0.02) return float4(E, 0);
          float along = dif(E, C) + dif(E, G) + dif(I, F4) + dif(I, H5) + 4 * dif(H, F); float across = dif(H, D) + dif(H, I5) + dif(F, I4) + dif(F, B) + 4 * dif(E, I); if (along >= across) return float4(E, 0);
          float fg = dif(F, G); float hc = dif(H, C); float a = soft(1.5 - w, 1.5 + w, f.x + f.y);
          if (2 * fg <= hc && dif(E, G) > 0.02 && dif(D, G) > 0.02) a = max(a, soft(1 - w, 1 + w, f.x * 0.5 + f.y)); if (2 * hc <= fg && dif(E, C) > 0.02 && dif(B, C) > 0.02) a = max(a, soft(1 - w, 1 + w, f.x + f.y * 0.5));
          return float4(dif(E, F) <= dif(E, H) ? F : H, a); }

        """;

    public sealed record Filter(string Body, params FilterParam[] Params);

    public static readonly Dictionary<string, Filter> All = new()
    {
        ["Pixellate"] = new("half4 main(float2 p) { return area(p / dst * size); }"),
        ["Scanlines"] = new("half4 main(float2 p) { float2 uv = p / dst * size; half4 c = area(uv); float s = 0.5 + 0.5 * cos((fract(uv.y) - 0.5) * 6.2831853); float a = fade() * scan; return half4(c.rgb * half(mix(1.0, 0.45 + 0.6 * s, a) * mix(1.0, bright, min(a, 1.0))), 1); }",
            Scan, P("bright", "Brightness", 1.15, 1, 1.6, 0.05)),
        ["LCD"] = new("half4 main(float2 p) { float2 uv = p / dst * size; half4 c = area(uv); float2 g = abs(fract(uv) - 0.5) * 2; float e = 1 - grid * fade() * max(soft(0.75, 1.0, g.x), soft(0.75, 1.0, g.y)); return half4(c.rgb * half(e * bright), 1); }",
            P("grid", "Grid Strength", 0.35, 0, 1, 0.05), P("bright", "Brightness", 1, 0.8, 1.5, 0.05)),
        ["CRT"] = new("""
            half4 main(float2 p) { float2 q = p / dst * 2 - 1; float2 k = q * (1 + float2(q.y * q.y * 0.018, q.x * q.x * 0.028) * curve); float2 t = k * 0.5 + 0.5; if (t.x < 0 || t.y < 0 || t.x > 1 || t.y > 1) return half4(0, 0, 0, 1);
             float2 uv = t * size; float2 f = fract(uv.xx - 0.5); half4 c = mix(at(float2(uv.x - 0.5, uv.y)), at(float2(uv.x + 0.5, uv.y)), half(soft(0.15, 0.85, f.x)));
             float l = dot(c.rgb, half3(0.3, 0.59, 0.11)); float a = fade(); float y = abs(fract(uv.y) - 0.5) * 2; float s = exp(-y * y * (2.6 - 1.7 * l) * scan); float3 rgb = c.rgb * mix(1.0, s * bright, a);
             float m = (floor(uv.x / px.x) - 3 * floor(floor(uv.x / px.x) / 3)); float3 dots = float3(1 - 0.14 * mask); if (m < 1) dots.r = 1 + 0.14 * mask; else if (m < 2) dots.g = 1 + 0.14 * mask; else dots.b = 1 + 0.14 * mask; rgb = rgb * mix(float3(1), dots, a); float v = 1 - 0.08 * vig * dot(q, q); return half4(half3(rgb * v), 1); }
            """, Curve, Scan, P("mask", "Mask Strength", 1, 0, 2, 0.1), P("bright", "Brightness", 1.25, 1, 1.8, 0.05), P("vig", "Vignette", 1, 0, 3, 0.1)),
        ["Scale2x"] = new("""
            half same(half4 a, half4 b) { half3 d = abs(a.rgb - b.rgb); return d.r + d.g + d.b < 0.02 ? 1 : 0; }
            half4 main(float2 p) { float2 uv = p / dst * size; float2 c = floor(uv) + 0.5; float2 f = fract(uv); half4 e = at(c); half4 b = at(c + float2(0, -1)); half4 h = at(c + float2(0, 1)); half4 d = at(c + float2(-1, 0)); half4 g = at(c + float2(1, 0));
             if (same(b, h) > 0.5 || same(d, g) > 0.5) return e; half4 v = f.y < 0.5 ? b : h; half4 s = f.x < 0.5 ? d : g; return same(v, s) > 0.5 ? s : e; }
            """),

        ["Blinky"] = new(Tube + """
            half4 main(float2 p) { float2 t = tube(p / dst, curve * 0.7); float2 uv = t * size; float3 c; @beam(c, uv, 0.15, 0.55 * scan); c *= dots(p / dst * size / px, mask) * bright; float2 q = p / dst * 2 - 1; return enc(c * edge(t, 0.02) * (1 - 0.10 * dot(q, q))); }
            """, Curve, Scan, Mask(0.4), Bright(1.15)),
        ["CRT Geom"] = new(Tube + """
            half4 main(float2 p) { float2 t = (tube(p / dst, curve) - 0.5) / over + 0.5; float2 uv = t * size; float3 c; @beam(c, uv, 0.12, scan); c *= magenta(p / dst * size / px, mask) * bright; return enc(c * edge(t, corner)); }
            """, Curve, Corner, P("over", "Overscan", 1, 0.9, 1.1, 0.005), Scan, Mask(0.3), Bright(1.1)),
        ["CRT Geom Deluxe"] = new(Tube + """
            half4 main(float2 p) { float2 t = (tube(p / dst, curve) - 0.5) / over + 0.5; float2 uv = t * size; float3 c; @beam(c, uv, 0.1, scan); c *= slot(p / dst * size / px, mask) * bright; float3 h; @halo(h, uv, 1.8); c = mix(c, h, glow * 0.45) + h * glow * 0.1; return enc(c * edge(t, corner)); }
            """, Curve, Corner, P("over", "Overscan", 1, 0.9, 1.1, 0.005), Scan, Mask(0.4), Glow(0.5), Bright(1.15)),
        ["CRT Royale Kurozumi"] = new(Tube + """
            half4 main(float2 p) { float2 t = tube(p / dst, curve); float2 uv = t * size; float3 c; @beam(c, uv, 0.25, 1.5 * scan); c *= grille(p / dst * size / px, mask) * bright; float3 h; @halo(h, uv, 1.3); c += h * glow * 0.35; return enc(c * edge(t, 0.002)); }
            """, P("curve", "Curvature", 0, 0, 3, 0.1), Scan, Mask(0.5), Glow(0.5), Bright(1.6)),
        ["MAME HLSL"] = new(Tube + """
            half4 main(float2 p) { float2 t = tube(p / dst, curve * 0.8); float2 uv = t * size; float d = conv * 0.5; float3 c; float3 x; @beam(x, uv - float2(d, 0), 0.0, 0.8 * scan); c.r = x.r; @beam(x, uv, 0.0, 0.8 * scan); c.g = x.g; @beam(x, uv + float2(d, 0), 0.0, 0.8 * scan); c.b = x.b;
             float l = dot(c, float3(0.299, 0.587, 0.114)); c = mix(float3(l), c, sat) * dots(p / dst * size / px, mask) * bright; float3 h; @halo(h, uv, 2.5); c += h * glow * 0.25; float2 q = p / dst * 2 - 1; return enc(c * edge(t, 0.025) * (1 - vig * 0.18 * dot(q, q))); }
            """, Curve, Scan, Mask(0.35), P("conv", "Convergence", 0.3, 0, 2, 0.05), Glow(0.3), P("sat", "Saturation", 1.1, 0, 2, 0.05), P("vig", "Vignette", 1, 0, 3, 0.1), Bright(1.1)),

        ["Dither"] = new("""
            float bayer2(float2 a) { a = floor(a); return fract(a.x / 2 + a.y * a.y * 0.75); }
            half4 main(float2 p) { float2 uv = p / dst * size; half4 c = at(uv); float2 q = floor(uv * detail); float b = bayer2(q * 0.5) * 0.25 + bayer2(q); float n = max(levels - 1, 1); float3 v = floor(float3(c.rgb) * n + b * 0.94 + 0.03) / n; return half4(half3(mix(float3(c.rgb), v, amount)), 1); }
            """, P("levels", "Color Levels", 4, 2, 16, 1), P("detail", "Pattern Detail", 2, 1, 4, 1), P("amount", "Strength", 1, 0, 1, 0.05)),
        ["Halftone"] = new("""
            float ink(float2 q, float a, float v) { float2 r = float2(q.x * cos(a) - q.y * sin(a), q.x * sin(a) + q.y * cos(a)); float2 g = fract(r) - 0.5; float s = max(px.x, px.y) / max(cell, 0.1); float d = sqrt(clamp(v, 0, 1)) * 0.5642; return 1 - clamp((length(g) - d) / (s * 1.2) + 0.5, 0, 1); }
            half4 main(float2 p) { float2 uv = p / dst * size; float2 q = uv / max(cell, 0.1); float3 o0; @bil(o0, uv); float3 c = 1 - o0; c = c * c * (0.6 + 0.4 * c); float k = min(c.r, min(c.g, c.b)) * 0.92; float3 o = float3(1 - ink(q, 0.2618, c.r - k), 1 - ink(q, 1.309, c.g - k), 1 - ink(q, 0, c.b - k)) * (1 - ink(q, 0.7854, k)); return half4(half3(mix(o0, o, amount)), 1); }
            """, P("cell", "Dot Size", 1.6, 0.5, 6, 0.1), P("amount", "Strength", 0.9, 0, 1, 0.05)),
        ["LCD PSP"] = new("""
            float bar(float x, float c) { float d = abs(x - c); return exp(-d * d * 14); }
            half4 main(float2 p) { float2 uv = p / dst * size; float3 c = pow(float3(area(uv).rgb), float3(2.2)); c = float3(dot(c, float3(0.84, 0.20, -0.04)), dot(c, float3(0.06, 0.85, 0.09)), dot(c, float3(0.02, 0.10, 0.88))) * 1.0;
             float2 f = fract(uv); float a = clamp(0.35 / px.x - 0.7, 0, 1); float3 s = float3(bar(f.x, 0.17) + bar(f.x, 1.17), bar(f.x, 0.5), bar(f.x, 0.83) + bar(f.x, -0.17)); float y = 1 - soft(0.7, 1, abs(f.y - 0.5) * 2) * 0.55; c *= mix(float3(1), (0.35 + s * 1.15) * y, grid * a) * bright; return half4(half3(pow(clamp(c, 0, 1), float3(1 / 2.2))), 1); }
            """, P("grid", "Grid Strength", 0.7, 0, 1, 0.05), P("bright", "Brightness", 1.15, 0.8, 2, 0.05)),
        ["Motion Blur"] = new("half4 main(float2 p) { return area(p / dst * size); }", P("trail", "Trail Length", 0.6, 0, 0.95, 0.05)), // iz, Filters.Draw'da önceki karelerle karıştırılarak yapılır

        ["NTSC"] = new(Composite + """
            half4 main(float2 p) { float2 uv = p / dst * size; float f = floor(time * 60 + 0.5); float3 c = cable(uv, art, bleed, (f - 2 * floor(f / 2)) * 0.5); float s = 0.5 + 0.5 * cos((fract(uv.y) - 0.5) * 6.2831853); return half4(half3(c * mix(1.0, 0.72 + 0.38 * s, fade() * scan)), 1); }
            """, P("art", "Artifacts", 0.5, 0, 1, 0.05), P("bleed", "Color Bleed", 0.6, 0, 1.5, 0.05), P("scan", "Scanline Weight", 0.5, 0, 1.5, 0.05)),
        ["NTSC VCR"] = new(Composite + """
            half4 main(float2 p) { float2 uv = p / dst * size; float l = floor(uv.y); uv.x += (rnd(float2(l, floor(time * 30))) - 0.5) * 0.7 * jitter; float f = floor(time * 60 + 0.5); float3 c = cable(uv, art, bleed, (f - 2 * floor(f / 2)) * 0.5);
             c = c * 0.93 + 0.03; c += (rnd(float2(floor(uv.x * 1.5), l) + fract(time) * 7) - 0.5) * noise * 0.22; float s = 0.5 + 0.5 * cos((fract(uv.y) - 0.5) * 6.2831853); return half4(half3(clamp(c * mix(1.0, 0.75 + 0.33 * s, fade() * 0.6), 0, 1)), 1); }
            """, P("art", "Artifacts", 0.6, 0, 1, 0.05), P("bleed", "Color Bleed", 1.1, 0, 1.5, 0.05), P("noise", "Noise", 0.5, 0, 1, 0.05), P("jitter", "Jitter", 0.4, 0, 1, 0.05)),
        ["VHS"] = new("""
            float3 yiq(float3 c) { return float3(dot(c, float3(0.299, 0.587, 0.114)), dot(c, float3(0.596, -0.274, -0.322)), dot(c, float3(0.211, -0.523, 0.312))); }
            half4 main(float2 p) { float2 t = p / dst; float2 uv = t * size; float l = floor(uv.y); float band = fract(time * 0.11); float d = abs(t.y - band); float tear = soft(0.05, 0, d) * wave;
             uv.x += (sin(time * 2.1 + t.y * 9) * 0.35 + sin(time * 5.3 + t.y * 31) * 0.15) * wave + (rnd(float2(l, floor(time * 24))) - 0.5) * tear * 9; uv.x += soft(0.965, 1, t.y) * sin(t.y * 90 + time * 21) * 6 * wave;
             float y = 0; float2 iq = float2(0); float3 a; for (int i = 0; i < 9; i++) { float o = float(i); @bil(a, uv + float2((o - 4) * 0.3, 0)); y += yiq(a).x / 9; @bil(a, uv - float2(o * 0.8 * smear - 0.8, 0)); iq += yiq(a).yz / 9; }
             @bil(a, uv); float sharp = yiq(a).x; y = mix(y, sharp, 0.45) + (sharp - y) * 0.25; float n = rnd(float2(floor(uv.x * 1.3), l) + fract(time * 1.7) * 11) - 0.5; y += n * noise * 0.2 + (rnd(float2(floor(uv.x / 5), l) + floor(time * 24) * 0.37) > 0.985 ? 1.0 : 0.0) * tear * 0.7; y = y * 0.92 + 0.035; iq *= 1.05;
             return half4(half3(clamp(float3(y + 0.956 * iq.x + 0.621 * iq.y, y - 0.272 * iq.x - 0.647 * iq.y, y - 1.106 * iq.x + 1.703 * iq.y), 0, 1)), 1); }
            """, P("wave", "Tape Wobble", 0.6, 0, 1.5, 0.05), P("smear", "Color Bleed", 0.7, 0, 2, 0.05), P("noise", "Noise", 0.5, 0, 1, 0.05)),

        ["SABR"] = new(Edges + "half4 main(float2 p) { float3 r; @smart(r, p / dst * size, 0.32); return half4(half3(r), 1); }"),
        ["Smooth"] = new("half4 main(float2 p) { float2 uv = p / dst * size; float2 q = uv - 0.5; float2 f = fract(q); f = f * f * f * (f * (f * 6 - 15) + 10); float2 b = floor(q) + 0.5; return mix(mix(at(b), at(b + float2(1, 0)), half(f.x)), mix(at(b + float2(0, 1)), at(b + float2(1, 1)), half(f.x)), half(f.y)); }"),
        ["xBRZ Freescale"] = new(Edges + "half4 main(float2 p) { float3 r; float w = clamp(max(px.x, px.y) * 0.75, 0.02, 0.5); @smart(r, p / dst * size, w); return half4(half3(r), 1); }"),
        ["xBRZ Multipass Freescale"] = new(Edges + """
            half4 main(float2 p) { float2 uv = p / dst * size; float w = clamp(max(px.x, px.y) * 0.75, 0.02, 0.5); float2 o = px * 0.25 + 0.06; float3 a; float3 b; @smart(a, uv - o, w); @smart(b, uv + o, w); return half4(half3((a + b) * 0.5), 1); }
            """),
    };
}