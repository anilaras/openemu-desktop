using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using OpenEmu.Core;

namespace OpenEmu.UI;

/// <summary>Izgaradaki bir öğe; Key nesnesi (Game, SaveState, Screenshot) seçimi yeniden yüklemeler arasında korur.</summary>
public sealed class Tile
{
    public required object Key; public required string Title; public string? Subtitle; public int? Rating; public string? Image; public double Aspect = 1.4; public bool Missing, Busy;
}
public sealed record TileGroup(string? Title, string? Right, IReadOnlyList<Tile> Items);

/// <summary>
/// Kapak ızgarası. Kütüphane, kayıt durumları ve ekran görüntüleri aynı denetimi kullanır;
/// yalnızca görünen hücreler çizilir, bu yüzden binlerce oyunda da akıcıdır.
/// </summary>
public sealed class TileGrid : Surface
{
    const double BoxW = 142, BoxH = 143, CellW = 168, Gap = 33, Below = 55, RowGap = 35, HeaderH = 25, Top = 15, Bottom = 45;
    readonly ScrollViewer _host; List<TileGroup> _groups = new(); readonly List<Tile> _flat = new();
    readonly List<(double Y, int Start, int Count, TileGroup G)> _rows = new(); readonly List<(double Y, TileGroup G)> _heads = new();
    int _cols = 1; double _space, _zoom = 1, _height;
    public readonly HashSet<object> Selection = new(ReferenceEqualityComparer.Instance);
    object? _anchor; Point? _pressed; Rect? _band; HashSet<object>? _bandBase; bool _dragging; string _typed = ""; DateTime _typedAt; int? _ratingHover; object? _ratingKey;
    readonly DispatcherTimer _spin; int _spinStep;

    // ---- Hareket: yalnızca görünen öğeler için tutulur, hepsi durunca kare istenmez ----
    sealed class Fx
    {
        public Vector Slide; public long SlideAt, BornAt, ImgAt, PopAt; public Avalonia.Media.Imaging.Bitmap? Bmp; public bool Waited; public long Seen; public double Hover, Sel, Press;
    }
    sealed record Ghost(Tile T, Rect Cell, long At, bool Launch);
    readonly Dictionary<object, Fx> _fx = new(ReferenceEqualityComparer.Instance); readonly List<Ghost> _ghosts = new(); Dictionary<object, Rect> _drawn = new(ReferenceEqualityComparer.Instance);
    object? _hot; bool _more, _asked, _smooth; long _frame, _lastDraw; int _drawnCols;
    static double Part(long at, long now, double ms) => at == 0 ? 1 : Math.Clamp((now - at) / ms, 0, 1);
    /// <summary>v'yi hedefe yaklaştırır; varmadıysa yeni kare ister.</summary>
    double Toward(double v, double to, double dt, double ms) { if (!Motion.On || Math.Abs(to - v) < 0.01) return to; _more = true; return v + (to - v) * (1 - Math.Exp(-dt / ms)); }
    void AskFrame() { if (_asked || TopLevel.GetTopLevel(this) is not { } top) return; _asked = true; top.RequestAnimationFrame(_ => { _asked = false; InvalidateVisual(); }); }

    /// <summary>Yerleşim değişti: kalanlar eski yerlerinden kayar, yeniler büyüyerek gelir, gidenler sönerek kaybolur.</summary>
    void Rearranged()
    {
        if (!_smooth || !Motion.On || _drawn.Count == 0) { _smooth = false; return; } _smooth = false; var now = Motion.Now; double top = _host.Offset.Y - 200, bottom = top + _host.Viewport.Height + 400; var here = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var (y, s, n, _) in _rows)
            for (var i = 0; i < n; i++)
            {
                var t = _flat[s + i]; here.Add(t.Key); var cell = Cell(y, i); if (_drawn.TryGetValue(t.Key, out var was))
                {
                    var d = new Vector(was.X + (was.Width - cell.Width) / 2 - cell.X, was.Y - cell.Y); if (Math.Abs(d.X) + Math.Abs(d.Y) < 1.5) continue; var f = FxOf(t.Key); f.Slide = d; f.SlideAt = now;
                }
                else if (y + cell.Height > top && y < bottom && !_fx.ContainsKey(t.Key)) FxOf(t.Key).BornAt = now;
            }
        foreach (var (k, r) in _drawn) if (!here.Contains(k) && _last.TryGetValue(k, out var gone)) _ghosts.Add(new(gone, r, now, false));
    }
    Dictionary<object, Tile> _last = new(ReferenceEqualityComparer.Instance);
    Fx FxOf(object k) { if (!_fx.TryGetValue(k, out var f)) _fx[k] = f = new(); return f; }

    public event Action? SelectionChanged; public event Action<object>? Activated; public event Action<object, int>? Rated; public event Action<object, string>? Renamed;
    public event Action? DeleteRequested; public Func<IReadOnlyList<object>, IEnumerable<Control>>? Menu;
    public Func<IReadOnlyList<object>, PointerEventArgs, Task>? BeginDrag;
    /// <summary>Boşluk tuşu (ekran görüntülerinde Quick Look).</summary>
    public Func<bool>? SpacePressed;
    object? _drop;
    /// <summary>Üzerine kapak resmi bırakılmak üzere olan öğe.</summary>
    public object? DropTarget { get => _drop; set { if (ReferenceEquals(_drop, value)) return; _drop = value; InvalidateVisual(); } }
    public void Restore(IEnumerable<object> keys) { Selection.Clear(); foreach (var k in keys) if (IndexOf(k) >= 0) Selection.Add(k); _anchor = _flat.FirstOrDefault(t => Selection.Contains(t.Key))?.Key; InvalidateVisual(); if (_anchor is { } a) Dispatcher.UIThread.Post(() => Reveal(IndexOf(a)), DispatcherPriority.Loaded); }

    public static (TileGrid Grid, ScrollViewer Host) Create()
    {
        var sv = new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var g = new TileGrid(sv); sv.Content = g; return (g, sv);
    }
    TileGrid(ScrollViewer host)
    {
        _host = host; Focusable = true; FocusAdorner = null; Background = C.Clear; ClipToBounds = false;
        host.ScrollChanged += (_, _) => InvalidateVisual();
        Thumbs.Loaded += InvalidateVisual;
        _spin = new(TimeSpan.FromMilliseconds(83), DispatcherPriority.Background, (_, _) => { _spinStep++; if (_flat.Any(t => t.Busy)) InvalidateVisual(); }); _spin.Stop();
    }

    public double Zoom { get => _zoom; set { if (_zoom == value) return; _zoom = value; EndRename(false); InvalidateMeasure(); InvalidateVisual(); } }

    /// <param name="animate">Aynı içerik yenileniyorsa (ekleme, silme, arama) öğeler yeni yerlerine kayar.</param>
    public void SetItems(IEnumerable<TileGroup> groups, bool animate = false)
    {
        EndRename(false); _smooth = animate; if (animate) _last = _flat.Where(t => _drawn.ContainsKey(t.Key)).DistinctBy(t => t.Key, ReferenceEqualityComparer.Instance).ToDictionary(t => t.Key, ReferenceEqualityComparer.Instance); else { _fx.Clear(); _ghosts.Clear(); _drawn.Clear(); } _groups = groups.Where(g => g.Items.Count > 0).ToList(); _flat.Clear(); foreach (var g in _groups) _flat.AddRange(g.Items);
        var keys = _flat.Select(t => t.Key).ToHashSet(ReferenceEqualityComparer.Instance);
        if (Selection.RemoveWhere(k => !keys.Contains(k)) > 0) SelectionChanged?.Invoke();
        if (_flat.Any(t => t.Busy)) _spin.Start(); else _spin.Stop();
        InvalidateMeasure(); InvalidateVisual();
    }

    protected override Size MeasureOverride(Size a)
    {
        base.MeasureOverride(a);
        // Pencere ya da kapak boyu değişince sütun sayısı değiştiyse kapaklar yeni yerlerine kayar.
        var w = double.IsInfinity(a.Width) ? 644 : a.Width; Arrange_(w); if (_cols != _drawnCols && _drawnCols > 0) _smooth = true; Rearranged(); return new Size(w, _height);
    }

    void Arrange_(double w)
    {
        var cw = CellW * _zoom; _cols = Math.Max(1, (int)((w - Gap + 0.5) / (cw + Gap))); _space = Math.Max(0, (w - _cols * cw) / (_cols + 1));
        _rows.Clear(); _heads.Clear(); double y = 0, pitch = BoxH * _zoom + Below + RowGap; var i = 0;
        foreach (var g in _groups)
        {
            if (g.Title is not null) { _heads.Add((y, g)); y += HeaderH; }
            y += Top;
            for (var k = 0; k < g.Items.Count; k += _cols) { _rows.Add((y, i + k, Math.Min(_cols, g.Items.Count - k), g)); y += pitch; }
            y += Bottom - RowGap; i += g.Items.Count;
        }
        _height = y;
    }

    Rect Cell(double y, int col) => new(_space + col * (CellW * _zoom + _space), y, CellW * _zoom, BoxH * _zoom + Below);
    static double AspectOf(Tile t) => Thumbs.Get(t.Image) is { } b && b.PixelSize.Width > 0 ? (double)b.PixelSize.Height / b.PixelSize.Width : t.Aspect;
    Rect ImageRect(Rect cell, Tile t)
    {
        double w = BoxW * _zoom, h = BoxH * _zoom, a = Math.Max(0.05, AspectOf(t)); if (w * a > h) w = h / a; else h = w * a;
        return new Rect(Math.Round(cell.X + (cell.Width - w) / 2), Math.Round(cell.Y + BoxH * _zoom - h), Math.Round(w), Math.Round(h));
    }
    Rect TitleRect(Rect cell) => new(cell.X - 8, cell.Y + BoxH * _zoom + 15, cell.Width + 16, 18);
    Rect StarRect(Rect cell) => new(Math.Round(cell.Center.X - 27.5), cell.Y + BoxH * _zoom + 36, 55, 11);

    public override void Render(DrawingContext c)
    {
        base.Render(c); var now = Motion.Now; var dt = Math.Clamp(now - _lastDraw, 1, 40); _lastDraw = now; _more = false; _frame++; _drawn.Clear(); _drawnCols = _cols;
        var top = _host.Offset.Y; var bottom = top + _host.Viewport.Height; var active = IsFocused || IsKeyboardFocusWithin;
        foreach (var (y, start, count, _) in _rows)
        {
            if (y + BoxH * _zoom + Below < top || y > bottom) continue;
            for (var i = 0; i < count; i++) DrawTile(c, _flat[start + i], Cell(y, i), active, now, dt);
        }
        for (var i = _ghosts.Count - 1; i >= 0; i--)
        {
            var g = _ghosts[i]; var t = Part(g.At, now, g.Launch ? 340 : 190); if (t >= 1) { _ghosts.RemoveAt(i); continue; } _more = true; t = Motion.Out(t); var r = ImageRect(g.Cell, g.T);
            using (c.PushOpacity((1 - t) * (g.Launch ? 0.75 : 1))) using (Zoom_(c, r.Center, g.Launch ? 1 + t * 0.45 : 1 - t * 0.16)) DrawImage(c, g.T, r, Thumbs.Get(g.T.Image));
        }
        if (_fx.Count > 300) foreach (var k in _fx.Where(p => p.Value.Seen < _frame - 1).Select(p => p.Key).ToList()) _fx.Remove(k);
        for (var i = 0; i < _heads.Count; i++)
        {
            // Üstteki grup başlığı kaydırırken yapışkan kalır.
            var y = _heads[i].Y; var end = i + 1 < _heads.Count ? _heads[i + 1].Y : _height; if (end < top || y > bottom) continue;
            DrawHeader(c, _heads[i].G, Math.Max(y, Math.Min(top, end - HeaderH)));
        }
        if (_band is { } b) c.DrawRectangle(C.B(0xFFFFFF, 0.12), new Pen(C.B(0xFFFFFF, 0.5)), b);
        if (_more) AskFrame();
    }
    static DrawingContext.PushedState Zoom_(DrawingContext c, Point p, double k) => c.PushTransform(Matrix.CreateTranslation(-p.X, -p.Y) * Matrix.CreateScale(k, k) * Matrix.CreateTranslation(p.X, p.Y));
    /// <summary>Oyun başlarken kapağı büyüyerek dağılır.</summary>
    void Launch(int i) { if (Motion.On) { _ghosts.Add(new(_flat[i], CellOf(i), Motion.Now, true)); InvalidateVisual(); } Activated?.Invoke(_flat[i].Key); }

    static readonly IBrush HeadBrush = C.V(0x3A3A3A, 0x2B2B2B);
    void DrawHeader(DrawingContext c, TileGroup g, double y)
    {
        var w = Bounds.Width; c.FillRectangle(HeadBrush, new Rect(0, y, w, HeaderH)); c.FillRectangle(C.B(0x141414), new Rect(0, y, w, 1)); c.FillRectangle(C.B(0x4A4A4A), new Rect(0, y + 1, w, 1)); c.FillRectangle(C.B(0x121112), new Rect(0, y + HeaderH - 1, w, 1));
        T.Draw(c, g.Title!, 13, FontWeight.SemiBold, C.B(0xF0F0F0), new Rect(14, y, w * 0.65, HeaderH));
        T.Draw(c, g.Right ?? "", 13, FontWeight.Medium, C.B(0xB4B4B4), new Rect(w * 0.6, y, w * 0.4 - 14, HeaderH), TextAlignment.Right);
    }

    static readonly BoxShadows Shadow = BoxShadows.Parse("0 2 4 0 #90000000");
    static readonly BoxShadows Lifted = BoxShadows.Parse("0 6 14 0 #A0000000");
    void DrawTile(DrawingContext c, Tile t, Rect cell, bool active, long now, double dt)
    {
        var fx = FxOf(t.Key); var sel = Selection.Contains(t.Key); var bmp = Thumbs.Get(t.Image); var fresh = fx.Seen < _frame - 1; fx.Seen = _frame;
        fx.Hover = Toward(fx.Hover, ReferenceEquals(_hot, t.Key) && _band is null ? 1 : 0, dt, 60); fx.Press = Toward(fx.Press, _pressed is not null && _band is null && ReferenceEquals(_anchor, t.Key) ? 1 : 0, dt, 35); fx.Sel = fresh ? sel ? 1 : 0 : Toward(fx.Sel, sel ? 1 : 0, dt, 45);
        // Kapak sonradan yüklenirse belirir; ekrandayken değişirse Mac'teki gibi küçükten büyüyüp yerine oturur (OE_displayOnDropEntered).
        if (bmp is null) { fx.Waited = true; if (fx.Bmp is not null && fresh) fx.Bmp = null; } else if (!ReferenceEquals(bmp, fx.Bmp)) { if (Motion.On && fx.Bmp is not null && !fresh) fx.PopAt = now; else if (Motion.On && fx.Waited) fx.ImgAt = now; fx.Bmp = bmp; fx.Waited = false; }
        if (Part(fx.SlideAt, now, 280) is var s0 and < 1) { cell = cell.Translate(fx.Slide * (1 - Motion.Out(s0))); _more = true; } _drawn[t.Key] = cell;
        double alpha = 1, zoom = 1 + fx.Hover * 0.03 - fx.Press * 0.035; if (Part(fx.BornAt, now, 260) is var b0 and < 1) { alpha = Motion.Out(b0); zoom *= 0.82 + 0.18 * alpha; _more = true; }
        var r = ImageRect(cell, t); using var fade = c.PushOpacity(alpha);
        using (Zoom_(c, r.Center, zoom))
        {
            if (ReferenceEquals(_drop, t.Key)) c.DrawRectangle(C.B(0x3E80DE, 0.35), new Pen(C.Accent, 4), r.Inflate(4), 3, 3);
            else if (fx.Sel > 0) using (c.PushOpacity(fx.Sel)) c.DrawRectangle(null, new Pen(active ? Dk.B(0x5293EC) : Dk.B(0xA6A6A6), 4), r.Inflate(4), 3, 3);
            if (fx.Hover > 0) using (c.PushOpacity(fx.Hover)) c.DrawRectangle(Dk.B(0x1A1A1A), null, new RoundedRect(r), Lifted);
            double img = Part(fx.ImgAt, now, 220), pop = Part(fx.PopAt, now, 430); if (img < 1 || pop < 1) _more = true;
            if (img < 1) { DrawImage(c, t, r, null); using (c.PushOpacity(Motion.Out(img))) DrawImage(c, t, r, bmp); }
            else if (pop < 1)
            {
                // Mac'teki anahtar kareler: 4/13 bekleme, 9/13'te %105, sonra %100.
                double k = pop < 4 / 13.0 ? 0.55 : pop < 9 / 13.0 ? Motion.Mix(0.55, 1.05, Motion.Out((pop - 4 / 13.0) * 13 / 5)) : Motion.Mix(1.05, 1, Motion.Out((pop - 9 / 13.0) * 13 / 4)), a = pop < 4 / 13.0 ? 0 : pop < 9 / 13.0 ? (pop - 4 / 13.0) * 13 / 5 * 0.8 : 0.8 + (pop - 9 / 13.0) * 13 / 4 * 0.2;
                DrawImage(c, t, r, null); using (c.PushOpacity(a)) using (Zoom_(c, r.Center, k)) DrawImage(c, t, r, bmp);
            }
            else DrawImage(c, t, r, bmp);
            DrawMarks(c, t, r);
        }
        if (_rename?.Tag != t) T.Draw(c, t.Title, 13, FontWeight.Medium, C.B(0xF4F4F4), TitleRect(cell), TextAlignment.Center);
        if (t.Subtitle is not null) T.Draw(c, t.Subtitle, 11, FontWeight.Medium, C.B(0xA8A8A8), new Rect(cell.X - 10, cell.Y + BoxH * _zoom + 31, cell.Width + 20, 16), TextAlignment.Center);
        if (t.Rating is { } rate)
        {
            var hover = ReferenceEquals(_ratingKey, t.Key) ? _ratingHover : null; var s = StarRect(cell);
            if (sel || rate > 0 || hover is not null) Img.Get("grid_rating").Tint(c, s, C.B(0xD6D6D6), new Rect(0, (hover ?? rate) * 11, 55, 11));
        }
    }
    void DrawImage(DrawingContext c, Tile t, Rect r, Avalonia.Media.Imaging.Bitmap? bmp)
    {
        c.DrawRectangle(Dk.B(0x1A1A1A), null, new RoundedRect(r), Shadow);
        if (bmp is not null) { c.DrawImage(bmp, new Rect(bmp.Size), r); c.FillRectangle(Dk.B(0xFFFFFF, 0.22), new Rect(r.X, r.Y, r.Width, 1)); }
        else if (!Thumbs.Pending(t.Image) && (t.Image is null || Thumbs.Get(t.Image) is null)) // kapak yüklenirken renkli desen parlamasın
        {
            var art = Img.Get("missing_artwork"); using (c.PushClip(r)) for (var y = Math.Floor(r.Y / 4) * 4; y < r.Bottom; y += 4) /* ortak faz: çizgiler her satırda aynı görünür */ art.Draw(c, new Rect(r.X, y, r.Width, 4));
        }
    }
    void DrawMarks(DrawingContext c, Tile t, Rect r)
    {
        if (t.Missing)
        {
            c.FillRectangle(C.B(0xFD0000, 0.4), r); var s = r.Width * 0.45; var p = r.Center;
            using (c.PushTransform(Matrix.CreateTranslation(p.X, p.Y))) { var g = Geometry.Parse(FormattableString.Invariant($"M 0,{-s * .45} L {s * .5},{s * .42} L {-s * .5},{s * .42} Z")); c.DrawGeometry(Dk.B(0xF2F2F2), new Pen(Dk.B(0xF2F2F2), 4, lineJoin: PenLineJoin.Round), g); }
            T.Draw(c, "!", s * 0.6, FontWeight.Bold, C.B(0xC01818), new Rect(p.X - 30, p.Y - s * 0.32, 60, s * 0.8), TextAlignment.Center);
        }
        if (t.Busy)
        {
            c.FillRectangle(C.B(0, 0.7), r); var sp = Img.Get("spinner"); var p = r.Center; var d = Math.Min(46, r.Width * 0.45) / 2;
            using (c.PushTransform(Matrix.CreateRotation(_spinStep % 12 * Math.PI / 6) * Matrix.CreateTranslation(p.X, p.Y))) sp.Draw(c, new Rect(-d, -d, d * 2, d * 2));
        }
    }

    // ---- Fare ----
    int Hit(Point p, bool imageOrTitle = true)
    {
        foreach (var (y, start, count, _) in _rows)
        {
            if (p.Y < y || p.Y > y + BoxH * _zoom + Below) continue;
            for (var i = 0; i < count; i++)
            {
                var cell = Cell(y, i); var t = _flat[start + i];
                if (ImageRect(cell, t).Inflate(3).Contains(p) || imageOrTitle && (TitleRect(cell).Deflate(new Thickness(20, 0)).Contains(p) || StarRect(cell).Contains(p))) return start + i;
            }
        }
        return -1;
    }
    Rect CellOf(int index) { foreach (var (y, s, n, _) in _rows) if (index >= s && index < s + n) return Cell(y, index - s); return default; }
    int IndexOf(object? key) => key is null ? -1 : _flat.FindIndex(t => ReferenceEquals(t.Key, key));

    void Select(int i, bool add, bool range)
    {
        var key = _flat[i].Key;
        if (range && IndexOf(_anchor) is var a and >= 0) { if (!add) Selection.Clear(); for (var k = Math.Min(a, i); k <= Math.Max(a, i); k++) Selection.Add(_flat[k].Key); }
        else if (add) { if (!Selection.Remove(key)) Selection.Add(key); _anchor = key; }
        else { Selection.Clear(); Selection.Add(key); _anchor = key; }
        InvalidateVisual(); SelectionChanged?.Invoke();
    }
    public void SelectAll() { foreach (var t in _flat) Selection.Add(t.Key); InvalidateVisual(); SelectionChanged?.Invoke(); }
    public void SelectKey(object key) { var i = IndexOf(key); if (i < 0) return; Select(i, false, false); Dispatcher.UIThread.Post(() => Reveal(IndexOf(key)), DispatcherPriority.Loaded); }
    public IReadOnlyList<object> Selected => _flat.Where(t => Selection.Contains(t.Key)).Select(t => t.Key).ToList();

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (e.Source is TextBox) return;
        Focus(); EndRename(true); var pt = e.GetCurrentPoint(this); var p = pt.Position; var i = Hit(p); var add = e.Cmd(); var range = (e.KeyModifiers & KeyModifiers.Shift) != 0; e.Handled = true;
        if (pt.Properties.IsRightButtonPressed)
        {
            if (i >= 0 && !Selection.Contains(_flat[i].Key)) Select(i, false, false);
            if (i < 0) { Selection.Clear(); InvalidateVisual(); SelectionChanged?.Invoke(); }
            if (Menu?.Invoke(Selected).ToList() is { Count: > 0 } items) M.Show(this, items, p);
            return;
        }
        if (!pt.Properties.IsLeftButtonPressed) return;
        if (i < 0)
        {
            if (!add && !range) Selection.Clear();
            _bandBase = new(Selection, ReferenceEqualityComparer.Instance); _band = new Rect(p, default(Size)); _pressed = p; InvalidateVisual(); SelectionChanged?.Invoke(); return;
        }
        var t = _flat[i]; var cell = CellOf(i);
        if (t.Rating is not null && StarRect(cell).Inflate(new Thickness(4, 2)).Contains(p)) { if (!Selection.Contains(t.Key)) Select(i, false, false); Rate(t, StarAt(cell, p)); return; }
        if (e.ClickCount == 2) { _pressed = null; if (!TitleRect(cell).Contains(p)) Launch(i); else StartRename(t); return; }
        if (add || range || !Selection.Contains(t.Key)) Select(i, add, range); else _anchor = t.Key;
        _pressed = p; _dragging = false; InvalidateVisual();
    }
    protected override void OnPointerExited(PointerEventArgs e) { if (_hot is not null) { _hot = null; InvalidateVisual(); } }
    static int StarAt(Rect cell, Point p) => Math.Clamp((int)Math.Ceiling((p.X - (cell.Center.X - 27.5)) / 11), 0, 5);
    void Rate(Tile t, int n) { if (n == t.Rating && n == 1) n = 0; t.Rating = n; _ratingKey = null; Rated?.Invoke(t.Key, n); InvalidateVisual(); }

    protected override async void OnPointerMoved(PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_band is not null && _pressed is { } o)
        {
            _band = new Rect(new Point(Math.Min(o.X, p.X), Math.Min(o.Y, p.Y)), new Point(Math.Max(o.X, p.X), Math.Max(o.Y, p.Y)));
            Selection.Clear(); foreach (var k in _bandBase!) Selection.Add(k);
            foreach (var (y, s, n, _) in _rows) for (var i = 0; i < n; i++) if (ImageRect(Cell(y, i), _flat[s + i]).Intersects(_band.Value)) Selection.Add(_flat[s + i].Key);
            var vy = p.Y - _host.Offset.Y; if (vy < 0) _host.Offset += new Vector(0, vy / 3); else if (vy > _host.Viewport.Height) _host.Offset += new Vector(0, (vy - _host.Viewport.Height) / 3);
            InvalidateVisual(); return;
        }
        if (_pressed is { } q && !_dragging && Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y) > 6 && BeginDrag is not null && Selection.Count > 0) { _dragging = true; _pressed = null; await BeginDrag(Selected, e); return; }
        var h = Hit(p); int? hv = null; object? hk = null; var hot = h >= 0 ? _flat[h].Key : null; if (!ReferenceEquals(hot, _hot)) { _hot = hot; InvalidateVisual(); }
        if (h >= 0 && _flat[h].Rating is not null && StarRect(CellOf(h)).Contains(p)) { hv = StarAt(CellOf(h), p); hk = _flat[h].Key; }
        if (hv != _ratingHover || hk != _ratingKey) { _ratingHover = hv; _ratingKey = hk; InvalidateVisual(); }
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_band is not null) { _band = null; InvalidateVisual(); SelectionChanged?.Invoke(); }
        else if (_pressed is { } p && !_dragging && !e.Cmd() && (e.KeyModifiers & KeyModifiers.Shift) == 0 && Selection.Count > 1 && Hit(p) is var i and >= 0) Select(i, false, false);
        _pressed = null; InvalidateVisual();
    }

    // ---- Klavye ----
    void Reveal(int i)
    {
        if (i < 0) return; var r = CellOf(i); var y = _host.Offset.Y;
        if (r.Y - 20 < y) y = r.Y - 20; else if (r.Bottom > y + _host.Viewport.Height) y = r.Bottom + 6 - _host.Viewport.Height; if (_lastDraw == 0 || TopLevel.GetTopLevel(this) is null) _host.Offset = new Vector(0, Math.Max(0, y)); else Motion.ScrollTo(_host, y);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Source is TextBox || _flat.Count == 0) return;
        var cur = IndexOf(_anchor); var next = -1; var row = _rows.FindIndex(r => cur >= r.Start && cur < r.Start + r.Count);
        switch (e.Key)
        {
            case Key.A when e.Cmd(): SelectAll(); e.Handled = true; return;
            case Key.Space when _typed.Length == 0 || DateTime.Now - _typedAt > TimeSpan.FromSeconds(0.9): if (SpacePressed?.Invoke() == true) e.Handled = true; return;
            // Orijinalde Enter yeniden adlandırır; oyun çift tıklama ya da Ctrl+Enter ile başlar.
            case Key.Enter when e.Cmd(): return;
            case Key.Enter or Key.F2: if (Selection.Count == 1 && IndexOf(Selection.First()) is var r and >= 0) StartRename(_flat[r]); e.Handled = true; return;
            case Key.Delete or Key.Back: if (Selection.Count > 0) DeleteRequested?.Invoke(); e.Handled = true; return;
            case Key.Right: next = Math.Min(_flat.Count - 1, cur + 1); break;
            case Key.Left: next = Math.Max(0, cur - 1); break;
            case Key.Down: next = row < 0 ? 0 : row + 1 < _rows.Count ? _rows[row + 1].Start + Math.Min(cur - _rows[row].Start, _rows[row + 1].Count - 1) : cur; break;
            case Key.Up: next = row > 0 ? _rows[row - 1].Start + Math.Min(cur - _rows[row].Start, _rows[row - 1].Count - 1) : Math.Max(0, cur); break;
            case Key.Home: next = 0; break;
            case Key.End: next = _flat.Count - 1; break;
            default: return;
        }
        var anchor = _anchor; Select(next, false, false); Reveal(next); e.Handled = true;
        if ((e.KeyModifiers & KeyModifiers.Shift) != 0 && anchor is not null) { Selection.Add(anchor); InvalidateVisual(); }
    }
    protected override void OnTextInput(TextInputEventArgs e)
    {
        if (e.Source is TextBox || string.IsNullOrWhiteSpace(e.Text) && _typed.Length == 0) return;
        if (DateTime.Now - _typedAt > TimeSpan.FromSeconds(0.9)) _typed = ""; _typedAt = DateTime.Now; _typed += e.Text;
        var i = _flat.FindIndex(t => t.Title.StartsWith(_typed, StringComparison.CurrentCultureIgnoreCase)); if (i >= 0) { Select(i, false, false); Reveal(i); } e.Handled = true;
    }
    protected override void OnGotFocus(GotFocusEventArgs e) => InvalidateVisual();
    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e) => InvalidateVisual();

    // ---- Yerinde yeniden adlandırma ----
    TextBox? _rename;
    public void StartRename(object key) { if (IndexOf(key) is var i and >= 0) StartRename(_flat[i]); }
    void StartRename(Tile t)
    {
        if (Renamed is null) return; EndRename(false); var r = TitleRect(CellOf(_flat.IndexOf(t)));
        var b = Kit.PlainText(13); b.Background = C.B(0x1C1C1C); foreach (var k in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" }) b.Resources[k] = C.B(0x1C1C1C);
        b.Text = t.Title; b.Tag = t; b.TextAlignment = TextAlignment.Center; b.HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center; b.At(r.X, r.Y - 1, r.Width, 20); _rename = b; Children.Add(b);
        b.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; EndRename(true); Focus(); } else if (e.Key == Key.Escape) { e.Handled = true; EndRename(false); Focus(); } };
        b.LostFocus += (_, _) => EndRename(true);
        InvalidateVisual(); Dispatcher.UIThread.Post(() => { b.Focus(); b.SelectAll(); });
    }
    void EndRename(bool commit)
    {
        if (_rename is not { } b) return; _rename = null; Children.Remove(b); var t = (Tile)b.Tag!; var s = b.Text?.Trim() ?? "";
        if (commit && s.Length > 0 && s != t.Title) { t.Title = s; Renamed?.Invoke(t.Key, s); }
        InvalidateVisual();
    }

    internal void DevHover(object k) { _hot = k; InvalidateVisual(); } internal double DevOffset => _host.Offset.Y;
    internal Point DevCenter(object key) { var i = IndexOf(key); return ImageRect(CellOf(i), _flat[i]).Center; }
    /// <summary>Verilen noktadaki öğe (dosya bırakma için).</summary>
    public object? KeyAt(Point p) => Hit(p) is var i and >= 0 ? _flat[i].Key : null;
}

static class PointerExt { public static bool Cmd(this PointerEventArgs e) => (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0; }
