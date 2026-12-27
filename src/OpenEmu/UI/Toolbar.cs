using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using OpenEmu.Core;

namespace OpenEmu.UI;

/// <summary>Araç çubuğundaki bölmeli düğmeler (Kütüphane | Kayıt Durumları | ...) ve ızgara/liste seçici.</summary>
public sealed class Segments : Control
{
    static readonly IBrush Normal = C.V(0x363636, 0x252525), Selected = C.V(0x171717, 0x2A2A2A, 0x1E1E1E), Blue = C.V(0x7AD6FF, 0x3F9CFF), Off = C.B(0x6A6A6A);
    readonly string[]? _labels; readonly double[] _w; int _sel; int _down = -1; public string[]? Tips;
    protected override void OnPointerMoved(PointerEventArgs e) { if (Tips is not null) ToolTip.SetTip(this, Tips[Hit(e.GetPosition(this).X)]); }
    public event Action<int>? Changed;
    public int Selected_ { get => _sel; set { if (_sel == value) return; _sel = value; _pos.To(value); } }
    readonly Ease _pos;

    public Segments(string[]? labels, double[] widths, double height)
    {
        _pos = new(this, 200); _labels = labels; _w = widths; Width = widths.Sum() + widths.Length + 1; Height = height + 1;
        AutomationProperties.SetName(this, labels is null ? L.T("View Mode") : L.T("Category"));
    }
    int Hit(double x) { var p = 1.0; for (var i = 0; i < _w.Length; i++) { if (x < p + _w[i]) return i; p += _w[i] + 1; } return _w.Length - 1; }

    public override void Render(DrawingContext c)
    {
        var h = Bounds.Height - 1; var en = IsEffectivelyEnabled;
        c.DrawRectangle(null, new Pen(C.B(0x4A4A4A)), new Rect(0.5, 1.5, Bounds.Width - 1, h - 1), 3.5, 3.5);      // alt ışık çizgisi
        c.DrawRectangle(C.B(0x101010), null, new Rect(0, 0, Bounds.Width, h), 3.5, 3.5);
        using var clip = c.PushClip(new RoundedRect(new Rect(1, 1, Bounds.Width - 2, h - 2), 2.5));
        // Seçili zemin yeni bölmeye kayar; yazılar yalnızca onun altında kalan kısımda mavi olur.
        Draw(false); if (!en) return; double Left(int i) => 1 + _w.Take(i).Sum() + i; var at = Math.Clamp(_pos.V, 0, _w.Length - 1); int a0 = (int)at, a1 = Math.Min(_w.Length - 1, a0 + 1); var f = at - a0; var pill = new Rect(Motion.Mix(Left(a0), Left(a1), f), 1, Motion.Mix(_w[a0], _w[a1], f), h - 2);
        using (c.PushClip(pill)) { c.FillRectangle(Selected, pill); Draw(true); }
        void Draw(bool on) { var x = 1.0;
        for (var i = 0; i < _w.Length; i++)
        {
            var r = new Rect(x, 1, _w[i], h - 2);
            if (!on) c.FillRectangle(on ? Selected : i == _down ? C.B(0x1E1E1E) : Normal, r);
            if (!on) { c.FillRectangle(C.B(0x4F4F4F), new Rect(x, 1, _w[i], 1)); c.FillRectangle(C.B(0xFFFFFF, 0.04), new Rect(x, 1, 1, h - 2)); }
            var fg = !en ? Off : on ? Blue : C.B(0xE8E8E8);
            if (_labels is not null)
            {
                T.Draw(c, _labels[i], 11.5, FontWeight.SemiBold, C.Emboss, r.Translate(new Vector(0, Look.Light ? 1 : -1)), TextAlignment.Center);
                T.Draw(c, _labels[i], 11.5, FontWeight.SemiBold, fg, r, TextAlignment.Center);
            }
            else if (i == 0) for (var a = 0; a < 3; a++) for (var b = 0; b < 2; b++) c.FillRectangle(fg, new Rect(x + 7 + a * 4.5, r.Center.Y - 4 + b * 4.5, 3.5, 3.5));
            else for (var b = 0; b < 4; b++) c.FillRectangle(fg, new Rect(x + 6, r.Center.Y - 5 + b * 2.7, 14, 1.4));
            x += _w[i] + 1;
        } }
    }
    protected override void OnPointerPressed(PointerPressedEventArgs e) { e.Handled = true; if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { _down = Hit(e.GetPosition(this).X); InvalidateVisual(); } }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        var d = _down; _down = -1; InvalidateVisual();
        if (d < 0 || !new Rect(Bounds.Size).Contains(e.GetPosition(this)) || Hit(e.GetPosition(this).X) != d || d == _sel) return;
        _sel = d; _pos.To(d); Changed?.Invoke(d);
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs c) { base.OnPropertyChanged(c); if (c.Property == IsEffectivelyEnabledProperty) InvalidateVisual(); }
}

/// <summary>Izgara boyutu kaydırıcısı (0,5–2,5).</summary>
public sealed class GridSlider : Control
{
    const double X0 = 12, X1 = 70, Min = 0.5, Max = 2.5; double _v = 1; bool _drag;
    public event Action<double>? Changed;
    public double Value { get => _v; set { _v = Math.Clamp(value, Min, Max); InvalidateVisual(); } }
    public GridSlider() { Width = 88; Height = 20; AutomationProperties.SetName(this, L.T("Grid Size")); }
    // Orijinalde kaydırıcının ortası değil sol çeyreği 1x değerine denk gelir (doğrusal ölçek).
    double Pos => X0 + 5 + (_v - Min) / (Max - Min) * (X1 - X0 - 10);
    public override void Render(DrawingContext c)
    {
        c.FillRectangle(C.Clear, new Rect(Bounds.Size)); var en = IsEffectivelyEnabled; var y = 10.0; var fg = en ? C.B(0xD0D0D0) : C.B(0x666666);
        c.DrawRectangle(null, new Pen(fg, 1.2), new Rect(1.5, y - 2, 4.5, 4.5), 0.6, 0.6); c.DrawRectangle(null, new Pen(fg, 1.4), new Rect(75.5, y - 3.5, 7, 7), 0.8, 0.8);
        c.DrawRectangle(C.B(0x131313), null, new Rect(X0, y - 1.5, X1 - X0, 3), 1.5, 1.5); c.FillRectangle(C.B(0x4A4A4A), new Rect(X0 + 1, y + 1.5, X1 - X0 - 2, 0.7));
        c.DrawEllipse(en ? Dk.V(Look.Light ? 0xFFFFFFu : 0xE2E2E2, Look.Light ? 0xEEEEEEu : 0xA6A6A6) : C.B(0x5A5A5A), new Pen(C.B(0x101010)), new Point(Pos, y), 5.3, 5.3);
    }
    void Set(double x) { Value = Min + (x - X0 - 5) / (X1 - X0 - 10) * (Max - Min); if (Math.Abs(_v - 1) < 0.06) Value = 1; Changed?.Invoke(_v); }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        e.Handled = true; var x = e.GetPosition(this).X;
        if (x < X0 - 2) { Value -= 0.5; Changed?.Invoke(_v); } else if (x > X1 + 2) { Value += 0.5; Changed?.Invoke(_v); } else { _drag = true; Set(x); }
    }
    protected override void OnPointerMoved(PointerEventArgs e) { if (_drag) Set(e.GetPosition(this).X); }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) => _drag = false;
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e) { Value += e.Delta.Y * 0.1; Changed?.Invoke(_v); e.Handled = true; }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs c) { base.OnPropertyChanged(c); if (c.Property == IsEffectivelyEnabledProperty) InvalidateVisual(); }
}

/// <summary>Arama kutusu.</summary>
public sealed class SearchField : Decorator
{
    static readonly IBrush Fill = C.V(0x222222, 0x2C2C2C);
    public readonly TextBox Box = Kit.PlainText(12);
    public event Action<string>? Changed; Func<IEnumerable<Control>>? _scope;
    /// <summary>Büyütecin yanındaki ok ile açılan "Filter by:" menüsü (searchMenuTemplate).</summary>
    public Func<IEnumerable<Control>>? Scope { get => _scope; set { _scope = value; Padding = new(value is null ? 27 : 33, 0, 18, 1); InvalidateVisual(); } }
    public SearchField()
    {
        Width = 166; Height = 21; Padding = new(27, 0, 18, 1); Box.Watermark = L.T("Search"); Child = Box; Box.Named(L.T("Search")); Cursor = new Cursor(StandardCursorType.Ibeam);
        Box.TextChanged += (_, _) => { InvalidateVisual(); Changed?.Invoke(Box.Text ?? ""); };
        Box.KeyDown += (_, e) => { if (e.Key == Key.Escape) { Box.Text = ""; e.Handled = true; } };
        Box.GotFocus += (_, _) => InvalidateVisual(); Box.LostFocus += (_, _) => InvalidateVisual();
    }
    public override void Render(DrawingContext c)
    {
        var r = new Rect(0, 0, Bounds.Width, 20);
        c.DrawRectangle(null, new Pen(C.B(0x454545)), r.Deflate(0.5).Translate(new Vector(0, 1)), 10, 10);
        c.DrawRectangle(Fill, new Pen(C.B(0x131313)), r.Deflate(0.5), 10, 10);
        if (Box.IsFocused) c.DrawRectangle(null, new Pen(C.B(0x5293EC, 0.6), 2), r, 10, 10);
        var pen = new Pen(C.B(0xD8D8D8), 1.7, lineCap: PenLineCap.Round); c.DrawEllipse(null, pen, new Point(11, 9), 3.4, 3.4); c.DrawLine(pen, new Point(13.7, 11.7), new Point(16.2, 14.2));
        if (_scope is not null) c.DrawGeometry(null, new Pen(C.B(0xC0C0C0), 1.3, lineCap: PenLineCap.Round), Geometry.Parse("M 21,9 l 2.6,2.6 l 2.6,-2.6"));
        if (!string.IsNullOrEmpty(Box.Text))
        {
            c.DrawEllipse(C.B(0x8A8A8A), null, new Point(r.Right - 11, 10), 6, 6); var p = new Pen(Dk.B(Look.Light ? 0xFFFFFFu : 0x2A2A2A), 1.3);
            c.DrawLine(p, new Point(r.Right - 13.2, 7.8), new Point(r.Right - 8.8, 12.2)); c.DrawLine(p, new Point(r.Right - 8.8, 7.8), new Point(r.Right - 13.2, 12.2));
        }
    }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (_scope is not null && e.GetPosition(this).X < 32 && IsEffectivelyEnabled) { e.Handled = true; M.Show(this, _scope()); return; }
        if (e.GetPosition(this).X > Bounds.Width - 20 && !string.IsNullOrEmpty(Box.Text)) Box.Text = "";
        Box.Focus(); e.Handled = true;
    }
}
