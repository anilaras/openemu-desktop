using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using OpenEmu.Core;
using OpenEmu.Emulation;
using SkiaSharp;

namespace OpenEmu.UI;

/// <summary>Gölgelendirici parametresi (ShaderParamValue karşılığı).</summary>
public sealed record FilterParam(string Name, string Desc, double Default, double Min, double Max, double Step);

/// <summary>Görüntü filtreleri. Orijinaldeki slang gölgelendiricilerin yerine Skia (SkSL) ile yazılmış küçük bir set.</summary>
public static class Filters
{
    public static readonly string[] Names = { "Pixellate", "Nearest Neighbor", "Linear", "CRT", "Scanlines", "LCD", "Scale2x" };

    static readonly Dictionary<string, FilterParam[]> Params = new()
    {
        ["CRT"] = new FilterParam[] { new("curve", "Curvature", 1, 0, 3, 0.1), new("scan", "Scanline Weight", 1, 0, 1.5, 0.05), new("mask", "Mask Strength", 1, 0, 2, 0.1), new("bright", "Brightness", 1.25, 1, 1.8, 0.05), new("vig", "Vignette", 1, 0, 3, 0.1) },
        ["Scanlines"] = new FilterParam[] { new("scan", "Scanline Weight", 1, 0, 1.5, 0.05), new("bright", "Brightness", 1.15, 1, 1.6, 0.05) },
        ["LCD"] = new FilterParam[] { new("grid", "Grid Strength", 0.35, 0, 1, 0.05), new("bright", "Brightness", 1, 0.8, 1.5, 0.05) },
    };
    public static IReadOnlyList<FilterParam> ParamsOf(string name) => Params.GetValueOrDefault(name) ?? Array.Empty<FilterParam>();

    // size: kaynak boyutu, px: bir fiziksel ekran pikselinin kaynaktaki karşılığı
    const string Head = "uniform shader src; uniform float2 size; uniform float2 dst; uniform float2 px;\nfloat soft(float a, float b, float x) { float t = clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }\nhalf4 at(float2 c) { return TEX(clamp(floor(c), float2(0), size - 1) + 0.5); }\n" +
        "half4 area(float2 uv) { float2 lo = uv - px * 0.5; float2 hi = uv + px * 0.5; float2 w = clamp((hi - floor(hi)) / px, 0, 1);\n return mix(mix(at(lo), at(float2(hi.x, lo.y)), half(w.x)), mix(at(float2(lo.x, hi.y)), at(hi), half(w.x)), half(w.y)); }\n";
    static readonly Dictionary<string, string> Code = new()
    {
        ["Pixellate"] = "half4 main(float2 p) { return area(p / dst * size); }",
        ["Scanlines"] = "half4 main(float2 p) { float2 uv = p / dst * size; half4 c = area(uv); float s = 0.5 + 0.5 * cos((fract(uv.y) - 0.5) * 6.2831853); float a = clamp(0.5 / px.y - 0.5, 0, 1) * scan; return half4(c.rgb * half(mix(1.0, 0.45 + 0.6 * s, a) * mix(1.0, bright, min(a, 1.0))), 1); }",
        ["LCD"] = "half4 main(float2 p) { float2 uv = p / dst * size; half4 c = area(uv); float2 g = abs(fract(uv) - 0.5) * 2; float a = clamp(0.5 / px.y - 0.5, 0, 1); float e = 1 - grid * a * max(soft(0.75, 1.0, g.x), soft(0.75, 1.0, g.y)); return half4(c.rgb * half(e * bright), 1); }",
        ["CRT"] = "half4 main(float2 p) { float2 q = p / dst * 2 - 1; float2 k = q * (1 + float2(q.y * q.y * 0.018, q.x * q.x * 0.028) * curve); float2 t = k * 0.5 + 0.5; if (t.x < 0 || t.y < 0 || t.x > 1 || t.y > 1) return half4(0, 0, 0, 1);\n" +
            " float2 uv = t * size; float2 f = fract(uv.xx - 0.5); half4 c = mix(at(float2(uv.x - 0.5, uv.y)), at(float2(uv.x + 0.5, uv.y)), half(soft(0.15, 0.85, f.x)));\n" +
            " float l = dot(c.rgb, half3(0.3, 0.59, 0.11)); float a = clamp(0.5 / px.y - 0.5, 0, 1); float y = abs(fract(uv.y) - 0.5) * 2; float s = exp(-y * y * (2.6 - 1.7 * l) * scan); float3 rgb = c.rgb * mix(1.0, s * bright, a);\n" +
            " float m = (floor(uv.x / px.x) - 3 * floor(floor(uv.x / px.x) / 3)); float3 dots = float3(1 - 0.14 * mask); if (m < 1) dots.r = 1 + 0.14 * mask; else if (m < 2) dots.g = 1 + 0.14 * mask; else dots.b = 1 + 0.14 * mask; rgb = rgb * mix(float3(1), dots, a); float v = 1 - 0.08 * vig * dot(q, q); return half4(half3(rgb * v), 1); }",
        ["Scale2x"] = "half same(half4 a, half4 b) { half3 d = abs(a.rgb - b.rgb); return d.r + d.g + d.b < 0.02 ? 1 : 0; }\nhalf4 main(float2 p) { float2 uv = p / dst * size; float2 c = floor(uv) + 0.5; float2 f = fract(uv); half4 e = at(c); half4 b = at(c + float2(0, -1)); half4 h = at(c + float2(0, 1)); half4 d = at(c + float2(-1, 0)); half4 g = at(c + float2(1, 0));\n" +
            " if (same(b, h) > 0.5 || same(d, g) > 0.5) return e; half4 v = f.y < 0.5 ? b : h; half4 s = f.x < 0.5 ? d : g; return same(v, s) > 0.5 ? s : e; }",
    };
    static readonly Dictionary<string, SKRuntimeEffect?> Cache = new();

    static SKRuntimeEffect? Effect(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var e)) return e; if (!Code.TryGetValue(name, out var body)) return Cache[name] = null; string? err = null;
            var head = Head + string.Concat(ParamsOf(name).Select(p => $"uniform float {p.Name};\n"));
            foreach (var tex in new[] { "src.eval", "sample" }) // Skia sürümüne göre iki yazım
            {
                var src = head.Replace("TEX(", tex == "sample" ? "sample(src, " : "src.eval(") + body; e = SKRuntimeEffect.Create(src, out err); if (e is not null) break;
            }
            if (e is null) Log.Write($"filtre {name}: {err}"); return Cache[name] = e;
        }
    }
    public static bool Available(string name) => name is "Nearest Neighbor" or "Linear" || Effect(name) is not null;

    public static void Draw(SKCanvas c, SKImage img, SKRect r, string filter, IReadOnlyDictionary<string, double> values, float scale, bool gpu)
    {
        if (!gpu) { DrawRaster(c, img, r, filter, scale); return; }
        using var paint = new SKPaint { IsAntialias = false, FilterQuality = filter == "Nearest Neighbor" ? SKFilterQuality.None : SKFilterQuality.Medium };
        if (filter is "Nearest Neighbor" or "Linear" || Effect(filter) is not { } fx) { c.DrawImage(img, r, paint); return; }
        using var tex = img.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp);
        var u = new SKRuntimeEffectUniforms(fx); u["size"] = new float[] { img.Width, img.Height }; u["dst"] = new[] { r.Width, r.Height }; u["px"] = new[] { Math.Min(1, img.Width / (r.Width * scale)), Math.Min(1, img.Height / (r.Height * scale)) };
        foreach (var p in ParamsOf(filter)) u[p.Name] = (float)values.GetValueOrDefault(p.Name, p.Default);
        var ch = new SKRuntimeEffectChildren(fx) { ["src"] = tex }; using var sh = fx.ToShader(true, u, ch); paint.Shader = sh;
        c.Save(); c.Translate(r.Left, r.Top); c.DrawRect(0, 0, r.Width, r.Height, paint); c.Restore();
    }

    /// <summary>
    /// Ekran kartı yokken kullanılan yol. Skia'nın yazılım çizicisi SkSL'i desteklemez ve süreci düşürür;
    /// bu yüzden aynı görünüm önce tam sayı katı büyütme, sonra yumuşak ölçekleme ve çizgilerle elde edilir.
    /// </summary>
    static void DrawRaster(SKCanvas c, SKImage img, SKRect r, string filter, float scale)
    {
        using var paint = new SKPaint { FilterQuality = filter is "Linear" ? SKFilterQuality.Low : SKFilterQuality.None };
        float kx = r.Width * scale / img.Width, ky = r.Height * scale / img.Height; var n = (int)Math.Clamp(Math.Ceiling(Math.Max(kx, ky)), 1, 8);
        if (filter is "Nearest Neighbor" or "Linear" || n < 2 || (long)img.Width * n * img.Height * n > 12_000_000) { c.DrawImage(img, r, paint); return; }
        using var big = SKSurface.Create(new SKImageInfo(img.Width * n, img.Height * n, SKColorType.Bgra8888, SKAlphaType.Opaque)); if (big is null) { c.DrawImage(img, r, paint); return; }
        big.Canvas.DrawImage(img, new SKRect(0, 0, img.Width * n, img.Height * n), paint);
        if (n >= 3 && filter is "CRT" or "Scanlines" or "LCD")
        {
            using var dark = new SKPaint { Color = new SKColor(0, 0, 0, (byte)(filter == "LCD" ? 80 : 110)) };
            for (var y = 0; y < img.Height; y++) big.Canvas.DrawRect(0, (y + 1) * n - 1, img.Width * n, 1, dark);
            if (filter == "LCD") for (var x = 0; x < img.Width; x++) big.Canvas.DrawRect((x + 1) * n - 1, 0, 1, img.Height * n, dark);
        }
        using var snap = big.Snapshot(); paint.FilterQuality = SKFilterQuality.Low; c.DrawImage(snap, r, paint);
    }
}

/// <summary>Kullanıcının adlandırdığı parametre takımı.</summary>
public sealed class ShaderPreset
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N"); public string Name { get; set; } = ""; public string Shader { get; set; } = "";
    public Dictionary<string, double> Params { get; set; } = new(); public DateTime Created { get; set; } = DateTime.Now;
}

/// <summary>Sistem başına seçili gölgelendirici, parametreleri ve ön ayarlar (ShaderControl.swift).</summary>
public static class Shaders
{
    static readonly Dictionary<string, (string Name, Dictionary<string, double> Values, string? Preset)> Cache = new();
    public static event Action? Changed;
    static Shaders() => Settings.Changed += k => { if (k.StartsWith("videoShader") || k.StartsWith("shaderPreset")) { lock (Cache) Cache.Clear(); Dispatcher.UIThread.Post(() => Changed?.Invoke()); } };

    public static List<ShaderPreset> Presets => Settings.Get("shaderPresets", new List<ShaderPreset>());
    public static (string Name, Dictionary<string, double> Values, string? Preset) For(GameSystem s)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(s.Id, out var hit)) return hit;
            if (Settings.Get($"shaderPreset.{s.Id}", "") is { Length: > 0 } id && Presets.FirstOrDefault(p => p.Id == id) is { } preset) return Cache[s.Id] = (preset.Shader, preset.Params, preset.Id);
            var name = Settings.Get($"videoShader.{s.Id}", Settings.Shader); return Cache[s.Id] = (name, Settings.Get($"videoShaderParams.{s.Id}.{name}", new Dictionary<string, double>()), null);
        }
    }
    public static string DefaultPresetName(GameSystem s, string shader) => L.F("Default %@ preset for %@", shader, s.Name);
    public static void Select(GameSystem s, string shader) { Settings.Remove($"shaderPreset.{s.Id}"); Settings.Set($"videoShader.{s.Id}", shader); }
    public static void Select(GameSystem s, ShaderPreset p) => Settings.Set($"shaderPreset.{s.Id}", p.Id);
    /// <summary>Kaydırıcı sürüklenirken yalnızca görüntüyü günceller; kalıcı kayıt <see cref="Save"/> ile yapılır.</summary>
    public static void Preview(GameSystem s, Dictionary<string, double> values) { var c = For(s); lock (Cache) Cache[s.Id] = (c.Name, values, c.Preset); Changed?.Invoke(); }
    public static void Save(GameSystem s, Dictionary<string, double> values)
    {
        var c = For(s); var changed = values.Where(v => Filters.ParamsOf(c.Name).Any(p => p.Name == v.Key && Math.Abs(p.Default - v.Value) > 1e-9)).ToDictionary(v => v.Key, v => v.Value);
        if (c.Preset is null) { Settings.Set($"videoShaderParams.{s.Id}.{c.Name}", changed); return; }
        var l = Presets; if (l.FirstOrDefault(p => p.Id == c.Preset) is { } preset) { preset.Params = changed; Settings.Set("shaderPresets", l); }
    }
    public static void Store(ShaderPreset p) { var l = Presets; l.RemoveAll(x => x.Id == p.Id); l.Add(p); Settings.Set("shaderPresets", l); }
    public static void Delete(ShaderPreset p) { var l = Presets; l.RemoveAll(x => x.Id == p.Id); Settings.Set("shaderPresets", l); }
    /// <summary>Genel varsayılanı değiştirir ve sistemlere özel seçimleri sıfırlar (PrefGameplayController).</summary>
    public static void SetGlobal(string name) { Settings.RemoveWhere(k => k.StartsWith("videoShader.")); Settings.Shader = name; }
}

/// <summary>Oyun görüntüsünü en-boy oranını koruyarak çizer.</summary>
public sealed class GameScreen : Control
{
    readonly GameSession _s; TaskCompletionSource<byte[]?>? _want;
    /// <summary>Tam ekranda sabit ölçek isteniyorsa görüntünün boyutu; null: alanı doldur.</summary>
    public Func<Size?>? Fixed;
    public GameScreen(GameSession s) { _s = s; s.FrameReady += InvalidateVisual; s.GeometryChanged += InvalidateVisual; }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); Shaders.Changed += InvalidateVisual; }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); Shaders.Changed -= InvalidateVisual; }

    public Rect Picture
    {
        get
        {
            var b = Bounds.Size; if (b.Width < 1 || b.Height < 1) return default; double w = b.Width, h = w / _s.Aspect; if (h > b.Height + 0.5) { h = b.Height; w = h * _s.Aspect; }
            if (Fixed?.Invoke() is { } f && f.Width <= b.Width + 1 && f.Height <= b.Height + 1) (w, h) = (f.Width, f.Height);
            return new Rect(Math.Round((b.Width - w) / 2), Math.Round((b.Height - h) / 2), Math.Round(w), Math.Round(h));
        }
    }

    /// <summary>Ekranda görünen (filtre uygulanmış) görüntüyü PNG olarak döndürür; çizilemiyorsa null.</summary>
    public async Task<byte[]?> Capture()
    {
        var t = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously); _want = t; InvalidateVisual();
        if (await Task.WhenAny(t.Task, Task.Delay(800)) == t.Task) return await t.Task;
        _want = null; return null;
    }

    public override void Render(DrawingContext c)
    {
        IBrush bg = Brushes.Black; if (TopLevel.GetTopLevel(this) is Window { WindowState: WindowState.FullScreen } && Color.TryParse(Settings.Get("gameViewBackgroundColor", ""), out var col)) bg = new SolidColorBrush(col);
        c.FillRectangle(bg, new Rect(Bounds.Size)); if (_s.Snapshot() is not { } img) return;
        var f = Shaders.For(_s.System); c.Custom(new Op(img, Picture, new Rect(Bounds.Size), f.Name, f.Values, (float)(TopLevel.GetTopLevel(this)?.RenderScaling ?? 1), Interlocked.Exchange(ref _want, null)));
    }

    sealed class Op : ICustomDrawOperation
    {
        readonly SKImage _img; readonly Rect _r; readonly string _f; readonly IReadOnlyDictionary<string, double> _v; readonly float _k; TaskCompletionSource<byte[]?>? _want; public Rect Bounds { get; }
        public Op(SKImage i, Rect r, Rect b, string f, IReadOnlyDictionary<string, double> v, float k, TaskCompletionSource<byte[]?>? want) { _img = i; _r = r; Bounds = b; _f = f; _v = v; _k = k; _want = want; }
        public void Dispose() => _img.Dispose();
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? o) => false;
        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) is not ISkiaSharpApiLeaseFeature f) return; using var l = f.Lease();
            var r = new SKRect((float)_r.X, (float)_r.Y, (float)_r.Right, (float)_r.Bottom); if (r.Width < 1 || r.Height < 1) return;
            try { Filters.Draw(l.SkCanvas, _img, r, _f, _v, _k, l.GrContext is not null); } catch (Exception e) { Log.Write($"çizim: {e.Message}"); }
            if (Interlocked.Exchange(ref _want, null) is not { } want) return;
            try { want.TrySetResult(Shoot(l.GrContext, r)); } catch (Exception e) { Log.Write($"ekran görüntüsü: {e.Message}"); want.TrySetResult(null); }
        }
        byte[]? Shoot(GRContext? gr, SKRect r)
        {
            var info = new SKImageInfo((int)(r.Width * _k), (int)(r.Height * _k), SKColorType.Rgba8888, SKAlphaType.Premul); using var s = gr is null ? SKSurface.Create(info) : SKSurface.Create(gr, false, info); if (s is null) return null;
            s.Canvas.Clear(SKColors.Black); s.Canvas.Scale(_k); Filters.Draw(s.Canvas, _img, new SKRect(0, 0, r.Width, r.Height), _f, _v, _k, gr is not null); s.Canvas.Flush();
            using var o = s.Snapshot(); using var cpu = o.ToRasterImage(); using var data = cpu.Encode(SKEncodedImageFormat.Png, 100); return data.ToArray();
        }
    }
}

/// <summary>"Shader Parameters" penceresi (ShaderParametersViewController.swift).</summary>
public sealed class ShaderWindow : AppWindow
{
    readonly GameSystem _s; readonly PopupButton _shader, _preset; readonly StackPanel _rows = new() { Spacing = 10, Margin = new(18, 14) }; Dictionary<string, double> _values = new(); readonly DispatcherTimer _save; string _shown = "";
    static string O(string k) => L.T(k, "OEControls");
    public ShaderWindow(GameSystem s)
    {
        _s = s; Width = 440; Height = 330; MinWidth = 340; MinHeight = 200; Title = L.T("Shader Parameters"); WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        _shader = new(() => Filters.Names.Where(Filters.Available).Select(n => (Control)M.Item(n, () => Shaders.Select(_s, n), check: n == Shaders.For(_s).Name))) { Width = 170 };
        _preset = new(() =>
        {
            var c = Shaders.For(_s); var mine = Shaders.Presets.Where(p => p.Shader == c.Name).OrderBy(p => p.Name).ThenBy(p => p.Created).ToList();
            return mine.Select(p => (Control)M.Item(p.Name, () => Shaders.Select(_s, p), check: p.Id == c.Preset)).Append(M.Item(Shaders.DefaultPresetName(_s, c.Name), () => Shaders.Select(_s, c.Name), check: c.Preset is null));
        });
        var gear = new IconButton(c => Img.Get("hud_options").Tint(c, new Rect(2, 2, 14, 14), C.B(0xD4D4D4), new Rect(0, 0, 14, 14)), L.T("Options"), b => M.Show(b, Actions())) { Width = 18, Height = 18, Margin = new(8, 0, 14, 0) };
        _save = new(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => { _save!.Stop(); Shaders.Save(_s, _values); }); _save.Stop();
        var title = T.Block(L.T("Parameters"), 13, FontWeight.SemiBold); title.VerticalAlignment = VerticalAlignment.Center; title.Margin = new(78, 0, 0, 0);
        var top = new DockPanel { Height = 38, Background = C.V(0x3F3F3F, 0x2F2F2F) }; _shader.Margin = new(0, 0, 14, 0); top.Children.Add(_shader.Dock(Avalonia.Controls.Dock.Right)); top.Children.Add(title); DragHandle(top);
        var bar = new Panel { Children = { top, new TrafficLights(this) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new(10, 0, 0, 0) } } };
        var second = new DockPanel { Height = 34, Background = C.B(0x2F2F2F) }; _preset.Margin = new(14, 0, 0, 0); second.Children.Add(gear.Dock(Avalonia.Controls.Dock.Right)); second.Children.Add(_preset);
        var d = new DockPanel { Background = C.B(0x292929) }; d.Children.Add(bar.Dock(Avalonia.Controls.Dock.Top)); d.Children.Add(second.Dock(Avalonia.Controls.Dock.Top)); d.Children.Add(Kit.Scroll(_rows)); Body = d;
        Shaders.Changed += Sync; Closed += (_, _) => { Shaders.Changed -= Sync; if (_save.IsEnabled) { _save.Stop(); Shaders.Save(_s, _values); } }; KeyDown += (_, e) => { if (e.Key == Key.Escape || e.Cmd() && e.Key == Key.W) Close(); }; Sync();
    }
    void Sync()
    {
        var c = Shaders.For(_s); _shader.Set(c.Name); _preset.Set(Shaders.Presets.FirstOrDefault(p => p.Id == c.Preset)?.Name ?? Shaders.DefaultPresetName(_s, c.Name));
        var key = c.Name + "/" + c.Preset; if (key == _shown) return; _shown = key; Build(c.Name, c.Values);
    }
    void Build(string name, Dictionary<string, double> values)
    {
        _rows.Children.Clear(); _values = new(values); var ps = Filters.ParamsOf(name);
        if (ps.Count == 0) { var none = T.Block(L.T("No parameters available."), 13, FontWeight.Normal, C.Dim, TextAlignment.Center); none.Margin = new(0, 70, 0, 0); _rows.Children.Add(none); return; }
        foreach (var p in ps)
        {
            var v = values.GetValueOrDefault(p.Name, p.Default); var g = new Grid { ColumnDefinitions = new("130,*,48") }; var num = T.Block(v.ToString("0.00"), 12, FontWeight.Normal, null, TextAlignment.Right); var sl = new MacSlider(p.Min, p.Max, p.Step, v).Named(p.Desc);
            sl.Changed += x => { num.Text = x.ToString("0.00"); _values[p.Name] = x; Shaders.Preview(_s, new(_values)); _save.Stop(); _save.Start(); };
            Grid.SetColumn(sl, 1); Grid.SetColumn(num, 2); g.Children.Add(T.Block(p.Desc, 12)); g.Children.Add(sl); g.Children.Add(num); _rows.Children.Add(g);
        }
    }
    void Apply(Dictionary<string, double> v) { _save.Stop(); Shaders.Save(_s, v); Build(Shaders.For(_s).Name, v); Shaders.Preview(_s, v); }
    async Task<string?> AskName(string title, string text)
    {
        while (true)
        {
            var a = new Alert { Message = title, InputLabel = L.T("Name:"), InputText = text, Ok = O("Save Preset"), Cancel = L.T("Cancel") }; if (await a.Ask(this) != 1) return null; text = a.Text;
            if (text.Length > 0 && text.IndexOfAny(new[] { '"', '#' }) < 0) return text;
            await Alert.Info_(text.Length == 0 ? L.T("A name is required.") : L.F("Name must not contain “%@.”", text[text.IndexOfAny(new[] { '"', '#' })].ToString()), "", this);
        }
    }
    IEnumerable<Control> Actions()
    {
        var c = Shaders.For(_s); var cur = Shaders.Presets.FirstOrDefault(p => p.Id == c.Preset); var any = Filters.ParamsOf(c.Name).Count > 0;
        yield return M.Item(L.T("New Preset…"), async () => { if (await AskName(L.T("New Shader Preset"), "") is { } n) { var p = new ShaderPreset { Name = n, Shader = c.Name, Params = new(_values) }; Shaders.Store(p); Shaders.Select(_s, p); } });
        yield return M.Item(L.T("Rename Preset…"), async () => { if (cur is not null && await AskName(L.T("Rename Shader Preset"), cur.Name) is { } n) { cur.Name = n; Shaders.Store(cur); } }, cur is not null);
        yield return M.Item(L.T("Delete Shader Preset"), async () => { if (cur is not null && await Alert.Confirm(L.F("Are you sure you want to delete the shader preset called '%@'?", cur.Name), "", L.T("Delete Shader Preset"), this, "deletePreset")) { Shaders.Select(_s, c.Name); Shaders.Delete(cur); } }, cur is not null);
        yield return M.Sep; yield return M.Item(O("Reset All"), () => Apply(new()), any);
        yield return M.Item(L.T("Copy Parameters"), () => { if (Clipboard is not null) _ = Clipboard.SetTextAsync($"$shader=\"{c.Name}\";" + string.Join(';', _values.Select(v => FormattableString.Invariant($"{v.Key}={v.Value}")))); }, any);
        yield return M.Item(L.T("Paste Parameters"), Paste);
    }
    async void Paste()
    {
        if (Clipboard is null || await Clipboard.TryGetTextAsync() is not { } t) return; var m = Regex.Match(t.Trim(), "^\\$shader=\"([^\"]+)\";?(.*)$"); if (!m.Success || !Filters.Names.Contains(m.Groups[1].Value)) return;
        var v = new Dictionary<string, double>(); foreach (var kv in m.Groups[2].Value.Split(';').Select(x => x.Split('='))) if (kv.Length == 2 && double.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) v[kv[0]] = n;
        if (Shaders.For(_s).Name != m.Groups[1].Value) Shaders.Select(_s, m.Groups[1].Value); Apply(v);
    }
}
