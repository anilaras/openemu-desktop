using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using OpenEmu.Core;

namespace OpenEmu.UI;

/// <summary>Mantıksal boyutu bilinen (@2x/@4x) gömülü görsel.</summary>
public sealed class Art
{
    public readonly Bitmap Bmp; public readonly double W, H; public readonly double Scale;
    public Art(Bitmap b, double scale) { Bmp = b; Scale = scale; W = b.PixelSize.Width / scale; H = b.PixelSize.Height / scale; }

    public void Draw(DrawingContext c, Rect r) => c.DrawImage(Bmp, new Rect(Bmp.Size), r);
    public void Draw(DrawingContext c, double x, double y) => Draw(c, new Rect(x, y, W, H));
    /// <summary>Görselin (mantıksal birimle) bir parçasını çizer.</summary>
    public void Part(DrawingContext c, Rect src, Rect dst)
    {
        if (dst.Width <= 0 || dst.Height <= 0) return;
        var k = Bmp.Size.Width / W; c.DrawImage(Bmp, new Rect(src.X * k, src.Y * k, src.Width * k, src.Height * k), dst);
    }
    /// <summary>Şablon görseli tek renkle boyar (macOS template image).</summary>
    public void Tint(DrawingContext c, Rect r, IBrush brush, Rect? src = null)
    {
        var k = Bmp.Size.Width / W; var s = src ?? new Rect(0, 0, W, H);
        c.DrawImage(Tinted(((ISolidColorBrush)brush).Color), new Rect(s.X * k, s.Y * k, s.Width * k, s.Height * k), r);
    }
    readonly Dictionary<uint, Bitmap> _tinted = new();
    /// <summary>Görselin saydamlığını koruyup rengini değiştiren kopya (renk başına bir kez üretilir).</summary>
    public unsafe Bitmap Tinted(Color color)
    {
        if (_tinted.TryGetValue(color.ToUInt32(), out var hit)) return hit;
        int w = Bmp.PixelSize.Width, h = Bmp.PixelSize.Height; var px = new uint[w * h];
        fixed (uint* p = px)
        {
            Bmp.CopyPixels(new PixelRect(0, 0, w, h), (nint)p, px.Length * 4, w * 4);
            for (var i = 0; i < px.Length; i++) { var a = (px[i] >> 24) * color.A / 255; px[i] = a << 24 | color.R * a / 255 << 16 | color.G * a / 255 << 8 | color.B * a / 255; }
            return _tinted[color.ToUInt32()] = new Bitmap(Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul, (nint)p, new PixelSize(w, h), Bmp.Dpi, w * 4);
        }
    }
    public void Tint(DrawingContext c, double x, double y, IBrush b) => Tint(c, new Rect(x, y, W, H), b);

    /// <summary>Dokuz parçalı esnetme.</summary>
    public void Nine(DrawingContext c, Rect d, double l, double r, double t, double b)
    {
        double[] sx = { 0, l, W - r, W }, sy = { 0, t, H - b, H }, dx = { d.X, d.X + l, d.Right - r, d.Right }, dy = { d.Y, d.Y + t, d.Bottom - b, d.Bottom };
        for (var i = 0; i < 3; i++) for (var j = 0; j < 3; j++)
            if (sx[i + 1] > sx[i] && sy[j + 1] > sy[j]) Part(c, new Rect(sx[i], sy[j], sx[i + 1] - sx[i], sy[j + 1] - sy[j]), new Rect(dx[i], dy[j], Math.Max(0, dx[i + 1] - dx[i]), Math.Max(0, dy[j + 1] - dy[j])));
    }
}

public static class Img
{
    static readonly Dictionary<string, Art?> Cache = new();

    /// <summary>"Images/" altındaki görsel; ör. Get("hud_pause").</summary>
    public static Art Get(string name) => Load($"Images/{name}.png") ?? Load($"Images/{name}.jpg") ?? throw new FileNotFoundException(name);

    public static Art? Load(string path)
    {
        if (Cache.TryGetValue(path, out var a)) return a;
        var dot = path.LastIndexOf('.'); string stem = path[..dot], ext = path[dot..];
        foreach (var (suffix, scale) in new[] { ("@4x", 5.0), ("@2x", 2.0), ("", 1.0) })
            if (Res.Exists(stem + suffix + ext)) { using var s = Res.Open(stem + suffix + ext); a = new Art(new Bitmap(s), scale); break; }
        // "@4x" dosyalar PDF'ten 5 kat çözünürlükle üretildi (bkz. tools/build-assets.ps1).
        return Cache[path] = a;
    }
}

/// <summary>Diskteki kapak/ekran görüntülerini arka planda yükleyen önbellek.</summary>
public static class Thumbs
{
    sealed class Entry { public Bitmap? Bmp; public bool Loading; public long Used; }
    static readonly Dictionary<string, Entry> Cache = new();
    static readonly SemaphoreSlim Gate = new(4);
    static long _tick;
    public static event Action? Loaded;

    public static Bitmap? Get(string? path)
    {
        if (path is null) return null;
        if (Cache.TryGetValue(path, out var e)) { e.Used = ++_tick; return e.Bmp; }
        Cache[path] = e = new Entry { Loading = true, Used = ++_tick };
        _ = LoadAsync(path, e);
        return null;
    }

    /// <summary>Resim var ama henüz okunmadı.</summary>
    public static bool Pending(string? path) => path is not null && Cache.TryGetValue(path, out var e) && e.Loading;
    public static void Forget(string? path) { if (path is not null) Cache.Remove(path); }

    static async Task LoadAsync(string path, Entry e)
    {
        await Gate.WaitAsync();
        try
        {
            e.Bmp = await Task.Run(() =>
            {
                if (!File.Exists(path)) return null;
                using var f = File.OpenRead(path);
                var b = new Bitmap(f); var max = Math.Max(b.PixelSize.Width, b.PixelSize.Height);
                if (max <= 900) return b;
                var k = 900.0 / max; var small = b.CreateScaledBitmap(new PixelSize(Math.Max(1, (int)(b.PixelSize.Width * k)), Math.Max(1, (int)(b.PixelSize.Height * k))), BitmapInterpolationMode.HighQuality);
                b.Dispose(); return small;
            });
        }
        catch (Exception x) { Log.Write($"görsel {path}: {x.Message}"); }
        finally { Gate.Release(); e.Loading = false; }
        if (Cache.Count > 400)
            foreach (var k in Cache.Where(p => !p.Value.Loading).OrderBy(p => p.Value.Used).Take(100).Select(p => p.Key).ToList()) Cache.Remove(k);
        Loaded?.Invoke();
    }
}

public static class T
{
    public static readonly FontFamily Family = new("fonts:Inter#Inter, Segoe UI, Noto Sans, DejaVu Sans, sans-serif");
    static readonly Dictionary<FontWeight, Typeface> Faces = new();
    public static Typeface Face(FontWeight w) { if (!Faces.TryGetValue(w, out var f)) Faces[w] = f = new Typeface(Family, FontStyle.Normal, w); return f; }

    public static FormattedText Make(string s, double size, FontWeight w, IBrush b, double maxWidth = double.PositiveInfinity, TextAlignment align = TextAlignment.Left, int lines = 1)
    {
        var t = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face(w), size, b) { TextAlignment = align, Trimming = TextTrimming.CharacterEllipsis, MaxLineCount = Math.Max(1, lines) };
        if (!double.IsInfinity(maxWidth)) t.MaxTextWidth = Math.Max(1, maxWidth);
        return t;
    }
    /// <summary>Metni dikdörtgenin içinde dikey ortalı çizer.</summary>
    public static void Draw(DrawingContext c, string s, double size, FontWeight w, IBrush b, Rect r, TextAlignment align = TextAlignment.Left)
    {
        if (s.Length == 0 || r.Width <= 1) return;
        var t = Make(s, size, w, b, r.Width, align); c.DrawText(t, new Point(r.X, Math.Round(r.Y + (r.Height - t.Height) / 2)));
    }
    public static double Width(string s, double size, FontWeight w) => Make(s, size, w, C.White).WidthIncludingTrailingWhitespace;

    public static TextBlock Block(string s, double size = 12, FontWeight w = FontWeight.Normal, IBrush? b = null, TextAlignment align = TextAlignment.Left) => new()
    { Text = s, FontFamily = Family, FontSize = size, FontWeight = w, Foreground = b ?? C.Text, TextWrapping = TextWrapping.Wrap, TextAlignment = align };
}

public static class Kit
{
    public static T At<T>(this T c, double x, double y, double w = double.NaN, double h = double.NaN) where T : Control
    {
        Canvas.SetLeft(c, x); Canvas.SetTop(c, y); if (!double.IsNaN(w)) c.Width = w; if (!double.IsNaN(h)) c.Height = h; return c;
    }
    public static T Dock<T>(this T c, Dock d) where T : Control { DockPanel.SetDock(c, d); return c; }
    public static T Named<T>(this T c, string name) where T : Control { AutomationProperties.SetName(c, name); return c; }

    /// <summary>Çerçevesiz metin kutusu; arka plan çizimi çağırana aittir.</summary>
    public static TextBox PlainText(double size = 13, IBrush? fg = null)
    {
        var t = new TextBox
        {
            FontFamily = T.Family, FontSize = size, Foreground = fg ?? C.Text, Background = C.Clear, BorderThickness = default, Padding = new(0), MinHeight = 0, MinWidth = 0,
            VerticalContentAlignment = VerticalAlignment.Center, CaretBrush = fg ?? C.White, SelectionBrush = Dk.B(Look.Light ? 0xB3D7FFu : 0x3F638B)
        };
        foreach (var k in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "TextControlBackgroundDisabled", "TextControlBorderBrushDisabled", "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" }) t.Resources[k] = Brushes.Transparent;
        foreach (var k in new[] { "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused" }) t.Resources[k] = fg ?? C.Text;
        t.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        return t;
    }

    public static ScrollViewer Scroll(Control content) => new()
    { Content = content, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, AllowAutoHide = true };

    public static string Date(DateTime t, bool time = false)
    {
        var c = CultureInfo.CurrentCulture; if (time && L.Relative(t) is { } near) return near + ", " + t.ToString("T", c); var d = t.ToString(c.TwoLetterISOLanguageName == "en" && c.Name != "en-GB" ? "MMM d, yyyy" : "d MMM yyyy", c); return time ? d + ", " + t.ToString("T", c) : d;
    }

    public static bool Cmd(this KeyEventArgs e) => (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
}

/// <summary>Menü kurucu.</summary>
public static class M
{
    public static MenuItem Item(string text, Action? act, bool enabled = true, bool check = false, Art? icon = null, string? keys = null)
    {
        var m = new MenuItem { Header = new TextBlock { Text = text }, IsEnabled = enabled };
        if (check) m.Icon = new TextBlock { Text = "✓", HorizontalAlignment = HorizontalAlignment.Center };
        else if (icon is not null) m.Icon = new Image { Source = icon.Bmp, Width = 16, Height = 16 };
        if (keys is not null) m.InputGesture = KeyGesture.Parse(keys);
        if (act is not null) m.Click += (_, e) => { if (ReferenceEquals(e.Source, m)) act(); };
        return m;
    }

    /// <summary>macOS'taki "alternate" öğe çifti: Alt (ya da Shift) basılıyken ikincisi görünür; ör. Yükle → Sil.</summary>
    public static IEnumerable<Control> Alternate(MenuItem normal, MenuItem alternate)
    {
        normal.Classes.Add("primary"); alternate.Classes.Add("alternate"); alternate.IsVisible = false; yield return normal; yield return alternate;
    }
    static void Swap(IEnumerable<object?> items, bool alt)
    {
        foreach (var i in items.OfType<MenuItem>()) { if (i.Classes.Contains("primary")) i.IsVisible = !alt; else if (i.Classes.Contains("alternate")) i.IsVisible = alt; Swap(i.Items, alt); }
    }
    /// <summary>Menüde Alt/Shift tuşunu izler.</summary>
    public static void Watch(ContextMenu m)
    {
        static bool Mod(Key k) => k is Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift;
        m.AddHandler(InputElement.KeyDownEvent, (_, e) => { if (Mod(e.Key)) { Swap(m.Items, true); e.Handled = true; } }, Avalonia.Interactivity.RoutingStrategies.Tunnel | Avalonia.Interactivity.RoutingStrategies.Bubble);
        m.AddHandler(InputElement.KeyUpEvent, (_, e) => { if (Mod(e.Key)) { Swap(m.Items, false); e.Handled = true; } }, Avalonia.Interactivity.RoutingStrategies.Tunnel | Avalonia.Interactivity.RoutingStrategies.Bubble);
    }
    public static MenuItem Sub(string text, IEnumerable<Control> items, bool enabled = true)
    {
        var m = Item(text, null, enabled); foreach (var i in items) m.Items.Add(i); if (m.Items.Count == 0) m.IsEnabled = false; return m;
    }
    public static Separator Sep => new();

    internal static ContextMenu? Last; // Dev görüntüleri için
    public static ContextMenu Show(Control owner, IEnumerable<Control> items, Point? at = null, PlacementMode mode = PlacementMode.BottomEdgeAlignedLeft, Action? closed = null)
    {
        var m = new ContextMenu { Placement = at is null ? mode : PlacementMode.AnchorAndGravity, PlacementTarget = owner };
        if (at is { } p)
        {
            m.PlacementRect = new Rect(p, new Size(1, 1)); m.PlacementAnchor = Avalonia.Controls.Primitives.PopupPositioning.PopupAnchor.BottomLeft;
            m.PlacementGravity = Avalonia.Controls.Primitives.PopupPositioning.PopupGravity.BottomRight;
        }
        foreach (var i in items) m.Items.Add(i);
        Watch(m); if (closed is not null) m.Closed += (_, _) => closed();
        Track(m, owner); m.Open(owner); Last = m;
        return m;
    }

    static ContextMenu? _open; static bool _hooked;
    /// <summary>
    /// Aynı anda tek menü açık kalır ve uygulamanın herhangi bir penceresine basınca kapanır. Avalonia 11.3 (Popup.PointerPressedDismissOverlay)
    /// menü açıkken dışarı yapılan sağ tıklamayı önce alttaki denetime iletir, yeni menü açılır; ardından eskisini kapatırken ortak "dışarı
    /// tıklama" katmanını da gizler. Yeni menü sahipsiz kalıp ekranda birikiyordu. Burada eski menü, tıklama iletilmeden önce kapatılır.
    /// </summary>
    public static void Track(ContextMenu m, Control owner)
    {
        CloseOpen(); _open = m; m.Closed += (_, _) => { if (_open == m) _open = null; };
        if (TopLevel.GetTopLevel(owner) is Window w) { void Gone(object? s, EventArgs e) { if (_open == m) m.Close(); } w.Deactivated += Gone; w.Closed += Gone; m.Closed += (_, _) => { w.Deactivated -= Gone; w.Closed -= Gone; }; }
        if (_hooked) return; _hooked = true;
        // Menünün kendisi ve alt menüleri ayrı üst düzey yüzeylerdir (Window değil); oralara basmak kapatmaz.
        InputElement.PointerPressedEvent.AddClassHandler<Window>((_, _) => CloseOpen(), Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
    }
    static void CloseOpen() { var m = _open; _open = null; m?.Close(); }
}

/// <summary>macOS tarzı düğme.</summary>
public sealed class MacButton : Control
{
    public string Text; public bool Default; readonly Action _act; bool _down, _over; readonly Ease _press, _hover;
    public MacButton(string text, Action act, bool isDefault = false)
    {
        _press = new(this, 90); _hover = new(this, 140); Text = text; _act = act; Default = isDefault; Height = 21; MinWidth = 70; Focusable = true; FocusAdorner = null; AutomationProperties.SetName(this, text);
    }
    public void SetText(string s) { Text = s; AutomationProperties.SetName(this, s); InvalidateMeasure(); InvalidateVisual(); }
    public void Press() { if (IsEffectivelyEnabled) _act(); }
    protected override Size MeasureOverride(Size a) => new(Math.Ceiling(T.Width(Text, 13, FontWeight.Normal)) + 28, 21);
    public override void Render(DrawingContext c)
    {
        var r = new Rect(Bounds.Size).Deflate(0.5);
        using var _ = c.PushOpacity(IsEffectivelyEnabled ? 1 : 0.45);
        c.DrawRectangle(Default ? Dk.V(0x4A90F0, 0x2A6FE0) : C.Control, null, new RoundedRect(r, 5), BoxShadows.Parse("0 1 1 0 #50000000"));
        if (_hover.V > 0) using (c.PushOpacity(_hover.V)) c.DrawRectangle(Dk.B(0xFFFFFF, 0.07), null, r, 5, 5); if (_press.V > 0) using (c.PushOpacity(_press.V)) c.DrawRectangle(Default ? Dk.B(0x2458AC) : C.ControlDown, null, r, 5, 5);
        if (Look.Light && !Default) c.DrawRectangle(null, new Pen(C.Edge, 0.8), r, 5, 5); else c.DrawLine(new Pen(Dk.B(0xFFFFFF, 0.14)), new Point(5, 1), new Point(Bounds.Width - 5, 1));
        if (IsFocused && !Default) c.DrawRectangle(null, new Pen(C.B(0x5293EC, 0.7), 2), r, 5, 5);
        T.Draw(c, Text, 13, FontWeight.Normal, Default ? Dk.White : C.White, new Rect(Bounds.Size), TextAlignment.Center);
    }
    protected override void OnPointerPressed(PointerPressedEventArgs e) { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { _down = _over = true; _press.To(1); e.Handled = true; } }
    protected override void OnPointerEntered(PointerEventArgs e) => _hover.To(1); protected override void OnPointerExited(PointerEventArgs e) => _hover.To(0);
    protected override void OnPointerMoved(PointerEventArgs e) { if (_down) { _over = new Rect(Bounds.Size).Contains(e.GetPosition(this)); _press.To(_over); } }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { if (!_down) return; _down = false; _press.To(0); e.Handled = true; if (_over) Press(); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.Key is Key.Space or Key.Enter) { e.Handled = true; Press(); } }
    protected override void OnGotFocus(GotFocusEventArgs e) => InvalidateVisual();
    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e) => InvalidateVisual();
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs c) { base.OnPropertyChanged(c); if (c.Property == IsEffectivelyEnabledProperty) InvalidateVisual(); }
}

/// <summary>macOS tarzı onay kutusu.</summary>
public sealed class MacCheck : Control
{
    readonly string _text; readonly Action<bool>? _changed; bool _on; readonly Ease _k;
    public bool On { get => _on; set { _on = value; _k.To(value); } }
    public MacCheck(string text, bool on, Action<bool>? changed) { _k = new(this, 140, on ? 1 : 0); _text = text; _on = on; _changed = changed; Focusable = true; FocusAdorner = null; AutomationProperties.SetName(this, text); }
    // Uzun çeviriler (ör. Türkçe) kesilmek yerine iki satıra bölünür.
    FormattedText Label(double w) => T.Make(_text, 13, FontWeight.Normal, C.Text, w - 22, TextAlignment.Left, 2);
    protected override Size MeasureOverride(Size a)
    {
        if (_text.Length == 0) return new(16, 18); var one = Math.Ceiling(T.Width(_text, 13, FontWeight.Normal)) + 23; return one <= a.Width ? new(one, 18) : new(a.Width, Math.Max(18, Math.Ceiling(Label(a.Width).Height) + 2));
    }
    public override void Render(DrawingContext c)
    {
        using var _ = c.PushOpacity(IsEffectivelyEnabled ? 1 : 0.45);
        c.FillRectangle(C.Clear, new Rect(Bounds.Size));
        var r = new Rect(0.5, 2, 14, 14);
        var k = _k.V; c.DrawRectangle(C.Box, new Pen(C.Edge, Look.Light ? 0.9 : 0.5), r, 3.5, 3.5); if (k > 0) using (c.PushOpacity(k)) c.DrawRectangle(Dk.V(0x4A90F0, 0x2A6FE0), new Pen(C.Edge, Look.Light ? 0.9 : 0.5), r, 3.5, 3.5);
        if (IsFocused) c.DrawRectangle(null, new Pen(C.B(0x5293EC, 0.7), 1.5), r.Inflate(1.5), 4.5, 4.5);
        if (k > 0) using (c.PushOpacity(k)) using (c.PushTransform(Matrix.CreateTranslation(-7.5, -9) * Matrix.CreateScale(0.5 + k * 0.5, 0.5 + k * 0.5) * Matrix.CreateTranslation(7.5, 9))) c.DrawGeometry(null, new Pen(Dk.White, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Geometry.Parse("M 4,9 L 6.7,12 L 11,5.5"));
        if (_text.Length > 0) c.DrawText(Label(Math.Max(30, Bounds.Width)), new Point(21, 1));
    }
    void Toggle() { On = !_on; _changed?.Invoke(_on); }
    protected override void OnPointerPressed(PointerPressedEventArgs e) { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { e.Handled = true; Toggle(); } }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.Key == Key.Space) { e.Handled = true; Toggle(); } }
    protected override void OnGotFocus(GotFocusEventArgs e) => InvalidateVisual();
    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e) => InvalidateVisual();
}

/// <summary>Açılır liste düğmesi (NSPopUpButton). Wood=true: kontroller sayfasındaki ahşap görünüm.</summary>
public sealed class PopupButton : Control
{
    readonly Func<IEnumerable<Control>> _items; readonly bool _wood;
    string _text = ""; Art? _icon; bool _down;
    public PopupButton(Func<IEnumerable<Control>> items, bool wood = false) { _items = items; _wood = wood; Height = wood ? 23 : 21; Focusable = true; FocusAdorner = null; }
    public void Set(string text, Art? icon = null) { _text = text; _icon = icon; AutomationProperties.SetName(this, text); InvalidateVisual(); }
    public override void Render(DrawingContext c)
    {
        var r = new Rect(Bounds.Size); var x = 10.0;
        using var _ = c.PushOpacity(IsEffectivelyEnabled ? 1 : 0.5);
        if (_wood) { Img.Get("wood_popup_button").Nine(c, r, 8, 20, 11, 11); if (_down) c.DrawRectangle(C.B(0, 0.15), null, r.Deflate(1), 4, 4); }
        else
        {
            c.DrawRectangle(_down ? C.ControlDown : C.Control, null, new RoundedRect(r.Deflate(0.5), 5), BoxShadows.Parse("0 1 1 0 #50000000"));
            if (Look.Light) c.DrawRectangle(null, new Pen(C.Edge, 0.8), r.Deflate(0.5), 5, 5); c.DrawRectangle(Dk.V(0x4A90F0, 0x2A6FE0), null, new Rect(r.Right - 18, 2.5, 16, r.Height - 5), 3.5, 3.5);
            c.DrawGeometry(null, new Pen(Dk.White, 1.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Geometry.Parse(FormattableString.Invariant($"M {r.Right - 13},8.5 l 3,-3 l 3,3 M {r.Right - 13},12.5 l 3,3 l 3,-3")));
        }
        if (_icon is not null) { _icon.Draw(c, new Rect(x + 1, (r.Height - 16) / 2, 16, 16)); x += 20; }
        T.Draw(c, _text, _wood ? 11 : 13, _wood ? FontWeight.Bold : FontWeight.Normal, _wood ? Brushes.Black : C.White, new Rect(x, 0, r.Width - x - 20, r.Height));
        if (IsFocused && !_wood) c.DrawRectangle(null, new Pen(C.B(0x5293EC, 0.6), 1.5), r.Deflate(0.5), 5, 5);
    }
    void Open() { _down = true; InvalidateVisual(); M.Show(this, _items(), closed: () => { _down = false; InvalidateVisual(); }); }
    protected override void OnPointerPressed(PointerPressedEventArgs e) { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { e.Handled = true; Open(); } }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.Key is Key.Space or Key.Down or Key.Enter) { e.Handled = true; Open(); } }
    protected override void OnGotFocus(GotFocusEventArgs e) => InvalidateVisual();
    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e) => InvalidateVisual();
}

/// <summary>macOS tarzı kaydırıcı.</summary>
public sealed class MacSlider : Control
{
    readonly double _min, _max, _step; double _v; bool _drag; public event Action<double>? Changed;
    public double Value { get => _v; set { _v = Math.Clamp(value, _min, _max); InvalidateVisual(); } }
    public MacSlider(double min, double max, double step, double value) { _min = min; _max = max; _step = step; _v = value; Height = 18; MinWidth = 80; Focusable = true; FocusAdorner = null; }
    double X => 8 + (Bounds.Width - 16) * (_v - _min) / Math.Max(1e-9, _max - _min);
    public override void Render(DrawingContext c)
    {
        c.FillRectangle(C.Clear, new Rect(Bounds.Size)); c.DrawRectangle(C.B(0x1C1C1C), null, new Rect(2, 7.5, Bounds.Width - 4, 3), 1.5, 1.5); c.DrawRectangle(C.B(0x3E80DE), null, new Rect(2, 7.5, Math.Max(0, X - 2), 3), 1.5, 1.5);
        c.DrawEllipse(Dk.V(Look.Light ? 0xFFFFFFu : 0xE6E6E6, Look.Light ? 0xF0F0F0u : 0xB4B4B4), new Pen(IsFocused ? Dk.B(0x5293EC) : C.B(0x101010), 1), new Point(X, 9), 6.5, 6.5);
    }
    void Put(double v) { v = Math.Clamp(_min + Math.Round((v - _min) / _step) * _step, _min, _max); if (v == _v) return; _v = v; InvalidateVisual(); Changed?.Invoke(v); }
    void At(PointerEventArgs e) => Put(_min + (e.GetPosition(this).X - 8) / Math.Max(1, Bounds.Width - 16) * (_max - _min));
    protected override void OnPointerPressed(PointerPressedEventArgs e) { e.Handled = true; Focus(); _drag = true; At(e); }
    protected override void OnPointerMoved(PointerEventArgs e) { if (_drag) At(e); }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) => _drag = false;
    protected override void OnKeyDown(KeyEventArgs e) { if (e.Key is Key.Left or Key.Down) { Put(_v - _step); e.Handled = true; } else if (e.Key is Key.Right or Key.Up) { Put(_v + _step); e.Handled = true; } }
}

/// <summary>Dönen ilerleme göstergesi.</summary>
public sealed class Spinner : Control
{
    readonly DispatcherTimer _t; int _i;
    public Spinner(double size) { Width = Height = size; _t = new(TimeSpan.FromMilliseconds(80), DispatcherPriority.Background, (_, _) => { _i++; InvalidateVisual(); }); }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) => _t.Start();
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) => _t.Stop();
    public override void Render(DrawingContext c)
    {
        var r = Bounds.Width / 2;
        for (var i = 0; i < 12; i++)
        {
            var a = i * Math.PI / 6; var o = 1 - ((_i - i) % 12 + 12) % 12 / 12.0;
            c.DrawLine(new Pen(C.B(0xFFFFFF, Math.Round(0.15 + o * 0.7, 2)), r / 5.5, lineCap: PenLineCap.Round), new Point(r + Math.Sin(a) * r * 0.5, r - Math.Cos(a) * r * 0.5), new Point(r + Math.Sin(a) * r * 0.88, r - Math.Cos(a) * r * 0.88));
        }
    }
}

/// <summary>İnce ilerleme çubuğu.</summary>
public sealed class Bar : Control
{
    readonly Ease _e; double _v => _e.V; public double Value { get => _e.Target; set { if (value < _e.Target) _e.Set(value); else _e.To(value); } }
    public Bar() { _e = new(this, 220); Height = 6; }
    public override void Render(DrawingContext c)
    {
        var r = new Rect(0, 0, Bounds.Width, 6); c.DrawRectangle(C.B(0x1E1E1E), new Pen(C.B(0x141414)), r.Deflate(0.5), 3, 3);
        if (_v > 0) c.DrawRectangle(C.V(0x5AA5FF, 0x2F78E0), null, new Rect(1, 1, Math.Max(4, (r.Width - 2) * Math.Min(1, _v)), 4), 2, 2);
    }
}

/// <summary>Kendi çizimini yapan ama Canvas gibi konumlandırılmış alt denetimler de taşıyabilen taban sınıf.</summary>
public abstract class Surface : Control
{
    public Avalonia.Controls.Controls Children { get; } = new();
    public IBrush? Background { get; set; }
    protected Surface()
    {
        Children.CollectionChanged += (_, e) =>
        {
            if (e.OldItems is not null) foreach (Control c in e.OldItems) { VisualChildren.Remove(c); LogicalChildren.Remove(c); }
            if (e.NewItems is not null) foreach (Control c in e.NewItems) { LogicalChildren.Add(c); VisualChildren.Add(c); }
            InvalidateMeasure();
        };
    }
    protected override Size MeasureOverride(Size a) { foreach (var c in Children) c.Measure(Size.Infinity); return default; }
    protected override Size ArrangeOverride(Size f)
    {
        foreach (var c in Children) { double x = Canvas.GetLeft(c), y = Canvas.GetTop(c); c.Arrange(new Rect(double.IsNaN(x) ? 0 : x, double.IsNaN(y) ? 0 : y, c.DesiredSize.Width, c.DesiredSize.Height)); }
        return f;
    }
    public override void Render(DrawingContext c) { if (Background is not null) c.FillRectangle(Background, new Rect(Bounds.Size)); }
}