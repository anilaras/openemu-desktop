using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using OpenEmu.Core;

namespace OpenEmu.UI;

public enum PrefTab { Library, Gameplay, Controls, Appearance, Cores, Bios, Secrets }

public sealed class PreferencesWindow : AppWindow
{
    static readonly (string Key, string Icon, double W, double H)[] AllTabs = { ("Library", "library_tab_icon", 620, 400), ("Gameplay", "gameplay_tab_icon", 540, 272), ("Controls", "controls_tab_icon", 755, 450), ("Appearance", "", 540, 292), ("Cores", "cores_tab_icon", 500, 450), ("System Files", "bios_tab_icon", 500, 450), ("Advanced", "debug_tab_icon", 560, 500) };
    /// <summary>macOS'ta Konami koduyla açılan gizli "Secrets" sayfası burada her zaman görünen "Gelişmiş" sayfasıdır; kod (↑↑↓↓←→←→BA) yine çalışır.</summary>
    static (string Key, string Icon, double W, double H)[] Tabs => AllTabs;
    static double[] TabWidths => Tabs.Select(t => Math.Max(50, Math.Ceiling(T.Width(L.T(t.Key), 11, FontWeight.Medium)) + 13)).ToArray();
    static readonly Key[] Konami = { Key.Up, Key.Up, Key.Down, Key.Down, Key.Left, Key.Right, Key.Left, Key.Right, Key.B, Key.A }; int _konami;
    [System.Runtime.InteropServices.DllImport("winmm.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int mciSendStringW(string cmd, IntPtr ret, int len, IntPtr h);
    bool Secret(Key k)
    {
        if (k != Konami[_konami]) { _konami = k == Konami[0] ? 1 : 0; return false; } if (++_konami < Konami.Length) return true; _konami = 0; Settings.Debug = !Settings.Debug;
        try { if (OperatingSystem.IsWindows()) { var f = Path.Combine(Path.GetTempPath(), "openemu-secret.mp3"); using (var s = Res.Open("secret.mp3")) using (var o = File.Create(f)) s.CopyTo(o); mciSendStringW("close oesecret", 0, 0, 0); mciSendStringW($"open \"{f}\" type mpegvideo alias oesecret", 0, 0, 0); mciSendStringW("play oesecret", 0, 0, 0); } } catch (Exception e) { Log.Write($"ses: {e.Message}"); }
        Show(PrefTab.Secrets); return true;
    }
    const double Head = 76; readonly Header _head; readonly Panel _body = new(); PrefTab _tab; ControlsPane? _controls;
    public PreferencesWindow(PrefTab tab, GameSystem? sys) : base(false)
    {
        WindowStartupLocation = WindowStartupLocation.CenterScreen; _head = new Header(this) { Height = Head }; DragHandle(_head); var d = new DockPanel(); d.Children.Add(_head.Dock(Avalonia.Controls.Dock.Top)); d.Children.Add(_body); Body = d; Show(tab, sys);
        Deactivated += (_, _) => _konami = 0;
        AddHandler(KeyDownEvent, (_, e) => { if (e.Source is TextBox) return; if (_controls is not null && _controls.HandleKey(e)) { e.Handled = true; return; } if (!e.Cmd() && Secret(e.Key)) { e.Handled = true; return; } if (e.Cmd() && e.Key == Key.W || e.Key == Key.Escape && _controls is null) { Close(); e.Handled = true; } }, RoutingStrategies.Tunnel);
    }
    internal void DevSelect(string k) => _controls?.Select(k);
    public void Show(PrefTab tab, GameSystem? sys = null)
    {
        if ((int)tab >= Tabs.Length) tab = PrefTab.Library; var dir = Math.Sign((int)tab - (int)_tab); _tab = tab; Settings.Set("lastPreferencesTab", tab); var (key, _, w, h) = Tabs[(int)tab]; w = Math.Max(w, TabWidths.Sum() + 2 * Tabs.Length + 24); SeeThrough(tab == PrefTab.Controls && Look.Controls == Look.Vibrant); Title = L.T(key); _controls = null;
        Control page = tab switch { PrefTab.Library => Panes.LibraryPane(this), PrefTab.Gameplay => Panes.GameplayPane(), PrefTab.Controls => _controls = new ControlsPane(sys), PrefTab.Appearance => Panes.AppearancePane(this), PrefTab.Cores => Panes.CoresPane(this), PrefTab.Bios => Panes.BiosPane(this), _ => Panes.SecretsPane(this) }; _head.Pick((int)tab, IsVisible);
        // Pencere yeni sayfanın boyuna akar (updateWindowFrame(animated:)); sol üst köşesi yerinde kalır. Sayfa bu sırada son ölçüsünde durur ki yazılar kaymasın.
        _size?.Stop(); double w0 = Width, h0 = Height; if (!IsVisible || !Motion.On) { Width = w; Height = h + Head; Motion.Swap(_body, page); return; }
        page.Width = w; page.Height = h; page.HorizontalAlignment = HorizontalAlignment.Left; page.VerticalAlignment = VerticalAlignment.Top; Motion.Swap(_body, page, dir * 18, 230);
        _size = Motion.Play(this, 230, t => { Width = Math.Round(Motion.Mix(w0, w, t)); Height = Math.Round(Motion.Mix(h0, h + Head, t)); }, () => { if (page is ControlsPane) return; page.Width = page.Height = double.NaN; page.HorizontalAlignment = HorizontalAlignment.Stretch; page.VerticalAlignment = VerticalAlignment.Stretch; }, Motion.InOut);
    }
    Motion.Run? _size;

    sealed class Header : Surface
    {
        // Seçili sayfanın zemini yeni simgeye kayar.
        readonly Ease _pos; public void Pick(int i, bool glide) { if (glide) _pos.To(i); else _pos.Set(i); InvalidateVisual(); }
        readonly PreferencesWindow _w; public Header(PreferencesWindow w) { _w = w; _pos = new(this, 200); Background = C.V(0x3A3A3A, 0x353535); Children.Add(new TrafficLights(w, true, false).At(5, 4)); }
        IEnumerable<(Rect R, string Text, string Icon)> Items()
        {
            var ws = TabWidths; var x = Math.Round((Bounds.Width - ws.Sum() - 2 * (ws.Length - 1)) / 2); for (var i = 0; i < Tabs.Length; i++) { yield return (new Rect(x, 28, ws[i], 45), L.T(Tabs[i].Key), Tabs[i].Icon); x += ws[i] + 2; }
        }
        public override void Render(DrawingContext c)
        {
            base.Render(c); T.Draw(c, _w.Title ?? "", 13, FontWeight.Bold, C.B(0xD8D8D8), new Rect(70, 4, Bounds.Width - 140, 20), TextAlignment.Center); var i = 0;
            var all = Items().ToList(); var at = Math.Clamp(_pos.V, 0, all.Count - 1); Rect a = all[(int)at].R, b = all[Math.Min(all.Count - 1, (int)at + 1)].R; var f = at - (int)at; c.DrawRectangle(C.B(0x474747), null, new Rect(Motion.Mix(a.X, b.X, f), a.Y, Motion.Mix(a.Width, b.Width, f), a.Height), 5, 5);
            foreach (var (r, t, icon) in all) { var on = i++ == (int)_w._tab; if (icon.Length > 0) Img.Get(icon).Draw(c, new Rect(r.Center.X - 14, r.Y + 2, 28, 28)); else Halves(c, new Point(r.Center.X, r.Y + 15)); T.Draw(c, t, 11, FontWeight.Medium, on ? C.B(0x3FA2FF) : C.B(0xB9B9B9), new Rect(r.X, r.Y + 27, r.Width, 14), TextAlignment.Center); }
            c.FillRectangle(C.B(0x151515), new Rect(0, Bounds.Height - 1, Bounds.Width, 1));
        }
        /// <summary>Görünüm sayfasının simgesi: yarısı açık, yarısı koyu daire.</summary>
        static void Halves(DrawingContext c, Point p) { c.DrawEllipse(Dk.B(0xF2F2F2), new Pen(Dk.B(0x8A8A8A), 1.2), p, 10.5, 10.5); using (c.PushClip(new Rect(p.X, p.Y - 11, 12, 22))) c.DrawEllipse(Dk.V(0x5A5A5A, 0x2A2A2A), null, p, 10, 10); }
        protected override void OnPointerPressed(PointerPressedEventArgs e) { var p = e.GetPosition(this); var i = 0; foreach (var (r, _, _) in Items()) { if (r.Contains(p)) { e.Handled = true; if (i != (int)_w._tab) _w.Show((PrefTab)i); return; } i++; } }
    }
}

/// <summary>Tercih sayfaları.</summary>
static class Panes
{
    static readonly IBrush Bg = C.B(0x2F2F2F), ListBg = C.B(0x1E1E1E), Alt = C.B(0x272727);
    static string O(string k) => L.T(k, "OEControls");
    static Grid Form(double labelW) => new() { ColumnDefinitions = new($"{labelW},*"), Margin = new(20, 18, 20, 14) };
    static void Row(Grid g, string label, Control c, double top = 0)
    {
        var r = g.RowDefinitions.Count; g.RowDefinitions.Add(new(GridLength.Auto)); var l = T.Block(label, 13, FontWeight.Normal, null, TextAlignment.Right); l.Margin = new(0, top + 1, 8, 0); l.VerticalAlignment = VerticalAlignment.Top; c.Margin = new(0, top, 0, 0); c.HorizontalAlignment = c is Border ? HorizontalAlignment.Stretch : HorizontalAlignment.Left; Grid.SetRow(l, r); Grid.SetRow(c, r); Grid.SetColumn(c, 1); g.Children.Add(l); g.Children.Add(c);
    }

    public static Control LibraryPane(Window w)
    {
        var g = Form(205); var path = T.Block(Library.Root, 11.5, FontWeight.Normal, C.B(0xC0C0C0)); path.TextWrapping = TextWrapping.NoWrap; path.TextTrimming = TextTrimming.PathSegmentEllipsis; path.VerticalAlignment = VerticalAlignment.Center; ToolTip.SetTip(path, Library.Root);
        Row(g, O("Game Library Folder Location:"), new Border { Child = path, Background = ListBg, BorderBrush = C.B(0x4A4A4A), BorderThickness = new(1), Padding = new(6, 0), Height = 22 });
        MacButton? reset = null; static bool IsDefault() => string.Equals(Path.GetFullPath(Library.Root), Path.GetFullPath(Paths.DefaultLibrary), StringComparison.OrdinalIgnoreCase);
        async Task Move(string dest)
        {
            if (Games.Current is not null || Importer.Active) { await Alert.Info_(L.T("Please close all games and wait for the importer to finish."), "", w); return; }
            try { await Alert.Progress(L.T("Moving Library…"), w, (p, _) => Library.MoveTo(dest, p), false); path.Text = Library.Root; reset!.IsVisible = !IsDefault(); await Alert.Info_(L.T("Your library was moved sucessfully."), Library.Root, w); } catch (Exception e) { await Alert.Info_(L.T("Move Library Failed"), e.Message, w); }
        }
        reset = new MacButton(O("Move to Default Location"), () => _ = Move(Paths.DefaultLibrary)) { IsVisible = !IsDefault() };
        // Orijinaldeki gibi varsayılan düğme "Cancel"dır; taşımak için riskin anlaşıldığı onaylanır.
        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new MacButton(O("Move..."), async () => { if (await new Alert { Message = L.T("Moving the Game Library is not recommended"), Info = L.Html("ALERT_MOVE_LIBRARY_HTML"), Ok = L.T("Cancel"), Other = L.T("I understand the risks") }.Ask(w) != 2) return; var f = await w.StorageProvider.OpenFolderPickerAsync(new() { AllowMultiple = false }); if (f.FirstOrDefault()?.TryGetLocalPath() is { } p) await Move(p); }), reset } }; Row(g, "", btns, 7);
        Row(g, O("Organization Methods:"), new StackPanel { Spacing = 4, Children = { new MacCheck(O("Copy files to Game Library folder when adding to library"), Settings.CopyToLibrary, v => Settings.CopyToLibrary = v), new MacCheck(O("Automatically lookup game information & artwork"), Settings.AutoInfo, v => Settings.AutoInfo = v), new MacCheck(L.T("Automatically check for updates"), Updates.Automatic, v => Updates.Automatic = v) } }, 14);
        var list = new WrapPanel { ItemWidth = 180, ItemHeight = 21, Margin = new(6, 4, 0, 4) }; foreach (var s in Systems.All) { MacCheck? ck = null; ck = new MacCheck(s.Name, s.Enabled, on => { if (on) { s.Enabled = true; Library.NotifyChanged(); } else if (!Sidebar.Hide(s)) ck!.On = true; }); list.Children.Add(ck); }
        Row(g, O("Available Libraries:"), new Border { Background = ListBg, BorderBrush = C.B(0x4A4A4A), BorderThickness = new(1), Height = 128, Child = Kit.Scroll(list) }, 14);
        Row(g, O("Reset all dialog warnings:"), new MacButton(O("Reset Warnings"), () => Settings.RemoveWhere(k => k.StartsWith("alert."))), 14); return new Panel { Background = Bg, Children = { g } };
    }

    public static Control GameplayPane()
    {
        var g = Form(140); MacCheck K(string t, bool v, Action<bool> set) => new(O(t), v, set);
        Row(g, O("Window Management:"), new StackPanel { Spacing = 3.5, Children = { K("Always use popout gameplay window", Settings.ForcePopout, v => Settings.ForcePopout = v), K("Always launch games fullscreen", Settings.FullScreen, v => Settings.FullScreen = v), K("Always pause gameplay when in background", Settings.BackgroundPause, v => Settings.BackgroundPause = v), K("Always snap popout gameplay window to integer scale", Settings.IntegerScale, v => Settings.IntegerScale = v), K("Always float popout gameplay window on top", Settings.OnTop, v => Settings.OnTop = v), K("Allow playing with controllers when in background", Settings.BackgroundControllers, v => Settings.BackgroundControllers = v) } });
        PopupButton? p = null; p = new PopupButton(() => Filters.Names.Where(Filters.Available).Select(n => (Control)M.Item(n, () => { Shaders.SetGlobal(n); p!.Set(n); }, check: n == Settings.Shader))) { Width = 220 }; p.Set(Settings.Shader); Row(g, O("Shader:"), p, 10);
        Row(g, "", new MacCheck(L.T("Adaptive Sync"), AdaptiveSync.Enabled, v => { AdaptiveSync.Enabled = v; if (OperatingSystem.IsWindows()) _ = App.OfferRestart(App.Prefs); }), 8); return new Panel { Background = Bg, Children = { g } };
    }

    static TextBlock Cell(string s, double size, FontWeight w, IBrush b) { var t = T.Block(s, size, w, b); t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; return t; }

    public static Control CoresPane(Window w)
    {
        // Sütunlar PrefCoresController.xib'deki gibi: Core | System | Version. Kurulu olmayanlar soluk yazılır.
        const string cols = "131,*,96"; var rows = new StackPanel(); var i = 0; _ = CoreStore.CheckForUpdates(); static Control Mid(Control c, int col, double left = 10) { c.VerticalAlignment = VerticalAlignment.Center; c.Margin = new(left, 0, 4, 0); Grid.SetColumn(c, col); return c; }
        foreach (var core in CoreStore.Listed)
        {
            var g = new Grid { ColumnDefinitions = new(cols), Height = 24, Background = i++ % 2 == 0 ? ListBg : Alt }; var name = Cell(core.Name, 11.5, FontWeight.Bold, C.Text); var sys = Cell(string.Join(", ", core.SystemList.Select(s => s.Name)), 11.5, FontWeight.Normal, C.Text); ToolTip.SetTip(sys, sys.Text); g.Children.Add(Mid(name, 0)); g.Children.Add(Mid(sys, 1));
            var side = new Panel { Margin = new(0, 0, 10, 0) }; Grid.SetColumn(side, 2); g.Children.Add(side); Bar? bar = null;
            void Sync()
            {
                name.Foreground = sys.Foreground = core.Installed ? C.Text : C.B(0x7C7C7C);
                if (core.Downloading is { } d) { if (bar is null || !side.Children.Contains(bar)) { side.Children.Clear(); side.Children.Add(bar = new Bar { Width = 69, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center }); } bar.Value = d; return; }
                side.Children.Clear(); if (!core.Installed || core.HasUpdate && Games.Current?.CoreInfo != core) { side.Children.Add(new MacButton(L.T(core.Installed ? "Update" : "Install"), () => _ = Install()) { Height = 18, MinWidth = 75, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center }); return; } var v = Cell(core.Version.Length > 0 ? core.Version : L.T("Installed"), 11.5, FontWeight.Normal, C.Text); v.VerticalAlignment = VerticalAlignment.Center; side.Children.Add(v);
            }
            async Task Install() { try { await CoreStore.Install(core); } catch (Exception e) { Log.Write($"{core.Id}: {e}"); await Alert.Info_(L.T("Download Failed"), e.Message, w); } }
            void H(CoreInfo c) { if (c == core) Avalonia.Threading.Dispatcher.UIThread.Post(Sync); } g.AttachedToVisualTree += (_, _) => CoreStore.Changed += H; g.DetachedFromVisualTree += (_, _) => CoreStore.Changed -= H; Sync();
            g.PointerPressed += (_, e) => { if (!e.GetCurrentPoint(g).Properties.IsRightButtonPressed) return; var m = new List<Control> { M.Item(core.Name + " ›", () => App.OpenUrl(core.Project)) }; if (core.Installed) { m.Add(M.Item(L.T("Reinstall"), () => _ = Install(), Games.Current?.CoreInfo != core)); m.Add(M.Item(L.T("Remove Core"), () => { try { CoreStore.Remove(core); } catch (Exception x) { _ = Alert.Info_(L.T("Error!"), x.Message, w); } }, Games.Current?.CoreInfo != core)); } M.Show(g, m, e.GetPosition(g)); }; rows.Children.Add(g);
        }
        var hg = new Grid { ColumnDefinitions = new(cols) }; foreach (var (k, n) in new[] { ("Core", 0), ("System", 1), ("Version", 2) }) hg.Children.Add(Mid(Cell(L.T(k), 11, FontWeight.SemiBold, C.Text), n, n == 2 ? 0 : 10)); var head = new Border { Height = 23, Background = C.V(0x3C3C3C, 0x333333), BorderBrush = C.B(0x151515), BorderThickness = new(0, 0, 0, 1), Child = hg };
        // Birden çok çekirdeğin yeni derlemesi varsa hepsini birden günceller.
        var all = new MacButton(L.T("Update All"), () => _ = CoreStore.UpdateAll(), true) { HorizontalAlignment = HorizontalAlignment.Right }; var foot = new Border { Background = Bg, Padding = new(12, 7), Child = all, IsVisible = false };
        void Count(CoreInfo? _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => foot.IsVisible = CoreStore.All.Count(c => c.HasUpdate && c.Downloading is null) > 1);
        var d = new DockPanel { Background = ListBg }; d.AttachedToVisualTree += (_, _) => { CoreStore.Changed += Count; Count(null); }; d.DetachedFromVisualTree += (_, _) => CoreStore.Changed -= Count;
        d.Children.Add(head.Dock(Avalonia.Controls.Dock.Top)); d.Children.Add(foot.Dock(Avalonia.Controls.Dock.Bottom)); d.Children.Add(Kit.Scroll(rows)); return d;
    }

    public static Control BiosPane(Window w)
    {
        var rows = new StackPanel(); var scroll = Kit.Scroll(rows); var d = new DockPanel { Background = ListBg };
        var guide = L.T("User guide on BIOS files"); var parts = L.T("In order to emulate some systems, BIOS files are needed due to increasing complexity of the hardware and software of modern gaming consoles. Please read our %@ for more information.").Split("%@"); var t = T.Block("", 12); t.Text = null; t.Inlines!.Add(new Avalonia.Controls.Documents.Run(parts[0])); t.Inlines.Add(new Avalonia.Controls.Documents.Run(guide) { Foreground = C.B(0x6CB6FF) }); if (parts.Length > 1) t.Inlines.Add(new Avalonia.Controls.Documents.Run(parts[1] + " " + L.T("BIOS Drop Hint"))); t.Cursor = new Cursor(StandardCursorType.Hand); t.PointerPressed += (_, _) => App.OpenUrl(App.BiosGuide);
        d.Children.Add(new Border { Padding = new(14, 12), Background = Bg, BorderBrush = C.B(0x151515), BorderThickness = new(0, 0, 0, 1), Child = t }.Dock(Avalonia.Controls.Dock.Top)); d.Children.Add(scroll);
        void Fill()
        {
            rows.Children.Clear();
            foreach (var g in BiosFiles.All.GroupBy(b => b.System).Select(g => (S: Systems.Get("openemu.system." + g.Key), Files: g)).Where(x => x.S is not null).OrderBy(x => x.S!.Name))
            {
                rows.Children.Add(new Border { Background = C.B(0x343434), Height = 24, Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Margin = new(12, 0), Children = { new Image { Source = Img.Load(g.S!.IconPath)?.Bmp, Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = g.S.Name, FontFamily = T.Family, FontSize = 12, FontWeight = FontWeight.Bold, Foreground = C.Text, VerticalAlignment = VerticalAlignment.Center } } } });
                foreach (var b in g.Files)
                {
                    var ok = BiosFiles.Found(b); var r = new Grid { ColumnDefinitions = new("*,44"), Height = 46, Background = C.Clear }; var icon = new Image { Source = Img.Get(ok ? "bios_found" : "bios_missing").Bmp, Width = 24, Height = 24 }; Grid.SetColumn(icon, 1); r.Children.Add(icon);
                    var size = b.Size >= 1 << 20 ? $"{b.Size >> 20} MB" : b.Size >= 1024 ? $"{b.Size >> 10} KB" : $"{b.Size} bytes"; var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Margin = new(12, 0), Children = { Cell(b.Description, 12.5, FontWeight.Medium, ok ? C.Text : C.B(0xA8A8A8)), Cell($"{b.File} ({size})", 11, FontWeight.Normal, C.Dim) } }; ToolTip.SetTip(s, "MD5: " + b.Md5); r.Children.Add(s); rows.Children.Add(r);
                    r.PointerPressed += (_, e) => { if (e.GetCurrentPoint(r).Properties.IsRightButtonPressed) M.Show(r, new[] { M.Item(L.T("Delete"), () => BiosFiles.Delete(b), BiosFiles.Found(b)) }, e.GetPosition(r)); };
                }
            }
        }
        Fill(); void H() => Avalonia.Threading.Dispatcher.UIThread.Post(Fill); d.AttachedToVisualTree += (_, _) => BiosFiles.Changed += H; d.DetachedFromVisualTree += (_, _) => BiosFiles.Changed -= H;
        DragDrop.SetAllowDrop(d, true); d.AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None); d.AddHandler(DragDrop.DropEvent, (_, e) => { foreach (var f in DragItems.Files(e)) { if (File.Exists(f)) BiosFiles.TryInstall(f); else if (Directory.Exists(f)) foreach (var x in Directory.EnumerateFiles(f, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })) BiosFiles.TryInstall(x); } }); return d;
    }

    /// <summary>Görünüm: macOS'ta gizli ayarlarda duran seçimler (PrefDebugController.swift: Appearance) ile araç çubuğu ve Touch Bar.</summary>
    public static Control AppearancePane(PreferencesWindow w)
    {
        static string D(string k) => L.T(k, "Debug"); var g = Form(200);
        PopupButton Pop(string key, int def, Action? then, params (string Label, int Value)[] opts) { PopupButton? p = null; p = new PopupButton(() => opts.Select(o => (Control)M.Item(D(o.Label), () => { if (Settings.Get(key, def) == o.Value) return; Settings.Set(key, o.Value); p!.Set(D(o.Label)); then?.Invoke(); }, check: Settings.Get(key, def) == o.Value))) { Width = 190 }; p.Set(D(opts.First(o => o.Value == Settings.Get(key, def)).Label)); return p; }
        Row(g, L.T("Application:"), Pop(Look.AppKey, Look.Dark, () => _ = App.OfferRestart(w), ("System", Look.System_), ("Dark (default)", Look.Dark), ("Light", Look.LightValue)));
        Row(g, L.T("Controls Page:"), Pop(Look.ControlsKey, Look.Wood, null, ("Wood", Look.Wood), ("Vibrant", Look.Vibrant), ("Vibrant Wood", Look.WoodVibrant)), 10);
        Row(g, L.T("Game Control Bar:"), Pop(Look.HudKey, 0, null, ("Vibrant", 0), ("Dark", 1)), 10);
        var hex = Kit.PlainText(12); hex.Text = Settings.Get("gameViewBackgroundColor", "#000000"); hex.MaxLength = 9; var swatch = new Border { Width = 24, Height = 20, BorderBrush = C.B(0x777777), BorderThickness = new(1), CornerRadius = new(3) };
        void Paint() { if (Color.TryParse(hex.Text, out var c)) { swatch.Background = new SolidColorBrush(c); Settings.Set("gameViewBackgroundColor", hex.Text!); } } Paint(); hex.TextChanged += (_, _) => Paint(); Row(g, D("Game View Background color:"), new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { swatch, new Border { Child = hex, Width = 84, Height = 20, Background = ListBg, BorderBrush = C.B(0x555555), BorderThickness = new(1), CornerRadius = new(3), Padding = new(5, 0) } } }, 10);
        Row(g, L.T("Toolbar:"), new MacButton(L.T("Customize Toolbar…"), App.CustomizeToolbar), 14); Row(g, "Touch Bar:", new MacCheck(L.T("Touch Bar Check"), TouchBar.Enabled, v => TouchBar.Enabled = v), 12);
        Row(g, "", new MacCheck(L.T("Animate Interface"), Motion.Enabled, v => Motion.Enabled = v), 10); return new Panel { Background = Bg, Children = { g } };
    }

    /// <summary>Gelişmiş ayarlar (PrefDebugController.swift, macOS'ta gizli). Yalnızca bu sürümde karşılığı olan satırlar gösterilir.</summary>
    public static Control SecretsPane(Window w)
    {
        static string D(string k) => L.T(k, "Debug"); var g = new Grid { ColumnDefinitions = new("190,*"), Margin = new(20, 16) }; var first = true;
        void Put(Control? left, Control right, double top = 5) { var r = g.RowDefinitions.Count; g.RowDefinitions.Add(new(GridLength.Auto)); if (left is not null) { left.Margin = new(0, top + 1, 8, 0); left.VerticalAlignment = VerticalAlignment.Top; Grid.SetRow(left, r); g.Children.Add(left); } right.Margin = new(0, top, 0, 0); right.HorizontalAlignment = HorizontalAlignment.Left; Grid.SetRow(right, r); Grid.SetColumn(right, 1); g.Children.Add(right); }
        void Group(string t) { if (!first) { var r = g.RowDefinitions.Count; g.RowDefinitions.Add(new(GridLength.Auto)); var line = new Border { Height = 1, Background = C.B(0x4A4A4A), Margin = new(0, 12, 0, 6) }; Grid.SetRow(line, r); Grid.SetColumnSpan(line, 2); g.Children.Add(line); } first = false; Put(null, T.Block(D(t), 13, FontWeight.Bold), 2); }
        void Check(string key, string label, bool def = false) { var c = new MacCheck(D(label), Settings.Get(key, def), v => Settings.Set(key, v)); ToolTip.SetTip(c, L.T("Default Value: %@", "Debug").Replace("%@", D(def ? "Checked" : "Unchecked"))); Put(null, c); }
        void Pop<TV>(string label, string key, TV def, params (string Label, TV Value)[] opts) where TV : notnull { var cur = Settings.Get(key, def); PopupButton? p = null; p = new PopupButton(() => opts.Select(o => (Control)M.Item(D(o.Label), async () => { Settings.Set(key, o.Value); p!.Set(D(o.Label)); if (key == "region") await Alert.Info_(L.T("Restart App Hint"), "", w); }, check: Equals(o.Value, Settings.Get(key, def))))) { Width = 170 }; p.Set(D(opts.FirstOrDefault(o => Equals(o.Value, cur)).Label ?? opts[0].Label)); Put(T.Block(D(label), 13, FontWeight.Normal, null, TextAlignment.Right), p); }
        void Button(string label, Func<Task<int?>> act) => Put(null, new MacButton(D(label), async () => { int? n = null; try { n = await act(); } catch (Exception e) { await Alert.Info_(L.T("Error!"), e.Message, w); return; } Library.NotifyChanged(); if (n is { } k) await Alert.Info_(L.F("Cleaned", k), "", w); }));
        void Do(string label, Func<int> act) => Button(label, () => Task.FromResult<int?>(act())); void Run(string label, Action act) => Button(label, () => { act(); return Task.FromResult<int?>(null); });

        Group("General"); Check("setupAssistantFinished", "Setup Assistant has finished"); Pop("Region:", "region", "", ("Auto (region)", ""), ("North America", "NorthAmerica"), ("Japan", "Japan"), ("Europe", "Europe"));
        Group("Library Window"); Check("displayGameTitle", "Show game titles instead of rom names", true); Check("OEImportManualSystems", "Manually choose system on import"); Check("OEDBSavedGamesMediaShowsAutoSaves", "Show autosave states in save state category", true); Check("OEDBSavedGamesMediaShowsQuickSaves", "Show quicksave states in save state category", true); Run("Reset main window size", () => App.MainWin?.ResetSize()); Run("Toggle game scanner view", () => { Scanner.Pinned = !Scanner.Pinned; App.MainWin?.Library_.Side.UpdateScanner(); });
        Group("HUD Bar / Gameplay"); Check("OEShowNotifications", "Show notifications during gameplay", true); Check("UseQuickSaveSlots", "Use quicksave slots"); Check("HUDBarShowQuicksaveState", "Show quicksave in menu"); Check("HUDBarShowAutosaveState", "Show autosave in menu"); Check("HUDBarShowAudioOutput", "Show audio output device in menu"); Check("takeNativeScreenshots", "Take screenshots in native size"); Check("disableScreenshotAspectRatioCorrection", "Disable aspect ratio correction in screenshots"); Check("OEPopoutGameWindowTreatScaleFactorAsPixels", "Change scale menu unit from points to pixels");
        Group("Controls Setup"); Check("controlsButtonHighlightRollsOver", "Select first field after setting the last"); var num = T.Block(Settings.AdcThreshold.ToString("0.00"), 12); var slider = new MacSlider(0.01, 0.99, 0.01, Settings.AdcThreshold) { Width = 140 }; slider.Changed += v => { num.Text = v.ToString("0.00"); Settings.Set("OESystemResponderADCThreshold", v); }; Put(T.Block(D("Threshold for analog controls bound to buttons:"), 13, FontWeight.Normal, null, TextAlignment.Right), new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { slider, num } });
        Group("Save States"); Do("Cleanup autosave state", Library.RemoveAutoSaves); Do("Cleanup Save States", Library.RemoveBroken);
        Group("OpenVGDB"); Button("Update OpenVGDB", async () => { await GameInfo.ForceUpdate(); return null; });
        Group("Database Actions"); void Fetch(IEnumerable<Game> gs) { foreach (var x in gs.ToList()) GameInfo.Request(x); } Run("Download missing artwork…", () => Fetch(Library.Games.Where(x => x.Box is null))); Run("Sync games without artwork", () => Fetch(Library.Games.Where(x => x.Box is null || x.Title is null))); Do("Remove untracked artwork files", Library.RemoveUntrackedArtwork); Run("Cancel cover sync for all games", () => { foreach (var x in Library.Games) GameInfo.Cancel(x); });
        Button("Remove duplicated roms", async () => await Alert.Confirm(D("Remove duplicated roms"), L.T("Only files in the OpenEmu Library folder will be moved to the Trash."), L.T("Delete Games"), w) ? Library.RemoveDuplicates() : null);
        return new Panel { Background = Bg, Children = { Kit.Scroll(g) } };
    }
}

/// <summary>"OpenEmu Hakkında" penceresi.</summary>
public sealed class AboutWindow : AppWindow
{
    public AboutWindow() : base(false)
    {
        Width = 400; Height = 463; WindowStartupLocation = WindowStartupLocation.CenterScreen; Title = L.T("About OpenEmu", "MainMenu"); var bg = Img.Get("about_background"); var c = new Canvas { Children = { new Image { Source = bg.Bmp, Width = 400, Height = 463, Stretch = Stretch.Fill } } }; c.Children.Add(new TrafficLights(this, false, false).At(8, 8));
        c.Children.Add(T.Block(L.T("Version") + $" {Updates.Current} · Windows & Linux", 12, FontWeight.Normal, Dk.B(0xC0C0C0), TextAlignment.Center).At(0, 200, 400));
        void Link(string text, string url, double y, double size) { var t = T.Block(text, size, FontWeight.Medium, Dk.B(0x6CB6FF), TextAlignment.Center); t.Cursor = new Cursor(StandardCursorType.Hand); t.PointerPressed += (_, e) => { e.Handled = true; App.OpenUrl(url); }; c.Children.Add(t.At(60, y, 280)); }
        var s = T.Block(L.T("About Thanks"), 12, FontWeight.Normal, Dk.B(0xD8D8D8), TextAlignment.Center); c.Children.Add(s.At(20, 240, 360)); Link("github.com/OpenEmu", "https://github.com/OpenEmu", 346, 12);
        c.Children.Add(new Border { Height = 1, Background = Dk.B(0xFFFFFF, 0.16) }.At(120, 374, 160)); c.Children.Add(T.Block(L.T("Unofficial Port"), 11.5, FontWeight.Normal, Dk.B(0xD8D8D8), TextAlignment.Center).At(30, 384, 340)); Link("github.com/anilaras/openemu-desktop", App.Repo, 432, 12); DragHandle(c); Body = c; KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }
}
