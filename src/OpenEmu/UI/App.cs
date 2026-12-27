using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using OpenEmu.Core;
using OpenEmu.Emulation;

namespace OpenEmu.UI;

public sealed class App : Application
{
    public static MainWindow? MainWin { get; private set; }
    static PreferencesWindow? _prefs; static AboutWindow? _about; public static string[] Args = Array.Empty<string>();
    public const string DiscGuide = "https://github.com/OpenEmu/OpenEmu/wiki/User-guide:-CD-based-games", BiosGuide = "https://github.com/OpenEmu/OpenEmu/wiki/User-guide:-BIOS-files";

    public override void Initialize()
    {
        // Arayüz dili sistem dilinden farklıysa tarihler de o dilde yazılsın (bölge seçimi sistemden okunduktan sonra).
        _ = Systems.Region; var lang = CultureInfo.GetCultureInfo(L.Lang);
        if (lang.TwoLetterISOLanguageName != CultureInfo.CurrentCulture.TwoLetterISOLanguageName) CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CreateSpecificCulture(L.Lang);
        RequestedThemeVariant = Look.Light ? ThemeVariant.Light : ThemeVariant.Dark; Styles.Add(new FluentTheme()); Resources["SystemAccentColor"] = Color.FromRgb(0x3E, 0x80, 0xDE); Resources["ContentControlThemeFontFamily"] = T.Family;
        // Menüler macOS yoğunluğunda: küçük satırlar, mavi seçim.
        foreach (var (k, v) in new (string, object)[]
        {
            ("MenuFlyoutPresenterBackground", C.B(0x2B2B2B)), ("MenuFlyoutPresenterBorderBrush", C.B(0x555555)), ("MenuFlyoutItemBackgroundPointerOver", C.Accent), ("MenuFlyoutItemBackgroundPressed", C.Accent), ("MenuFlyoutSubItemBackgroundPointerOver", C.Accent), ("MenuFlyoutSubItemBackgroundSubMenuOpened", C.Accent),
            ("MenuFlyoutItemThemePadding", new Thickness(8, 3, 8, 3)), ("MenuFlyoutPresenterThemePadding", new Thickness(0, 4)), ("OverlayCornerRadius", new CornerRadius(6)), ("ToolTipBackground", C.B(0x2F2F2F)), ("ToolTipBorderBrush", C.B(0x555555)), ("MenuFlyoutItemForegroundPointerOver", Dk.White), ("MenuFlyoutItemForegroundPressed", Dk.White), ("MenuFlyoutSubItemForegroundPointerOver", Dk.White), ("MenuFlyoutSubItemForegroundSubMenuOpened", Dk.White),
        }) Resources[k] = v;
        Styles.Add(new Style(x => x.OfType<MenuItem>()) { Setters = { new Setter(Avalonia.Controls.Primitives.TemplatedControl.FontSizeProperty, 13.0), new Setter(Avalonia.Controls.Primitives.TemplatedControl.FontFamilyProperty, T.Family), new Setter(Layoutable_MinHeight, 22.0) } });
        // macOS gibi: kaydırma çubuğu yalnızca kaydırırken ya da üstüne gelince görünür.
        Styles.Add(new Style(x => x.OfType<ScrollViewer>().Template().OfType<Avalonia.Controls.Primitives.ScrollBar>()) { Setters = { new Setter(Visual.OpacityProperty, 0.0), new Setter(Avalonia.Animation.Animatable.TransitionsProperty, new Avalonia.Animation.Transitions { new Avalonia.Animation.DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(180) } }) } });
        Styles.Add(new Style(x => x.OfType<ScrollViewer>().Class("scrolling").Template().OfType<Avalonia.Controls.Primitives.ScrollBar>()) { Setters = { new Setter(Visual.OpacityProperty, 1.0) } });
        Styles.Add(new Style(x => x.OfType<ScrollViewer>().Template().OfType<Avalonia.Controls.Primitives.ScrollBar>().Class(":pointerover")) { Setters = { new Setter(Visual.OpacityProperty, 1.0) } });
        // Kenar çubuğunda görünmeyen kaydırma çubuğu satırın sağ ucuna yapılan tıklamayı yutmasın; tutmak için önce kaydırmak yeter.
        Styles.Add(new Style(x => x.OfType<ScrollViewer>().Class("rows").Template().OfType<Avalonia.Controls.Primitives.ScrollBar>()) { Setters = { new Setter(Avalonia.Input.InputElement.IsHitTestVisibleProperty, false) } });
        Styles.Add(new Style(x => x.OfType<ScrollViewer>().Class("rows").Class("scrolling").Template().OfType<Avalonia.Controls.Primitives.ScrollBar>()) { Setters = { new Setter(Avalonia.Input.InputElement.IsHitTestVisibleProperty, true) } });
        Motion.Hook(); var hide = new System.Runtime.CompilerServices.ConditionalWeakTable<ScrollViewer, Avalonia.Threading.DispatcherTimer>();
        ScrollViewer.ScrollChangedEvent.AddClassHandler<ScrollViewer>((s, e) =>
        {
            if (e.OffsetDelta == default) return; if (!hide.TryGetValue(s, out var t)) { t = new() { Interval = TimeSpan.FromSeconds(0.9) }; var tm = t; t.Tick += (_, _) => { tm.Stop(); s.Classes.Remove("scrolling"); }; hide.Add(s, t); }
            if (!s.Classes.Contains("scrolling")) s.Classes.Add("scrolling"); t.Stop(); t.Start();
        });
        Styles.Add(new Style(x => x.OfType<ToolTip>()) { Setters = { new Setter(Avalonia.Controls.Primitives.TemplatedControl.FontSizeProperty, 11.5), new Setter(Avalonia.Controls.Primitives.TemplatedControl.PaddingProperty, new Thickness(6, 3)) } });
    }
    static readonly AvaloniaProperty Layoutable_MinHeight = Avalonia.Layout.Layoutable.MinHeightProperty;

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d)
        {
            var error = ""; if (!LibraryChooser.Needed && LibraryChooser.TryOpen(null, out error)) Begin(d);
            else { d.ShutdownMode = ShutdownMode.OnExplicitShutdown; Avalonia.Threading.Dispatcher.UIThread.Post(async () => { if (await LibraryChooser.Run(error)) { Begin(d); MainWin!.Show(); } else { Instance.Release(); d.Shutdown(); } }); }
        }
        base.OnFrameworkInitializationCompleted();
    }

    static void Begin(IClassicDesktopStyleApplicationLifetime d)
    {
            Importer.CleanStale(); EmuThread.Start(); d.ShutdownMode = ShutdownMode.OnMainWindowClose; d.MainWindow = MainWin = new MainWindow();
            // Windows kapanırken ya da kurulum programı güncellerken: soru sorulmaz, açık oyun otomatik kaydedilip kapatılır.
            d.ShutdownRequested += (_, _) =>
            {
                if (MainWin is { } main) main.AllowClose(); if (Games.Current is not { Closed: false }) return;
                var frame = new Avalonia.Threading.DispatcherFrame(); var done = Games.CloseCurrent(); Avalonia.Threading.DispatcherTimer.RunOnce(() => frame.Continue = false, TimeSpan.FromSeconds(10));
                done.ContinueWith(_ => Avalonia.Threading.Dispatcher.UIThread.Post(() => frame.Continue = false)); Avalonia.Threading.Dispatcher.UIThread.PushFrame(frame); Log.Write("kapanma isteği: oyun kapatıldı");
            };
            d.Exit += (_, _) => { Instance.Release(); EmuThread.Stop(); Importer.Cleanup(); Library.Close(); if (_restart && Environment.ProcessPath is { } exe) try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false }); } catch (Exception e) { Log.Write($"yeniden başlatma: {e.Message}"); } };
            MainWin.Opened += (_, _) => { var files = Args.Where(a => File.Exists(a) || Directory.Exists(a)).Select(Path.GetFullPath).ToList(); if (files.Count > 0) OpenOnStart(files); Instance.Attach(f => Avalonia.Threading.Dispatcher.UIThread.Post(() => Received(f))); if (Settings.AutoInfo && Library.Games.Count > 0) _ = GameInfo.FillMissing(); _ = CoreStore.ResumePending(); if (!Dev.Active) { _ = CoreStore.CheckForUpdates(); _ = Updates.Watch(); } Dev.Run(); };
    }

    /// <summary>İkinci kez açılmak istendi: pencere öne gelir, verilen oyunlar burada açılır.</summary>
    static void Received(string[] files)
    {
        if (MainWin is not { } w) return; if (Dev.Active) Log.Write($"TEST ikinci kopyadan: {string.Join(" | ", files)}"); if (files.Length == 0 && Games.CurrentView is { Embedded: false } gv) { gv.Raise(); return; }
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Activate(); if (files.Length > 0) OpenOnStart(files.ToList());
    }

    /// <summary>Dosya ilişkilendirmesiyle / komut satırından açılan tek oyun başlatılır; kütüphanede yoksa önce içe aktarılıp sorulur.</summary>
    static void OpenOnStart(List<string> files)
    {
        if (files.Count == 1 && File.Exists(files[0])) _ = Games.OpenFile(files[0]); else Importer.Import(files);
    }

    public static void ShowPreferences(PrefTab? tab = null, GameSystem? sys = null)
    {
        if (_prefs is null) { _prefs = new PreferencesWindow(tab ?? Settings.Get("lastPreferencesTab", PrefTab.Library), sys); _prefs.Closed += (_, _) => _prefs = null; _prefs.Show(); } else { if (tab is { } t) _prefs.Show(t, sys); _prefs.Activate(); }
    }
    public static PreferencesWindow? Prefs => _prefs;
    static bool _restart;
    /// <summary>Açılışta okunan ayarlar için: hemen yeniden başlatmayı önerir.</summary>
    public static async Task OfferRestart(Window? w) { if (await new Alert { Message = L.T("Restart App Hint"), Ok = L.T("Restart Now"), Cancel = L.T("Later") }.Ask(w) == 1) { _restart = true; _prefs?.Close(); MainWin?.Close(); DispatcherTimer_(() => _restart = false); } }
    static void DispatcherTimer_(Action a) => Avalonia.Threading.DispatcherTimer.RunOnce(a, TimeSpan.FromMinutes(1)); // kapatma sorusunda vazgeçilirse sonraki çıkışta yeniden açılmasın
    public const string Repo = "https://github.com/anilaras/openemu-desktop";
    static ToolbarWindow? _toolbar; public static void CustomizeToolbar() { if (_toolbar is not null) { _toolbar.Activate(); return; } _toolbar = new(); _toolbar.Closed += (_, _) => _toolbar = null; if (MainWin is { } w) _toolbar.Show(w); else _toolbar.Show(); }

    public static IEnumerable<Control> MainMenu()
    {
        // Yapı ve kısayollar OpenEmu 2.4.1'in ana menüsünden (Main.storyboardc/MainMenu.nib); ⌘ yerine Ctrl. macOS'a özgü ve gizli öğeler yok.
        static string T_(string k) => L.T(k, "MainMenu"); var w = MainWin!; var gv = Games.CurrentView; var free = !w.Busy; var sel = free ? w.Selected : Array.Empty<object>();
        yield return M.Item(T_("About OpenEmu"), ShowAbout); yield return M.Item(T_("Check for Updates…"), () => _ = Updates.Check()); yield return M.Item(T_("Send a Donation…"), () => OpenUrl("https://openemu.org/donate/")); yield return M.Sep; yield return M.Item(L.T("Preferences…"), () => ShowPreferences(), keys: "Ctrl+OemComma");
        var langs = new[] { "ar", "ca", "de", "en", "en-GB", "es", "fr", "it", "ja", "nl", "pt", "ru", "tr", "zh-Hans", "zh-Hant" }; var lang = Settings.Get("language", "");
        yield return M.Sub(L.T("Language:").TrimEnd(':'), langs.Select(l => { var c = new CultureInfo(l); return (l, c.TextInfo.ToTitleCase(c.NativeName)); }).Prepend(("", L.T("Automatic"))).Select(o => (Control)M.Item(o.Item2, async () => { Settings.Set("language", o.Item1); await Alert.Info_(L.T("Restart App Hint")); }, check: lang == o.Item1))); yield return M.Sep;

        yield return M.Sub(T_("File"), new Control[]
        {
            M.Item(T_("Launch Game…"), () => _ = Games.OpenAndPlay(w), keys: "Ctrl+O"), M.Item(L.T("New Collection"), () => { w.ShowTab(0); w.Library_.Side.NewCollection(); }, free, keys: "Ctrl+N"), M.Item(T_("Close Window"), () => w.Close(), keys: "Ctrl+W"), M.Sep,
            M.Item(L.T("Add to Library…"), () => _ = Games.OpenFiles(w)), M.Item(L.T("Add Folder to Library…"), () => _ = Games.AddFolder(w)), M.Sep, M.Item(L.T("Show in Finder"), w.RevealSelected, sel.Count > 0, keys: "Ctrl+Shift+R")
        });
        yield return M.Sub(T_("Edit"), new Control[] { M.Item(T_("Copy"), w.CopySelected, sel.Any(o => o is Game or Screenshot), keys: "Ctrl+C"), M.Item(T_("Paste"), w.PasteCover, free && w.Tab == 0, keys: "Ctrl+V"), M.Item(T_("Delete"), w.DeleteSelected, sel.Count > 0, keys: "Delete"), M.Item(T_("Select All"), w.SelectAll, free && w.Tab < 3, keys: "Ctrl+A"), M.Sep, M.Item(T_("Find…"), w.FocusSearch, free && w.CanSearch, keys: "Ctrl+F") });
        var list = w.Library_.ListMode; var has = free && w.Library_.HasGames;
        yield return M.Sub(T_("View"), new Control[]
        {
            M.Item(T_("as Grid"), () => w.SetList(false), has, w.Tab == 0 && !list, keys: "Ctrl+1"), M.Item(T_("as List"), () => w.SetList(true), has, w.Tab == 0 && list, keys: "Ctrl+2"), M.Sep
        }.Concat(new[] { "Library", "Save States", "Screenshots", "Homebrew" }.Select((k, i) => (Control)M.Item(L.T("Toolbar: " + k), () => w.ShowTab(i), free, w.Tab == i, keys: $"Ctrl+{i + 3}"))).Concat(new Control[]
        {
            M.Sep, M.Item(T_("Show ROM Names"), () => Settings.ShowTitles = !Settings.ShowTitles, free, !Settings.ShowTitles), M.Sep, M.Item(L.T("Show Touch Bar"), () => TouchBar.Enabled = !TouchBar.Enabled, check: TouchBar.Enabled), M.Item(L.T("Customize Toolbar…"), CustomizeToolbar, free), M.Sep, M.Item(T_("Float on Top"), () => Settings.OnTop = !Settings.OnTop, check: Settings.OnTop),
            M.Item(T_("Fullscreen"), () => { if (gv is not null) gv.ToggleFullScreen(); else w.WindowState = w.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; }, keys: "F11"), M.Item(T_("Undock Game Window"), () => gv!.Undock(), gv is { Embedded: true })
        }));
        var play = gv is not null; var slots = Settings.QuickSlots; Control Quick(string t, bool load) => slots ? M.Sub(T_(t), Enumerable.Range(1, 9).Select(n => M.Item(L.F("Slot %ld", n), () => gv!.Quick(n, load), keys: (load ? "Ctrl+Shift+" : "Ctrl+") + n)), play) : M.Item(T_(t), () => gv!.Quick(0, load), play && (!load || Library.Special(gv!.Session.Game, SaveState.QuickName) is not null), keys: load ? "Ctrl+L" : "Ctrl+S");
        yield return M.Sub(T_("Controls"), new Control[]
        {
            M.Item(T_("Start Game"), w.StartSelected, sel is [Game or SaveState], keys: "Ctrl+Enter"), M.Sub(T_("Last Played"), LastPlayed()), M.Sep, M.Item(T_("Volume Up"), () => gv!.Session.SetVolume(Settings.Volume + 0.1), play, keys: "Ctrl+OemPlus"), M.Item(T_("Volume Down"), () => gv!.Session.SetVolume(Settings.Volume - 0.1), play, keys: "Ctrl+OemMinus"), M.Sep,
            Quick("Save State", false), Quick("Load State", true), M.Item(T_("Take Screenshot"), () => _ = gv!.Shoot(false), play, keys: "Ctrl+T"), M.Item(T_("Take Native Screenshot"), () => _ = gv!.Shoot(true), play, keys: "Ctrl+Shift+T"), M.Sep,
            M.Item(T_("Always Hide HUD"), () => gv!.ToggleHud(), play, gv?.HudHidden == true, keys: "Ctrl+Shift+H"), M.Sep, M.Item(L.T(gv?.Session.Paused == true ? "Resume Game" : "Pause Game"), () => gv!.TogglePause(), play, keys: "Ctrl+P"), M.Item(L.T("Restart Game"), () => gv!.Restart(), play), M.Item(L.T("Quit Game"), () => _ = gv!.RequestClose(), play)
        });
        yield return M.Sub(T_("Window"), new Control[] { M.Item(T_("Minimize"), () => w.WindowState = WindowState.Minimized, keys: "Ctrl+M"), M.Item(T_("Zoom"), () => w.WindowState = w.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized) });
        yield return M.Sub(T_("Help"), new Control[] { M.Item(T_("User Guide"), () => OpenUrl("https://github.com/OpenEmu/OpenEmu/wiki/User-guide")), M.Item(T_("Release Notes"), () => OpenUrl(Repo + "/releases")), M.Item(T_("OpenEmu Web Site"), () => OpenUrl("https://openemu.org/")), M.Item(L.T("This Port on GitHub"), () => OpenUrl(Repo)), M.Sep, M.Item(T_("Submit Feedback"), () => OpenUrl(Repo + "/issues")) });
        yield return M.Sep; yield return M.Item(T_("Quit OpenEmu"), () => w.Close(), keys: "Ctrl+Q");
    }
    static void ShowAbout() { if (_about is null) { _about = new(); _about.Closed += (_, _) => _about = null; _about.Show(); } else _about.Activate(); }

    /// <summary>Son oynanan 10 oyun, konsollara göre gruplanmış.</summary>
    static IEnumerable<Control> LastPlayed()
    {
        var games = Library.Games.Where(g => g.LastPlayed is not null && g.System is not null).OrderByDescending(g => g.LastPlayed).Take(10).ToList(); if (games.Count == 0) { yield return M.Item(L.T("No game played yet!"), null, false); yield break; }
        foreach (var s in games.GroupBy(g => g.System!).OrderBy(s => s.Key.Name, StringComparer.CurrentCultureIgnoreCase)) { yield return M.Item(s.Key.Name, null, false); foreach (var g in s) yield return M.Item("   " + g.Name, () => _ = Games.Play(g)); }
    }

    public static void OpenUrl(string url) { if (!url.StartsWith("http://") && !url.StartsWith("https://")) return; try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception e) { Log.Write($"url: {e.Message}"); } }
    public static void OpenFile(string path) { try { if (File.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch (Exception e) { Log.Write($"aç: {e.Message}"); } }
    /// <summary>Dosyaları bulundukları klasörde gösterir; birden çok klasör varsa her biri bir kez açılır.</summary>
    public static void Reveal(IEnumerable<string> paths) { foreach (var g in paths.GroupBy(p => Path.GetDirectoryName(p)).Take(5)) Reveal(g.First()); }
    public static void Reveal(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start("explorer.exe", $"/select,\"{Path.GetFullPath(path)}\"");
            else { var psi = new ProcessStartInfo("xdg-open") { UseShellExecute = false }; psi.ArgumentList.Add(Path.GetDirectoryName(path)!); Process.Start(psi); }
        }
        catch (Exception e) { Log.Write($"göster: {e.Message}"); }
    }
}
