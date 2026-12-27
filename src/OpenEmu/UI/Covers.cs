using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OpenEmu.Core;
using SkiaSharp;

namespace OpenEmu.UI;

/// <summary>
/// Kapak resmini panodan ya da sürüklenen veriden alır. Kaynak bir resim dosyası, kopyalanmış bir resim ya da tarayıcıdan gelen bir
/// resim (HTML içindeki adres, bağlantı) olabilir; biçim adları Windows ve X11'de farklıdır.
/// </summary>
public static class Covers
{
    static DataFormat<byte[]> P(string n) => DataFormat.CreateBytesPlatformFormat(n);
    static readonly DataFormat<byte[]>[] Images = { P("image/png"), P("PNG"), P("image/jpeg"), P("JFIF"), P("image/webp"), P("image/gif"), P("image/bmp") };
    static readonly DataFormat<byte[]>[] Html = { P("text/html"), P("HTML Format") }, Links = { P("text/x-moz-url"), P("UniformResourceLocatorW"), P("UniformResourceLocator"), P("text/uri-list") };
    static readonly HashSet<string> Names = Images.Concat(Html).Concat(Links).Select(f => f.Identifier).ToHashSet();
    public static bool IsImageFile(string p) => Path.GetExtension(p).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif";

    /// <summary>Kaynakta bulunanlar; ağdan henüz bir şey indirilmemiştir.</summary>
    public sealed class Found { public List<string> Files = new(); public byte[]? Image; public string? Url; public bool Any => Image is not null || Url is not null || Files is [var f] && IsImageFile(f); }

    /// <summary>Sürüklenen veride kapak olabilecek bir şey var mı? Bırakılana kadar içerik okunmaz.</summary>
    public static bool Offers(IDataTransfer d) => d.Contains(DataFormat.Bitmap) || d.Formats.Any(f => Names.Contains(f.Identifier));

    public static Found From(IDataTransfer d)
    {
        var r = new Found { Files = d.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() ?? new() }; if (r.Files.Count > 0) return r;
        foreach (var f in Html) if (r.Url is null && Try(() => d.TryGetValue(f)) is { } b) r.Url = FromHtml(Text(b));
        foreach (var f in Links) if (r.Url is null && Try(() => d.TryGetValue(f)) is { } b) r.Url = Link(Text(b));
        foreach (var f in Images) r.Image ??= Try(() => d.TryGetValue(f));
        if (r.Image is null && d.Contains(DataFormat.Bitmap) && Try(d.TryGetBitmap) is { } bmp) r.Image = Png(bmp);
        return r;
    }

    public static async Task<Found> FromClipboard(IClipboard c)
    {
        var r = new Found(); IAsyncDataTransfer? data = null; try { data = await c.TryGetDataAsync(); } catch (Exception e) { Log.Write($"pano: {e.Message}"); } if (data is null) return r;
        using (data)
        {
            async Task<byte[]?> Get(DataFormat<byte[]> f) { if (!data.Formats.Any(x => x.Identifier == f.Identifier)) return null; try { return await data.TryGetValueAsync(f) is { Length: > 0 } b ? b : null; } catch (Exception e) { Log.Write($"pano {f.Identifier}: {e.Message}"); return null; } }
            foreach (var f in Images) r.Image ??= await Get(f);
            if (r.Image is null && data.Contains(DataFormat.Bitmap)) try { if (await data.TryGetBitmapAsync() is { } bmp) r.Image = Png(bmp); } catch (Exception e) { Log.Write($"pano resmi: {e.Message}"); }
            if (r.Image is null && data.Contains(DataFormat.File)) try { r.Files = (await data.TryGetFilesAsync())?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() ?? new(); } catch (Exception e) { Log.Write($"pano dosyası: {e.Message}"); }
            if (r.Any || r.Files.Count > 0) return r;
            foreach (var f in Html) if (r.Url is null && await Get(f) is { } b) r.Url = FromHtml(Text(b));
            // Düz metin olarak kopyalanmış resim adresi
            if (r.Url is null && data.Contains(DataFormat.Text)) try { if (await data.TryGetTextAsync() is { Length: < 4000 } t && Regex.IsMatch(t.Trim(), @"^https?://\S+\.(png|jpe?g|webp|gif|bmp)(\?\S*)?$", RegexOptions.IgnoreCase)) r.Url = t.Trim(); } catch (Exception e) { Log.Write($"pano metni: {e.Message}"); }
            return r;
        }
    }

    static T? Try<T>(Func<T?> f) where T : class { try { return f() is { } v && v is not Array { Length: 0 } ? v : null; } catch (Exception e) { Log.Write($"sürüklenen veri: {e.Message}"); return null; } }
    static byte[] Png(Bitmap b) { using var m = new MemoryStream(); b.Save(m); return m.ToArray(); }
    /// <summary>Firefox UTF-16, diğerleri UTF-8 verir.</summary>
    internal static string Text(byte[] b) => (b.Length >= 2 && (b[0] == 0xFF && b[1] == 0xFE || b[1] == 0) ? Encoding.Unicode : Encoding.UTF8).GetString(b).Trim('\0', '\uFEFF', ' ', '\r', '\n');
    internal static string? FromHtml(string h) => Regex.Match(h, "<img\\b[^>]*?\\bsrc\\s*=\\s*(?:\"([^\"]+)\"|'([^']+)')", RegexOptions.IgnoreCase | RegexOptions.Singleline) is { Success: true } m ? Usable(System.Net.WebUtility.HtmlDecode(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)) : null;
    internal static string? Link(string s) => s.Split('\n', '\r').Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').Select(Usable).FirstOrDefault();
    static string? Usable(string u)
    {
        if (u.StartsWith("//")) u = "https:" + u; if (u.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)) return u; if (!u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return null;
        // Google Görseller'deki sonuç bağlantısı asıl resmin adresini de taşır.
        if (Uri.TryCreate(u, UriKind.Absolute, out var x) && x.Host.Contains("google.") && Regex.Match(x.Query, "[?&]imgurl=([^&]+)") is { Success: true } m) return Uri.UnescapeDataString(m.Groups[1].Value);
        return u;
    }

    const int MaxBytes = 25 * 1024 * 1024;
    /// <summary>Resmi okur (gerekirse indirir) ve gerçekten resim olduğunu doğrular.</summary>
    public static async Task<(byte[] Data, string Ext)?> Load(Found f)
    {
        if (f.Files is [var file] && IsImageFile(file)) return Check(await File.ReadAllBytesAsync(file));
        if (f.Url is { } u)
            try
            {
                if (u.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) { var i = u.IndexOf(','); if (i > 0 && u[..i].Contains("base64") && Check(Convert.FromBase64String(Uri.UnescapeDataString(u[(i + 1)..]))) is { } d) return d; }
                else
                {
                    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20)); using var r = await Net.Http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead, stop.Token); r.EnsureSuccessStatusCode();
                    if (r.Content.Headers.ContentLength is not > MaxBytes)
                    {
                        using var s = await r.Content.ReadAsStreamAsync(stop.Token); using var m = new MemoryStream(); var buf = new byte[81920]; int n; while ((n = await s.ReadAsync(buf, stop.Token)) > 0) { if (m.Length + n > MaxBytes) return null; m.Write(buf, 0, n); }
                        if (Check(m.ToArray()) is { } ok) return ok;
                    }
                }
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or FormatException or InvalidOperationException) { Log.Write($"kapak indirilemedi: {e.Message}"); }
        return f.Image is { } img ? Check(img) : null;
    }

    static (byte[], string)? Check(byte[] b)
    {
        using var s = new SKMemoryStream(b); using var c = SKCodec.Create(s); if (c is null || c.Info.Width < 8 || c.Info.Height < 8) return null;
        var ext = c.EncodedFormat switch { SKEncodedImageFormat.Jpeg => ".jpg", SKEncodedImageFormat.Png => ".png", SKEncodedImageFormat.Webp => ".webp", SKEncodedImageFormat.Gif => ".gif", _ => "" }; if (ext.Length > 0) return (b, ext);
        using var bmp = SKBitmap.Decode(b); if (bmp is null) return null; using var data = bmp.Encode(SKEncodedImageFormat.Png, 100); return (data.ToArray(), ".png"); // BMP gibi büyük biçimler
    }

    /// <summary>Kapağı ayarlar; beklerken oyunun üstünde dönen gösterge görünür.</summary>
    public static async Task<bool> Set(IReadOnlyList<Game> games, Found f, bool quiet = false)
    {
        if (games.Count == 0) return false; foreach (var g in games) g.Downloading = true; Library.NotifyChanged(); (byte[] Data, string Ext)? img = null;
        try { img = await Load(f); if (img is { } i) foreach (var g in games) if (Library.Games.Contains(g)) GameInfo.SetBox(g, i.Data, i.Ext); }
        catch (Exception e) { Log.Write($"kapak: {e.Message}"); }
        finally { foreach (var g in games) g.Downloading = false; Library.NotifyChanged(); }
        if (img is null && !quiet) await Alert.Info_(L.T("Cover Failed"), L.T("Cover Failed Info")); return img is not null;
    }

    /// <summary>Ctrl+V / "Kapak Resmini Yapıştır".</summary>
    public static async Task Paste(Window w, IReadOnlyList<Game> games)
    {
        if (w.Clipboard is null) return; var f = await FromClipboard(w.Clipboard);
        if (f.Any && games.Count > 0) { await Set(games, f); return; }
        if (f.Files.Count > 0 && !f.Any) { Importer.Import(f.Files); return; } // dosya yöneticisinden kopyalanan oyunlar
        await Alert.Info_(L.T(f.Any ? "Select Game First" : "No Picture"), L.T(f.Any ? "Select Game First Info" : "No Picture Info"), w);
    }

    static string Query(Game g) => $"{Regex.Replace(g.Name, @"\s*[\(\[][^\)\]]*[\)\]]", "").Trim()} {g.System?.Name} box art";
    static CoverSearch? _search;
    /// <summary>Tarayıcıda Google Görseller'i açar; orada kopyalanan resim kapak olur.</summary>
    public static void Search(Game g) { _search?.Close(); _search = new CoverSearch(g, Query(g)); _search.Closed += (s, _) => { if (_search == s) _search = null; }; if (App.MainWin is { } w) _search.Show(w); else _search.Show(); }
    public static string GoogleUrl(string q) => "https://www.google.com/search?udm=2&q=" + Uri.EscapeDataString(q);
}

/// <summary>Kapak araması: arama tarayıcıda yapılır, bu küçük pencere panoyu izleyip kopyalanan resmi kapağa koyar.</summary>
public sealed class CoverSearch : AppWindow
{
    readonly Game _g; readonly TextBox _q = Kit.PlainText(13); readonly Image _img = new() { Stretch = Stretch.Uniform }; readonly TextBlock _state; readonly DispatcherTimer _t; string _last = ""; uint _seq; bool _busy, _started;
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();

    public CoverSearch(Game g, string query) : base(false)
    {
        _g = g; Width = 470; Height = 262; Title = L.T("Find Cover Art"); WindowStartupLocation = WindowStartupLocation.CenterOwner; Topmost = true; ShowInTaskbar = false; _q.Text = query;
        var title = T.Block(L.F("Cover for %@", g.Name), 13, FontWeight.Bold, C.White); title.TextWrapping = TextWrapping.NoWrap; title.TextTrimming = TextTrimming.CharacterEllipsis; _state = T.Block(L.T("Cover Search Hint"), 12);
        var field = new Border { Child = _q, Background = C.B(0x1E1E1E), BorderBrush = C.B(0x555555), BorderThickness = new(1), CornerRadius = new(3), Padding = new(5, 2), Height = 24 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new MacButton(L.T("Search on Google"), Open), new MacButton(L.T("Paste", "MainMenu"), () => _ = Take(true)), new MacButton(L.T("Done"), Close, true) }, HorizontalAlignment = HorizontalAlignment.Right };
        var right = new DockPanel { Margin = new(16, 0, 0, 0) }; title.Margin = new(0, 0, 0, 10); buttons.Margin = new(0, 12, 0, 0); _state.Margin = new(0, 10, 0, 0); right.Children.Add(title.Dock(Avalonia.Controls.Dock.Top)); right.Children.Add(buttons.Dock(Avalonia.Controls.Dock.Bottom)); right.Children.Add(field.Dock(Avalonia.Controls.Dock.Top)); right.Children.Add(_state);
        var box = new Border { Child = _img, Width = 130, Background = C.B(0x262626), BorderBrush = C.B(0x4A4A4A), BorderThickness = new(1), CornerRadius = new(4), Padding = new(6) };
        var d = new DockPanel { Margin = new(16, 32, 16, 16) }; d.Children.Add(box.Dock(Avalonia.Controls.Dock.Left)); d.Children.Add(right); var bg = new Panel { Background = C.V(0x3A3A3A, 0x303030), Children = { d, new TrafficLights(this, false, false) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new(6, 5, 0, 0) } } }; DragHandle(bg); Body = bg; Preview();
        DragDrop.SetAllowDrop(this, true); AddHandler(DragDrop.DragOverEvent, (_, e) => { e.DragEffects = e.DataTransfer.Contains(DataFormat.File) || Covers.Offers(e.DataTransfer) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; });
        AddHandler(DragDrop.DropEvent, (_, e) => { e.Handled = true; _ = Put(Covers.From(e.DataTransfer), true); });
        _q.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Open(); } }; KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); else if (e.Cmd() && e.Key == Key.V && e.Source is not TextBox) { e.Handled = true; _ = Take(true); } };
        _t = new(TimeSpan.FromMilliseconds(800), DispatcherPriority.Background, (_, _) => _ = Take(false)); _t.Stop(); Opened += async (_, _) => { await Baseline(); if (!Dev.Active) Open(); _started = true; _t.Start(); }; Closed += (_, _) => _t.Stop();
    }
    void Open() => App.OpenUrl(Covers.GoogleUrl(_q.Text ?? ""));
    void Preview() { try { _img.Source = _g.BoxPath is { } p && File.Exists(p) ? new Bitmap(p) : null; } catch (Exception e) { Log.Write($"kapak önizlemesi: {e.Message}"); _img.Source = null; } }
    static string Hash(Covers.Found f) => f.Image is { } i ? Convert.ToHexString(MD5.HashData(i)) : f.Url ?? (f.Files is [var x] ? x : "");
    // Pencere açılırken panoda duran resim kendiliğinden kapak yapılmaz.
    async Task Baseline() { if (OperatingSystem.IsWindows()) _seq = GetClipboardSequenceNumber(); else if (Clipboard is { } c) _last = Hash(await Covers.FromClipboard(c)); }

    async Task Take(bool asked)
    {
        if (_busy || !_started && !asked || Clipboard is null) return;
        if (!asked && OperatingSystem.IsWindows()) { var n = GetClipboardSequenceNumber(); if (n == _seq) return; _seq = n; }
        _busy = true;
        try { var f = await Covers.FromClipboard(Clipboard); if (!f.Any) { if (asked) _state.Text = L.T("No Picture"); return; } var h = Hash(f); if (!asked && h == _last) return; _last = h; await Apply(f); }
        finally { _busy = false; }
    }
    async Task Put(Covers.Found f, bool _) { if (_busy) return; _busy = true; try { if (f.Any) await Apply(f); else _state.Text = L.T("No Picture"); } finally { _busy = false; } }
    async Task Apply(Covers.Found f) { _state.Text = L.T("Cover Loading"); var ok = await Covers.Set(new[] { _g }, f, true); _state.Text = L.T(ok ? "Cover Set" : "Cover Failed Info"); if (ok) Preview(); Log.Write($"kapak araması: {(ok ? "ayarlandı" : "olmadı")}"); }
}
