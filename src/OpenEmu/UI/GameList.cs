using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using OpenEmu.Core;

namespace OpenEmu.UI;

public enum SortKey { Name, Rating, LastPlayed, System, SaveStates, PlayCount, PlayTime }

/// <summary>Oyunların liste görünümü (GameTableView.swift): sıralanabilir, genişliği değişen ve gizlenebilen sütunlar, yatay kaydırma.</summary>
public sealed class GameList : DockPanel
{
    const double RowH = 20, HeadH = 18, StatusW = 17;
    static readonly (SortKey Key, string Title, double W, double Min)[] Defs =
    {
        (SortKey.Name, "Name", 334, 100), (SortKey.Rating, "Rating", 71, 62), (SortKey.LastPlayed, "Last Played", 104, 80), (SortKey.System, "System", 106, 80), (SortKey.SaveStates, "Save States", 90, 60), (SortKey.PlayCount, "Play Count", 90, 60), (SortKey.PlayTime, "Play Time", 90, 60)
    };
    sealed class Column { public SortKey Key; public string Title = ""; public double W, Min; public bool Hidden; }
    readonly List<Column> _cols; readonly Rows _rows; readonly Head _head; readonly ScrollViewer _scroll;
    List<Game> _games = new(); Dictionary<long, int> _states = new(); bool _system = true;
    public SortKey Sort { get; private set; } = Settings.Get("listSort", SortKey.Name); public bool Descending { get; private set; } = Settings.Get("listSortDescending", false);
    public readonly HashSet<Game> Selection = new();
    public event Action? SelectionChanged; public event Action<Game>? Activated; public event Action<Game, int>? Rated; public event Action<Game, string>? Renamed; public event Action? DeleteRequested;
    public Func<IReadOnlyList<object>, IEnumerable<Control>>? Menu; public Func<IReadOnlyList<object>, PointerEventArgs, Task>? BeginDrag;
    public Func<Game, bool>? IsPlaying;

    public GameList()
    {
        var saved = Settings.Get("OEGameTableColumns", new Dictionary<string, double>()); // genişlik; eksi: gizli
        _cols = Defs.Select(d => { var w = saved.GetValueOrDefault(d.Key.ToString(), d.W); return new Column { Key = d.Key, Title = d.Title, Min = d.Min, W = Math.Max(d.Min, Math.Abs(w)), Hidden = w < 0 }; }).ToList();
        Background = C.B(0x101010); _head = new Head(this).Dock(Avalonia.Controls.Dock.Top); _rows = new Rows(this);
        _scroll = new ScrollViewer { Content = _rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto }; _scroll.ScrollChanged += (_, _) => { _rows.InvalidateVisual(); _head.InvalidateVisual(); };
        Children.Add(_head); Children.Add(_scroll); AutomationProperties.SetName(this, L.T("Library"));
    }

    /// <param name="showSystem">Tek konsolun listesinde "System" sütunu gizlenir (shouldShowSystemColumnInListView).</param>
    public void SetItems(IEnumerable<Game> games, bool showSystem)
    {
        _system = showSystem; _states = Library.States.GroupBy(s => s.GameId).ToDictionary(g => g.Key, g => g.Count()); _games = games.ToList(); Resort(); Selection.RemoveWhere(g => !_games.Contains(g)); _rows.InvalidateMeasure();
    }
    int StatesOf(Game g) => _states.GetValueOrDefault(g.Id);
    static string Elapsed(double sec) { var t = TimeSpan.FromSeconds(sec); var p = new List<string>(); if (t.Days > 0) p.Add($"{t.Days}d"); if (t.Hours > 0) p.Add($"{t.Hours}h"); if (t.Minutes > 0) p.Add($"{t.Minutes}m"); if (t.Seconds > 0 && t.Days == 0) p.Add($"{t.Seconds}s"); return string.Join(' ', p); }
    void Resort()
    {
        int ByName(Game a, Game b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
        _games.Sort((a, b) =>
        {
            // Listede ada göre sıralama tanımlıkları da sayar; yalnızca ızgara "The" gibi ekleri atlar (listViewTitle / cleanDisplayName).
            var r = Sort switch
            {
                SortKey.Rating => a.Rating.CompareTo(b.Rating), SortKey.LastPlayed => Nullable.Compare(a.LastPlayed, b.LastPlayed), SortKey.System => string.Compare(a.System?.Name, b.System?.Name, StringComparison.CurrentCultureIgnoreCase),
                SortKey.SaveStates => StatesOf(a).CompareTo(StatesOf(b)), SortKey.PlayCount => a.PlayCount.CompareTo(b.PlayCount), SortKey.PlayTime => a.PlayTime.CompareTo(b.PlayTime), _ => ByName(a, b)
            };
            if (Descending) r = -r; return r != 0 ? r : ByName(a, b);
        });
        _rows.InvalidateVisual(); _head.InvalidateVisual();
    }
    public void FocusRows() => _rows.Focus();
    /// <summary>Verilen noktadaki oyun (kapak bırakma için); nokta bu denetime göredir.</summary>
    public Game? KeyAt(Point p) => this.TranslatePoint(p, _rows) is { Y: >= 0 } q && p.Y > HeadH && (int)(q.Y / RowH) is var i && i < _games.Count ? _games[i] : null;
    Game? _dropOn; public Game? DropTarget { get => _dropOn; set { if (_dropOn == value) return; _dropOn = value; _rows.InvalidateVisual(); } }
    public IReadOnlyList<object> Selected => _games.Where(Selection.Contains).Cast<object>().ToList();
    public void Select(Game g) { Selection.Clear(); Selection.Add(g); _rows.Anchor = g; _rows.InvalidateVisual(); }
    public void Restore(IEnumerable<Game> gs) { Selection.Clear(); foreach (var g in gs) if (_games.Contains(g)) Selection.Add(g); _rows.Anchor = _games.FirstOrDefault(Selection.Contains); _rows.InvalidateVisual(); if (_rows.Anchor is { } a) Dispatcher.UIThread.Post(() => _rows.Reveal(_games.IndexOf(a)), DispatcherPriority.Loaded); }
    public void SelectAll() { foreach (var g in _games) Selection.Add(g); _rows.InvalidateVisual(); SelectionChanged?.Invoke(); }
    public void StartRename(Game g) => _rows.StartRename(g);

    IEnumerable<Column> Shown => _cols.Where(c => !c.Hidden && (c.Key != SortKey.System || _system));
    double Total => StatusW + Shown.Sum(c => c.W);
    IEnumerable<(Column C, double X)> Layout() { var x = StatusW; foreach (var c in Shown) { yield return (c, x); x += c.W; } }
    void SaveColumns() => Settings.Set("OEGameTableColumns", _cols.ToDictionary(c => c.Key.ToString(), c => c.Hidden ? -c.W : c.W));

    sealed class Head : Control
    {
        readonly GameList _l; Column? _down, _size; double _start; static readonly IBrush Bg = C.V(0x494949, 0x292929);
        public Head(GameList l) { _l = l; Height = HeadH; ClipToBounds = true; }
        double Off => _l._scroll.Offset.X;
        public override void Render(DrawingContext c)
        {
            var w = Bounds.Width; c.FillRectangle(Bg, new Rect(0, 0, w, HeadH)); c.FillRectangle(C.B(0x686868), new Rect(0, 0, w, 1)); c.FillRectangle(C.B(0x0A0A0A), new Rect(0, HeadH - 1, w, 1));
            void Edge(double x) { c.FillRectangle(C.B(0x141414), new Rect(x - 1, 1, 1, HeadH - 2)); c.FillRectangle(C.B(0x505050), new Rect(x, 1, 1, HeadH - 2)); }
            Edge(StatusW - Off);
            foreach (var (col, x0) in _l.Layout())
            {
                var x = x0 - Off; if (x > w || x + col.W < 0) continue; if (col == _down) c.FillRectangle(C.B(0, 0.25), new Rect(x, 0, col.W, HeadH)); Edge(x + col.W);
                T.Draw(c, L.T(col.Title), 11, FontWeight.SemiBold, C.B(0xD2D2D2), new Rect(x + 9, 0, col.W - 22, HeadH - 1));
                if (_l.Sort == col.Key) { double px = x + col.W - 11, py = HeadH / 2 - 0.5; var d = _l.Descending ? 1 : -1; c.DrawGeometry(C.B(0xB8B8B8), null, Geometry.Parse(FormattableString.Invariant($"M {px - 3.5},{py - 2.5 * d} L {px + 3.5},{py - 2.5 * d} L {px},{py + 2.5 * d} Z"))); }
            }
        }
        Column? Edge(double x) => _l.Layout().Where(l => Math.Abs(l.X + l.C.W - Off - x) <= 4).Select(l => l.C).LastOrDefault();
        Column? Hit(double x) => _l.Layout().Where(l => x >= l.X - Off && x < l.X + l.C.W - Off).Select(l => l.C).FirstOrDefault();
        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            var p = e.GetPosition(this); if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
            {
                M.Show(this, _l._cols.Where(c => c.Key != SortKey.System || _l._system).Select(c => (Control)M.Item(L.T(c.Title), () => { c.Hidden = !c.Hidden; if (!_l.Shown.Any()) c.Hidden = false; _l.SaveColumns(); InvalidateVisual(); _l._rows.InvalidateMeasure(); _l._rows.InvalidateVisual(); }, check: !c.Hidden)), p); return;
            }
            if (Edge(p.X) is { } ed) { _size = ed; _start = p.X - ed.W; return; } _down = Hit(p.X); InvalidateVisual();
        }
        protected override void OnPointerMoved(PointerEventArgs e)
        {
            var x = e.GetPosition(this).X; if (_size is { } s) { s.W = Math.Clamp(Math.Round(x - _start), s.Min, 1000); InvalidateVisual(); _l._rows.InvalidateMeasure(); _l._rows.InvalidateVisual(); return; } Cursor = Edge(x) is null ? Cursor.Default : new Cursor(StandardCursorType.SizeWestEast);
        }
        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            if (_size is not null) { _size = null; _l.SaveColumns(); return; }
            var d = _down; _down = null; InvalidateVisual(); if (d is null || Hit(e.GetPosition(this).X) != d) return;
            if (_l.Sort == d.Key) _l.Descending = !_l.Descending; else { _l.Sort = d.Key; _l.Descending = d.Key is not (SortKey.Name or SortKey.System); }
            Settings.Set("listSort", _l.Sort); Settings.Set("listSortDescending", _l.Descending); _l.Resort();
        }
    }

    sealed class Rows : Surface
    {
        readonly GameList _l; public Game? Anchor; Point? _pressed; bool _drag; string _typed = ""; DateTime _typedAt, _selectedAt; TextBox? _rename; Game? _renaming;
        public Rows(GameList l) { _l = l; Focusable = true; FocusAdorner = null; Background = C.Clear; }
        protected override Size MeasureOverride(Size a) { base.MeasureOverride(a); return new(_l.Total, _l._games.Count * RowH); }

        public override void Render(DrawingContext c)
        {
            base.Render(c); var top = _l._scroll.Offset.Y; var vh = _l._scroll.Viewport.Height; var w = Math.Max(Bounds.Width, _l._scroll.Viewport.Width); var focus = IsFocused || IsKeyboardFocusWithin; var cols = _l.Layout().ToArray();
            for (var i = (int)(top / RowH); i * RowH < top + vh; i++)
            {
                var y = i * RowH; var g = i < _l._games.Count ? _l._games[i] : null; var sel = g is not null && _l.Selection.Contains(g);
                c.FillRectangle(sel ? focus ? Dk.B(Look.Light ? 0x3E80DEu : 0x2B42FF) : C.B(0x5A5A5A) : i % 2 == 0 ? Dk.B(Look.Light ? 0xFFFFFFu : 0x0F0F0F) : Dk.B(Look.Light ? 0xF3F5F8u : 0x1D1D1D), new Rect(0, y, w, RowH)); if (g is null) continue;
                if (g == _l._dropOn) c.DrawRectangle(Dk.B(0x3E80DE, 0.35), new Pen(C.Accent, 2), new Rect(1, y + 1, w - 2, RowH - 2));
                var icon = _l.IsPlaying?.Invoke(g) == true ? "playing" : g.FileMissing ? "missing" : g.LastPlayed is null ? "unplayed" : null;
                if (icon is not null) Img.Get("list_indicator_" + icon).Tint(c, new Rect(3, y + 4, 12, 12), sel ? Dk.White : icon == "missing" ? C.B(0xFF9F0A) : C.B(0x5AA0F5));
                foreach (var (col, x) in cols)
                {
                    if (col.Key == SortKey.Rating)
                    {
                        var hover = _hover == g ? _hoverStars : null; var r = new Rect(x + 9, y + 4, 55, 11);
                        if (sel || hover is not null) Img.Get("list_rating").Tint(c, r, sel && focus ? Dk.B(0xF0F0F0) : C.B(0xE0E0E0), new Rect(55, (hover ?? g.Rating) * 11, 55, 11)); else if (g.Rating > 0) Img.Get("list_rating").Tint(c, r, C.B(0xD6D6D6), new Rect(0, g.Rating * 11, 55, 11)); continue;
                    }
                    if (col.Key == SortKey.Name && _renaming == g) continue; var n = 0;
                    var t = col.Key switch
                    {
                        SortKey.Name => g.Name, SortKey.LastPlayed => g.LastPlayed is { } d ? Kit.Date(d) : "", SortKey.System => g.System?.Name ?? "", SortKey.SaveStates => (n = _l.StatesOf(g)) > 0 ? n.ToString() : "", SortKey.PlayCount => g.PlayCount > 0 ? g.PlayCount.ToString() : "", _ => g.PlayTime > 0 ? Elapsed(g.PlayTime) : ""
                    };
                    T.Draw(c, t, 11.5, FontWeight.Medium, sel && focus ? Dk.White : C.White, new Rect(x + 9, y, col.W - 13, RowH));
                }
            }
        }

        Game? _hover; int? _hoverStars;
        Rect Stars => _l.Layout().Where(l => l.C.Key == SortKey.Rating).Select(l => new Rect(l.X + 9, 0, 55, RowH)).FirstOrDefault(new Rect(-100, 0, 1, 1));
        int Row(Point p) { var i = (int)Math.Floor(p.Y / RowH); return i >= 0 && i < _l._games.Count ? i : -1; }
        void Pick(int i, bool add, bool range)
        {
            var g = _l._games[i]; var s = _l.Selection; _selectedAt = DateTime.Now;
            if (range && Anchor is not null && _l._games.IndexOf(Anchor) is var a and >= 0) { if (!add) s.Clear(); for (var k = Math.Min(a, i); k <= Math.Max(a, i); k++) s.Add(_l._games[k]); }
            else if (add) { if (!s.Remove(g)) s.Add(g); Anchor = g; } else { s.Clear(); s.Add(g); Anchor = g; }
            InvalidateVisual(); _l.SelectionChanged?.Invoke();
        }
        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (e.Source is TextBox) return; Focus(); EndRename(true); var pt = e.GetCurrentPoint(this); var i = Row(pt.Position); e.Handled = true; var add = e.Cmd(); var range = (e.KeyModifiers & KeyModifiers.Shift) != 0;
            if (i < 0) { _l.Selection.Clear(); InvalidateVisual(); _l.SelectionChanged?.Invoke(); }
            if (pt.Properties.IsRightButtonPressed)
            {
                if (i >= 0 && !_l.Selection.Contains(_l._games[i])) Pick(i, false, false); if (_l.Menu?.Invoke(_l.Selected).ToList() is { Count: > 0 } items) M.Show(this, items, pt.Position); return;
            }
            if (i < 0 || !pt.Properties.IsLeftButtonPressed) return; var g = _l._games[i];
            // Yıldızlar yalnızca bir süredir seçili olan satırda değişir; böylece seçmek için yapılan tıklama puanı bozmaz.
            if (_l.Selection.Contains(g) && e.ClickCount == 1 && DateTime.Now - _selectedAt > TimeSpan.FromMilliseconds(500) && new Rect(Stars.X - 3, 0, Stars.Width + 6, 1e9).Contains(pt.Position)) { var n = StarAt(pt.Position); if (n == g.Rating && n == 1) n = 0; _l.Rated?.Invoke(g, n); InvalidateVisual(); return; }
            if (e.ClickCount == 2) { _l.Activated?.Invoke(g); return; }
            if (add || range || !_l.Selection.Contains(g)) Pick(i, add, range); else Anchor = g; _pressed = pt.Position; _drag = false;
        }
        int StarAt(Point p) => Math.Clamp((int)Math.Ceiling((p.X - Stars.X) / 11), 0, 5);
        protected override async void OnPointerMoved(PointerEventArgs e)
        {
            var p = e.GetPosition(this);
            if (_pressed is { } q && !_drag && Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y) > 6 && _l.BeginDrag is not null) { _drag = true; _pressed = null; await _l.BeginDrag(_l.Selected, e); return; }
            var i = Row(p); var over = i >= 0 && _l.Selection.Contains(_l._games[i]) && p.X >= Stars.X && p.X <= Stars.Right; var g = over ? _l._games[i] : null; int? s = over ? StarAt(p) : null;
            if (g != _hover || s != _hoverStars) { _hover = g; _hoverStars = s; InvalidateVisual(); }
        }
        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            if (_pressed is { } p && !_drag && !e.Cmd() && (e.KeyModifiers & KeyModifiers.Shift) == 0 && _l.Selection.Count > 1 && Row(p) is var i and >= 0) Pick(i, false, false); _pressed = null;
        }
        public void Reveal(int i) { if (i < 0) return; var y = _l._scroll.Offset.Y; var r = i * RowH; if (r < y) y = r; else if (r + RowH > y + _l._scroll.Viewport.Height) y = r + RowH - _l._scroll.Viewport.Height; _l._scroll.Offset = new Vector(_l._scroll.Offset.X, y); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Source is TextBox || _l._games.Count == 0) return; var cur = Anchor is null ? -1 : _l._games.IndexOf(Anchor); int n; e.Handled = true; var page = Math.Max(1, (int)(_l._scroll.Viewport.Height / RowH) - 1);
            switch (e.Key)
            {
                case Key.A when e.Cmd(): _l.SelectAll(); return;
                case Key.Enter when !e.Cmd(): case Key.F2: if (cur >= 0 && _l.Selection.Count == 1) StartRename(Anchor!); return;
                case Key.Delete or Key.Back: if (_l.Selection.Count > 0) _l.DeleteRequested?.Invoke(); return;
                case Key.Down: n = cur + 1; break; case Key.Up: n = cur - 1; break; case Key.Home: n = 0; break; case Key.End: n = _l._games.Count - 1; break; case Key.PageDown: n = cur + page; break; case Key.PageUp: n = cur - page; break;
                default: e.Handled = false; return;
            }
            n = Math.Clamp(n, 0, _l._games.Count - 1); var a = Anchor; var range = (e.KeyModifiers & KeyModifiers.Shift) != 0 && a is not null; if (range) { _l.Selection.Add(_l._games[n]); Anchor = _l._games[n]; InvalidateVisual(); _l.SelectionChanged?.Invoke(); } else Pick(n, false, false); Reveal(n);
        }
        protected override void OnTextInput(TextInputEventArgs e)
        {
            if (e.Source is TextBox || string.IsNullOrWhiteSpace(e.Text) && _typed.Length == 0) return; if (DateTime.Now - _typedAt > TimeSpan.FromSeconds(0.9)) _typed = ""; _typedAt = DateTime.Now; _typed += e.Text;
            var i = _l._games.FindIndex(g => g.Name.StartsWith(_typed, StringComparison.CurrentCultureIgnoreCase)); if (i >= 0) { Pick(i, false, false); Reveal(i); } e.Handled = true;
        }
        protected override void OnGotFocus(GotFocusEventArgs e) => InvalidateVisual();
        protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e) => InvalidateVisual();

        public void StartRename(Game g)
        {
            EndRename(false); var i = _l._games.IndexOf(g); var col = _l.Layout().FirstOrDefault(l => l.C.Key == SortKey.Name); if (i < 0 || col.C is null) return; var b = Kit.PlainText(11.5); foreach (var k in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" }) b.Resources[k] = C.B(0x303030);
            b.Text = g.Name; b.At(col.X + 7, i * RowH, col.C.W - 10, RowH); _rename = b; _renaming = g; Children.Add(b); b.LostFocus += (_, _) => EndRename(true);
            b.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Escape) { e.Handled = true; EndRename(e.Key == Key.Enter); Focus(); } }; InvalidateVisual(); Dispatcher.UIThread.Post(() => { b.Focus(); b.SelectAll(); });
        }
        void EndRename(bool commit) { if (_rename is not { } b) return; var g = _renaming!; _rename = null; _renaming = null; Children.Remove(b); var s = b.Text?.Trim() ?? ""; if (commit && s.Length > 0 && s != g.Name) _l.Renamed?.Invoke(g, s); InvalidateVisual(); }
    }
}
