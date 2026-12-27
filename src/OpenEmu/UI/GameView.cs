using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using OpenEmu.Core;
using OpenEmu.Emulation;
using OpenEmu.Input;
using SkiaSharp;

namespace OpenEmu.UI;

/// <summary>Oyun alanı: görüntü, HUD çubuğu, bildirimler ve klavye/fare girdisi. Hem ayrı pencerede hem ana pencerede kullanılır.</summary>
public sealed class GameView : Panel
{
    public GameSession Session { get; }
    public readonly GameScreen Screen; internal readonly Hud _hud; readonly NoticeIcon _notice = new(); readonly DispatcherTimer _hide; bool _autoPaused, _closing; Window? _win; int _modal; Popup? _popup; ShaderWindow? _shaderWin;
    readonly HashSet<int> _down = new();

    public GameView(GameSession s)
    {
        Session = s; Focusable = true; FocusAdorner = null; Background = Brushes.Black; Screen = new GameScreen(s) { Fixed = () => IsFull && _win is GameWindow g ? g.FullSize : null }; _hud = new Hud(this) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 0, 19) }; Children.Add(Screen); Children.Add(_notice); Children.Add(_hud);
        AutomationProperties.SetName(this, s.Game.Name); _hide = new(TimeSpan.FromSeconds(1.5), DispatcherPriority.Background, (_, _) => { if (_hud.IsPointerOver || _hud.Busy) return; _hide!.Stop(); HideHud(); Cursor = new Cursor(StandardCursorType.None); }); _hide.Stop();
        _tip = new Border { Background = Dk.B(0, 0.7), CornerRadius = new(6), Padding = new(12, 6), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 14, 0, 0), IsHitTestVisible = false, Opacity = 0, Transitions = new() { new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromSeconds(0.3) } }, Child = T.Block(L.T("Mouse Captured"), 13, FontWeight.Medium, Dk.White) }; Children.Add(_tip);
        s.StateChanged += () => { if (s.Paused) ReleaseMouse(); }; Screen.SizeChanged += (_, _) => Recenter();
        s.StateChanged += _hud.InvalidateVisual; s.Notify += _notice.Show; s.SpecialKey += OnSpecial; s.Ended += OnEnded; SizeChanged += (_, _) => PlaceHud(); ShowHud();
    }

    // ---- Fare kilidi (DOS, Amiga) ----
    readonly Border _tip; int _tipNo; static bool ClickLocks { get => Settings.Get("captureMouse", true); set => Settings.Set("captureMouse", value); }
    ((int X, int Y) Center, int Slack) Middle() { var r = Screen.Picture; var p = Screen.PointToScreen(r.Center); return ((p.X, p.Y), (int)(Math.Min(r.Width, r.Height) * (_win?.RenderScaling ?? 1) / 4)); }
    void Recenter() { if (MouseLock.Active && _win is not null && Screen.Picture.Width >= 1) { var (c, s) = Middle(); MouseLock.Move(c, s); } }
    void WinMoved(object? s, PixelPointEventArgs e) => Recenter();
    /// <summary>İmleci gizleyip oyuna kilitler; Ctrl+F10, duraklatma ya da pencere değiştirme bırakır.</summary>
    internal async void CaptureMouse()
    {
        if (!Session.System.UsesMouse || Session.Paused || Session.Closed || _win is not { IsActive: true } || Screen.Picture.Width < 1 || MouseLock.Active) return;
        var (c, slack) = Middle(); if (!MouseLock.Start(OperatingSystem.IsWindows() ? _win.TryGetPlatformHandle()?.Handle ?? 0 : 0, c, slack)) return;
        _hide.Stop(); HideHud(); Cursor = new Cursor(StandardCursorType.None); _tip.Opacity = 1; var n = ++_tipNo; await Task.Delay(2500); if (n == _tipNo) _tip.Opacity = 0;
    }
    internal void ReleaseMouse(bool restore = true) { if (!MouseLock.Active) return; MouseLock.Stop(restore); _tipNo++; _tip.Opacity = 0; ShowHud(); }

    // ---- Pencere ilişkisi ----
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e); _win = TopLevel.GetTopLevel(this) as Window; if (_win is null) return; _win.Activated += Activated; _win.Deactivated += Deactivated; _win.PositionChanged += WinMoved; EmuThread.PadLost += PadLost; EmuThread.PadBatteryLow += PadBattery;
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); EmuThread.PadLost -= PadLost; EmuThread.PadBatteryLow -= PadBattery; ReleaseMouse(false); if (_popup is not null) _popup.IsOpen = false; if (_win is { } w) { w.Activated -= Activated; w.Deactivated -= Deactivated; w.PositionChanged -= WinMoved; } _win = null; }
    void Activated(object? s, EventArgs e) { Session.SetFocused(true); if (_autoPaused) { _autoPaused = false; Session.SetPaused(false); } Focus(); ShowHud(); }
    void Deactivated(object? s, EventArgs e) { ReleaseMouse(false); _down.Clear(); Session.SetFocused(false); if (Settings.BackgroundPause && !Session.Paused && !Session.Closed && _shaderWin is not { IsActive: true }) { _autoPaused = true; Session.SetPaused(true); } }
    public void Raise() { _win?.Activate(); Focus(); }
    public bool Embedded => _win is MainWindow;

    void OnEnded() { ReleaseMouse(); _shaderWin?.Close(); if (_win is MainWindow m) m.Unembed(); else if (_win is GameWindow g) g.ForceClose(); }

    public async Task RequestClose()
    {
        if (_closing || Session.Closed) return; _closing = true;
        try { if (await Ask(() => Alert.Confirm(L.T("Are you sure you want to quit the game?"), "", L.T("Quit"), _win, "quitGame"))) await Session.Close(true); } finally { _closing = false; }
    }
    public Task CloseNow() => Session.Close(true);

    /// <summary>Oyunu ana pencereden ayrı pencereye taşır (Undock Game Window).</summary>
    public void Undock() { if (_win is not MainWindow m) return; if (IsFull) ToggleFullScreen(); m.Unembed(); new GameWindow(this).Show(); Dispatcher.UIThread.Post(() => { Session.SetPaused(false); Focus(); }, DispatcherPriority.Background); }

    // ---- Kol koptu / pili azaldı (OEGameDocument.deviceDidDisconnect, didReceiveLowBatteryWarning) ----
    readonly Queue<(string Title, string Text)> _padAlerts = new(); bool _padAlertOpen;
    void PadLost(PadInfo p) => PadAlert("Device Disconnected", "Device number %lu, %@, has disconnected.", p);
    void PadBattery(PadInfo p) => PadAlert("Low Controller Battery", "The battery in device number %lu, %@, is low. Please charge or replace the battery.", p);
    void PadAlert(string title, string text, PadInfo p) => Dispatcher.UIThread.Post(async () =>
    {
        if (Session.Closed || _win is null) return; _padAlerts.Enqueue((L.T(title), L.F(text, p.Player, p.Name))); if (_padAlertOpen) return; _padAlertOpen = true;
        try { await Ask(async () => { while (!Session.Closed && _padAlerts.TryDequeue(out var a)) await new Alert { Message = a.Title, Info = a.Text, Ok = L.T("Resume") }.Ask(_win); return 0; }); }
        catch (Exception e) { Log.Write($"kol uyarısı: {e.Message}"); } finally { _padAlertOpen = false; }
    });

    /// <summary>Uyarı açıkken oyunu duraklatır, sonra önceki durumuna döndürür.</summary>
    async Task<TR> Ask<TR>(Func<Task<TR>> f)
    {
        var was = Session.Paused && !_autoPaused; _modal++; Session.SetPaused(true); try { return await f(); } finally { _modal--; _autoPaused = false; if (!was && !Session.Closed) Session.SetPaused(false); Focus(); }
    }

    // ---- Girdi ----
    protected override void OnKeyDown(KeyEventArgs e)
    {
        e.Handled = true; var shift = (e.KeyModifiers & KeyModifiers.Shift) != 0; var pc = Session.System.IsComputer; // DOS, Amiga…: Ctrl oyuna aittir, kısayollar Ctrl+Shift ister
        // Kısayollar orijinal ana menüyle aynıdır (⌘ yerine Ctrl).
        if (e.Cmd() && (e.KeyModifiers & KeyModifiers.Alt) == 0 && (!pc || shift)) switch (e.Key)
        {
            case Key.S: Quick(0, false); return; case Key.L: Quick(0, true); return; case Key.T: _ = Shoot(shift && !pc); return; case Key.P: TogglePause(); return; case Key.H when shift: ToggleHud(); return;
            case Key.W: _ = RequestClose(); return; case Key.M: if (_win is { } w) w.WindowState = WindowState.Minimized; return; case Key.OemPlus or Key.Add: Session.SetVolume(Settings.Volume + 0.1); ShowHud(); return; case Key.OemMinus or Key.Subtract: Session.SetVolume(Settings.Volume - 0.1); ShowHud(); return;
            case Key.OemComma: App.ShowPreferences(); return; case >= Key.D1 and <= Key.D9 when Settings.QuickSlots: Quick(e.Key - Key.D0, shift && !pc); return;
        }
        if (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Control && Session.System.UsesMouse) { if (MouseLock.Active) ReleaseMouse(); else CaptureMouse(); return; }
        if (e.Key == Key.F11 || e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Alt) { ToggleFullScreen(); return; }
        if (e.Key == Key.Escape && !pc && _win?.WindowState == WindowState.FullScreen) { ToggleFullScreen(); return; }
        var u = Hid.Usage(e.PhysicalKey); if (u != 0 && _down.Add(u)) EmuThread.SetKey(u, true);
    }
    protected override void OnKeyUp(KeyEventArgs e) { var u = Hid.Usage(e.PhysicalKey); if (u != 0) { _down.Remove(u); EmuThread.SetKey(u, false); } e.Handled = true; }
    protected override void OnLostFocus(RoutedEventArgs e) { ReleaseMouse(false); _down.Clear(); EmuThread.ReleaseKeys(); }

    Point _last;
    protected override void OnPointerMoved(PointerEventArgs e) { if (MouseLock.Active) { Pointer_(e); return; } var p = e.GetPosition(this); if (p != _last) { _last = p; ShowHud(); } Pointer_(e); }
    protected override void OnPointerPressed(PointerPressedEventArgs e) { Focus(); if (e.Handled) return;
        // Kilitleyen tıklama oyuna gitmez.
        if (!MouseLock.Active && ClickLocks && Session.System.UsesMouse && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && Screen.Picture.Contains(e.GetPosition(Screen))) { CaptureMouse(); if (MouseLock.Active) return; }
        Pointer_(e); if (e.ClickCount == 2 && Session.System is { IsComputer: false, ShortId: not ("nds" or "3ds" or "wii") }) ToggleFullScreen(); }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) => Pointer_(e);
    protected override void OnPointerExited(PointerEventArgs e) { if (!_hud.Busy) { _hide.Stop(); _hide.Interval = TimeSpan.FromSeconds(_popup is { IsOpen: true } ? 1.5 : 0.5); _hide.Start(); } }
    void Pointer_(PointerEventArgs e) { var r = Screen.Picture; if (r.Width < 1) return; var p = e.GetCurrentPoint(Screen); Session.Pointer((p.Position.X - r.X) / r.Width, (p.Position.Y - r.Y) / r.Height, p.Properties.IsLeftButtonPressed && (MouseLock.Active || r.Contains(p.Position) && !_hud.IsPointerOver), p.Properties.IsRightButtonPressed); }

    // ---- HUD ----
    /// <summary>"Always Hide HUD" seçiliyse çubuk hiç görünmez.</summary>
    public bool HudHidden { get; private set; }
    public void ToggleHud() { HudHidden = !HudHidden; if (HudHidden) HideHud(); else ShowHud(); }
    void HideHud() { _hud.Opacity = 0; _hud.IsHitTestVisible = false; if (_popup is { IsOpen: true } p) DispatcherTimer.RunOnce(() => { if (_hud.Opacity == 0) p.IsOpen = false; }, TimeSpan.FromSeconds(0.3)); }
    public void ShowHud()
    {
        if (MouseLock.Active) return; Cursor = Cursor.Default; _hide.Stop(); _hide.Interval = TimeSpan.FromSeconds(1.5); _hide.Start(); if (HudHidden) return;
        if (_popup is not null && _hud.Parent == _popup && !_popup.IsOpen && _win is { IsVisible: true, WindowState: not WindowState.Minimized }) _popup.IsOpen = true; _hud.Opacity = 1; _hud.IsHitTestVisible = true;
    }
    /// <summary>Çubuk pencereye sığmıyorsa pencerenin altına ayrı bir yüzeyde konur (GameControlsBar.repositionOnGameWindow).</summary>
    void PlaceHud()
    {
        _hud.ResetOffset(); var narrow = Bounds.Width is > 0 and < Hud.W && _win is GameWindow && !IsFull;
        if (narrow == (_hud.Parent is Popup)) return;
        if (narrow)
        {
            Children.Remove(_hud); _hud.Margin = default; _popup ??= new Popup { PlacementTarget = this, Placement = PlacementMode.Bottom, VerticalOffset = 19, IsLightDismissEnabled = false, WindowManagerAddShadowHint = false }; if (_popup.Parent is null) Children.Add(_popup); _popup.Child = _hud; ShowHud();
        }
        else { _popup!.IsOpen = false; _popup.Child = null; _hud.Margin = new(0, 0, 0, 19); Children.Add(_hud); }
    }

    void OnSpecial(string k) { switch (k) { case SpecialKeys.Reset: Restart(); break; case SpecialKeys.FullScreen: ToggleFullScreen(); break; case SpecialKeys.Save: SaveAs(); break; case SpecialKeys.Screenshot: _ = Shoot(false); break; case SpecialKeys.NextMode: CycleMode(1); break; case SpecialKeys.LastMode: CycleMode(-1); break; } }

    /// <summary>Çekirdeğin görüntü kipleri (macOS'taki "Display Modes"): palet, renk düzeltme, ekran yerleşimi… İlk sıradaki kısayolla değişir.</summary>
    static readonly Dictionary<string, string[]> ModeKeys = new()
    {
        ["nestopia"] = new[] { "nestopia_palette", "nestopia_nospritelimit" }, ["fceumm"] = new[] { "fceumm_palette", "fceumm_nospritelimit" }, ["gambatte"] = new[] { "gambatte_gb_colorization", "gambatte_gb_internal_palette", "gambatte_gbc_color_correction" },
        ["bsnes"] = new[] { "bsnes_blur_emulation", "bsnes_mode7_scale", "bsnes_ppu_no_sprite_limit" }, ["mednafen_vb"] = new[] { "vb_color_mode", "vb_3dmode" }, ["stella"] = new[] { "stella_console", "stella_palette" }, ["vice_x64"] = new[] { "vice_c64_model" },
        ["desmume"] = new[] { "desmume_screens_layout", "desmume_screens_gap" }, ["melondsds"] = new[] { "melonds_screen_layout1", "melonds_screen_gap" }, ["genesis_plus_gx"] = new[] { "genesis_plus_gx_lcd_filter" }, ["mgba"] = new[] { "mgba_gb_colors" },
    };
    List<CoreOption> Modes()
    {
        var c = Session.CoreInfo.Id; if (c == "genesis_plus_gx" && Session.System.ShortId != "gg" || c == "mgba" && Session.System.ShortId != "gb" || !ModeKeys.TryGetValue(c, out var keys)) return new();
        return keys.Select(k => Session.Options.FirstOrDefault(o => o.Key == k)).OfType<CoreOption>().Where(o => o.Values.Length > 1).ToList();
    }
    internal void CycleMode(int step) { if (Modes().FirstOrDefault() is not { } o) return; var n = o.Values.Length; Session.SetOption(o.Key, o.Values[((Array.IndexOf(o.Values, o.Value) + step) % n + n) % n]); }

    // ---- Eylemler ----
    public void Quick(int slot, bool load) { if (load) Session.QuickLoad(slot); else Session.QuickSave(slot); }
    /// <summary>Ekran görüntüsü varsayılan olarak filtre uygulanmış hâliyle alınır; native: çekirdeğin kendi karesi.</summary>
    public async Task Shoot(bool native) { var png = native || Settings.NativeShots ? null : await Screen.Capture(); if (!Session.Closed) Session.TakeScreenshot(png); }
    public void TogglePause() { _autoPaused = false; Session.SetPaused(!Session.Paused); }
    public async void Restart() { if (await Ask(() => Alert.Confirm(L.T("Are you sure you want to restart the game?"), "", L.T("Restart"), _win, "resetGame"))) Session.Reset(); }
    public void ToggleFullScreen() { if (_win is null) return; var on = _win.WindowState != WindowState.FullScreen; _win.WindowState = on ? WindowState.FullScreen : WindowState.Normal; AdaptiveSync.FullScreen(_win, on); if (_win is MainWindow m) m.SetChrome(!on); else if (_win is GameWindow g) g.SetChrome(!on); PlaceHud(); ShowHud(); _hud.InvalidateVisual(); }
    public bool IsFull => _win?.WindowState == WindowState.FullScreen;
    public void ConfigureShader() { if (_shaderWin is not null) { _shaderWin.Activate(); return; } _shaderWin = new ShaderWindow(Session.System); _shaderWin.Closed += (_, _) => { _shaderWin = null; if (!Session.Closed) Raise(); }; if (_win is not null) _shaderWin.Show(_win); else _shaderWin.Show(); }

    public async void SaveAs()
    {
        var n = Library.States.Count(s => s.GameId == Session.Game.Id && !s.IsSpecial) + 1; var name = L.F("Save-Game-%ld %@", n, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        var a = new Alert { InputLabel = L.T("Save As:"), InputText = name, InputLimit = 40, Ok = L.T("Save Game"), Cancel = L.T("Cancel"), SuppressKey = "saveGame", Suppress = L.T("Do not ask me again") };
        await Ask(async () => { if (await a.Ask(_win) != 1) return 0; try { if (await Session.Save(a.Text.Length > 0 ? a.Text : name) is null && !Session.Lost) await Alert.Info_(L.T("Error!"), Session.CoreInfo.Name, _win); } catch (Exception e) { await Alert.Info_(L.T("Error!"), e.Message, _win); } return 0; });
    }
    public async Task LoadState(SaveState s)
    {
        if (s.CoreId != Session.CoreInfo.Id && CoreStore.Get(s.CoreId) is { } other)
        {
            if (!await Ask(() => Alert.Confirm(L.T("This save state was created with a different core. Do you want to switch to that core now?"), "", L.T("Change Core"), _win, "switchCore"))) return;
            if (!other.Installed && !await Games.Install(other, L.F("To launch the save state %@ you will need to install the '%@' Core", s.DisplayName, other.Name), _win)) return;
            var g = Session.Game; await Session.Close(false); await Games.Play(g, s, other); return;
        }
        try { if (!await Session.Load(s) && !Session.Lost) await Alert.Info_(L.T("Error!"), s.DisplayName, _win); } catch (Exception e) { await Alert.Info_(L.T("Error!"), e.Message, _win); }
    }
    async void DeleteState(SaveState s) { if (await Ask(() => Alert.Confirm(L.F("Are you sure you want to delete the save state called '%@' from your OpenEmu library?", s.DisplayName), "", L.T("Delete Save State"), _win, "deleteState"))) { Library.DeleteState(s); Library.NotifyChanged(); } }

    /// <summary>Kayıt menüsü: Alt basılıyken "Load" başlığı "Delete" olur ve seçilen kayıt silinir (GameControlsBar.saveMenu).</summary>
    internal IEnumerable<Control> SaveMenu()
    {
        yield return M.Item(L.T("Save Current Game…"), SaveAs); var g = Session.Game; var list = Library.StatesFor(g).Where(s => !s.IsSpecial).ToList();
        if (Settings.QuickInMenu && !Settings.QuickSlots && Library.Special(g, SaveState.QuickName) is { } q) list.Insert(0, q); if (Settings.AutoInMenu && Library.Special(g, SaveState.AutoName) is { } auto) list.Insert(0, auto);
        var slots = Settings.QuickInMenu && Settings.QuickSlots; if (list.Count == 0 && !slots) yield break;
        yield return M.Sep; foreach (var i in M.Alternate(M.Item(L.T("Load"), null, false), M.Item(L.T("Delete"), null, false))) yield return i;
        if (slots) yield return M.Sub(L.T("Quick Load"), Enumerable.Range(1, 9).Select(n => M.Item(L.F("Slot %ld", n), () => Quick(n, true), Library.Special(g, SaveState.Quick(n)) is not null)));
        foreach (var s in list) foreach (var i in M.Alternate(M.Item("   " + s.DisplayName, () => _ = LoadState(s)), M.Item("   " + s.DisplayName, () => DeleteState(s)))) yield return i;
    }

    internal IEnumerable<Control> OptionsMenu(List<(uint Id, string Name)> audio)
    {
        var s = Session; yield return M.Item(L.T("Edit Game Controls…"), () => App.ShowPreferences(PrefTab.Controls, s.System));
        var ch = new List<Control> { M.Item(L.T("Add Cheat…"), AddCheat) }; if (s.Cheats.Count > 0) ch.Add(M.Sep); ch.AddRange(s.Cheats.Select(c => M.Item(c.Name, () => { c.Enabled = !c.Enabled; s.ApplyCheats(); }, check: c.Enabled))); yield return M.Sub(L.T("Select Cheat"), ch);
        var cores = CoreStore.For(s.System).Where(c => c.Installed).OrderBy(c => c.Name).ToList(); if (cores.Count > 1) yield return M.Sub(L.T("Select Core"), cores.Select(c => M.Item(c.Name, () => SwitchCore(c), check: c == s.CoreInfo)));
        if (s.TakesDisks && s.System.IsComputer) yield return M.Item(L.T("Insert Cart/Disk/Tape…"), InsertDisk);
        if (s.DiskCount > 1)
        {
            // Adlarda numara varsa menü onu izler: liste, açılan diskle başlayabilir.
            var no = s.Disks.Select(DiskSets.Number).ToList(); var named = no.All(n => n > 0) && no.Distinct().Count() == no.Count;
            var disks = Enumerable.Range(0, s.DiskCount).OrderBy(i => named ? no[i] : i).Select(i => (Control)M.Item(L.F("Disc %u", named ? no[i] : i + 1) + (s.DiskCount > 1 && s.Disks[i].Length > 0 && s.System.IsComputer ? "   " + Shorten(s.Disks[i]) : ""), () => s.SetDisk(i), check: i == s.DiskIndex)).ToList();
            yield return M.Sub(L.T("Select Disc"), disks);
        }
        if (s.System.UsesMouse) yield return M.Item(L.T("Capture Mouse on Click"), () => ClickLocks = !ClickLocks, check: ClickLocks, keys: "Ctrl+F10");
        if (s.System.ShortId == "wii" && s.PortTypes.Count > 1)
        {
            var ir = s.Options.FirstOrDefault(o => o.Key == GameSession.WiiPointer)?.Value; var wii = s.PortTypes.Where(t => t.Id != 0).Select(t => (Control)M.Item(t.Name, () => s.SetWiiRemote(t.Id), check: t.Id == s.WiiRemote)).ToList();
            wii.Add(M.Sep); wii.Add(M.Item(L.T("Pointer: Mouse"), () => s.SetOption(GameSession.WiiPointer, "2"), check: ir == "2")); wii.Add(M.Item(L.T("Pointer: Right Stick"), () => s.SetOption(GameSession.WiiPointer, "1"), check: ir is "0" or "1")); yield return M.Sub(L.T("Select Wii Controller"), wii);
        }
        if (Modes() is { Count: > 0 } modes) { IEnumerable<Control> Values(CoreOption o) => o.Values.Select(v => M.Item(v, () => s.SetOption(o.Key, v), check: v == o.Value)); yield return M.Sub(L.T("Select Display Mode"), modes.Count == 1 ? Values(modes[0]) : modes.Select(o => (Control)M.Sub(o.Label, Values(o)))); }
        if (s.Options.Any(o => o.Values.Length > 1)) yield return M.Sub(L.T("Edit Core Options"), s.Options.Where(o => o.Values.Length > 1).Select(o => (Control)M.Sub(o.Label, o.Values.Select(v => M.Item(v, () => s.SetOption(o.Key, v), check: v == o.Value)))).Append(M.Sep).Append(M.Item(L.T("Restart required"), null, false)));
        var cur = Shaders.For(s.System).Name; yield return M.Sub(L.T("Select Shader"), new Control[] { M.Item(L.T("Configure Shader…"), ConfigureShader), M.Sep }.Concat(Filters.Names.Where(Filters.Available).Select(n => M.Item(n, () => Shaders.Select(s.System, n), check: n == cur))));
        yield return _win is GameWindow g ? M.Sub(L.T("Select Scale"), g.ScaleMenu()) : M.Item(L.T("Select Scale"), null, false);
        if (!Settings.AudioInMenu) yield break; var dev = Settings.Get("audioOutput", "");
        yield return M.Sub(L.T("Select Audio Output Device"), audio.Select(d => (Control)M.Item(d.Name, () => { Settings.Set("audioOutput", d.Name); s.ReopenAudio(); }, check: d.Name == dev)).Prepend(M.Sep).Prepend(M.Item(L.T("System Default"), () => { Settings.Set("audioOutput", ""); s.ReopenAudio(); }, check: dev.Length == 0)));
    }
    /// <summary>Uzun disk adlarında ayırt edici olan son kısım kalır: "Monkey Isl…(Disk 2 of 11)".</summary>
    static string Shorten(string s) => s.Length <= 44 ? s : s[..16].TrimEnd() + "…" + s[^27..];
    async void InsertDisk()
    {
        if (_win is null) return; var ext = Session.System.Extensions.Where(e => e is not ("m3u" or "exe" or "com" or "bat" or "conf")).ToHashSet();
        var f = await Ask(() => Games.Pick(_win, false, ext)); if (f.Count == 0 || Session.Closed) return;
        try { var disk = await Task.Run(() => ArchiveFile.ForDrive(Path.GetFullPath(f[0]), ext)); if (!Session.Closed) Session.InsertDisk(disk); }
        catch (Exception e) { Log.Write($"disk arşivi: {e.Message}"); if (_win is not null) await Alert.Info_(L.T("Unreadable"), $"{Path.GetFileName(f[0])}\n{e.Message}", _win); }
    }
    async void SwitchCore(CoreInfo c)
    {
        if (c == Session.CoreInfo || !await Ask(() => Alert.Confirm(L.T("If you change the core you current progress will be lost and save states will not work anymore."), "", L.T("Change Core"), _win, "switchCore"))) return;
        var g = Session.Game; await Session.Close(false); await Games.Play(g, null, c, fresh: true);
    }
    async void AddCheat()
    {
        var a = new Alert { Input2Label = L.T("Title:"), Input2Placeholder = L.T("Cheat Description"), InputLabel = L.T("Code:"), InputPlaceholder = L.T("Join multi-line cheats with '+' e.g. 000-000+111-111"), InputLimit = 1000, Ok = L.T("Add Cheat"), Cancel = L.T("Cancel"), Suppress = L.T("Enable now") };
        if (await Ask(() => a.Ask(_win)) != 1 || a.Text.Length == 0) return; var c = new Cheat { Name = a.Text2.Length > 0 ? a.Text2 : a.Text, Code = a.Text, Enabled = a.Suppressed }; Session.Cheats.Add(c); CheatDb.AddCustom(Session.Game, c); Session.ApplyCheats();
    }
}

/// <summary>Alttaki kontrol çubuğu (GameControlsBar / GameControlsBarView.swift): 442 pt geniş, sürüklenebilir, yarı saydam ya da koyu.</summary>
public sealed class Hud : Control
{
    public const double W = 442; enum B { None = -1, Power, Pause, Restart, Save, Options, VolDown, Slider, VolUp, Full }
    static readonly string[] Tips = { "Quit Game", "Pause Game", "Restart Game", "Create or Load Save State", "Options", "Mute Audio", "Change Volume", "Unmute Audio", "Toggle Fullscreen" };
    readonly GameView _v; B _down = B.None, _over = B.None; bool _menu, _dark; Point? _grab; readonly TranslateTransform _move = new(); public bool Busy => _menu || _down != B.None || _grab is not null;
    // Yerleşim GameControlsBarView kısıtlarından: soldan 10|51|14|32|0|32|15|32|8|32, sağdan 10|51|22|ses|3|70|3|ses.
    readonly Rect[] _hits; readonly double _cy;
    public Hud(GameView v)
    {
        _v = v; _dark = Settings.DarkHud; Width = W; Height = _dark ? 45 : 42; _cy = _dark ? 20.5 : 21; double up = Img.Get("hud_volume_up").W, dn = Img.Get("hud_volume_down").W, ux = 359 - up, sx = ux - 73, dx = sx - 3 - dn; Rect R(double x, double w, double h) => new(x, _cy - h / 2, w, h);
        _hits = new[] { R(10, 51, 22), R(75, 32, 32), R(107, 32, 32), R(154, 32, 32), R(194, 32, 32), R(dx - 2, dn + 3, 28), R(sx, 70, 28), R(ux - 1, up + 4, 28), R(381, 51, 22) };
        RenderTransform = _move; Transitions = new() { new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromSeconds(0.25) } }; AutomationProperties.SetName(this, L.T("Controls"));
    }
    B Hit(Point p) { for (var i = 0; i < _hits.Length; i++) if (_hits[i].Contains(p)) return (B)i; return B.None; }
    public void ResetOffset() { _move.X = _move.Y = 0; }

    public override void Render(DrawingContext c)
    {
        var all = new Rect(Bounds.Size); c.FillRectangle(Dk.Clear, all); var s = _v.Session;
        if (_dark) Img.Get("hud_bar").Nine(c, all, 15, 15, 0, 0); else { c.DrawRectangle(null, null, new RoundedRect(all, 8), BoxShadows.Parse("0 3 10 0 #80000000")); c.Custom(new Frost(all, Parent is Popup)); c.DrawRectangle(null, new Pen(Dk.B(0xFFFFFF, 0.16), 1), all.Deflate(0.5), 7.5, 7.5); }
        IBrush F(B b) => _down == b ? Dk.B(0x9A9A9A) : _over == b ? Dk.White : Dk.B(0xDCDCDC); void Icon(string n, B b) { var a = Img.Get(n); var r = _hits[(int)b]; a.Tint(c, Math.Round(r.Center.X - a.W / 2), Math.Round(_cy - a.H / 2), F(b)); }
        Img.Get(_down == B.Power ? "hud_button_red_pressed" : "hud_button_red").Draw(c, _hits[0].X, _hits[0].Y); Icon("hud_power", B.Power); Icon(s.Paused ? "hud_play" : "hud_pause", B.Pause); Icon("hud_restart", B.Restart); Icon("hud_save", B.Save); Icon("hud_options", B.Options); Icon("hud_volume_down", B.VolDown);
        var v = s.Muted ? 0 : Settings.Volume; var t = _hits[(int)B.Slider]; double x0 = t.X + 5, w = t.Width - 10, y = _cy; c.DrawRectangle(Dk.B(0x000000, 0.45), null, new Rect(x0, y - 1.7, w, 3.4), 1.7, 1.7); c.DrawRectangle(Dk.B(0xD0D0D0), null, new Rect(x0, y - 1.7, v * w, 3.4), 1.7, 1.7); c.DrawEllipse(Dk.V(0xE2E2E2, 0xAFAFAF), new Pen(Dk.B(0, 0.5), 0.8), new Point(x0 + v * w, y), 5.5, 5.5);
        Icon("hud_volume_up", B.VolUp); Img.Get(_down == B.Full ? "hud_button_black_pressed" : "hud_button_black").Draw(c, _hits[8].X, _hits[8].Y); Icon(_v.IsFull ? "hud_fullscreen_exit" : "hud_fullscreen_enter", B.Full);
    }
    void SetVol(double x) { var t = _hits[(int)B.Slider]; _v.Session.SetVolume((x - t.X - 5) / (t.Width - 10)); }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var p = e.GetPosition(this); if (_down == B.Slider) { SetVol(p.X); return; }
        if (_grab is { } g && Parent is Control par) { var q = e.GetPosition(par); _move.X = q.X - g.X; _move.Y = q.Y - g.Y; return; }
        var h = Hit(p); if (h == _over) return; _over = h; ToolTip.SetTip(this, h == B.None ? null : L.T(h == B.Pause && _v.Session.Paused ? "Resume Game" : Tips[(int)h])); InvalidateVisual();
    }
    protected override void OnPointerExited(PointerEventArgs e) { _over = B.None; InvalidateVisual(); }
    protected override async void OnPointerPressed(PointerPressedEventArgs e)
    {
        e.Handled = true; _down = Hit(e.GetPosition(this)); InvalidateVisual();
        // Boş yerinden tutulup taşınabilir (isMovableByWindowBackground).
        if (_down == B.None) { if (Parent is Control par and not Popup) { var q = e.GetPosition(par); _grab = new Point(q.X - _move.X, q.Y - _move.Y); } return; }
        if (_down == B.Slider) SetVol(e.GetPosition(this).X);
        else if (_down is B.Save or B.Options)
        {
            var opt = _down == B.Options; _down = B.None; _menu = true; var dev = opt && Settings.AudioInMenu ? await EmuThread.Ask(EmuThread.AudioDevices) : new(); var r = _hits[opt ? 4 : 3];
            var m = new ContextMenu { Placement = PlacementMode.Top, PlacementRect = r, PlacementTarget = this }; foreach (var i in opt ? _v.OptionsMenu(dev) : _v.SaveMenu()) m.Items.Add(i); M.Watch(m); M.Track(m, this); m.Closed += (_, _) => { _menu = false; _v.ShowHud(); _v.Focus(); }; m.Open(this);
        }
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        e.Handled = true; _grab = null; var d = _down; _down = B.None; InvalidateVisual(); if (d == B.None || d != Hit(e.GetPosition(this))) return;
        switch (d) { case B.Power: _ = _v.RequestClose(); break; case B.Pause: _v.TogglePause(); break; case B.Restart: _v.Restart(); break; case B.VolDown: _v.Session.SetMuted(true); break; case B.VolUp: _v.Session.SetMuted(false); break; case B.Full: _v.ToggleFullScreen(); break; }
    }

    /// <summary>Arkasındaki görüntüyü bulanıklaştıran koyu cam (NSVisualEffectView, hudWindow).</summary>
    sealed class Frost : ICustomDrawOperation
    {
        readonly bool _solid; public Rect Bounds { get; } public Frost(Rect r, bool solid) { Bounds = r; _solid = solid; }
        public void Dispose() { } public bool HitTest(Point p) => Bounds.Contains(p); public bool Equals(ICustomDrawOperation? o) => false;
        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) is not ISkiaSharpApiLeaseFeature f) return; using var l = f.Lease(); var c = l.SkCanvas; var r = new SKRect(0, 0, (float)Bounds.Width, (float)Bounds.Height);
            c.Save(); using var clip = new SKPath(); clip.AddRoundRect(r, 8, 8); c.ClipPath(clip, SKClipOperation.Intersect, true);
            if (!_solid && l.SkSurface is { } surf)
            {
                var dev = SKRectI.Round(c.TotalMatrix.MapRect(r)); using var snap = surf.Snapshot(dev);
                if (snap is not null) { using var blur = SKImageFilter.CreateBlur(18, 18, SKShaderTileMode.Clamp); using var p = new SKPaint { ImageFilter = blur, FilterQuality = SKFilterQuality.Low }; c.DrawImage(snap, r, p); }
            }
            using var tint = new SKPaint { Color = new SKColor(0x1E, 0x1E, 0x1E, (byte)(_solid ? 245 : 165)) }; c.DrawRect(r, tint); c.Restore();
        }
    }
}

/// <summary>Sol üstte beliren bildirim simgesi (OEGameLayerNotificationView.swift).</summary>
public sealed class NoticeIcon : Control
{
    Art? _a; DateTime _t; bool _hold, _fast, _rewind; readonly DispatcherTimer _timer;
    public NoticeIcon()
    {
        Width = Height = 28; HorizontalAlignment = HorizontalAlignment.Left; VerticalAlignment = VerticalAlignment.Top; Margin = new(60, 10, 0, 0); IsHitTestVisible = false; Opacity = 0;
        _timer = new(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => { if (_hold) return; var x = (DateTime.Now - _t).TotalSeconds / 1.75; Opacity = x < 0.15 ? x / 0.15 : x < 0.85 ? 1 : Math.Max(0, (1 - x) / 0.15); if (x >= 1) _timer!.Stop(); }); _timer.Stop();
    }
    public void Show(Notice n, bool on)
    {
        if (!Settings.ShowNotifications) return;
        if (n == Notice.FastForward) { _fast = on; if (_rewind) return; } // geri sarma + hızlı ileri = hızlı geri sarma
        if (n == Notice.Rewind) { _rewind = on; if (!on && _fast) (n, on) = (Notice.FastForward, true); }
        if (!on) { _hold = false; _t = DateTime.Now.AddSeconds(-1.49); _timer.Start(); return; }
        _a = Img.Get("hud_" + n.ToString().ToLowerInvariant() + "_notification"); _hold = n is Notice.FastForward or Notice.Rewind; _t = DateTime.Now; if (_hold) Opacity = 1; InvalidateVisual(); _timer.Start();
    }
    public override void Render(DrawingContext c) => _a?.Draw(c, 0, 0);
}

/// <summary>
/// Ayrı oyun penceresi (GameWindowController.swift): ilk açılışta ekrana sığan en büyük tam sayı ölçeği, sistem başına hatırlanan ölçek,
/// boyutlandırırken tam sayıya yapışma (Shift davranışı tersine çevirir) ve tam ekran için ayrı ölçek.
/// </summary>
public sealed class GameWindow : AppWindow
{
    const double Bar = 22; const int Fit = 0; readonly GameView _v; readonly Panel _bar; readonly TouchBar _touch; double Extra => Bar + (TouchBar.Enabled ? TouchBar.H : 0); bool _force, _started; readonly DispatcherTimer _snap; int _scale, _full; double _baseH; Size _expect;
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int k);
    string Key_(string n) => $"OEIntegralScale.{_v.Session.System.Id}.{n}";
    public GameWindow(GameView v)
    {
        _v = v; Title = v.Session.Game.Name; WindowStartupLocation = WindowStartupLocation.CenterScreen; Topmost = Settings.OnTop; MinWidth = 100; MinHeight = 100 + Bar; Background = Brushes.Black;
        var close = new IconButton(c => { c.DrawEllipse(Dk.B(0x8E8E8E), null, new Point(7, 7), 6, 6); var p = new Pen(Dk.B(0x1E1E1E), 1.4, lineCap: PenLineCap.Round); c.DrawLine(p, new Point(4.8, 4.8), new Point(9.2, 9.2)); c.DrawLine(p, new Point(9.2, 4.8), new Point(4.8, 9.2)); }, L.T("Quit Game"), _ => Close()) { Width = 14, Height = 14, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(5, 0, 0, 0) };
        var t = T.Block(Title, 13, FontWeight.Normal, Dk.B(0xDADADA), TextAlignment.Center); t.VerticalAlignment = VerticalAlignment.Center; t.TextTrimming = TextTrimming.CharacterEllipsis; t.TextWrapping = TextWrapping.NoWrap; t.Margin = new(26, 0); _bar = new Panel { Height = Bar, Background = Dk.V(0x2C2C2C, 0x1C1C1C), Children = { t, close } }; DragHandle(_bar);
        var d = new DockPanel(); d.Children.Add(_bar.Dock(Avalonia.Controls.Dock.Top)); _touch = new TouchBar(() => v) { IsVisible = TouchBar.Enabled }; d.Children.Add(_touch.Dock(Avalonia.Controls.Dock.Bottom)); d.Children.Add(v); Body = d;
        _full = Settings.Get(Key_("full"), Fit); _scale = Math.Min(Settings.Get(Key_("window"), Max), Max);
        if (_scale == Fit && Settings.Get(Key_("size"), "").Split('x') is [var sw, var sh] && double.TryParse(sw, System.Globalization.CultureInfo.InvariantCulture, out var w0) && double.TryParse(sh, System.Globalization.CultureInfo.InvariantCulture, out var h0)) { _baseH = Base.H; Put(w0, h0); } else SetScale(_scale == Fit ? Max : _scale);
        _snap = new(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Snap()); _snap.Stop();
        Opened += (_, _) => { if (Settings.FullScreen) v.ToggleFullScreen(); v.Focus(); Dispatcher.UIThread.Post(() => _started = true, DispatcherPriority.Background); };
        SizeChanged += (_, _) => { if (!_started || WindowState != WindowState.Normal || Math.Abs(ClientSize.Width - _expect.Width) + Math.Abs(ClientSize.Height - _expect.Height) < 3) return; _snap.Stop(); _snap.Start(); }; Settings.Changed += OnSetting; v.Session.GeometryChanged += Refit;
    }
    void OnSetting(string k) { if (k == "OEPopoutGameWindowAlwaysOnTop") Dispatcher.UIThread.Post(() => Topmost = Settings.OnTop); if (k == TouchBar.Key) Dispatcher.UIThread.Post(() => { if (!_bar.IsVisible) return; _touch.IsVisible = TouchBar.Enabled; if (WindowState == WindowState.Normal) Put(ClientSize.Width, ClientSize.Height + (TouchBar.Enabled ? TouchBar.H : -TouchBar.H)); }); }
    (double W, double H) Base { get { var s = _v.Session; var h = (double)Math.Max(1, s.Height); if (h > 300) h /= Math.Ceiling(h / 300); return (Math.Round(h * s.Aspect), h); } }
    double Unit => Settings.ScaleInPixels ? 1 / (IsVisible ? RenderScaling : Screens.Primary?.Scaling ?? 1) : 1;
    // Çekirdek çözünürlüğü değişince (ör. SNES menüsü 256→512) pencere aynı ölçeği korur.
    void Refit() { if (WindowState == WindowState.Normal && _started && _scale != Fit && Math.Abs(Base.H - _baseH) > 0.5) SetScale(_scale); }
    int Max { get { var sc = (IsVisible ? Screens.ScreenFromWindow(this) : null) ?? Screens.Primary; if (sc is null) return 3; var (w, h) = Base; double k = sc.Scaling, u = Unit; return Math.Max(1, (int)Math.Min(sc.WorkingArea.Width / k / (w * u), (sc.WorkingArea.Height / k - Extra) / (h * u))); } }
    void Put(double w, double h) { _expect = new(Math.Max(MinWidth, Math.Round(w)), Math.Max(MinHeight, Math.Round(h))); var old = ClientSize; Width = _expect.Width; Height = _expect.Height; if (IsVisible && old.Width > 0) Position = new PixelPoint(Math.Max(0, Position.X + (int)((old.Width - Width) / 2 * RenderScaling)), Math.Max(0, Position.Y + (int)((old.Height - Height) / 2 * RenderScaling))); }
    void SetScale(int k) { var (w, h) = Base; _baseH = h; _scale = Math.Clamp(k, 1, Max); var u = Unit * _scale; Put(w * u, h * u + Extra); }
    void Snap()
    {
        if (OperatingSystem.IsWindows() && GetAsyncKeyState(1) < 0) return; _snap.Stop(); var (w, h) = Base; var shift = OperatingSystem.IsWindows() && GetAsyncKeyState(0x10) < 0; double cw = ClientSize.Width, ch = ClientSize.Height - Extra;
        if (Settings.IntegerScale != shift) { SetScale((int)Math.Round(Math.Min(cw / w, ch / h) / Unit)); return; }
        // Serbest boyut: oran korunur, siyah kenar kalmaz (contentAspectRatio).
        _scale = Fit; if (Math.Abs(cw - _expect.Width) >= Math.Abs(ch + Extra - _expect.Height)) ch = cw * h / w; else cw = ch * w / h; Put(cw, ch + Extra);
    }
    /// <summary>Tam ekranda seçili ölçeğin boyutu; null: ekranı doldur.</summary>
    public Size? FullSize { get { if (_full == Fit) return null; var (w, h) = Base; var u = Unit * _full; return new(w * u, h * u); } }
    public IEnumerable<Control> ScaleMenu()
    {
        var full = _v.IsFull; var cur = full ? _full : _scale;
        for (var i = 1; i <= Max; i++) { var k = i; yield return M.Item(L.F("%ux", k), () => { if (full) { _full = k; _v.Screen.InvalidateVisual(); } else SetScale(k); }, check: k == cur); }
        if (full) yield return M.Item(L.T("Fill Screen"), () => { _full = Fit; _v.Screen.InvalidateVisual(); }, check: cur == Fit);
    }
    public void SetChrome(bool on) { _bar.IsVisible = on; _touch.IsVisible = on && TouchBar.Enabled; }
    public void ForceClose() { _force = true; Close(); }
    protected override async void OnClosing(WindowClosingEventArgs e) { base.OnClosing(e); if (_force || _v.Session.Closed) return; e.Cancel = true; await _v.RequestClose(); }
    protected override void OnClosed(EventArgs e)
    {
        Settings.Set(Key_("window"), _scale); Settings.Set(Key_("full"), _full); if (WindowState == WindowState.Normal) Settings.Set(Key_("size"), FormattableString.Invariant($"{ClientSize.Width:0}x{ClientSize.Height:0}"));
        _snap.Stop(); Settings.Changed -= OnSetting; base.OnClosed(e);
    }
}
