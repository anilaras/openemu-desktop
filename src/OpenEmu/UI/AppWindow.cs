using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using OpenEmu.Core;

namespace OpenEmu.UI;

/// <summary>Trafik ışıkları: kapat, küçült, büyüt.</summary>
public sealed class TrafficLights : Control
{
    readonly Window _w; readonly bool _min, _max; bool _over; int _down = -1; readonly Ease _glyph;
    public Action? Zoom;
    public TrafficLights(Window w, bool min = true, bool max = true)
    {
        _glyph = new(this, 120); _w = w; _min = min; _max = max; Width = 60; Height = 20; AutomationProperties.SetName(this, "Window controls");
        w.PropertyChanged += (_, e) => { if (e.Property == WindowBase.IsActiveProperty) InvalidateVisual(); };
    }
    static double X(int i) => 9 + i * 20;
    int Hit(Point p) { for (var i = 0; i < 3; i++) if (Math.Abs(p.X - X(i)) <= 8 && Math.Abs(p.Y - 10) <= 8) return i; return -1; }
    bool On(int i) => i == 0 || i == 1 && _min || i == 2 && _max;
    public override void Render(DrawingContext c)
    {
        c.FillRectangle(C.Clear, new Rect(Bounds.Size));
        uint[] col = { 0xFC615D, 0xFDBC40, 0x34C749 }; string[] glyph = { "M -2.6,-2.6 L 2.6,2.6 M 2.6,-2.6 L -2.6,2.6", "M -3.4,0 L 3.4,0", "M -3,0 L 3,0 M 0,-3 L 0,3" };
        for (var i = 0; i < 3; i++)
        {
            var p = new Point(X(i), 10); var active = On(i) && (_w.IsActive || _over);
            c.DrawEllipse(active ? Dk.B(col[i]) : C.B(0x5C5C5C), new Pen(C.B(0, 0.18), 0.8), p, 5.8, 5.8);
            if (_down == i) c.DrawEllipse(C.B(0, 0.25), null, p, 6, 6);
            if (_glyph.V > 0 && On(i)) using (c.PushOpacity(_glyph.V)) using (c.PushTransform(Matrix.CreateTranslation(p.X, p.Y))) c.DrawGeometry(null, new Pen(C.B(0, 0.6), 1.2), Geometry.Parse(glyph[i]));
        }
    }
    protected override void OnPointerEntered(PointerEventArgs e) { _over = true; _glyph.To(1); InvalidateVisual(); }
    protected override void OnPointerExited(PointerEventArgs e) { _over = false; _glyph.To(0); InvalidateVisual(); }
    protected override void OnPointerPressed(PointerPressedEventArgs e) { _down = Hit(e.GetPosition(this)); if (_down >= 0) { e.Handled = true; InvalidateVisual(); } }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        var d = _down; _down = -1; InvalidateVisual(); if (d < 0 || Hit(e.GetPosition(this)) != d || !On(d)) return; e.Handled = true;
        switch (d)
        {
            case 0: _w.Close(); break;
            case 1: _w.WindowState = WindowState.Minimized; break;
            case 2: if (Zoom is not null) Zoom(); else _w.WindowState = _w.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; break;
        }
    }
}

/// <summary>Kendi başlık çubuğunu çizen pencere. Windows'ta sistem gölgesi/kenarları korunur, Linux'ta kenarlardan boyutlandırma elle yapılır.</summary>
public class AppWindow : Window
{
    readonly Border _root = new() { ClipToBounds = true };
    static readonly bool Native = OperatingSystem.IsWindows();
    readonly bool _resizable;

    public AppWindow(bool resizable = true)
    {
        _resizable = resizable; CanResize = resizable; FontFamily = T.Family; Background = C.WindowBg; UseLayoutRounding = true;
        Title = "OpenEmu";
        using (var s = Res.Open("OpenEmu.ico")) Icon = new WindowIcon(s);
        if (Native)
        {
            ExtendClientAreaToDecorationsHint = true; ExtendClientAreaChromeHints = ExtendClientAreaChromeHints.NoChrome; ExtendClientAreaTitleBarHeightHint = -1;
        }
        else
        {
            SystemDecorations = SystemDecorations.None; TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent }; Background = Brushes.Transparent;
            _root.CornerRadius = new(6); _root.Background = C.WindowBg;
            _root.BorderBrush = C.B(0x5A5A5A); _root.BorderThickness = new(0.5);
        }
        base.Content = _root; Opened += (_, _) => { if (Body is { } b) Motion.Appear(b, this is Alert ? 150 : 200, scale: this is Alert ? 0.97 : 1); }; if (!Native) Opened += (_, _) => Xdnd.Attach(this);
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty || e.Property == OffScreenMarginProperty)
            {
                _root.Margin = WindowState == WindowState.Maximized && Native ? OffScreenMargin : default;
                if (!Native) _root.CornerRadius = new(WindowState == WindowState.Normal ? 6 : 0);
            }
        };
        if (!Native && resizable)
        {
            AddHandler(PointerPressedEvent, (_, e) => { if (Edge(e.GetPosition(this)) is { } ed && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { BeginResizeDrag(ed, e); e.Handled = true; } }, RoutingStrategies.Tunnel);
            AddHandler(PointerMovedEvent, (_, e) => Cursor = Edge(e.GetPosition(this)) switch
            {
                WindowEdge.West or WindowEdge.East => new Cursor(StandardCursorType.SizeWestEast), WindowEdge.North or WindowEdge.South => new Cursor(StandardCursorType.SizeNorthSouth),
                WindowEdge.NorthWest => new Cursor(StandardCursorType.TopLeftCorner), WindowEdge.NorthEast => new Cursor(StandardCursorType.TopRightCorner),
                WindowEdge.SouthWest => new Cursor(StandardCursorType.BottomLeftCorner), WindowEdge.SouthEast => new Cursor(StandardCursorType.BottomRightCorner), _ => null
            }, RoutingStrategies.Tunnel);
        }
    }

    protected Control? Body { get => _root.Child; set => _root.Child = value; }
    /// <summary>Arkasını gösteren zemin; yalnızca kendi zeminini çizen sayfalarda kullanılır.</summary>
    protected void SeeThrough(bool on) { if (Native) { TransparencyLevelHint = on ? new[] { WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur, WindowTransparencyLevel.Transparent } : new[] { WindowTransparencyLevel.None }; Background = on ? Brushes.Transparent : C.WindowBg; } else _root.Background = on ? Brushes.Transparent : C.WindowBg; }

    WindowEdge? Edge(Point p)
    {
        if (WindowState != WindowState.Normal || !_resizable) return null;
        const double m = 5; bool l = p.X < m, r = p.X > Bounds.Width - m, t = p.Y < m, b = p.Y > Bounds.Height - m;
        return (l, r, t, b) switch
        {
            (true, _, true, _) => WindowEdge.NorthWest, (_, true, true, _) => WindowEdge.NorthEast, (true, _, _, true) => WindowEdge.SouthWest, (_, true, _, true) => WindowEdge.SouthEast,
            (true, _, _, _) => WindowEdge.West, (_, true, _, _) => WindowEdge.East, (_, _, true, _) => WindowEdge.North, (_, _, _, true) => WindowEdge.South, _ => null
        };
    }

    /// <summary>Verilen alanı pencereyi taşıma tutamağı yapar; çift tıklama büyütür.</summary>
    protected void DragHandle(Control c, Action? zoom = null)
    {
        c.PointerPressed += (_, e) =>
        {
            if (e.Handled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2) { if (_resizable) { if (zoom is not null) zoom(); else WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; } return; }
            BeginMoveDrag(e);
        };
    }

    protected override void OnClosed(EventArgs e) { base.OnClosed(e); Body = null; }
}

/// <summary>Uyarı ve soru pencereleri (OEAlert karşılığı).</summary>
public sealed class Alert : AppWindow
{
    public string Message = "", Info = "", Ok = L.T("OK"); public string? Cancel, Other, Suppress, InputLabel, InputText, InputPlaceholder, Input2Label, Input2Placeholder;
    public string? SuppressKey; public int InputLimit, CancelResult;
    public TextBox? Field, Field2; MacCheck? _check; int _result; Bar? _bar;
    public bool Suppressed => _check?.On == true;
    public string Text => Field?.Text?.Trim() ?? "";
    public string Text2 => Field2?.Text?.Trim() ?? "";
    public CancellationToken Token => _cts.Token; readonly CancellationTokenSource _cts = new();

    public Alert() : base(false) { SizeToContent = SizeToContent.Height; Width = 440; ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.CenterOwner; Title = "OpenEmu"; }

    internal void DevAnswer(int r) { _result = r; Close(); }
    /// <summary>1: onay, 0: iptal/kapatma, 2: diğer düğme.</summary>
    public async Task<int> Ask(Window? owner)
    {
        if (SuppressKey is not null && Settings.Get<int?>("alert." + SuppressKey, null) is { } remembered) return remembered;
        Build();
        owner ??= App.MainWin;
        if (owner is { IsVisible: true }) await ShowDialog(owner);
        else { var t = new TaskCompletionSource(); Closed += (_, _) => t.SetResult(); WindowStartupLocation = WindowStartupLocation.CenterScreen; ShowInTaskbar = App.MainWin is null; Show(); await t.Task; }
        if (SuppressKey is not null && Suppressed && _result != 0) Settings.Set("alert." + SuppressKey, _result);
        return _result;
    }

    static Border Box(TextBox t) => new() { Child = t, Background = C.B(0x1E1E1E), BorderBrush = C.B(0x555555), BorderThickness = new(1), CornerRadius = new(3), Padding = new(5, 2), Height = 24 };

    void Build(bool progress = false)
    {
        var col = new StackPanel { Spacing = 8, Margin = new(0, 0, 0, 14) };
        if (Message.Length > 0) col.Children.Add(T.Block(Message, 13, FontWeight.Bold, C.White));
        if (Info.Length > 0) { var info = T.Block(Info, 11.5); col.Children.Add(Info.Length < 700 ? info : new ScrollViewer { Content = info, MaxHeight = 300 }); }
        if (Input2Label is not null) { Field2 = Kit.PlainText(); Field2.Watermark = Input2Placeholder; col.Children.Add(T.Block(Input2Label, 12)); col.Children.Add(Box(Field2)); }
        if (InputText is not null || InputLabel is not null)
        {
            Field = Kit.PlainText(); Field.MaxLength = InputLimit; Field.Text = InputText ?? ""; Field.Watermark = InputPlaceholder ?? InputText;
            if (InputLabel is not null) col.Children.Add(T.Block(InputLabel, 12)); col.Children.Add(Box(Field));
        }
        if (progress) col.Children.Add(_bar = new Bar { Margin = new(0, 6, 0, 0) });
        if (Suppress is not null) col.Children.Add(_check = new MacCheck(Suppress, false, null));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right };
        void Add(string? text, int r, bool def) { if (text is not null) buttons.Children.Add(new MacButton(text, () => { _result = r; Close(); }, def)); }
        Add(Other, 2, false); Add(Cancel, CancelResult, false); if (!progress) Add(Ok, 1, true);
        buttons.Measure(Size.Infinity); Width = Math.Max(Width, Math.Ceiling(buttons.DesiredSize.Width) + 82 + 44); // uzun çevirilerde düğmeler kesilmesin
        var right = new StackPanel { Children = { col, buttons } };
        var g = new Grid { Margin = new(22, 30, 22, 18), ColumnDefinitions = new("82,*") };
        g.Children.Add(new Image { Source = Img.Get("appicon").Bmp, Width = 64, Height = 64, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left });
        Grid.SetColumn(right, 1); g.Children.Add(right);
        var bg = new Border { Background = C.V(0x3A3A3A, 0x303030), Child = g }; DragHandle(bg); Body = bg;
        Opened += (_, _) => { if ((Field2 ?? Field) is { } f) { f.Focus(); f.SelectAll(); } else buttons.Children.LastOrDefault()?.Focus(); };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { _result = 0; Close(); }
            else if (e.Key == Key.Enter && !progress && FocusManager?.GetFocusedElement() is not MacButton) { _result = 1; Close(); }
        };
        Closed += (_, _) => _cts.Cancel();
    }

    public static Task<int> Info_(string message, string info = "", Window? owner = null) => new Alert { Message = message, Info = info }.Ask(owner);
    public static async Task<bool> Confirm(string message, string info, string ok, Window? owner = null, string? suppressKey = null)
        => await new Alert { Message = message, Info = info, Ok = ok, Cancel = L.T("Cancel"), SuppressKey = suppressKey, Suppress = suppressKey is null ? null : L.T("Do not ask me again") }.Ask(owner) == 1;

    /// <summary>İptal edilebilir ilerleme penceresi; iş bitince kendiliğinden kapanır.</summary>
    public static async Task Progress(string message, Window? owner, Func<IProgress<double>, CancellationToken, Task> work, bool cancellable = true)
    {
        var a = new Alert { Message = message, Cancel = cancellable ? L.T("Cancel") : null };
        a.Build(true);
        var task = work(new Progress<double>(v => a._bar!.Value = v), a.Token);
        _ = task.ContinueWith(_ => Avalonia.Threading.Dispatcher.UIThread.Post(a.Close));
        var done = false; a.Closing += (_, e) => { if (!cancellable && !task.IsCompleted && !done) e.Cancel = true; };
        owner ??= App.MainWin;
        if (!task.IsCompleted) { if (owner is { IsVisible: true }) await a.ShowDialog(owner); else a.Show(); }
        done = true; await task;
    }
}
