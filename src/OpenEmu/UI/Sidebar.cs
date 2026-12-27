using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OpenEmu.Core;

namespace OpenEmu.UI;

/// <summary>Uygulama içi sürükleme verisi (oyunlar, kayıtlar).</summary>
public static class DragItems
{
    static readonly DataFormat<string> Format = DataFormat.CreateStringApplicationFormat("openemu-items");
    public static IReadOnlyList<object>? Current { get; private set; }
    public static async Task Begin(IReadOnlyList<object> items, PointerEventArgs e, Visual owner)
    {
        Current = items; var d = new DataTransfer(); d.Add(DataTransferItem.Create(Format, "items"));
        // Dosyalar dışarıya (Gezgin'e) da bırakılabilsin.
        if (TopLevel.GetTopLevel(owner)?.StorageProvider is { } sp)
            foreach (var o in items.Take(50))
            {
                var p = o switch { Game g => g.SourceUrl is null ? g.FullPath : null, Screenshot s => s.FullPath, _ => null };
                if (p is not null && File.Exists(p) && await sp.TryGetFileFromPathAsync(p) is { } f) d.Add(DataTransferItem.CreateFile(f));
            }
        try { await DragDrop.DoDragDropAsync(e, d, DragDropEffects.Copy | DragDropEffects.Move); } finally { Current = null; }
    }
    public static List<string> Files(DragEventArgs e) => Current is not null ? new() : e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() ?? new();
}

/// <summary>Konsollar ve koleksiyonlar listesi.</summary>
public sealed class Sidebar : DockPanel
{
    public const double DefaultW = 186, MinW = 105, MaxW = 450; const double RowH = 24, HeadH = 27;
    readonly List_ _list; readonly ScrollViewer _scroll; readonly Scanner _scanner = new();
    public object? Selected { get; private set; }
    public event Action? SelectionChanged; public event Action? EnterPressed;

    public Sidebar()
    {
        Background = C.B(0x414141); _list = new List_(this); _scroll = new ScrollViewer { Content = _list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Classes = { "rows" } };
        var add = new IconButton(c => { var p = new Pen(C.B(0xD4D4D4), 1.2); c.DrawLine(p, new Point(9, 3.5), new Point(9, 14.5)); c.DrawLine(p, new Point(3.5, 9), new Point(14.5, 9)); }, L.T("New Collection"), b => NewCollection()).At(8, 4, 18, 18);
        var menu = new IconButton(c => Img.Get("hud_options").Tint(c, new Rect(2, 2, 14, 14), C.B(0xD4D4D4), new Rect(0, 0, 14, 14)), L.T("Menu"), b => M.Show(b, App.MainMenu(), mode: PlacementMode.TopEdgeAlignedLeft)).At(32, 4, 18, 18);
        Children.Add(new Canvas { Height = 27, Children = { add, menu } }.Dock(Avalonia.Controls.Dock.Bottom)); Children.Add(_scanner.Dock(Avalonia.Controls.Dock.Bottom)); Children.Add(_scroll);
        DragDrop.SetAllowDrop(_list, true); AutomationProperties.SetName(this, L.T("Library")); Reload();
    }

    public void Reload()
    {
        _list.Build();
        var all = _list.Items.Where(i => i.Obj is not null).Select(i => i.Obj!).ToList();
        if (Selected is null || !all.Contains(Selected))
        {
            var id = Settings.Get("lastSidebarSelection", ""); var hit = all.FirstOrDefault(o => IdOf(o) == id) ?? all.FirstOrDefault(); Selected = hit; SelectionChanged?.Invoke();
        }
        _list.Glide(false); _list.InvalidateMeasure(); _list.InvalidateVisual();
    }
    internal void FocusList() => _list.Focus();
    public void UpdateScanner() => _scanner.Refresh();
    static string IdOf(object o) => o switch { GameSystem s => s.Id, Collection c => "c" + c.Id, _ => "" };
    public void Select(object o) { if (ReferenceEquals(Selected, o)) return; Selected = o; _list.Glide(true); Settings.Set("lastSidebarSelection", IdOf(o)); _list.InvalidateVisual(); SelectionChanged?.Invoke(); }
    public void NewCollection(IEnumerable<Game>? games = null)
    {
        // Tek oyundan oluşturulan koleksiyon o oyunun adını alır.
        var list = games?.ToList(); var c = Library.AddCollection(list is { Count: 1 } ? list[0].Name : null, list); Library.NotifyChanged(); Select(c); Dispatcher.UIThread.Post(() => _list.StartRename(c), DispatcherPriority.Background);
    }

    public async Task Remove(Collection c)
    {
        if (!await Alert.Confirm(L.F("Are you sure you want to remove the collection '%@'?", c.Name), "", L.T("Remove Collection"), suppressKey: "removeCollection")) return;
        Library.Delete(c); Library.NotifyChanged();
    }

    IEnumerable<Control> MenuFor(object? o)
    {
        switch (o)
        {
            case GameSystem s:
                yield return M.Item(L.T("Edit Game Controls…"), () => App.ShowPreferences(PrefTab.Controls, s));
                var cores = CoreStore.For(s).Where(c => c.Installed).ToList();
                if (cores.Count > 1) { var def = CoreStore.DefaultFor(s); yield return M.Sub(L.T("Default Core"), cores.Select(c => M.Item(c.Name, () => _ = Games.ChooseDefault(s, c), check: c == def))); }
                yield return M.Item(L.F("Hide \"%@\"", s.Name), () => Hide(s)); break;
            case Collection { Editable: true } c:
                yield return M.Item(L.F("Rename \"%@\"", c.Name), () => _list.StartRename(c));
                yield return M.Item(L.T("Duplicate Collection"), () => { Library.AddCollection(L.F("%@ copy", c.Name), Library.Games.Where(g => c.GameIds.Contains(g.Id))); Library.NotifyChanged(); });
                yield return M.Item(L.T("Delete Collection"), () => _ = Remove(c)); yield return M.Sep; yield return M.Item(L.T("New Collection"), () => NewCollection()); break;
            default: yield return M.Item(L.T("New Collection"), () => NewCollection()); break;
        }
    }
    /// <summary>Yalnızca otomatik test: satırın ekrandaki yeri (piksel).</summary>
    internal PixelRect DevRow(string id) { var it = _list.Items.First(i => i.Obj is GameSystem s && s.ShortId == id); var p = _list.PointToScreen(new Point(0, it.Y + it.H / 2)); var q = _list.PointToScreen(new Point(Bounds.Width, it.Y + it.H / 2)); return new(p.X, p.Y, q.X - p.X, 1); }
    public static bool Hide(GameSystem s)
    {
        if (Systems.Enabled.Count() <= 1) { _ = Alert.Info_(L.T("At least one System must be enabled")); return false; }
        s.Enabled = false; Library.NotifyChanged(); return true;
    }

    void ShowLibraries(Control owner, Rect at)
    {
        var p = new StackPanel { Margin = new(14, 12), Spacing = 5 }; p.Children.Add(T.Block(L.T("Available Libraries:", "OEControls"), 12, FontWeight.Bold));
        foreach (var s in Systems.All)
        {
            MacCheck? ck = null; ck = new MacCheck(s.Name, s.Enabled, on => { if (on) { s.Enabled = true; Library.NotifyChanged(); } else if (!Hide(s)) ck!.On = true; }) { Width = 200 }; p.Children.Add(ck);
        }
        var f = new Flyout { Content = new ScrollViewer { Content = p, MaxHeight = 480 }, Placement = PlacementMode.RightEdgeAlignedTop }; f.ShowAt(owner);
    }

    sealed record Item(object? Obj, string Text, double Y, double H);

    sealed class List_ : Surface
    {
        double W => _s.Bounds.Width > 0 ? _s.Bounds.Width : DefaultW;
        readonly Sidebar _s; public List<Item> Items = new(); object? _drop; int _hoverHead = -1; bool _over; TextBox? _edit; Collection? _editing;
        readonly Ease _y; /// <summary>Seçim çubuğu yeni satıra kayar; liste yeniden kurulurken doğrudan yerine geçer.</summary>
        public void Glide(bool on) { if (Items.FirstOrDefault(i => i.Obj is not null && ReferenceEquals(i.Obj, _s.Selected)) is not { } it) return; if (on) _y.To(it.Y); else if (_y.Target != it.Y) _y.Set(it.Y); }
        public List_(Sidebar s)
        {
            _y = new(this, 150); _s = s; Focusable = true; FocusAdorner = null; Background = C.Clear;
            AddHandler(DragDrop.DragOverEvent, (_, e) =>
            {
                var o = Target(e); e.DragEffects = o is null ? DragDropEffects.None : DragDropEffects.Copy; if (_drop != o) { _drop = o; InvalidateVisual(); } e.Handled = true;
            });
            AddHandler(DragDrop.DragLeaveEvent, (_, _) => { _drop = null; InvalidateVisual(); });
            AddHandler(DragDrop.DropEvent, (_, e) =>
            {
                var o = Target(e); _drop = null; InvalidateVisual(); e.Handled = true; if (o is null) return;
                if (DragItems.Current is { } items) { if (o is Collection c) { Library.AddTo(c, items.OfType<Game>()); Library.NotifyChanged(); } else if (o as string == "new") _s.NewCollection(items.OfType<Game>()); }
                else Importer.Import(DragItems.Files(e), o as GameSystem, o is Collection { Editable: true } k ? k.Id : null);
            });
        }
        object? Target(DragEventArgs e)
        {
            var it = At(e.GetPosition(this)); var games = DragItems.Current?.OfType<Game>().Any() == true;
            if (DragItems.Current is not null) return !games ? null : it?.Obj is Collection { Editable: true } c ? c : it is null || it.Obj is null && it.Text == L.T("Collections") ? "new" : null;
            return e.DataTransfer.Contains(DataFormat.File) ? it?.Obj ?? "import" : null;
        }
        public void Build()
        {
            Items.Clear(); double y = 5; void Add(object? o, string t) { var h = o is null ? HeadH : RowH; Items.Add(new(o, t, y, h)); y += h; }
            Add(null, L.T("Consoles")); foreach (var s in Systems.Enabled) Add(s, s.Name); y += 3;
            Add(null, L.T("Collections")); Add(Library.AllGames, Library.AllGames.Name); Add(Library.Recent, Library.Recent.Name); foreach (var c in Library.UserCollections) Add(c, c.Name);
        }
        Item? At(Point p) => Items.FirstOrDefault(i => p.Y >= i.Y && p.Y < i.Y + i.H);
        protected override Size MeasureOverride(Size a) { base.MeasureOverride(a); return new(double.IsInfinity(a.Width) ? W : a.Width, Items.Count == 0 ? 0 : Items[^1].Y + Items[^1].H + 4); }

        public override void Render(DrawingContext c)
        {
            base.Render(c); // zemin: yazı ve simgenin dışına da tıklanabilsin
            var focus = IsFocused || IsKeyboardFocusWithin; var win = (TopLevel.GetTopLevel(this) as Window)?.IsActive ?? true;
            if (_s.Selected is not null) c.FillRectangle(focus && win ? C.Accent : C.AccentGray, new Rect(0, _y.V, W, RowH));
            for (var n = 0; n < Items.Count; n++)
            {
                var i = Items[n];
                if (i.Obj is null)
                {
                    T.Draw(c, i.Text, 11, FontWeight.Bold, C.B(0x9B9B9B), new Rect(10, i.Y, 120, i.H));
                    if (_over && _hoverHead == n) { if (n == 0) T.Draw(c, L.T("Edit", "OEControls"), 11, FontWeight.Medium, C.B(0xC8C8C8), new Rect(100, i.Y, W - 112, i.H), TextAlignment.Right); else { var p = new Pen(C.B(0xC8C8C8), 1.2); c.DrawLine(p, new Point(W - 21, i.Y + 13.5), new Point(W - 11, i.Y + 13.5)); c.DrawLine(p, new Point(W - 16, i.Y + 8.5), new Point(W - 16, i.Y + 18.5)); } }
                    continue;
                }
                var sel = ReferenceEquals(i.Obj, _s.Selected); var r = new Rect(0, i.Y, W, i.H);
                if (_drop is not null && ReferenceEquals(_drop, i.Obj)) c.DrawRectangle(C.B(0x3E80DE, 0.35), new Pen(C.Accent, 2), r.Deflate(1), 4, 4);
                var icon = i.Obj switch { GameSystem s => Img.Load(s.IconPath), Collection { Kind: CollectionKind.Normal } => Img.Get("collection_simple"), _ => Img.Get("collection_smart") };
                if (icon is not null) { var k = Math.Min(16 / icon.W, 16 / icon.H); c.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality }).Dispose(); icon.Draw(c, new Rect(23 + (16 - icon.W * k) / 2, i.Y + (i.H - icon.H * k) / 2, icon.W * k, icon.H * k)); }
                if (_editing != i.Obj) T.Draw(c, i.Text, 13, FontWeight.Medium, sel ? Dk.B(focus && win ? 0xFFFFFFu : 0x2A2A2A) : C.B(0xE6E6E6), new Rect(47, i.Y, W - 49, i.H));
            }
        }

        protected override void OnPointerMoved(PointerEventArgs e) { var it = At(e.GetPosition(this)); var h = it is { Obj: null } ? Items.IndexOf(it) : -1; if (h != _hoverHead || !_over) { _hoverHead = h; _over = true; InvalidateVisual(); } }
        protected override void OnPointerExited(PointerEventArgs e) { _over = false; InvalidateVisual(); }
        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (e.Source is TextBox) return; Focus(); EndRename(true); var pt = e.GetCurrentPoint(this); var it = At(pt.Position); e.Handled = true;
            if (it is { Obj: null }) { if (pt.Properties.IsLeftButtonPressed && pt.Position.X > W - 60) { if (Items.IndexOf(it) == 0) _s.ShowLibraries(this, default); else _s.NewCollection(); return; } if (!pt.Properties.IsRightButtonPressed) return; }
            if (pt.Properties.IsRightButtonPressed) { M.Show(this, _s.MenuFor(it?.Obj), pt.Position); return; }
            if (it?.Obj is null) return; if (e.ClickCount == 2 && it.Obj is Collection { Editable: true } c) { StartRename(c); return; }
            _s.Select(it.Obj); InvalidateVisual();
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Source is TextBox) return; var sel = Items.Where(i => i.Obj is not null).ToList(); var k = sel.FindIndex(i => ReferenceEquals(i.Obj, _s.Selected));
            if (e.Key is Key.Down or Key.Up) { k = Math.Clamp(k + (e.Key == Key.Down ? 1 : -1), 0, sel.Count - 1); _s.Select(sel[k].Obj!); var y = _s._scroll.Offset.Y; if (sel[k].Y < y) y = sel[k].Y - 6; else if (sel[k].Y + RowH > y + _s._scroll.Viewport.Height) y = sel[k].Y + RowH - _s._scroll.Viewport.Height; Motion.ScrollTo(_s._scroll, y); e.Handled = true; }
            else if (e.Key is Key.F2 or Key.Enter && _s.Selected is Collection { Editable: true } c) { StartRename(c); e.Handled = true; }
            else if (e.Key is Key.Delete or Key.Back && _s.Selected is Collection { Editable: true } d) { _ = _s.Remove(d); e.Handled = true; }
            else if (e.Key is Key.Enter or Key.Right) { _s.EnterPressed?.Invoke(); e.Handled = true; }
        }
        protected override void OnGotFocus(GotFocusEventArgs e) => InvalidateVisual();
        protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e) => InvalidateVisual();

        public void StartRename(Collection c)
        {
            EndRename(false); if (Items.FirstOrDefault(i => ReferenceEquals(i.Obj, c)) is not { } it) return; var b = Kit.PlainText(13); foreach (var k in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" }) b.Resources[k] = C.B(0x1E1E1E);
            b.Text = c.Name; b.At(45, it.Y + 2, W - 52, 20); _edit = b; _editing = c; Children.Add(b); b.LostFocus += (_, _) => EndRename(true); InvalidateVisual();
            b.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Escape) { e.Handled = true; EndRename(e.Key == Key.Enter); Focus(); } }; Dispatcher.UIThread.Post(() => { b.Focus(); b.SelectAll(); });
        }
        void EndRename(bool commit) { if (_edit is not { } b) return; var c = _editing!; _edit = null; _editing = null; Children.Remove(b); var s = b.Text?.Trim() ?? ""; if (commit && s.Length > 0 && s != c.Name) { Library.Rename(c, s); Library.NotifyChanged(); } InvalidateVisual(); }
    }
}

/// <summary>Küçük, çizimle tanımlanan düğme.</summary>
public sealed class IconButton : Control
{
    readonly Action<DrawingContext> _draw; readonly Action<Control> _act; bool _over, _down; readonly Ease _a; void Light() => _a.To(_down ? 0.55 : _over ? 1 : 0.85);
    public IconButton(Action<DrawingContext> draw, string name, Action<Control> act) { _a = new(this, 110, 0.85); _draw = draw; _act = act; AutomationProperties.SetName(this, name); ToolTip.SetTip(this, name); }
    public override void Render(DrawingContext c) { c.FillRectangle(C.Clear, new Rect(Bounds.Size)); using var _ = c.PushOpacity(_a.V); _draw(c); }
    protected override void OnPointerEntered(PointerEventArgs e) { _over = true; Light(); }
    protected override void OnPointerExited(PointerEventArgs e) { _over = false; Light(); }
    protected override void OnPointerPressed(PointerPressedEventArgs e) { _down = true; e.Handled = true; Light(); }
    /// <summary>Son tıklamadaki değiştirici tuşlar (Alt+tıklama gibi davranışlar için).</summary>
    public static KeyModifiers Modifiers { get; private set; }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { Modifiers = e.KeyModifiers; if (_down && new Rect(Bounds.Size).Contains(e.GetPosition(this))) _act(this); _down = false; Light(); }
}

/// <summary>Kenar çubuğunun altındaki "Oyun Tarayıcı" bölümü.</summary>
public sealed class Scanner : Surface
{
    readonly TextBlock _title = T.Block(L.T("Game Scanner"), 11, FontWeight.Bold, C.B(0x9B9B9B)), _status = T.Block("", 11, FontWeight.Normal, C.B(0xC8C8C8)); readonly Bar _bar = new(); readonly IconButton _pause; readonly Control _fix; string _fixText = "";
    // Büyük dosyalarda açılan ayrıntı: ad, kopyalanan miktar, kalan süre
    readonly TextBlock _name = Line(0xC8C8C8), _amount = Line(0x9B9B9B), _left = Line(0x9B9B9B); const double Small = 58, Large = 100;
    static TextBlock Line(uint c) { var t = T.Block("", 11, FontWeight.Normal, C.B(c)); t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; return t; }
    public Scanner()
    {
        Children.Add(_name); Children.Add(_amount); Children.Add(_left); Transfer.Moved += Update; ClipToBounds = true;
        Height = 58; IsVisible = false; _status.TextWrapping = TextWrapping.NoWrap; _status.TextTrimming = TextTrimming.CharacterEllipsis;
        _pause = new IconButton(c => Img.Get(Importer.Active ? Importer.Paused ? "game_scanner_continue" : "game_scanner_pause" : "game_scanner_cancel").Tint(c, 0, 0, C.B(0xC0C0C0)), L.T("Pause/Restart"), btn => _ = Button());
        _fix = new IconButton(c => T.Draw(c, _fixText + "  ›", 11, FontWeight.Bold, C.B(0x6CB6FF), new Rect(0, 0, 160, 16)), "Resolve Issues", btn => new ResolveWindow().ShowDialog(App.MainWin!));
        Children.Add(_title.At(10, 4)); Children.Add(_bar); Children.Add(_pause); Children.Add(_status); Children.Add(_fix.At(12, 35, 160, 16)); Place(Sidebar.DefaultW); SizeChanged += (_, e) => Place(e.NewSize.Width);
        Importer.Progress += Update; GameInfo.ProgressChanged += () => Dispatcher.UIThread.Post(Update); Importer.Finished += _ => { Update(); Games.ReportFailures(); };
    }
    void Place(double w) { _bar.At(12, 24, Math.Max(10, w - 46)); _pause.At(w - 26, 20, 14, 14); _status.At(12, 35, Math.Max(10, w - 24)); _name.At(12, 50, Math.Max(10, w - 24)); _amount.At(12, 65, Math.Max(10, w - 24)); _left.At(12, 80, Math.Max(10, w - 24)); InvalidateMeasure(); }

    /// <summary>Duraklat/sürdür; Alt basılıyken ya da yalnızca çözülmemiş dosyalar kaldıysa içe aktarmayı iptal etmeyi sorar.</summary>
    async Task Button()
    {
        if (!(IconButton.Modifiers.HasFlag(KeyModifiers.Alt) || !Importer.Active && Importer.Issues.Count > 0)) { if (Importer.Active) Importer.Paused = !Importer.Paused; Update(); return; }
        Importer.Paused = true; var r = await new Alert { Message = L.T("Do you really want to cancel importation?"), Info = L.T("This will remove all items from the queue. Items that finished importing will be preserved in your library."), Ok = L.T("Stop"), Cancel = L.T("Resume") }.Ask(App.MainWin);
        if (r == 1) { Importer.Cancel(); foreach (var p in Importer.Issues.ToList()) await Importer.Resolve(p, null); } Importer.Paused = false; Update();
    }
    /// <summary>"Secrets" sayfasındaki "Toggle game scanner view".</summary>
    public static bool Pinned;
    DispatcherTimer? _delay;
    void Visible_(bool on)
    {
        if (on == _open) { _delay?.Stop(); _delay = null; return; } if (_delay is not null) return;
        // Kısa işlerde yanıp sönmesin: 1 sn sonra açılır, bitince 0,5 sn sonra kapanır.
        _delay = new DispatcherTimer { Interval = TimeSpan.FromSeconds(on ? 1 : 0.5) }; _delay.Tick += (_, _) => { _delay?.Stop(); _delay = null; Open(Wanted); }; _delay.Start();
    }
    static string Amount(long done, long size)
    {
        var gb = Math.Max(done, size) >= 1L << 30; double k = gb ? 1 << 30 : 1 << 20; string N(long v) => (v / k).ToString(gb ? "0.0" : "0", System.Globalization.CultureInfo.CurrentCulture); return (size > 0 ? $"{N(Math.Min(done, size))} / {N(size)}" : N(done)) + (gb ? " GB" : " MB");
    }
    public void Refresh() => Update();
    // Panel alttan açılır, listeyi yukarı iter (layOutSidebarViews(animated:)).
    bool _open; double _full = Small; Motion.Run? _slide;
    void Open(bool on, double full = Small)
    {
        if (_open == on && (!on || _full == full)) return; _open = on; _full = full; _slide?.Stop(); var from = IsVisible ? Height : 0; ClipToBounds = true; Height = from; IsVisible = true;
        _slide = Motion.Play(App.MainWin ?? (Visual)this, 230, t => Height = Motion.Mix(from, on ? full : 0, t), () => IsVisible = on, Motion.InOut);
    }
    static bool Wanted => Pinned || Importer.Active || Importer.Issues.Count > 0 || GameInfo.DownloadProgress is not null;
    public override void Render(DrawingContext c) { c.FillRectangle(C.B(0x2C2C2C), new Rect(0, 0, Bounds.Width, 1)); c.FillRectangle(C.B(0x505050), new Rect(0, 1, Bounds.Width, 1)); }
    void Update()
    {
        var db = GameInfo.DownloadProgress; var issues = Importer.Issues.Count; if (issues > 0) Open(true); else Visible_(Wanted);
        _pause.IsVisible = db is null || Importer.Active; _fix.IsVisible = issues > 0 && !Importer.Active; _status.IsVisible = !_fix.IsVisible;
        _bar.Value = Importer.Active ? Importer.Overall : db ?? 1;
        // Büyük dosya dakikalarca sürebilir: ne yapıldığı ve ne kadar kaldığı yazılır.
        var big = Importer.Active && Transfer.Now != Transfer.Phase.None && (Transfer.Size >= 32 << 20 || Transfer.Size == 0 && Transfer.Bytes >= 32 << 20); if (big) _name.Text = Importer.CurrentName;
        if (big) { _amount.Text = L.T("Import " + Transfer.Now) + " " + Amount(Transfer.Bytes, Transfer.Size); ToolTip.SetTip(this, Importer.CurrentName); _left.Text = Importer.Paused ? "" : Importer.Left is { } l ? l.TotalMinutes < 1 ? L.T("Import Almost Done") : L.F("Import Minutes Left", (long)Math.Ceiling(l.TotalMinutes)) : L.T("Import Estimating"); }
        if (_open && Importer.Active) Open(true, big || _full == Large && Transfer.Now == Transfer.Phase.None ? Large : Small); else if (_open && _full == Large) Open(true, Small);
        _status.Text = Importer.Active ? Importer.Paused ? L.T("Scanner Paused") : Importer.ScanningFolder ? L.T("Scanning Directory") : L.F("Game %ld of %ld", Math.Min(Importer.Done + 1, Importer.Total), Importer.Total) : db is not null ? L.T("Downloading Game DB") : L.T("Done");
        _fixText = L.F(issues > 1 ? "Resolve %ld Issues" : "Resolve %ld Issue", issues); _fix.InvalidateVisual(); _pause.InvalidateVisual();
    }
}

/// <summary>Sistemi belirsiz dosyalar için seçim penceresi.</summary>
public sealed class ResolveWindow : AppWindow
{
    /// <summary>GameScanner.xib: işaretlenen dosyalar, alttaki "Import Into:" menüsünde seçilen konsola aktarılır.</summary>
    public ResolveWindow() : base(false)
    {
        Width = 517; Height = 388; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; Title = L.T("Resolve Issues:", "OEControls"); static string O(string k) => L.T(k, "OEControls");
        var rows = new StackPanel(); var picks = new List<(Importer.Pending P, MacCheck Check)>(); MacButton? apply = null; void Sync() => apply!.IsEnabled = picks.Any(x => x.Check.On);
        foreach (var p in Importer.Issues.ToList())
        {
            var ck = new MacCheck(Path.GetFileName(p.Path), false, _ => Sync()) { Margin = new(6, 1, 6, 1) }; ToolTip.SetTip(ck, p.Path); picks.Add((p, ck)); rows.Children.Add(new Border { Background = rows.Children.Count % 2 == 0 ? C.B(0x1E1E1E) : C.B(0x262626), Child = ck, MinHeight = 20 });
        }
        void All(bool on) { foreach (var x in picks) x.Check.On = on; Sync(); }
        rows.PointerPressed += (_, e) => { if (e.GetCurrentPoint(rows).Properties.IsRightButtonPressed) M.Show(rows, new[] { M.Item(L.T("Select All"), () => All(true)), M.Item(L.T("Deselect All"), () => All(false)) }, e.GetPosition(rows)); };
        GameSystem? into = null; var none = L.T("Don't Import Selected"); PopupButton? pop = null; var systems = picks.SelectMany(x => x.P.Candidates).Distinct().OrderBy(s => s.Name).ToList();
        pop = new PopupButton(() => systems.Select(s => (Control)M.Item(s.Name, () => { into = s; pop!.Set(s.Name, Img.Load(s.IconPath)); }, icon: Img.Load(s.IconPath))).Prepend(M.Sep).Prepend(M.Item(none, () => { into = null; pop!.Set(none); }))) { Width = 210 }; pop.Set(none);
        apply = new MacButton(O("Apply"), async () => { Close(); foreach (var x in picks.Where(x => x.Check.On)) await Importer.Resolve(x.P, into is { } s && x.P.Candidates.Contains(s) ? s : null); Games.ReportFailures(); }, true); Sync();
        var head = T.Block(O("Resolve Issues:"), 13, FontWeight.Bold); head.Margin = new(0, 0, 0, 8); var lbl = T.Block(O("Import Into:"), 13); lbl.VerticalAlignment = VerticalAlignment.Center; lbl.Margin = new(0, 0, 8, 0);
        var bar = new DockPanel { Margin = new(0, 12, 0, 0), LastChildFill = false }; bar.Children.Add(lbl.Dock(Avalonia.Controls.Dock.Left)); bar.Children.Add(pop.Dock(Avalonia.Controls.Dock.Left)); bar.Children.Add(apply.Dock(Avalonia.Controls.Dock.Right)); var cancel = new MacButton(L.T("Cancel"), Close) { Margin = new(0, 0, 10, 0) }; bar.Children.Add(cancel.Dock(Avalonia.Controls.Dock.Right));
        var d = new DockPanel { Margin = new(18, 26, 18, 16), Background = C.Clear }; d.Children.Add(head.Dock(Avalonia.Controls.Dock.Top)); d.Children.Add(bar.Dock(Avalonia.Controls.Dock.Bottom)); d.Children.Add(new Border { Background = C.B(0x1A1A1A), BorderBrush = C.B(0x505050), BorderThickness = new(1), Child = Kit.Scroll(rows) }); DragHandle(d); Body = d;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }
}
