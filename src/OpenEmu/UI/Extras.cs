using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OpenEmu.Core;

namespace OpenEmu.UI;

/// <summary>
/// MacBook'un Touch Bar'ındaki düğmeler, pencerenin altında bir şerit olarak (GameViewController+TouchBar.swift,
/// OEGameCollectionViewController+TouchBar.swift, OEMediaViewController+TouchBar.swift). Dokunmatik ekranlarda işe yarar; varsayılan kapalı.
/// </summary>
public sealed class TouchBar : Border
{
    public const double H = 40; public const string Key = "showTouchBar"; public static bool Enabled { get => Settings.Get(Key, false); set => Settings.Set(Key, value); }
    sealed record Item(string Name, Action<DrawingContext, Rect, IBrush> Icon, Action Act, Func<bool>? Can = null, bool Red = false);
    readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; readonly DispatcherTimer _t; readonly Func<object> _what; object? _shown;

    /// <param name="what">Gösterilecek içerik: oyun görünümü ya da ana pencerenin sekme numarası.</param>
    public TouchBar(Func<object> what)
    {
        _what = what; Height = H; Background = Dk.B(0x000000); Child = _row; AutomationProperties.SetName(this, "Touch Bar");
        _t = new(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Sync()); _t.Stop(); IsVisible = false;
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs c) { base.OnPropertyChanged(c); if (c.Property == IsVisibleProperty) { if (IsVisible) { Sync(); _t.Start(); } else _t.Stop(); } }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); _t.Stop(); }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); if (IsVisible) _t.Start(); }

    void Sync()
    {
        var w = _what(); if (!Equals(w, _shown)) { _shown = w; _row.Children.Clear(); foreach (var g in w is GameView v ? Game(v) : Library((int)w)) { var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 }; foreach (var i in g) p.Children.Add(new Button_(i)); _row.Children.Add(p); } }
        foreach (var b in _row.Children.OfType<StackPanel>().SelectMany(p => p.Children)) b.InvalidateVisual();
    }

    static Action<DrawingContext, Rect, IBrush> Art(string n) => (c, r, b) => { var a = Img.Get(n); a.Tint(c, new Rect(Math.Round(r.Center.X - a.W / 2), Math.Round(r.Center.Y - a.H / 2), a.W, a.H), b); };
    static Action<DrawingContext, Rect, IBrush> Line(string d) => (c, r, b) => { using (c.PushTransform(Matrix.CreateTranslation(r.Center.X, r.Center.Y))) c.DrawGeometry(null, new Pen(b, 1.8, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Geometry.Parse(d)); };
    static readonly Action<DrawingContext, Rect, IBrush> Stop = (c, r, b) => c.FillRectangle(b, new Rect(r.Center.X - 6, r.Center.Y - 6, 12, 12)), PlayIcon = (c, r, b) => { using (c.PushTransform(Matrix.CreateTranslation(r.Center.X, r.Center.Y))) c.DrawGeometry(b, null, Geometry.Parse("M -5,-7 L 7,0 L -5,7 Z")); };
    // quick_save / quick_load: kutuya giren ve kutudan çıkan ok
    const string Box = "M -4,-2 L -8,-2 L -8,8 L 8,8 L 8,-2 L 4,-2", SaveArrow = " M 0,-9 L 0,3 M -4,-1 L 0,3 L 4,-1", LoadArrow = " M 0,3 L 0,-9 M -4,-5 L 0,-9 L 4,-5";

    static IEnumerable<Item[]> Game(GameView v)
    {
        yield return new[] { new Item("Quit Game", Stop, () => _ = v.RequestClose(), Red: true) };
        yield return new[] { new Item("Pause Game", (c, r, b) => Art(v.Session.Paused ? "hud_play" : "hud_pause")(c, r, b), v.TogglePause), new Item("Restart Game", Art("hud_restart"), v.Restart) };
        yield return new[] { new Item("Quick Save", Line(Box + SaveArrow), () => v.Quick(0, false)), new Item("Quick Load", Line(Box + LoadArrow), () => v.Quick(0, true), () => Core.Library.Special(v.Session.Game, SaveState.QuickName) is not null) };
        yield return new[] { new Item("Volume Down", Art("hud_volume_down"), () => v.Session.SetVolume(Settings.Volume - 0.1), () => Settings.Volume > 0), new Item("Volume Up", Art("hud_volume_up"), () => v.Session.SetVolume(Settings.Volume + 0.1), () => Settings.Volume < 1) };
        yield return new[] { new Item("Toggle Fullscreen", (c, r, b) => Art(v.IsFull ? "hud_fullscreen_exit" : "hud_fullscreen_enter")(c, r, b), v.ToggleFullScreen) };
    }
    static IEnumerable<Item[]> Library(int tab)
    {
        var w = App.MainWin!;
        if (tab == 2)
        {
            yield return new[] { new Item("Show in Finder", Line("M -8,6 L -8,-6 L -3,-6 L -1,-4 L 8,-4 L 8,6 Z"), w.RevealSelected, () => w.Selected.Count > 0) };
            yield return new[] { new Item("Share", Line(Box + LoadArrow), () => M.Show(w, Share.Items(w.Selected.OfType<Screenshot>().Select(s => s.FullPath).ToList(), w), new Point(w.Bounds.Width / 2, w.Bounds.Height - H - 90)), () => w.Selected.Count > 0) };
        }
        else yield return new[] { new Item(tab == 1 ? "Resume Game" : "Play", PlayIcon, w.StartSelected, () => w.Selected.Count == 1) };
    }

    sealed class Button_ : Control
    {
        readonly Item _i; bool _down; public Button_(Item i) { _i = i; Width = 72; Height = 30; AutomationProperties.SetName(this, L.T(i.Name)); ToolTip.SetTip(this, L.T(i.Name)); }
        bool Can => _i.Can?.Invoke() != false;
        public override void Render(DrawingContext c)
        {
            var r = new Rect(Bounds.Size); c.DrawRectangle(_i.Red ? Dk.B(_down ? 0xB04048u : 0x903738) : Dk.B(_down ? 0x6A6A6Au : 0x363636), null, r, 6, 6); using (c.PushOpacity(Can ? 1 : 0.35)) _i.Icon(c, r, Dk.White);
        }
        protected override void OnPointerPressed(PointerPressedEventArgs e) { e.Handled = true; if (Can) { _down = true; InvalidateVisual(); } }
        protected override void OnPointerReleased(PointerReleasedEventArgs e) { e.Handled = true; if (!_down) return; _down = false; InvalidateVisual(); if (Can && new Rect(Bounds.Size).Contains(e.GetPosition(this))) _i.Act(); }
    }
}

/// <summary>Ekran görüntülerinin "Paylaş" menüsü (ScreenshotViewController.shareMenu). macOS'taki hizmet listesinin yerini Windows'un kendi paylaşma penceresi, Linux'ta e-posta tutar.</summary>
public static class Share
{
    static string? Tool(string name) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);

    public static IEnumerable<Control> Items(IReadOnlyList<string> files, Window w)
    {
        files = files.Where(File.Exists).ToList(); var any = files.Count > 0;
        if (OperatingSystem.IsWindows()) yield return M.Item(L.T("SHARE_STANDARD_MENU_ITEM_TITLE"), async () => { if (!await WinShare.Show(w.TryGetPlatformHandle()?.Handle ?? 0, files[0], Path.GetFileNameWithoutExtension(files[0]))) App.Reveal(files[0]); }, files.Count == 1);
        else if (Tool("xdg-email") is { } mail) yield return M.Item(L.T("E-mail…"), () => { var p = new ProcessStartInfo(mail); foreach (var f in files) { p.ArgumentList.Add("--attach"); p.ArgumentList.Add(f); } try { Process.Start(p); } catch (Exception e) { Log.Write($"e-posta: {e.Message}"); } }, any);
        yield return M.Item(L.T("Copy Picture"), () => _ = Copy(files, w), any); yield return M.Item(L.T("Save a Copy…"), () => _ = SaveCopy(files, w), any);
    }
    static async Task Copy(IReadOnlyList<string> files, Window w)
    {
        if (w.Clipboard is null) return; var d = new DataTransfer();
        try { foreach (var f in files) if (await w.StorageProvider.TryGetFileFromPathAsync(f) is { } s) { var i = new DataTransferItem(); i.SetFile(s); if (files.Count == 1) i.SetBitmap(new Bitmap(f)); d.Add(i); } await w.Clipboard.SetDataAsync(d); }
        catch (Exception e) { Log.Write($"resim kopyalama: {e.Message}"); }
    }
    static async Task SaveCopy(IReadOnlyList<string> files, Window w)
    {
        try
        {
            if (files.Count == 1) { var t = await w.StorageProvider.SaveFilePickerAsync(new() { SuggestedFileName = Path.GetFileName(files[0]), DefaultExtension = "png" }); if (t?.TryGetLocalPath() is { } p) File.Copy(files[0], p, true); return; }
            if ((await w.StorageProvider.OpenFolderPickerAsync(new())).FirstOrDefault()?.TryGetLocalPath() is { } dir) foreach (var f in files) File.Copy(f, Paths.Unique(Path.Combine(dir, Path.GetFileName(f))));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Alert.Info_(L.T("Error!"), e.Message, w); }
    }
}

/// <summary>Ana pencerenin araç çubuğundaki öğeler (LibraryToolbarDelegate.swift). Ayar yoksa özgün yerleşim kullanılır.</summary>
public static class ToolbarItems
{
    public const string Key = "toolbarItems"; public static readonly string[] Default = { "view", "size", "space1", "category", "space2", "search" }, All = Default.Append("add").ToArray();
    public static string[]? Current { get => Settings.Get<string[]?>(Key, null)?.Where(All.Contains).Distinct().ToArray(); set { if (value is null || value.SequenceEqual(Default)) Settings.Remove(Key); else Settings.Set(Key, value); Changed?.Invoke(); } }
    public static event Action? Changed;
    public static string Name(string id) => id switch { "view" => L.T("View Mode"), "size" => L.T("Grid Size"), "category" => L.T("Category"), "search" => L.T("Search"), "add" => L.T("Add"), _ => L.T("Flexible Space") };
}

/// <summary>"Araç Çubuğunu Özelleştir…": öğeler işaretlenir, sürüklenerek ya da oklarla sıralanır; değişiklik hemen görünür.</summary>
public sealed class ToolbarWindow : AppWindow
{
    readonly List<(string Id, bool On)> _items; readonly StackPanel _rows = new(); int _drag = -1; const double RowH = 28;
    public ToolbarWindow() : base(false)
    {
        Width = 360; Height = 338; Title = L.T("Customize Toolbar…").TrimEnd('…'); WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; var cur = ToolbarItems.Current ?? ToolbarItems.Default; _items = cur.Select(i => (i, true)).Concat(ToolbarItems.All.Except(cur).Select(i => (i, false))).ToList();
        var head = T.Block(L.T("Toolbar Hint"), 12); head.Margin = new(0, 0, 0, 10); var foot = new DockPanel { Margin = new(0, 12, 0, 0), LastChildFill = false }; foot.Children.Add(new MacButton(L.T("Default Set"), () => { _items.Clear(); _items.AddRange(ToolbarItems.Default.Select(i => (i, true)).Append(("add", false))); Apply(); }).Dock(Avalonia.Controls.Dock.Left)); foot.Children.Add(new MacButton(L.T("Done"), Close, true).Dock(Avalonia.Controls.Dock.Right));
        var d = new DockPanel { Margin = new(18, 30, 18, 16) }; d.Children.Add(head.Dock(Avalonia.Controls.Dock.Top)); d.Children.Add(foot.Dock(Avalonia.Controls.Dock.Bottom)); d.Children.Add(new Border { Background = C.B(0x1E1E1E), BorderBrush = C.B(0x505050), BorderThickness = new(1), Child = _rows }); var bg = new Panel { Background = C.V(0x3A3A3A, 0x303030), Children = { d, new TrafficLights(this, false, false) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new(6, 5, 0, 0) } } }; DragHandle(bg); Body = bg; Fill();
        _rows.PointerMoved += (_, e) => { if (_drag < 0) return; var to = Math.Clamp((int)(e.GetPosition(_rows).Y / RowH), 0, _items.Count - 1); if (to == _drag) return; var it = _items[_drag]; _items.RemoveAt(_drag); _items.Insert(to, it); _drag = to; Apply(); };
        _rows.PointerReleased += (_, _) => _drag = -1; KeyDown += (_, e) => { if (e.Key is Key.Escape or Key.Enter) Close(); };
    }
    void Apply() { ToolbarItems.Current = _items.Where(i => i.On).Select(i => i.Id).ToArray(); Fill(); }
    void Swap(int a, int b) { if (b < 0 || b >= _items.Count) return; (_items[a], _items[b]) = (_items[b], _items[a]); Apply(); }
    void Fill()
    {
        _rows.Children.Clear();
        for (var n = 0; n < _items.Count; n++)
        {
            var i = n; var (id, on) = _items[n]; var row = new DockPanel { Height = RowH, Background = i % 2 == 0 ? C.B(0x1E1E1E) : C.B(0x262626), Cursor = new Cursor(StandardCursorType.SizeNorthSouth) };
            IconButton Arrow(string g, string name, int to) => new(c => c.DrawGeometry(null, new Pen(C.B(0xC8C8C8), 1.6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Geometry.Parse(g)), name, _ => Swap(i, to)) { Width = 20, Height = 18, VerticalAlignment = VerticalAlignment.Center };
            var down = Arrow("M 5,7 L 10,12 L 15,7", L.T("Move Down"), i + 1); down.Margin = new(0, 0, 8, 0); row.Children.Add(down.Dock(Avalonia.Controls.Dock.Right)); row.Children.Add(Arrow("M 5,11 L 10,6 L 15,11", L.T("Move Up"), i - 1).Dock(Avalonia.Controls.Dock.Right));
            var ck = new MacCheck(ToolbarItems.Name(id), on, v => { _items[i] = (id, v); Dispatcher.UIThread.Post(Apply); }) { Margin = new(8, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left }; row.Children.Add(ck);
            row.PointerPressed += (_, e) => { if (!e.Handled) { e.Handled = true; _drag = i; e.Pointer.Capture(_rows); } }; _rows.Children.Add(row);
        }
    }
}
