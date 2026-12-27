using Avalonia.Controls;
using Avalonia.Platform.Storage;
using OpenEmu.Core;
using OpenEmu.Emulation;

namespace OpenEmu.UI;

/// <summary>Oyunlarla ilgili eylemler: başlatma, silme, puanlama, bağlam menüsü.</summary>
public static class Games
{
    public static GameView? CurrentView { get; private set; }
    public static GameSession? Current => CurrentView?.Session;
    static bool _launching;

    /// <param name="fresh">Otomatik kaydı sormadan baştan başlatır.</param>
    /// <param name="resume">Otomatik kaydı sormadan yükler (Homebrew ve son oynananlar).</param>
    public static async Task Play(Game g, SaveState? state = null, CoreInfo? core = null, bool fresh = false, bool resume = false)
    {
        if (_launching) return; _launching = true;
        try { await Launch(g, state, core, fresh, resume); }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Write($"başlatma: {e}"); await Alert.Info_(L.T("Core Failed"), e.Message); }
        finally { _launching = false; }
    }

    static async Task Launch(Game g, SaveState? state, CoreInfo? core, bool fresh, bool resume)
    {
        var owner = App.MainWin;
        if (Current is { } cur)
        {
            if (cur.Game == g && core is null) { CurrentView!.Raise(); if (state is not null) await CurrentView.LoadState(state); return; }
            await CloseCurrent();
        }
        if (g.System is not { } sys) return;
        if (g.SourceUrl is not null && !await Alert.Confirm(L.T("Game requires download"), L.T("In order to play the game it must be downloaded."), L.T("Download"), owner, "romDownload")) return;
        if (g.SourceUrl is not null) await Alert.Progress(L.F("Downloading %@…", g.Name), owner, (p, ct) => Homebrew.Materialize(g, p).WaitAsync(ct));
        if (!File.Exists(g.FullPath))
        {
            if (await new Alert { Message = L.F("The game '%@' could not be started because a rom file could not be found. Do you want to locate it?", g.Name), Ok = L.T("Locate…"), Cancel = L.T("Cancel") }.Ask(owner) != 1) return;
            var f = await Pick(owner!, false, sys.Extensions); if (f.Count == 0) return; g.RomPath = Library.Relative(f[0]); Library.Save(g); Library.NotifyChanged();
        }
        core ??= state is null ? CoreStore.DefaultFor(sys) : CoreStore.Get(state.CoreId) ?? CoreStore.DefaultFor(sys);
        if (core is null) { await Alert.Info_(L.T("OpenEmu could not find a Core to launch the game"), L.T("This System has no corresponding core installed.")); return; }
        if (!core.Installed && !await Install(core, state is not null ? L.F("To launch the save state %@ you will need to install the '%@' Core", state.DisplayName, core.Name) : L.F("OpenEmu uses 'Cores' to emulate games. You need the %@ Core to play %@", core.Name, g.Name))) return;
        if (!core.AssetsReady) try { await Alert.Progress(L.T("Downloading and Installing Core…"), owner, (_, ct) => CoreStore.InstallAssets(core).WaitAsync(ct), false); } catch (Exception e) when (e is not OperationCanceledException) { Log.Write($"{core.Id} ek dosyaları: {e.Message}"); await Alert.Info_(L.T("Download Failed"), e.Message); return; }
        if (BiosFiles.Missing(core, sys) is { Count: > 0 } lost)
        {
            var text = L.F("To run this core you need the following:\n\n%@Drag and drop the required file(s) onto the game library window and try again.", string.Concat(lost.OrderBy(b => b.File).Select(b => $"{b.Description}\n      \"{b.File}\"\n\n")));
            if (await new Alert { Message = L.T("Required files are missing."), Info = text, Other = L.T("Learn More") }.Ask(owner) == 2) App.OpenUrl(App.BiosGuide); return;
        }

        // Uyumluluk uyarısı (checkGlitches), eksik SBI dosyası ve eksik diskler. Otomatik testte pencere açılmaz.
        var fit = await Task.Run(() => Accessories.For(g, core));
        if (!Dev.Active || Settings.Get("devAlerts", false))
        {
            if (Accessories.HasGlitches(core, sys)) await new Alert { Message = L.T("Warning"), Info = L.F("The %@ core has compatibility issues and some games may contain glitches or not play at all.\n\nPlease do not report problems as we are not responsible for the development of %@.", core.Name, core.Name), Suppress = L.T("Do not show me again"), SuppressKey = $"glitches.{core.Id}.{sys.ShortId}" }.Ask(owner);
            if (await Task.Run(() => fit.MissingSbi(g)) is { Count: > 0 } sbi && await new Alert { Message = L.T("Sbi Missing"), Info = L.F("Sbi Missing Info", string.Join("\n", sbi.Select(x => $"“{x}”"))), Ok = L.T("Play Anyway"), Cancel = L.T("Cancel") }.Ask(owner) != 1) return;
            if (fit.Discs > 1 && Importer.Ext(g.FullPath) != "m3u" && DiskSets.Of(g).Count == 0) await new Alert { Message = L.F("Discs Missing", fit.Discs), Info = L.T("Discs Missing Info"), Suppress = L.T("Do not show me again"), SuppressKey = "discsMissing" }.Ask(owner);
        }

        if (state is null && resume) state = Library.Special(g, SaveState.AutoName) is { } last && last.CoreId == core.Id ? last : null;
        if (state is null && !fresh && !resume && Library.Special(g, SaveState.AutoName) is { } auto && auto.CoreId == core.Id)
        {
            var r = await new Alert { Message = L.T("Would you like to continue your last game?"), Info = L.T("Do you want to continue playing where you left off?"), Ok = L.T("Resume"), Other = L.T("Restart"), Suppress = L.T("Do not ask me again"), SuppressKey = "autoLoad" }.Ask(owner);
            if (r == 0) return; if (r == 1) state = auto;
        }
        GameSession s;
        using var stop = new CancellationTokenSource();
        try
        {
            // Uzun süren (ya da takılan) açılışta vazgeçilebilir; vazgeçince yardımcı süreç sonlandırılır.
            var start = GameSession.Launch(g, core, state, stop.Token, fit);
            if (await Task.WhenAny(start, Task.Delay(2500)) != start) await Alert.Progress(L.F("Starting Game", g.Name), owner, (_, ct) => { ct.Register(() => { if (!start.IsCompleted) stop.Cancel(); }); return start; });
            s = await start;
        }
        catch (OperationCanceledException) { return; }
        catch (CoreCrashedException) { if (await AskReopen(core, state is not null)) await Launch(g, null, core, true, false); return; }
        catch (Exception e)
        {
            Log.Write($"{core.Id}: {e}"); var missing = BiosFiles.All.Where(b => b.System == sys.ShortId && !BiosFiles.Found(b)).Select(b => "• " + b.Description + " (" + b.File + ")").ToList();
            var info = e.Message + (missing.Count > 0 ? "\n\n" + L.F("To run this core you need the following:\n\n%@Drag and drop the required file(s) onto the game library window and try again.", string.Join("\n", missing) + "\n\n") : "");
            await Alert.Info_(L.T("Core Failed"), info); return;
        }
        g.PlayCount++; g.LastPlayed = DateTime.Now; Library.Save(g);
        var v = new GameView(s); CurrentView = v; s.Ended += () => { if (CurrentView == v) CurrentView = null; Library.NotifyChanged(); }; s.Failed += async m => { if (m.Length > 0) await Alert.Info_(L.F("The %@ core has quit unexpectedly", core.Name), m); else if (await AskReopen(core, s.JustLoadedState)) await Play(g, null, core, fresh: true); };
        if (Settings.ForcePopout || owner is null) new GameWindow(v).Show(); else owner.Embed(v);
        Library.NotifyChanged();
    }

    /// <summary>Çekirdek çökünce gösterilen uyarı. Kayıt yüklendikten hemen sonra çöktüyse kayıtsız yeniden açmayı önerir (true).</summary>
    static async Task<bool> AskReopen(CoreInfo core, bool afterState)
    {
        if (!afterState) { await Alert.Info_(L.F("The %@ core has quit unexpectedly", core.Name), L.T("Core Crashed Info")); return false; }
        return await new Alert { Message = L.F("The %@ core has quit unexpectedly after loading a save state", core.Name), Info = L.T("Sometimes a crash may occur while loading a save state because of incompatibilities between different versions of the same core. Do you want to open the game without loading a save state?"), Ok = L.T("Reopen without loading state"), Cancel = L.T("Cancel") }.Ask(App.MainWin) == 1;
    }

    public static async Task CloseCurrent() { if (CurrentView is { } v) await v.CloseNow(); }

    public static async Task<bool> Install(CoreInfo core, string? reason = null, Window? owner = null)
    {
        if (reason is not null && await new Alert { Message = L.T("Missing Core"), Info = reason, Ok = L.T("Install"), Cancel = L.T("Cancel") }.Ask(owner) != 1) return false;
        try
        {
            await Alert.Progress(L.T("Downloading and Installing Core…"), owner, async (p, ct) =>
            {
                void H(CoreInfo c) { if (c == core && c.Downloading is { } d) p.Report(d); }
                CoreStore.Changed += H; try { await CoreStore.Install(core); } finally { CoreStore.Changed -= H; }
            }, false);
            return core.Installed;
        }
        catch (Exception e) { Log.Write($"{core.Id}: {e}"); await Alert.Info_(L.T("Download Failed"), e.Message, owner); return false; }
    }

    public static async Task ChooseDefault(GameSystem s, CoreInfo c) { if (c.Installed || await Install(c, L.F("OpenEmu uses 'Cores' to emulate games. You need the %@ Core to play %@", c.Name, s.Name))) CoreStore.SetDefault(s, c); }

    public static void Rate(IEnumerable<Game> gs, int n) { foreach (var g in gs) { g.Rating = n; Library.Save(g); } Library.NotifyChanged(); }

    public static async Task Delete(IReadOnlyList<Game> gs, Collection? from)
    {
        if (gs.Count == 0) return; var many = gs.Count > 1;
        if (from is { Editable: true })
        {
            if (!await Alert.Confirm(L.T(many ? "Are you sure you want to remove the selected games from the collection?" : "Are you sure you want to remove the selected game from the collection?"), "", L.T(many ? "Remove Games" : "Remove Game"), suppressKey: "removeFromCollection")) return;
            Library.RemoveFrom(from, gs); Library.NotifyChanged(); return;
        }
        if (!await Alert.Confirm(L.T(many ? "Are you sure you want to delete the selected games from your OpenEmu library?" : "Are you sure you want to delete the selected game from your OpenEmu library?"), L.T("Only files in the OpenEmu Library folder will be moved to the Trash."), L.T(many ? "Delete Games" : "Delete Game"), suppressKey: "deleteGames")) return;
        foreach (var g in gs) { if (Current?.Game == g) await CloseCurrent(); GameInfo.Cancel(g); Library.Delete(g); } Library.NotifyChanged();
    }

    public static async Task<List<string>> Pick(Window w, bool many, IEnumerable<string>? ext = null, string label = "Games Files")
    {
        var types = new List<FilePickerFileType>(); if (ext is not null) types.Add(new(L.T(label)) { Patterns = ext.Concat(ArchiveFile.Extensions).Distinct().Select(e => "*." + e).ToList() }); types.Add(new(L.T("All Files")) { Patterns = new[] { "*" } });
        var r = await w.StorageProvider.OpenFilePickerAsync(new() { AllowMultiple = many, FileTypeFilter = types }); return r.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }
    public static async Task OpenFiles(Window w) { var f = await Pick(w, true, Systems.AllExtensions); if (f.Count > 0) Importer.Import(f, App.MainWin?.Library_.Side.Selected as GameSystem); }

    public static async Task AddFolder(Window w) { var f = await w.StorageProvider.OpenFolderPickerAsync(new() { AllowMultiple = true }); var p = f.Select(x => x.TryGetLocalPath()).OfType<string>().ToList(); if (p.Count > 0) Importer.Import(p); }

    /// <summary>"Launch Game…": kütüphanedeki dosya hemen başlar, yeni dosya önce içe aktarılır.</summary>
    public static async Task OpenAndPlay(Window w) { var f = await Pick(w, false, Systems.AllExtensions); if (f.Count == 1) await OpenFile(f[0]); }
    public static async Task OpenFile(string path)
    {
        if (Library.Games.FirstOrDefault(g => string.Equals(g.FullPath, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) is { } known) { await Play(known); return; }
        var done = new TaskCompletionSource<int>(); void Done(int n) { Importer.Finished -= Done; done.TrySetResult(n); } Importer.LastAdded = null; Importer.Finished += Done; Importer.Import(new[] { path }); var added = await done.Task; if (Importer.LastAdded is not { } game) return;
        if (added == 0) { Importer.Failures.Clear(); await Play(game); return; } // zaten kütüphanedeymiş
        if (await new Alert { Message = L.T("Your game finished importing, do you want to play it now?"), Info = L.F("The game '%@' was imported.", game.Name), Ok = L.T("Play Game"), Cancel = L.T("Cancel") }.Ask(App.MainWin) == 1) await Play(game);
    }

    /// <summary>İçe aktarılamayan dosyaları türüne göre gruplayıp tek uyarıda gösterir.</summary>
    public static async void ReportFailures()
    {
        await Task.Delay(50); if (Importer.Failures.Count == 0 || Importer.Active) return; var list = Importer.Failures.ToList(); Importer.Failures.Clear(); foreach (var f in list) Log.Write($"içe aktarılamadı: {f.Kind} {f.File} {f.Detail}"); if (Dev.Active && !Settings.Get("devAlerts", false)) return;
        var text = string.Join("\n\n", list.GroupBy(f => f.Kind).OrderBy(g => g.Key).Select(g => g.Key switch
        {
            Importer.FailKind.AlreadyInLibrary => L.T("Already in library:") + string.Concat(g.Select(f => "\n• " + L.F("\"%@\" in %@", f.File, f.Detail))), Importer.FailKind.NoSystem => L.T("No valid system detected:") + string.Concat(g.Select(f => $"\n• \"{f.File}\"")),
            Importer.FailKind.NoSpace => Names("No Space", g), Importer.FailKind.EmptyFile => Names("Contains no data:", g), Importer.FailKind.Compressed => Names("Must not be compressed:", g), Importer.FailKind.NotText => Names("Not plain text:", g), Importer.FailKind.NoPermission => Names("No permission to open:", g),
            Importer.FailKind.BadCue => Names("Invalid cue sheet format:", g), Importer.FailKind.BadGdi => Names("Invalid gdi format:", g), Importer.FailKind.Ecm => Names("ECM compressed binary detected.", g) + "\n" + L.T("ECM compressed binaries cannot be imported. Please read the disc importing guide."), Importer.FailKind.MissingFiles => L.T("Missing referenced file:") + string.Concat(g.Select(f => $"\n• \"{f.File}\"\n   - " + L.F("NOT FOUND: \"%@\"", f.Detail))),
            _ => L.T("Unreadable") + string.Concat(g.Select(f => $"\n• \"{f.File}\"\n   {f.Detail}"))
        }));
        var disc = list.All(f => f.Kind is Importer.FailKind.MissingFiles or Importer.FailKind.NotText or Importer.FailKind.BadCue or Importer.FailKind.BadGdi or Importer.FailKind.Ecm);
        if (await new Alert { Message = L.T("Files failed to import."), Info = text, Ok = L.T("View Guide in Browser"), Cancel = L.T("Dismiss") }.Ask(App.MainWin) == 1) App.OpenUrl("https://github.com/OpenEmu/OpenEmu/wiki/User-guide:-" + (disc ? "CD-based-games" : "Importing"));
        static string Names(string key, IEnumerable<Importer.Failure> l) => L.T(key) + string.Concat(l.Select(f => $"\n• \"{f.File}\"" + (f.Detail.Length > 0 && f.Detail != f.File ? $"\n   - {f.Detail}" : "")));
    }

    static async Task Consolidate(IReadOnlyList<Game> gs)
    {
        if (!await Alert.Confirm(L.T("Consolidating will copy all of the selected games into the OpenEmu Library folder."), L.T("This cannot be undone."), L.T("Consolidate"))) return;
        try { await Alert.Progress(L.T("Copying Game Files…"), App.MainWin, async (p, ct) => { for (var i = 0; i < gs.Count && !ct.IsCancellationRequested; i++) { await Importer.Consolidate(gs[i]); p.Report((i + 1.0) / gs.Count); } }); } catch (Exception e) { await Alert.Info_(L.T("Consolidating files failed."), e.Message); } Library.NotifyChanged();
    }
    static async void DeleteState(SaveState s) { if (!await Alert.Confirm(L.F("Are you sure you want to delete the save state called '%@' from your OpenEmu library?", s.DisplayName), "", L.T("Delete Save State"), suppressKey: "deleteState")) return; Library.DeleteState(s); Library.NotifyChanged(); }

    static async Task CoverFromFile(IReadOnlyList<Game> gs)
    {
        if (App.MainWin is not { } w) return; var f = await w.StorageProvider.OpenFilePickerAsync(new() { FileTypeFilter = new[] { new FilePickerFileType(L.T("Images")) { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp", "*.gif", "*.bmp" } } } });
        if (f.FirstOrDefault()?.TryGetLocalPath() is not { } p) return; var b = await File.ReadAllBytesAsync(p); foreach (var g in gs) GameInfo.SetBox(g, b, Path.GetExtension(p).ToLowerInvariant()); Library.NotifyChanged();
    }

    public static IEnumerable<Control> Menu(IReadOnlyList<Game> gs, Collection? col, LibraryView view)
    {
        if (gs.Count == 0) { yield return M.Item(L.T("Add to Library…"), () => _ = OpenFiles(App.MainWin!)); yield break; }
        var g = gs[0]; var one = gs.Count == 1; var local = gs.Where(x => x.SourceUrl is null && !x.FileMissing).ToList();
        if (one)
        {
            yield return M.Item(L.T("Play Game"), () => _ = Play(g)); var st = Library.StatesFor(g).Where(s => !s.IsSpecial).Reverse().ToList(); IEnumerable<Control> List(Action<SaveState> act) => st.Count == 0 ? new[] { M.Item(L.T("No Save States available"), null, false) } : st.Select(s => M.Item(s.Name, () => act(s)));
            // Alt basılıyken "Play Save State" yerine "Delete Save State".
            foreach (var i in M.Alternate(M.Sub(L.T("Play Save State"), List(s => _ = Play(g, s))), M.Sub(L.T("Delete Save State"), List(DeleteState)))) yield return i; yield return M.Sep;
        }
        yield return M.Sub(L.T("Rating"), Enumerable.Range(0, 6).Select(n => M.Item(n == 0 ? L.T("None") : new string('★', n), () => Rate(gs, n), check: gs.All(x => x.Rating == n))));
        if (local.Count > 0) yield return M.Item(L.T("Show in Finder"), () => App.Reveal(local.Select(x => x.FullPath))); yield return M.Sep;
        if (gs.Any(x => x.Downloading)) yield return M.Item(L.T("Cancel Cover Art Download"), () => { foreach (var x in gs) GameInfo.Cancel(x); Library.NotifyChanged(); }); else yield return M.Item(L.T("Download Cover Art"), () => { foreach (var x in gs) GameInfo.Request(x); });
        yield return M.Item(L.T("Add Cover Art from File…"), () => _ = CoverFromFile(gs)); yield return M.Item(L.T("Paste Cover Art"), () => { if (App.MainWin is { } w) _ = Covers.Paste(w, gs); }, keys: "Ctrl+V"); if (one) yield return M.Item(L.T("Find Cover on Google…"), () => Covers.Search(g)); if (local.Count > 0) yield return M.Item(L.T("Consolidate Files…"), () => _ = Consolidate(local)); yield return M.Sep;
        var others = Library.UserCollections.Where(c => c != col).ToList(); var cols = new List<Control> { M.Item(L.T("New Collection from Selection"), () => view.Side.NewCollection(gs)) }; if (others.Count > 0) cols.Add(M.Sep); cols.AddRange(others.Select(c => M.Item(c.Name, () => { Library.AddTo(c, gs); Library.NotifyChanged(); }))); yield return M.Sub(L.T("Add to Collection"), cols); yield return M.Sep;
        if (one) yield return M.Item(L.T("Rename Game"), () => view.StartRename(g));
        yield return M.Item(L.T(col is { Editable: true } ? one ? "Remove Game" : "Remove Games" : one ? "Delete Game" : "Delete Games"), () => _ = Delete(gs, col));
    }
}
