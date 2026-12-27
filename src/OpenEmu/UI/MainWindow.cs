using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using OpenEmu.Core;

namespace OpenEmu.UI;

public sealed class MainWindow : AppWindow
{
    static readonly IBrush BarBrush = C.V(0x3F3F3F, 0x272727);
    public readonly LibraryView Library_ = new(); readonly MediaView _states = new(true), _shots = new(false); readonly HomebrewView _homebrew = new();
    readonly Segments _mode = new(null, new[] { 26.0, 26 }, 22), _tabs; readonly GridSlider _zoom = new(); readonly SearchField _search = new(); readonly Canvas _bar; readonly Panel _content = new(); readonly TextBlock _title = T.Block("", 13, FontWeight.SemiBold, C.B(0xD0D0D0), TextAlignment.Center);
    int _tab; public int Tab => _tab; bool _allowClose, _refreshPending; GameView? _game; readonly IconButton _add; readonly TouchBar _touch;

    public MainWindow()
    {
        Width = Settings.Get("mainWidth", 830.0); Height = Settings.Get("mainHeight", 577.0); MinWidth = 700; MinHeight = 400; WindowStartupLocation = WindowStartupLocation.CenterScreen; Title = "OpenEmu";
        var labels = new[] { "Toolbar: Library", "Toolbar: Save States", "Toolbar: Screenshots", "Toolbar: Homebrew" }.Select(k => L.T(k)).ToArray();
        // İngilizce genişlikler orijinaldeki 88'er pt; uzun çevirilerde metne göre genişler.
        var widths = labels.Select(s => Math.Max(87, Math.Ceiling(T.Width(s, 11.5, FontWeight.SemiBold)) + 16)).ToArray(); _tabs = new Segments(labels, widths, 24);
        _bar = new Canvas { Height = 37, Background = BarBrush, Children = { new TrafficLights(this).At(10, 8), _mode.At(76, 8), _zoom.At(147, 8), _tabs, _search, _title } }; Canvas.SetTop(_tabs, 7); Canvas.SetTop(_search, 10); Canvas.SetTop(_title, 10); _title.IsVisible = false;
        _bar.Children.Add(new Border { Background = C.B(0x5F5F5F), Height = 1 }); _bar.Children.Add(new Border { Background = C.B(0x171717), Height = 1 }); Canvas.SetTop(_bar.Children[^1], 36);
        _add = new IconButton(c => { c.DrawRectangle(C.V(0x363636, 0x252525), new Pen(C.B(0x101010)), new Rect(0.5, 0.5, 27, 21), 3.5, 3.5); var p = new Pen(C.B(0xE8E8E8), 1.6); c.DrawLine(p, new Point(14, 6), new Point(14, 16)); c.DrawLine(p, new Point(9, 11), new Point(19, 11)); }, L.T("Add"), b => M.Show(b, new[] { M.Item(L.T("Add to Library…"), () => _ = Games.OpenFiles(this)), (Control)M.Sep, M.Item(L.T("New Collection"), () => { ShowTab(0); Library_.Side.NewCollection(); }) })) { Width = 28, Height = 22 }; Canvas.SetTop(_add, 8); _bar.Children.Add(_add);
        _bar.SizeChanged += (_, _) => LayoutBar(); DragHandle(_bar); ToolbarItems.Changed += () => { Chrome(!_title.IsVisible); LayoutBar(); };
        _bar.PointerPressed += (_, e) => { if (!Busy && e.GetCurrentPoint(_bar).Properties.IsRightButtonPressed) { e.Handled = true; M.Show(_bar, new[] { M.Item(L.T("Customize Toolbar…"), App.CustomizeToolbar) }, e.GetPosition(_bar)); } };
        _touch = new TouchBar(() => _game is { } g ? g : _tab) { IsVisible = TouchBar.Enabled }; Settings.Changed += k => { if (k == TouchBar.Key) Dispatcher.UIThread.Post(() => _touch.IsVisible = TouchBar.Enabled && _bar.IsVisible); };
        var root = new DockPanel(); root.Children.Add(_bar.Dock(Avalonia.Controls.Dock.Top)); root.Children.Add(_touch.Dock(Avalonia.Controls.Dock.Bottom)); root.Children.Add(_content); Body = root;

        var z = Settings.Get("lastGridSize", 1.0); _zoom.Value = z; ApplyZoom(z); _zoom.Changed += v => { ApplyZoom(v); Settings.Set("lastGridSize", v); };
        _mode.Tips = new[] { L.T("Switch To Grid View"), L.T("Switch To List View") }; _mode.Selected_ = Library_.ListMode ? 1 : 0; _mode.Changed += i => { Library_.ListMode = i == 1; UpdateBar(); };
        _search.Changed += Search;
        _search.Box.KeyDown += (_, e) => { if (e.Key is Key.Down or Key.Enter) { FocusContent(); e.Handled = true; } };
        _tabs.Changed += ShowTab; Library_.Refreshed += UpdateBar;
        Library.Changed += QueueRefresh; CoreStore.Changed += _ => { if (_tab == 0 && !Library_.HasGames) QueueRefresh(); };

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => { if (e.Handled) return; e.DragEffects = DragItems.Current is null && e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None; });
        AddHandler(DragDrop.DropEvent, (_, e) => { if (e.Handled || DragItems.Current is not null) return; var f = DragItems.Files(e); if (f.Count > 0) Importer.Import(f, Library_.Side.Selected as GameSystem, Library_.Side.Selected is Collection { Editable: true } c ? c.Id : null); });
        Settings.Changed += k => { if (k.StartsWith("OEDBSavedGamesMedia")) QueueRefresh(); };
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel); ShowTab(Math.Clamp(Settings.Get("lastTab", 0), 0, 3));
        Chrome(true); if (!Settings.Get("setupAssistantFinished", false) && !Dev.Active) ShowSetup();
        SizeChanged += (_, _) => { if (WindowState == WindowState.Normal && _game is null) { _sizeDirty = true; } };
    }
    bool _sizeDirty; bool _setup;
    void Search(string s) { if (_tab == 0) Library_.Search = s; else if (_tab == 1) _states.Search = s; else if (_tab == 2) _shots.Search = s; }

    /// <summary>İlk açılıştaki kurulum asistanı.</summary>
    public void ShowSetup()
    {
        _setup = true; Chrome(false); _title.Text = ""; Motion.Swap(_content, new SetupAssistant(() => { _setup = false; Settings.Set("setupAssistantFinished", true); Chrome(true); ShowTab(0); }));
    }
    Control? BarItem(string id) => id switch { "view" => _mode, "size" => _zoom, "category" => _tabs, "search" => _search, "add" => _add, _ => null };
    void Chrome(bool on)
    {
        foreach (var c in _bar.Children) c.IsVisible = on || c is TrafficLights or Border; _title.IsVisible = !on; if (!on) return;
        var shown = (ToolbarItems.Current ?? ToolbarItems.Default).Select(BarItem).ToHashSet(); foreach (var id in ToolbarItems.All) if (BarItem(id) is { } c) c.IsVisible = shown.Contains(c);
    }

    void LayoutBar()
    {
        var w = _bar.Bounds.Width; Canvas.SetLeft(_search, w - 171); foreach (var c in _bar.Children.OfType<Border>()) c.Width = w; Canvas.SetLeft(_title, 80); _title.Width = Math.Max(0, w - 160);
        if (ToolbarItems.Current is { } items)
        {
            // Özelleştirilmiş yerleşim: öğeler sırayla dizilir, artan genişliği esnek boşluklar paylaşır.
            const double gap = 10; var ctl = items.Select(BarItem).ToList(); var used = ctl.Sum(c => c is null ? 0 : c.Width + gap); var flex = ctl.Count(c => c is null); var share = flex == 0 ? 0 : Math.Max(0, (w - 76 - 5 + gap - used) / flex); var x = 76.0;
            foreach (var c in ctl) { if (c is null) { x += share; continue; } Canvas.SetLeft(c, Math.Round(x)); x += c.Width + gap; } return;
        }
        Canvas.SetLeft(_mode, 76); Canvas.SetLeft(_zoom, 147);
        // Bölmeler pencerenin ortasında durur; dar pencerede kaydırıcı ile arama kutusu arasında kalır.
        Canvas.SetLeft(_tabs, Math.Round(Math.Clamp((w - _tabs.Width) / 2 + 17, 240, Math.Max(240, w - 171 - _tabs.Width - 10))));
    }
    void ApplyZoom(double v) { Library_.Zoom = v; _states.Zoom = v; _shots.Zoom = v; }
    void UpdateBar()
    {
        _tabs.Selected_ = _tab; var grid = _tab == 0 && !Library_.ListMode && Library_.HasGames || _tab == 1 && _states.HasItems || _tab == 2 && _shots.HasItems; _mode.IsEnabled = _tab == 0 && Library_.HasGames; _mode.Selected_ = Library_.ListMode ? 1 : 0; _zoom.IsEnabled = grid;
        _search.IsEnabled = _tab switch { 0 => Library_.HasGames, 1 => _states.HasItems, 2 => _shots.HasItems, _ => false }; _search.Scope = _tab switch { 1 => _states.ScopeMenu, 2 => _shots.ScopeMenu, _ => null };
    }
    public void ShowTab(int i)
    {
        // Sekmeden çıkınca arama sıfırlanır (viewDidDisappear).
        if (_game is not null || _setup) return; if (_tab != i && !string.IsNullOrEmpty(_search.Box.Text)) _search.Box.Text = ""; var dir = Math.Sign(i - _tab); _tab = i; Settings.Set("lastTab", i); Motion.Swap(_content, i switch { 1 => _states, 2 => _shots, 3 => _homebrew, _ => Library_ }, dir * 26); if (i == 3) _homebrew.Load(); UpdateBar(); Dispatcher.UIThread.Post(FocusContent, DispatcherPriority.Background);
    }
    void FocusContent() { switch (_tab) { case 0: Library_.FocusContent(); break; case 1: _states.FocusContent(); break; case 2: _shots.FocusContent(); break; } }
    void QueueRefresh()
    {
        if (_refreshPending) return; _refreshPending = true;
        Dispatcher.UIThread.Post(() => { _refreshPending = false; Library_.Side.Reload(); Library_.Refresh(); _states.Refresh(); _shots.Refresh(); UpdateBar(); }, DispatcherPriority.Background);
    }

    // ---- Ana menünün kullandığı işlemler ----
    public bool Busy => _game is not null || _setup;
    public void FocusSearch() { if (_search.IsEnabled) { _search.Box.Focus(); _search.Box.SelectAll(); } }
    public bool CanSearch => _search.IsEnabled;
    public void SetList(bool list) { ShowTab(0); Library_.ListMode = list; UpdateBar(); }
    Motion.Run? _zooming; double _zoomTo;
    void ChangeZoom(double d) { if (!_zoom.IsEnabled) return; var from = _zoom.Value; _zoomTo = Math.Clamp((_zooming is { Active: true } ? _zoomTo : from) + d, 0.5, 2.5); _zooming?.Stop(); Settings.Set("lastGridSize", _zoomTo); var to = _zoomTo; _zooming = Motion.Play(this, 180, t => { _zoom.Value = Motion.Mix(from, to, t); ApplyZoom(_zoom.Value); }); }
    public IReadOnlyList<object> Selected => _tab switch { 0 => Library_.SelectedGames, 1 => _states.Selected, 2 => _shots.Selected, _ => Array.Empty<object>() };
    /// <summary>Seçili oyunu ya da kayıt durumunu başlatır (Start Game, Ctrl+Enter).</summary>
    public void StartSelected() { if (Selected is [var o]) { if (o is Game g) _ = Games.Play(g); else if (o is SaveState s && Library.Find(s.GameId) is { } sg) _ = Games.Play(sg, s); } }
    public void RevealSelected() { var p = Selected.Select(o => o switch { Game { FileMissing: false, SourceUrl: null } g => g.FullPath, SaveState s => s.FullDir, Screenshot x => x.FullPath, _ => null }).OfType<string>().ToList(); if (p.Count > 0) App.Reveal(p); }
    public void DeleteSelected() { if (_tab == 0) Library_.DeleteSelected(); else if (_tab == 1) _states.DeleteSelected(); else if (_tab == 2) _shots.DeleteSelected(); }
    public void SelectAll() { if (_tab == 0) Library_.SelectAll(); else if (_tab == 1) _states.SelectAll(); else if (_tab == 2) _shots.SelectAll(); }
    /// <summary>Seçili dosyaları panoya koyar; Gezgin'e yapıştırılabilir.</summary>
    public async void CopySelected()
    {
        if (Clipboard is null || Selected.Count == 0) return; var d = new DataTransfer();
        foreach (var o in Selected) { var p = o switch { Game { FileMissing: false, SourceUrl: null } g => g.FullPath, Screenshot x => x.FullPath, _ => null }; if (p is not null && await StorageProvider.TryGetFileFromPathAsync(new Uri(p)) is { } f) d.Add(DataTransferItem.CreateFile(f)); }
        if (d.Items.Count > 0) await Clipboard.SetDataAsync(d);
    }

    void OnShortcut(object? s, KeyEventArgs e)
    {
        if (Busy || !e.Cmd()) return; var shift = (e.KeyModifiers & KeyModifiers.Shift) != 0; var typing = e.Source is TextBox; e.Handled = true;
        switch (e.Key)
        {
            case Key.F: FocusSearch(); return;
            case Key.D1 or Key.D2: SetList(e.Key == Key.D2); return; case >= Key.D3 and <= Key.D6: ShowTab(e.Key - Key.D3); return;
            case Key.OemComma: App.ShowPreferences(); return; case Key.O: _ = Games.OpenAndPlay(this); return; case Key.N: ShowTab(0); Library_.Side.NewCollection(); return;
            case Key.W or Key.Q: Close(); return; case Key.M: WindowState = WindowState.Minimized; return; case Key.OemPlus or Key.Add: ChangeZoom(0.25); return; case Key.OemMinus or Key.Subtract: ChangeZoom(-0.25); return;
            case Key.Enter when !typing: StartSelected(); return; case Key.R when shift: RevealSelected(); return; case Key.C when !typing: CopySelected(); return; case Key.V when !typing && _tab == 0: PasteCover(); return;
        }
        e.Handled = false;
    }

    // ---- Oyunu ana pencere içinde oynatma (Tercihler > Oynanış > "ayrı pencere" kapalıysa) ----
    public void Embed(GameView v)
    {
        _game = v; Chrome(false); _title.Text = v.Session.Game.Name; Motion.Swap(_content, v, ms: 280, scale: 0.96); Dispatcher.UIThread.Post(() => v.Focus(), DispatcherPriority.Background);
    }
    public void Unembed() { if (_game is null) return; _game = null; if (WindowState == WindowState.FullScreen) WindowState = WindowState.Normal; _content.Children.Clear(); Chrome(true); ShowTab(_tab); if (_content.Children.LastOrDefault() is { } back) Motion.Appear(back, 260, scale: 1.02); }
    /// <summary>"Reset main window size".</summary>
    public void ResetSize() { foreach (var k in new[] { "mainWidth", "mainHeight", "lastGridSize" }) Settings.Remove(k); WindowState = WindowState.Normal; Width = 830; Height = 577; _zoom.Value = 1; ApplyZoom(1); Library_.ResetSidebar(); _sizeDirty = false; }
    public void SetChrome(bool on) { _bar.IsVisible = on; _touch.IsVisible = on && TouchBar.Enabled; }
    /// <summary>Panodaki resmi seçili oyunların kapağı yapar.</summary>
    public void PasteCover() { if (_tab == 0) _ = Covers.Paste(this, Library_.SelectedGames); }
    public GameView? Embedded => _game;

    internal void AllowClose() { _allowClose = true; SaveSize(); }
    void SaveSize() { if (_sizeDirty) { Settings.Set("mainWidth", Width); Settings.Set("mainHeight", Height); } }
    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e); if (_allowClose) return;
        SaveSize(); if (_game is { } g) { e.Cancel = true; await g.RequestClose(); return; }
        if (Games.Current is not null)
        {
            e.Cancel = true; if (!await Alert.Confirm(L.T("Are you sure you want to quit the application?"), L.T("OpenEmu will save and quit all games that are currently running."), L.T("Quit"), this)) return;
            await Games.CloseCurrent(); _allowClose = true; Close(); return;
        }
        if (Importer.Active)
        {
            e.Cancel = true; if (!await Alert.Confirm(L.T("Do you really want to cancel importation?"), L.T("This will remove all items from the queue. Items that finished importing will be preserved in your library."), L.T("Yes"), this)) return;
            Importer.Cancel(); _allowClose = true; Close();
        }
    }
}
