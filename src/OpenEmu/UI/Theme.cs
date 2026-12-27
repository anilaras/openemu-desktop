using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using OpenEmu.Core;

namespace OpenEmu.UI;

/// <summary>
/// Görünüm seçimleri (OEAppearance.swift; değerler aynıdır). Arayüz koyu renklerle yazılmıştır; açık görünümde <see cref="C"/> bu renkleri
/// karşılıklarına çevirir. Oyun ekranı, kontrol çubuğu ve ahşap sayfa gibi hep aynı kalan yerler <see cref="Dk"/> kullanır.
/// </summary>
public static class Look
{
    public const string AppKey = "OEAppearance", HudKey = "OEHUDBarAppearance", ControlsKey = "OEControlsPrefsAppearance";
    public const int System_ = 0, Dark = 1, LightValue = 2, Wood = 0, Vibrant = 1, WoodVibrant = 2;

    /// <summary>Açılışta bir kez belirlenir; değişiklik uygulama yeniden başlayınca geçerli olur.</summary>
    public static bool Light { get; } = Settings.Get(AppKey, Dark) switch { LightValue => true, System_ => SystemIsLight(), _ => false };
    static bool SystemIsLight() { try { return Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant == PlatformThemeVariant.Light; } catch (Exception e) { Log.Write($"sistem görünümü: {e.Message}"); return false; } }

    public static int Controls => Settings.Get(ControlsKey, Wood);
    /// <summary>Açık/koyu çifti olan görsel (blank_slate_*).</summary>
    public static string Art(string name) => Light ? name : name + "_dark";

    // Gri tonların açık görünümdeki karşılığı: zemin koyudan açığa, yazı açıktan koyuya döner; çizgiler zeminden biraz koyu kalır.
    static readonly (int From, int To)[] Greys =
    {
        (0x00, 0xB8), (0x18, 0xC4), (0x1A, 0xFF), (0x23, 0xFC), (0x2C, 0xF4), (0x3F, 0xEC), (0x46, 0xE4), (0x50, 0xD8), (0x5A, 0xC6), (0x70, 0xB2),
        (0x7C, 0x90), (0x9B, 0x72), (0xB4, 0x5A), (0xD0, 0x3A), (0xE4, 0x24), (0xFF, 0x12),
    };

    public static uint Map(uint rgb)
    {
        int r = (int)(rgb >> 16 & 255), g = (int)(rgb >> 8 & 255), b = (int)(rgb & 255), max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        if (max - min <= 14)
        {
            var l = (max + min) / 2; var i = 1; while (i < Greys.Length - 1 && Greys[i].From < l) i++; var (x0, y0) = Greys[i - 1]; var (x1, y1) = Greys[i];
            var v = (uint)Math.Clamp((int)Math.Round(y0 + (double)(l - x0) / (x1 - x0) * (y1 - y0)), 0, 255); return v << 16 | v << 8 | v;
        }
        // Koyu zemin için açılmış renkler (bağlantı mavisi gibi) beyaz üzerinde okunacak kadar koyultulur.
        var k = (max + min) / 510.0; if (k <= 0.64) return rgb; var h = new HslColor(Color.FromUInt32(0xFF000000 | rgb)); return new HslColor(1, h.H, h.S, 0.42).ToRgb().ToUInt32() & 0xFFFFFF;
    }
}

/// <summary>Görünüme göre değişen renk ve fırçalar.</summary>
public static class C
{
    public static IBrush B(uint rgb, double a = 1) => Dk.B(Look.Light && (a >= 0.9 || rgb != 0) ? Look.Map(rgb) : rgb, a);
    public static IBrush V(params uint[] stops) => Dk.V(Look.Light ? stops.Select(Look.Map).ToArray() : stops);
    /// <summary>White: en belirgin yazı (açık görünümde siyaha yakın).</summary>
    public static readonly IBrush White = B(0xFFFFFF), Clear = Brushes.Transparent;
    public static readonly IBrush Text = B(0xE4E4E4), Dim = B(0x9A9A9A), Accent = Dk.B(0x3E80DE), AccentGray = Dk.B(Look.Light ? 0xDCDCDCu : 0x9C9C9C);
    public static readonly IBrush WindowBg = B(0x323232), Control = Look.Light ? Dk.V(0xFFFFFF, 0xF4F4F4) : Dk.V(0x6A6A6A, 0x616161), ControlDown = Dk.B(Look.Light ? 0xDADADAu : 0x7E7E7E);
    /// <summary>Onay kutusunun boş hâli ve düğmelerin kenarı.</summary>
    public static readonly IBrush Box = Look.Light ? Dk.V(0xFFFFFF, 0xF8F8F8) : Dk.V(0x5A5A5A, 0x666666), Edge = Dk.B(0, Look.Light ? 0.28 : 0.25);
    /// <summary>Kabartma yazının altındaki gölge.</summary>
    public static readonly IBrush Emboss = Look.Light ? Dk.B(0xFFFFFF, 0.7) : Dk.B(0, 0.8);
}

/// <summary>Görünümden bağımsız renk ve fırçalar.</summary>
public static class Dk
{
    static readonly Dictionary<uint, IBrush> Cache = new();
    public static IBrush B(uint rgb, double a = 1)
    {
        var argb = (uint)Math.Round(a * 255) << 24 | rgb;
        if (!Cache.TryGetValue(argb, out var b)) Cache[argb] = b = new SolidColorBrush(Color.FromUInt32(argb)).ToImmutable();
        return b;
    }
    public static IBrush V(params uint[] stops)
    {
        var g = new LinearGradientBrush { StartPoint = RelativePoint.TopLeft, EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative) };
        for (var i = 0; i < stops.Length; i++) g.GradientStops.Add(new GradientStop(Color.FromUInt32(0xFF000000 | stops[i]), stops.Length == 1 ? 0 : i / (stops.Length - 1.0)));
        return g.ToImmutable();
    }
    public static readonly IBrush White = Brushes.White, Clear = Brushes.Transparent, Text = B(0xE4E4E4), Dim = B(0x9A9A9A), Accent = B(0x3E80DE);
}
