using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OpenEmu.Core;

namespace OpenEmu.UI;

/// <summary>Boş kütüphane ekranı (BlankSlateView.swift ölçüleriyle).</summary>
public sealed class BlankSlate : Panel
{
    static readonly IBrush Bg = C.V(0x3F3F3F, 0x2F2F30);
    public BlankSlate(string art, string box, string headline, Control text, bool spinner = false)
    {
        Background = Bg; var c = new Canvas { Width = 427, Height = 418, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Image I(string n) { var a = Img.Get(n); return new Image { Source = a.Bmp, Width = a.W, Height = a.H, Stretch = Stretch.Fill }; }
        var border = I(Look.Art("blank_slate_box")); c.Children.Add(border.At(0, 0));
        if (spinner) c.Children.Add(new Spinner(90).At(168, 68)); else { var im = I(art); c.Children.Add(im.At((427 - im.Width) / 2, 52)); }
        c.Children.Add(T.Block(box, 24, FontWeight.Normal, C.B(0x7E7E7E), TextAlignment.Center).At(10, 202, 407)); c.Children.Add(T.Block(headline, 20, FontWeight.Medium, C.B(0xA0A0A0)).At(0, 327, 427)); c.Children.Add(text.At(0, 357, 427)); Children.Add(c);
    }

    public static BlankSlate For(object? source) => source is GameSystem s ? ForSystem(s) : new(Look.Art("blank_slate_arrow"), L.T("Drag & Drop Games Here"), L.T("Collections"),
        T.Block(L.F("Create a personal game selection. To add to a collection, select a game from your console library and drag it to ’%@’ in the sidebar.", (source as Collection)?.Name ?? ""), 12));

    static BlankSlate ForSystem(GameSystem s)
    {
        var g = new Grid { ColumnDefinitions = new("267,50,*") }; TextBlock t;
        if (s.UsesDiscs)
        {
            var guide = L.T("this guide"); var full = L.F("%@ games will appear here. Check out %@ on how to add disc-based games.", s.Name, guide); t = T.Block("", 12); t.Text = null; var i = full.IndexOf(guide, StringComparison.Ordinal);
            if (i < 0) t.Text = full; else { t.Inlines!.Add(new Run(full[..i])); t.Inlines.Add(new Run(guide) { TextDecorations = TextDecorations.Underline }); t.Inlines.Add(new Run(full[(i + guide.Length)..])); t.Cursor = new Cursor(StandardCursorType.Hand); t.PointerPressed += (_, _) => App.OpenUrl(App.DiscGuide); }
        }
        else t = T.Block(L.F("%@ games you add to OpenEmu will appear in this Console Library", s.Name), 12);
        t.LineSpacing = 2; g.Children.Add(t); var icon = Img.Get("blank_slate_core_icon"); var im = new Image { Source = icon.Bmp, Width = 40, Height = 40, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(6, 0, 0, 0) }; Grid.SetColumn(im, 1); g.Children.Add(im);
        var v = new StackPanel { Spacing = 2, Children = { T.Block(L.T("Core Provided By…"), 12) } };
        foreach (var core in CoreStore.For(s)) { var b = T.Block(core.Name + "  ›", 12, FontWeight.Bold); b.Cursor = new Cursor(StandardCursorType.Hand); ToolTip.SetTip(b, L.F("Takes you to the %@ project website", core.Name)); b.PointerPressed += (_, _) => App.OpenUrl(core.Project); v.Children.Add(b); }
        Grid.SetColumn(v, 2); g.Children.Add(v); return new BlankSlate(Look.Art("blank_slate_arrow"), L.T("Drag & Drop Games Here"), s.Name, g);
    }
}

/// <summary>Kütüphane sekmesi: kenar çubuğu + ızgara/liste.</summary>
public sealed class LibraryView : Grid
{
    public readonly Sidebar Side = new(); readonly Panel _content = new(), _area = new(); readonly DropFrame _frame = new(); readonly TileGrid _grid; readonly ScrollViewer _gridHost; readonly GameList _list = new(); string _search = ""; bool _listMode;
    static readonly IBrush Bg = C.V(0x3F3F3F, 0x2F2F30);
    public LibraryView()
    {
        ColumnDefinitions = new("186,1,*"); ColumnDefinitions[0].Width = new(Math.Clamp(Settings.Get("sidebarWidth", Sidebar.DefaultW), Sidebar.MinW, Sidebar.MaxW)); ColumnDefinitions[2].MinWidth = 420; Children.Add(Side); var line = new Border { Background = C.B(0x2C2C2C) }; SetColumn(line, 1); Children.Add(line);
        _area.Children.Add(_content); _area.Children.Add(_frame); SetColumn(_area, 2); Children.Add(_area); _content.Background = Bg; var split = new Splitter(this) { Margin = new(-3, 0) }; SetColumn(split, 1); Children.Add(split);
        (_grid, _gridHost) = TileGrid.Create(); _grid.Renamed += (o, s) => Rename((Game)o, s); _list.Renamed += Rename; _grid.Activated += o => _ = Games.Play((Game)o); _list.Activated += g => _ = Games.Play(g);
        _grid.Rated += (o, n) => Games.Rate(new[] { (Game)o }, n); _list.Rated += (g, n) => Games.Rate(new[] { g }, n); _grid.Menu = _list.Menu = s => Games.Menu(s.Cast<Game>().ToList(), Side.Selected as Collection, this);
        _grid.DeleteRequested += Delete; _list.DeleteRequested += Delete; _grid.BeginDrag = (s, e) => DragItems.Begin(s, e, this); _list.BeginDrag = _grid.BeginDrag; _list.IsPlaying = g => Games.Current?.Game == g;
        Side.SelectionChanged += () => { Motion.StopScroll(_gridHost); _gridHost.Offset = default; Refresh(); }; Side.EnterPressed += FocusContent; _listMode = Settings.Get("lastLibraryView", 0) == 1; Refresh(); RestoreSelection(); _grid.SelectionChanged += Remember; _list.SelectionChanged += Remember; Side.SelectionChanged += () => { RestoreSelection(); GuideLater(); };

        // Dosya bırakma: kapak resmi bir oyunun üstüne, diğer her şey içe aktarmaya.
        DragDrop.SetAllowDrop(_area, true);
        _area.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            var files = e.DataTransfer.Contains(DataFormat.File); e.Handled = true; if (DragItems.Current is not null || !files && !Covers.Offers(e.DataTransfer)) { Mark(null); e.DragEffects = DragDropEffects.None; return; }
            var on = CoverTarget(e); Mark(on); _frame.IsVisible = files && on is null; e.DragEffects = files || on is not null ? DragDropEffects.Copy : DragDropEffects.None;
        });
        _area.AddHandler(DragDrop.DragLeaveEvent, (_, _) => { Mark(null); _frame.IsVisible = false; });
        _area.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            var on = CoverTarget(e); Mark(null); _frame.IsVisible = false; e.Handled = true; if (DragItems.Current is not null) return;
            if (on is not null) { _ = Covers.Set(new[] { on }, Covers.From(e.DataTransfer)); return; }
            var f = DragItems.Files(e); if (f.Count > 0) Importer.Import(f, Side.Selected as GameSystem, Side.Selected is Collection { Editable: true } c ? c.Id : null);
        });
    }
    /// <summary>Yalnızca otomatik test: kapağın ekrandaki yeri.</summary>
    internal TileGrid DevGrid => _grid;
    internal Avalonia.PixelPoint DevTile(Game g) => _grid.PointToScreen(_grid.DevCenter(g));
    void Mark(Game? g) { _grid.DropTarget = _listMode ? null : g; _list.DropTarget = _listMode ? g : null; }
    /// <summary>Üzerine kapak bırakılan oyun: tek bir resim dosyası ya da tarayıcıdan sürüklenen resim.</summary>
    Game? CoverTarget(DragEventArgs e)
    {
        if (!HasGames || DragItems.Current is not null) return null; if (e.DataTransfer.Contains(DataFormat.File) ? DragItems.Files(e) is not [var f] || !Covers.IsImageFile(f) : !Covers.Offers(e.DataTransfer)) return null;
        return _listMode ? _list.KeyAt(e.GetPosition(_list)) : _grid.KeyAt(e.GetPosition(_grid)) as Game;
    }

    // ---- Seçim, açılışlar ve görünümler arasında hatırlanır (OESelectedGamesKey) ----
    bool _restoring;
    void Remember() { if (!_restoring) Settings.Set("OESelectedGames", (_listMode ? _list.Selected : _grid.Selected).Cast<Game>().Select(g => g.Id).ToArray()); }
    void RestoreSelection() { _restoring = true; try { var ids = Settings.Get("OESelectedGames", Array.Empty<long>()); var gs = ids.Select(Library.Find).OfType<Game>().ToList(); _grid.Restore(gs); _list.Restore(gs); } finally { _restoring = false; } }
    public IReadOnlyList<Game> SelectedGames => (_listMode ? _list.Selected : _grid.Selected).Cast<Game>().ToList();
    public void SelectAll() { if (_listMode) _list.SelectAll(); else _grid.SelectAll(); }
    public void DeleteSelected() { if (SelectedGames.Count > 0) Delete(); }

    // Boş bir diskli konsol seçilince içe aktarma kılavuzu bir kez önerilir; oklarla geçerken çıkmasın diye 200 ms beklenir.
    readonly HashSet<string> _guided = new();
    async void GuideLater()
    {
        var sel = Side.Selected; await Task.Delay(200); if (Dev.Active || sel != Side.Selected || sel is not GameSystem { UsesDiscs: true } s || HasGames || App.MainWin is not { IsActive: true } w || Settings.Get("OESkipDiscGuideMessageKey", false) || !_guided.Add(s.Id)) return;
        if (await new Alert { Message = L.T("Have you read the guide?"), Info = L.T("Disc-based games have special requirements. Please read the disc importing guide."), Ok = L.T("View Guide in Browser"), Cancel = L.T("Dismiss") }.Ask(w) == 1) App.OpenUrl(App.DiscGuide);
    }

    /// <summary>Kenar çubuğunun genişliğini değiştiren ayırıcı; çift tıklama varsayılana döndürür.</summary>
    sealed class Splitter : Control
    {
        readonly LibraryView _v; double? _grab; public Splitter(LibraryView v) { _v = v; Width = 7; Cursor = new Cursor(StandardCursorType.SizeWestEast); }
        public override void Render(DrawingContext c) => c.FillRectangle(C.Clear, new Rect(Bounds.Size));
        protected override void OnPointerPressed(PointerPressedEventArgs e) { e.Handled = true; if (e.ClickCount == 2) { Set(Sidebar.DefaultW); return; } _grab = e.GetPosition(_v).X - _v.ColumnDefinitions[0].ActualWidth; }
        protected override void OnPointerMoved(PointerEventArgs e) { if (_grab is { } g) Set(e.GetPosition(_v).X - g); }
        protected override void OnPointerReleased(PointerReleasedEventArgs e) { _grab = null; Settings.Set("sidebarWidth", _v.ColumnDefinitions[0].Width.Value); }
        void Set(double w) => _v.ColumnDefinitions[0].Width = new(Math.Round(Math.Clamp(w, Sidebar.MinW, Math.Min(Sidebar.MaxW, Math.Max(Sidebar.MinW, _v.Bounds.Width - 421)))));
    }
    public void ResetSidebar() { Settings.Remove("sidebarWidth"); ColumnDefinitions[0].Width = new(Sidebar.DefaultW); }
    public bool ListMode { get => _listMode; set { _listMode = value; Settings.Set("lastLibraryView", value ? 1 : 0); Refresh(); RestoreSelection(); } }
    public double Zoom { set => _grid.Zoom = value; }
    public string Search { set { _search = value.Trim(); Refresh(); } }
    public bool HasGames { get; private set; }
    public event Action? Refreshed;
    public void FocusContent() { if (_listMode) _list.FocusRows(); else _grid.Focus(); }
    public void StartRename(Game g) { if (_listMode) _list.StartRename(g); else _grid.StartRename(g); }
    public void Reveal(Game g) { if (g.System is { } s) Side.Select(s); if (_listMode) _list.Select(g); else _grid.SelectKey(g); }
    void Rename(Game g, string s) { g.Name = s; Library.Save(g); Library.NotifyChanged(); }
    void Delete() => _ = Games.Delete((_listMode ? _list.Selected : _grid.Selected).Cast<Game>().ToList(), Side.Selected as Collection);

    object? _shown; bool _fresh = true;
    /// <summary>İçeriği yerleştirir: başka bir konsola geçince belirir, ızgara/liste değişince birbirine karışır; aynı içerik yenilenirken kıpırdamaz.</summary>
    void Put(Control c, object? src)
    {
        var old = _content.Children.LastOrDefault(); var moved = !ReferenceEquals(_shown, src); _shown = src; if (ReferenceEquals(old, c) && _content.Children.Count == 1) { if (moved && !_fresh) Motion.Appear(c, 180, dy: 10); return; }
        if (_fresh || !moved && old is BlankSlate && c is BlankSlate) { _content.Children.Clear(); _content.Children.Add(c); _fresh = false; return; } Motion.Swap(_content, c, ms: 180);
    }
    public void Refresh()
    {
        var src = Side.Selected; var all = Library.GamesIn(src).ToList(); var hits = _search.Length == 0 ? all : all.Where(g => _search.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => g.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList(); HasGames = all.Count > 0; var same = ReferenceEquals(_shown, src) && !_fresh;
        if (all.Count == 0) Put(BlankSlate.For(src), src);
        else if (_listMode) { _list.SetItems(hits, src is not GameSystem); Put(_list, src); }
        else
        {
            if (src is not Collection { Kind: CollectionKind.RecentlyAdded }) hits.Sort((a, b) => string.Compare(a.SortName, b.SortName, StringComparison.CurrentCultureIgnoreCase));
            _grid.SetItems(new[] { new TileGroup(null, null, hits.Select(g => new Tile { Key = g, Title = g.Name, Rating = g.Rating, Image = g.BoxPath, Aspect = g.System?.CoverAspect ?? 1.4, Missing = g.FileMissing, Busy = g.Downloading }).ToList()) }, same); Put(_gridHost, src);
        }
        Refreshed?.Invoke();
    }
}

/// <summary>Dosya sürüklenirken içerik alanının çevresinde beliren çerçeve (drawDragOverlays).</summary>
public sealed class DropFrame : Border { protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e) { base.OnPropertyChanged(e); if (e.Property == IsVisibleProperty && IsVisible) Motion.Appear(this, 140, scale: 1.01); }
    public DropFrame() { IsVisible = false; IsHitTestVisible = false; BorderBrush = C.Accent; BorderThickness = new(2); CornerRadius = new(8); Margin = new(2); } }

/// <summary>Kayıt durumları ve ekran görüntüleri sekmeleri.</summary>
public sealed class MediaView : Panel
{
    readonly bool _states; readonly TileGrid _grid; readonly ScrollViewer _host; string _search = "", _scope = "Everything"; readonly DropFrame _frame = new(); Preview? _preview; bool _restored;
    public MediaView(bool states)
    {
        _states = states; Background = C.V(0x3E3E3E, 0x2F2F30); (_grid, _host) = TileGrid.Create();
        _grid.Activated += o => { if (o is SaveState s && Library.Find(s.GameId) is { } g) _ = Games.Play(g, s); else if (o is Screenshot p) App.Reveal(p.FullPath); };
        _grid.Renamed += async (o, n) =>
        {
            if (o is SaveState s)
            {
                if (n.StartsWith(SaveState.Prefix) || s.IsSpecial && (n == s.DisplayName || !await Alert.Confirm(L.T("Rename Special Save State or something?"), L.T("Won't be able to recognize it as special save state…"), L.T("Rename"), suppressKey: "renameSpecial"))) { Library.NotifyChanged(); return; }
                Library.Rename(s, n);
            }
            else if (o is Screenshot p) Library.Rename(p, n); Library.NotifyChanged();
        };
        if (!states) _grid.SpacePressed = () => { TogglePreview(); return true; };
        _grid.SelectionChanged += () => { if (_restored) Settings.Set(Key_, _grid.Selected.Select(Id).ToArray()); _preview?.Show_(_grid.Selected.OfType<Screenshot>().FirstOrDefault()); };
        DragDrop.SetAllowDrop(this, true); AddHandler(DragDrop.DragOverEvent, (_, e) => { var ok = DragItems.Current is null && e.DataTransfer.Contains(DataFormat.File); _frame.IsVisible = ok; e.DragEffects = ok ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; });
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => _frame.IsVisible = false); AddHandler(DragDrop.DropEvent, (_, e) => { _frame.IsVisible = false; e.Handled = true; var f = DragItems.Files(e); if (f.Count > 0) Importer.Import(f); });
        _grid.DeleteRequested += () => _ = Delete(_grid.Selected); _grid.Menu = Menu; _grid.BeginDrag = (s, e) => DragItems.Begin(s, e, this); Refresh();
    }
    public double Zoom { set => _grid.Zoom = value; }
    public string Search { set { _search = value.Trim(); Refresh(); } }
    public void FocusContent() => _grid.Focus();
    string Key_ => _states ? "SaveStateSelectedMedia" : "ScreenshotSelectedMedia"; static long Id(object o) => o is SaveState s ? s.Id : ((Screenshot)o).Id;
    public IReadOnlyList<object> Selected => _grid.Selected;
    public void DeleteSelected() => _ = Delete(_grid.Selected);
    public void SelectAll() => _grid.SelectAll();

    /// <summary>Aramanın nerede yapılacağı (Filter by: Everything / Name / Game Name / System).</summary>
    public IEnumerable<Control> ScopeMenu() => new[] { "Everything", "Name", "Game Name", "System" }.Select(k => (Control)M.Item("   " + L.T(k), () => { _scope = k; Refresh(); }, check: _scope == k)).Prepend(M.Item(L.T("Filter by:"), null, false));
    bool Match(Game g, string name)
    {
        if (_search.Length == 0) return true; var words = _search.Split(' ', StringSplitOptions.RemoveEmptyEntries); bool In(string? s) => s is not null && words.All(w => s.Contains(w, StringComparison.CurrentCultureIgnoreCase));
        return _scope is "Everything" or "Name" && In(name) || _scope is "Everything" or "Game Name" && (In(g.Title) || In(g.RawName)) || _scope is "Everything" or "System" && In(g.System?.Name);
    }

    /// <summary>Boşluk tuşuyla açılan önizleme (Quick Look).</summary>
    void TogglePreview()
    {
        if (_preview is not null) { _preview.Close(); return; } if (_grid.Selected.OfType<Screenshot>().FirstOrDefault() is not { } s || App.MainWin is not { } w) return;
        _preview = new Preview(e => _grid.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = e, Source = _grid })); _preview.Closed += (_, _) => { _preview = null; FocusContent(); }; _preview.Show_(s); _preview.Show(w);
    }
    sealed class Preview : AppWindow
    {
        readonly Image _img = new() { Stretch = Stretch.Uniform }; readonly TextBlock _t = T.Block("", 13, FontWeight.Normal, null, TextAlignment.Center);
        public Preview(Action<Key> arrows)
        {
            Width = 660; Height = 530; MinWidth = 240; MinHeight = 200; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; _t.VerticalAlignment = VerticalAlignment.Center; _t.TextWrapping = TextWrapping.NoWrap; _t.TextTrimming = TextTrimming.CharacterEllipsis; _t.Margin = new(76, 0);
            var top = new Panel { Height = 28, Background = C.V(0x3A3A3A, 0x2C2C2C), Children = { _t, new TrafficLights(this) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new(6, 0, 0, 0) } } }; DragHandle(top); var d = new DockPanel { Background = C.B(0x181818) }; d.Children.Add(top.Dock(Avalonia.Controls.Dock.Top)); d.Children.Add(_img); Body = d;
            KeyDown += (_, e) => { if (e.Key is Key.Space or Key.Escape) Close(); else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down) arrows(e.Key); };
        }
        public void Show_(Screenshot? s) { if (s is null) return; Title = _t.Text = s.Name; try { _img.Source = new Bitmap(s.FullPath); } catch { _img.Source = null; } }
    }

    IEnumerable<Control> Menu(IReadOnlyList<object> sel)
    {
        if (sel.Count == 0) yield break;
        if (sel.Count == 1)
        {
            var o = sel[0];
            if (o is SaveState s) { yield return M.Item(L.T("Play Save State"), () => { if (Library.Find(s.GameId) is { } g) _ = Games.Play(g, s); }); yield return M.Item(L.T("Rename"), () => _grid.StartRename(o)); }
            else if (o is Screenshot) yield return M.Item(L.T("Rename"), () => _grid.StartRename(o));
        }
        if (!_states && App.MainWin is { } win) yield return M.Sub(L.T("Share"), Share.Items(sel.OfType<Screenshot>().Select(s => s.FullPath).ToList(), win));
        yield return M.Item(L.T("Show in Finder"), () => App.Reveal(sel.Select(o => o is SaveState s ? s.FullDir : ((Screenshot)o).FullPath)));
        yield return M.Item(L.T(_states ? sel.Count > 1 ? "Delete Save States" : "Delete Save State" : sel.Count > 1 ? "Delete Screenshots" : "Delete Screenshot"), () => _ = Delete(sel));
    }

    async Task Delete(IReadOnlyList<object> sel)
    {
        if (sel.Count == 0) return;
        var msg = _states ? sel.Count > 1 ? L.F("Are you sure you want to delete %ld save states from your OpenEmu library?", sel.Count) : L.F("Are you sure you want to delete the save state called '%@' from your OpenEmu library?", ((SaveState)sel[0]).DisplayName)
            : sel.Count > 1 ? L.F("Are you sure you want to delete %ld screenshots from your OpenEmu library?", sel.Count) : L.F("Are you sure you want to delete the screenshot called '%@' from your OpenEmu library?", ((Screenshot)sel[0]).Name);
        if (!await Alert.Confirm(msg, "", L.T(_states ? sel.Count > 1 ? "Delete Save States" : "Delete Save State" : sel.Count > 1 ? "Delete Screenshots" : "Delete Screenshot"), suppressKey: _states ? "deleteState" : "deleteShot")) return;
        foreach (var o in sel) { if (o is SaveState s) Library.DeleteState(s); else if (o is Screenshot p) Library.DeleteShot(p); } Library.NotifyChanged();
    }

    public void Refresh()
    {
        Children.Clear(); Children.Add(_frame);
        if (!HasItems)
        {
            Children.Insert(0, _states ? new BlankSlate(Look.Art("blank_slate_arrow"), L.T("Drag & Drop Save States Here"), L.T("Save States"), T.Block(L.T("With OpenEmu you can save your progress at any time using save states. We will even make auto saves for you, when you leave a game. Come back here to get an overview of all your saves."), 12))
                : new BlankSlate(Look.Art("blank_slate_camera"), L.T("No Screenshots Found"), L.T("Screenshots"), T.Block(L.T("Screenshot Hint"), 12))); return;
        }
        TileGroup G(Game g, IEnumerable<Tile> t) => new(g.Name, g.System?.Name, t.ToList());
        // Quick/Auto kayıtların dosyası aynı adla yenilendiği için önizlemeyi güncel tut.
        _grid.SetItems(_states
            ? States.GroupBy(s => s.GameId).Select(g => (Game: Library.Find(g.Key)!, Items: g.OrderBy(s => s.Time))).Where(x => x.Game is not null).OrderBy(x => x.Game.SortName, StringComparer.CurrentCultureIgnoreCase)
                .Select(x => G(x.Game, x.Items.Where(s => Match(x.Game, s.DisplayName)).Select(s => new Tile { Key = s, Title = s.DisplayName, Subtitle = Kit.Date(s.Time, true), Image = s.ShotFile, Aspect = 0.75 })))
            : Library.Shots.GroupBy(s => s.GameId).Select(g => (Game: Library.Find(g.Key)!, Items: g.OrderBy(s => s.Time))).Where(x => x.Game is not null).OrderBy(x => x.Game.SortName, StringComparer.CurrentCultureIgnoreCase)
                .Select(x => G(x.Game, x.Items.Where(s => Match(x.Game, s.Name)).Select(s => new Tile { Key = s, Title = s.Name, Subtitle = Kit.Date(s.Time, true), Image = s.FullPath, Aspect = 0.75 }))), _restored);
        Children.Insert(0, _host); if (!_restored) { _restored = true; var ids = Settings.Get(Key_, Array.Empty<long>()); _grid.Restore((_states ? States.Cast<object>() : Library.Shots).Where(o => ids.Contains(Id(o)))); }
    }
    static IEnumerable<SaveState> States => Library.States.Where(s => (Settings.ShowAutoSaves || s.Name != SaveState.AutoName) && (Settings.ShowQuickSaves || !s.IsQuick));
    public bool HasItems => _states ? States.Any() : Library.Shots.Count > 0;
}

/// <summary>Homebrew sekmesi.</summary>
public sealed class HomebrewView : Panel
{
    static readonly IBrush Bg = C.V(0x3E3E3E, 0x2F2F30); bool _loading, _done;
    public HomebrewView() => Background = Bg;
    public async void Load()
    {
        if (_loading || _done) return; _loading = true; Children.Clear(); Children.Add(new BlankSlate("", L.T("Fetching Games…"), L.T("Homebrew Games"), T.Block(L.T("Check out some excellent homebrew games."), 12), true));
        try { var data = await Homebrew.Fetch(); Motion.Swap(this, Build(data), ms: 260); _done = true; }
        catch (Exception e) { Children.Clear(); Children.Add(new BlankSlate(Look.Art("blank_slate_warning"), L.T("No Internet Connection"), L.T("Homebrew Games"), T.Block(e.Message, 12))); }
        finally { _loading = false; }
    }

    static Control Head(string s) => new Border { Height = 25, Background = C.V(0x3A3A3A, 0x2B2B2B), BorderBrush = C.B(0x141414), BorderThickness = new(0, 1), Child = new TextBlock { Text = s, FontFamily = T.Family, FontWeight = FontWeight.SemiBold, FontSize = 13, Foreground = C.B(0xF0F0F0), Margin = new(14, 0), VerticalAlignment = VerticalAlignment.Center } };

    Control Build(List<(string System, List<HomebrewGame> Games)> data)
    {
        var col = new StackPanel(); var all = data.SelectMany(d => d.Games).ToList(); if (all.Count == 0) return new BlankSlate(Look.Art("blank_slate_warning"), "", L.T("Homebrew Games"), new Panel());
        col.Children.Add(Head(L.T("Featured Games"))); var feat = new Grid { ColumnDefinitions = new("*,*,*"), Margin = new(24, 16) };
        foreach (var (g, i) in all.Take(3).Select((g, i) => (g, i)))
        {
            var s = new StackPanel { Spacing = 6, Children = { new Cover(g.Images) { Height = 230, Act = () => Play(g) } } }; s.Children.Add(T.Block(g.Name, 15, FontWeight.Bold, C.White, TextAlignment.Center)); s.Children.Add(Buttons(g, HorizontalAlignment.Center)); Grid.SetColumn(s, i); feat.Children.Add(s);
        }
        col.Children.Add(feat);
        foreach (var (sys, games) in data)
        {
            var list = games.Except(all.Take(3)).ToList(); if (list.Count == 0) continue; col.Children.Add(Head(Systems.Get(sys)?.Name ?? sys));
            foreach (var g in list)
            {
                var row = new Grid { ColumnDefinitions = new("200,*"), Margin = new(24, 16) }; row.Children.Add(new Cover(g.Images) { Height = 150, Act = () => Play(g), VerticalAlignment = VerticalAlignment.Top });
                var t = new StackPanel { Spacing = 7, Margin = new(20, 6, 0, 0) }; t.Children.Add(T.Block(g.Name, 17, FontWeight.Bold, C.White)); var dev = T.Block(g.Developer, 12, FontWeight.Medium, C.B(0x6CB6FF)); if (g.Website.StartsWith("http")) { dev.Cursor = new Cursor(StandardCursorType.Hand); dev.PointerPressed += (_, _) => App.OpenUrl(g.Website); } if (g.Developer.Length > 0) t.Children.Add(dev);
                t.Children.Add(T.Block(g.Description, 12)); t.Children.Add(Buttons(g, HorizontalAlignment.Left)); Grid.SetColumn(t, 1); row.Children.Add(t); col.Children.Add(row);
            }
        }
        return Kit.Scroll(col);
    }
    static Control Buttons(HomebrewGame g, HorizontalAlignment a)
    {
        Border Tag(string s) => new() { BorderBrush = C.B(0x8A8A8A), BorderThickness = new(1), CornerRadius = new(3), Padding = new(5, 1), VerticalAlignment = VerticalAlignment.Center, Child = T.Block(s, 10, FontWeight.Bold, C.B(0xB0B0B0)) };
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = a }; p.Children.Add(Tag(g.SystemId.Split('.').Last().ToUpperInvariant())); if (g.Released is { } r) p.Children.Add(Tag(r.Year.ToString())); p.Children.Add(new MacButton(L.T("Play"), () => Play(g))); return p;
    }
    static void Play(HomebrewGame g) => _ = Games.Play(Homebrew.AddToLibrary(g), resume: true);

    /// <summary>Birden çok görsel arasında alttaki noktalarla gezilen kapak.</summary>
    sealed class Cover : Control
    {
        static readonly Dictionary<string, Bitmap?> Cache = new(); readonly List<string> _urls; int _i; public Action? Act;
        readonly Ease _fade, _hover; public Cover(List<string> urls) { _fade = new(this, 260); _hover = new(this, 150); _urls = urls; if (urls.Count > 0 && Cache.GetValueOrDefault(urls[0]) is not null) _fade.Set(1); _ = Fetch(0); }
        protected override void OnPointerEntered(PointerEventArgs e) => _hover.To(1);
        async Task Fetch(int i)
        {
            if (i >= _urls.Count || Cache.ContainsKey(_urls[i])) { InvalidateVisual(); return; } var u = _urls[i]; Cache[u] = null;
            try { var b = await Net.Http.GetByteArrayAsync(u); Cache[u] = await Task.Run(() => new Bitmap(new MemoryStream(b))); } catch (Exception e) { Log.Write($"homebrew görseli: {e.Message}"); }
            if (i == _i) { _fade.Set(0); _fade.To(1); } InvalidateVisual();
        }
        Rect Dot(int i) => new(Bounds.Width / 2 - (_urls.Count * 14 - 4) / 2.0 + i * 14, Bounds.Height - 11, 10, 10);
        public override void Render(DrawingContext c)
        {
            c.FillRectangle(C.Clear, new Rect(Bounds.Size)); var area = new Rect(10, 10, Math.Max(1, Bounds.Width - 20), Math.Max(1, Bounds.Height - 30));
            if (_i < _urls.Count && Cache.GetValueOrDefault(_urls[_i]) is { } b) { var k = Math.Min(area.Width / b.PixelSize.Width, area.Height / b.PixelSize.Height); double w = b.PixelSize.Width * k, h = b.PixelSize.Height * k; var r = new Rect(area.Center.X - w / 2, area.Bottom - h, w, h).Inflate(3 * _hover.V); using var o = c.PushOpacity(_fade.V); c.DrawRectangle(Brushes.Black, null, new RoundedRect(r), BoxShadows.Parse("0 3 3 0 #A0000000")); c.DrawImage(b, new Rect(b.Size), r); }
            else c.DrawRectangle(C.B(0xFFFFFF, 0.05), null, area, 3, 3);
            if (_urls.Count > 1) for (var i = 0; i < _urls.Count; i++) c.DrawEllipse(i == _i ? null : C.B(0x6A6A6A), i == _i ? new Pen(C.Accent, 1.5) : null, Dot(i).Deflate(1.5));
        }
        protected override void OnPointerMoved(PointerEventArgs e) { var p = e.GetPosition(this); for (var i = 0; i < _urls.Count; i++) if (Dot(i).Contains(p) && i != _i) { _i = i; _ = Fetch(i); InvalidateVisual(); } Cursor = Cursor.Default; }
        protected override void OnPointerExited(PointerEventArgs e) { _hover.To(0); if (_i != 0) { _i = 0; InvalidateVisual(); } }
        protected override void OnPointerPressed(PointerPressedEventArgs e) { if (e.ClickCount == 2) Act?.Invoke(); }
    }
}
