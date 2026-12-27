using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Threading;

namespace OpenEmu.Core;

/// <summary>Dosya/klasör/zip içe aktarımı. Ağır işler arka planda, kütüphane yazımı UI iş parçacığında yapılır.</summary>
public static partial class Importer
{
    sealed record Item(string Path, GameSystem? Hint, long? CollectionId);
    public sealed record Pending(string Path, List<GameSystem> Candidates, long? CollectionId, bool FromArchive);

    static readonly Queue<Item> Queue = new();
    static bool _running;
    static CancellationTokenSource _cts = new();
    public static int Done { get; private set; }
    public static int Total { get; private set; }
    public static bool Active => _running;
    public static bool Paused { get; set; }
    public static string CurrentName { get; private set; } = "";
    /// <summary>Sistemi otomatik belirlenemeyen dosyalar.</summary>
    public static readonly List<Pending> Issues = new();
    /// <summary>İçe aktarılamayan dosyalar; bitince tek uyarıda gösterilir (GameScannerViewController.showFailedImportItems).</summary>
    public enum FailKind { AlreadyInLibrary, NoSystem, Compressed, EmptyFile, Unreadable, MissingFiles, NotText, NoPermission, BadCue, BadGdi, Ecm, NoSpace }
    public sealed record Failure(FailKind Kind, string File, string Detail = "");
    public static readonly List<Failure> Failures = new();
    public static bool ScanningFolder { get; private set; }
    static void Fail(FailKind k, string path, string detail = "") => Failures.Add(new(k, Path.GetFileName(path), detail));
    public static event Action? Progress;
    /// <summary>Kuyruk bittiğinde, eklenen oyun sayısıyla.</summary>
    public static event Action<int>? Finished;
    static int _added;
    /// <summary>Geçici klasör kütüphanenin içindedir: biten dosya yeniden kopyalanmadan yerine taşınır, sistem sürücüsü dolmaz.</summary>
    internal static string TempDir => Path.Combine(Library.Root, TempRoot, Environment.ProcessId.ToString());
    const string TempRoot = ".import";
    internal static CancellationToken Token => _cts.Token;
    static readonly Dictionary<string, string> Sums = new(StringComparer.Ordinal);

    // ---- Sıranın bayt olarak ilerlemesi: kalan süre buradan hesaplanır ----
    static long _bytes, _doneBytes, _itemBytes; static readonly Queue<(long At, double Bytes)> Speed = new();
    static long SizeOf(string p) { try { return File.Exists(p) ? new FileInfo(p).Length : 0; } catch { return 0; } }
    static double Moved => _doneBytes + _itemBytes * Transfer.Part;
    /// <summary>Bütün sıranın 0–1 arası ilerlemesi.</summary>
    public static double Overall => _bytes > 0 ? Math.Clamp(Moved / _bytes, 0, 1) : Done / (double)Math.Max(1, Total);
    /// <summary>Kalan süre; henüz kestirilemiyorsa null.</summary>
    public static TimeSpan? Left
    {
        get
        {
            var now = Environment.TickCount64; if (Paused) { Speed.Clear(); return null; } Speed.Enqueue((now, Moved)); while (Speed.Count > 2 && now - Speed.Peek().At > 12_000) Speed.Dequeue();
            var (t0, b0) = Speed.Peek(); if (now - t0 < 2500 || Moved - b0 < 1) return null; return TimeSpan.FromMilliseconds((_bytes - Moved) / ((Moved - b0) / (now - t0)));
        }
    }

    public static void Import(IEnumerable<string> paths, GameSystem? hint = null, long? collection = null)
    {
        foreach (var p in paths) { Queue.Enqueue(new(p, hint, collection)); Total++; _bytes += SizeOf(p); }
        if (_running || Queue.Count == 0) return;
        _running = true; _added = 0; _cts = new();
        _ = Run(_cts.Token);
    }

    public static void Cancel() { _cts.Cancel(); Queue.Clear(); }

    static async Task Run(CancellationToken ct)
    {
        try
        {
            while (Queue.Count > 0 && !ct.IsCancellationRequested)
            {
                if (Paused) { await Task.Delay(100, CancellationToken.None); continue; }
                var item = Queue.Dequeue(); _itemBytes = SizeOf(item.Path); Transfer.End();
                CurrentName = Path.GetFileName(item.Path.TrimEnd('/', '\\')); Progress?.Invoke();
                try { await Process(item); }
                catch (OperationCanceledException) { }
                catch (Exception e) when (Transfer.IsFull(e)) { Fail(FailKind.NoSpace, item.Path); }
                catch (UnauthorizedAccessException) { Fail(FailKind.NoPermission, item.Path); }
                catch (Exception e) { Log.Write($"içe aktarma {item.Path}: {e}"); Fail(FailKind.Unreadable, item.Path, e.Message); }
                Done++; _doneBytes += _itemBytes; _itemBytes = 0; Transfer.End(); if (Issues.Count == 0) CleanTemp(); Progress?.Invoke();
            }
        }
        finally
        {
            _running = false; _bytes = _doneBytes = _itemBytes = 0; Speed.Clear(); Transfer.End(); Done = Total = 0; Paused = false;
            Progress?.Invoke();
            Library.NotifyChanged();
            Finished?.Invoke(_added);
        }
    }

    static async Task Process(Item item)
    {
        if (Directory.Exists(item.Path))
        {
            if (item.Path.TrimEnd('/', '\\').EndsWith(SaveState.Extension, StringComparison.OrdinalIgnoreCase)) { Library.ImportState(item.Path); return; }
            ScanningFolder = true; Progress?.Invoke(); List<string> files;             var dosDirs = new List<string>(); if (Dos is { Enabled: true } dos && (item.Hint is null || item.Hint == dos)) dosDirs = await Task.Run(() => DosFolders(item.Path, 0).ToList());
            try { files = await Task.Run(() => ExpandFolder(item.Path, dosDirs)); } finally { ScanningFolder = false; }
            foreach (var d in dosDirs) // DOS oyunu bir klasördür: tek dosyada toplanır
            {
                var z = Path.Combine(Paths.Ensure(Path.Combine(TempDir, Guid.NewGuid().ToString("N"))), Paths.SafeName(Path.GetFileName(d.TrimEnd('/', '\\'))) + ".dosz");
                await Task.Run(() => ZipFile.CreateFromDirectory(d, z, CompressionLevel.Fastest, false)); await AddGame(z, Dos!, item.CollectionId, true);
            }
            foreach (var f in files) { Queue.Enqueue(item with { Path = f }); Total++; _bytes += SizeOf(f); }
            return;
        }
        if (!File.Exists(item.Path)) return;

        var ext = Ext(item.Path);
        if (BiosFiles.TryInstall(item.Path)) return;
        if (ext == "sbi") { if (Settings.CopyToLibrary) await Task.Run(() => StoreSbi(item.Path)); return; }
        if (ext == "ecm") { Fail(FailKind.Ecm, item.Path); return; }
        if (!Systems.AllExtensions.Contains(ext) && !ArchiveFile.Is(ext)) return;
        if (new FileInfo(item.Path).Length == 0) { Fail(FailKind.EmptyFile, item.Path); return; }

        var source = item.Path; var fromArchive = false;
        var arcade = Systems.Get("openemu.system.arcade")!;
        if (ArchiveFile.Is(ext) && item.Hint != arcade)
        {
            using var a = await Task.Run(() => ArchiveFile.Load(item.Path)); if (a.Encrypted) { Fail(FailKind.Compressed, item.Path); return; }
            if (await Task.Run(() => ComputerZip(a, item.Hint)) is { } pc)
            {
                if (ext == "zip") { await AddGame(item.Path, pc, item.CollectionId, false); return; }
                await AddGame(await Task.Run(() => ArchiveFile.ToZip(item.Path, Paths.Ensure(Path.Combine(TempDir, Guid.NewGuid().ToString("N"))), pc.ShortId == "dos" ? ".dosz" : ".zip")), pc, item.CollectionId, true); return;
            }
            var inner = await Task.Run(() => ExtractRom(a));
            if (inner is not null) { source = inner; fromArchive = true; ext = Ext(inner); }
            else if (ext is not ("zip" or "7z") || !arcade.Enabled || !MaybeArcade(a)) { Fail(FailKind.NoSystem, item.Path); return; }
        }
        if (await Task.Run(() => Disc.Check(source)) is { } bad) { Fail(bad.Kind, item.Path, bad.Detail); if (fromArchive) TryDeleteTemp(source); return; }
        if (Disc.References(source).FirstOrDefault(f => !File.Exists(f)) is { } lost && ext != "ccd") { Fail(FailKind.MissingFiles, item.Path, Path.GetFileName(lost)); if (fromArchive) TryDeleteTemp(source); return; }

        if (ext is "exe" or "com" && !IsDos(ext, Disc.ReadAt(source, 0, 4096))) { Fail(FailKind.NoSystem, item.Path); return; } // Windows programı
        var candidates = Settings.ManualSystems ? Systems.All.ToList() : await Task.Run(() => Detect(source, ext));
        if (candidates.Count == 0) { Fail(FailKind.NoSystem, item.Path); if (fromArchive) TryDeleteTemp(source); return; }
        if (candidates.Count > 1 && item.Hint is { } h && candidates.Contains(h)) candidates = new() { h };
        if (candidates.Count > 1)
        {
            Issues.Add(new(source, candidates, item.CollectionId, fromArchive));
            return;
        }
        await AddGame(source, candidates[0], item.CollectionId, fromArchive);
    }

    public static async Task Resolve(Pending p, GameSystem? system)
    {
        Issues.Remove(p); if (_cts.IsCancellationRequested && !_running) _cts = new();
        if (system is not null)
        {
            try { await AddGame(p.Path, system, p.CollectionId, p.FromArchive); }
            catch (OperationCanceledException) { }
            catch (Exception e) when (Transfer.IsFull(e)) { Fail(FailKind.NoSpace, p.Path); }
            catch (Exception e) { Log.Write($"içe aktarma {p.Path}: {e}"); Fail(FailKind.Unreadable, p.Path, e.Message); }
            Library.NotifyChanged();
        }
        else if (p.FromArchive) TryDeleteTemp(p.Path);
        Progress?.Invoke();
    }

    static async Task AddGame(string path, GameSystem system, long? collection, bool temp)
    {
        var ct = Token; var copy = temp || Settings.CopyToLibrary && !NeedsFolder(path); string? staged = null; string? md5 = null; if (temp) Sums.Remove(path, out md5);
        // Büyük dosya bir kez okunur: kopyalanırken özeti de çıkarılır. Aynı boyda bir oyun varsa önce onun aynısı mı diye bakılır.
        var size = SizeOf(path); if (md5 is null && copy && !temp && size > 64 << 20 && !InLibrary(path) && !Disc.References(path).Any() && !Library.Games.Any(g => g.SystemId == system.Id && SizeOf(g.FullPath) == size))
            md5 = await Task.Run(() => { Transfer.NeedSpace(Library.Root, size); staged = Path.Combine(Paths.Ensure(Path.Combine(TempDir, Guid.NewGuid().ToString("N"))), Path.GetFileName(path)); Transfer.Begin(Transfer.Phase.Copying, size); return Transfer.Copy(path, staged, true, ct); }, CancellationToken.None);
        md5 ??= await Task.Run(() => Transfer.Hash(path, ct), CancellationToken.None);
        var existing = Library.FindMd5(md5, system.Id);
        if (existing is not null)
        {
            // Dosyası kaybolmuş oyun yeniden eklenirse yolunu onar.
            if (existing.FileMissing || existing.SourceUrl is not null)
            {
                existing.RomPath = Library.Relative(await Task.Run(() => Store(path, system, temp || Settings.CopyToLibrary, temp, staged, ct), CancellationToken.None));
                existing.SourceUrl = null; Library.Save(existing);
            }
            else if (collection is null) Fail(FailKind.AlreadyInLibrary, path, existing.System?.Name ?? "");
            AddToCollection(existing, collection); LastAdded = existing;
            if (temp) TryDeleteTemp(path); if (staged is not null) TryDeleteTemp(staged);
            return;
        }
        var stored = await Task.Run(() => Store(path, system, copy, temp, staged, ct), CancellationToken.None); if (staged is not null) TryDeleteTemp(staged);
        if (temp) TryDeleteTemp(path);
        var game = new Game { SystemId = system.Id, RawName = Path.GetFileNameWithoutExtension(path), RomPath = Library.Relative(stored), Md5 = md5 };
        Library.Add(game); _added++; LastAdded = game;
        AddToCollection(game, collection);
        Library.NotifyChanged();
        if (Settings.AutoInfo) GameInfo.Request(game);
    }

    static void AddToCollection(Game g, long? id)
    {
        if (id is { } c && Library.UserCollections.FirstOrDefault(x => x.Id == c) is { } col) Library.AddTo(col, new[] { g });
    }

    /// <summary>Son içe aktarmada eklenen (ya da zaten var olduğu görülen) oyun.</summary>
    public static Game? LastAdded { get; set; }

    /// <summary>PlayStation alt kanal dosyası (.sbi) oyunun klasörüne kopyalanır; kuyruğa oyun olarak girmez.</summary>
    static void StoreSbi(string path)
    {
        var h = Disc.ReadAt(path, 0, 4); if (h.Length < 4 || h[0] != 'S' || h[1] != 'B' || h[2] != 'I' || h[3] != 0) return;
        var folder = Regex.Replace(Path.GetFileNameWithoutExtension(path), @" \(Disc.*\)", "");
        var dir = Paths.Ensure(Path.Combine(Library.RomsDir, Paths.SafeName(Systems.Get("openemu.system.psx")!.Name), Paths.SafeName(folder))); File.Copy(path, Path.Combine(dir, Path.GetFileName(path)), true);
    }

    /// <summary>Kütüphane klasörü dışındaki oyunu kütüphaneye kopyalar (Consolidate Files…).</summary>
    public static async Task Consolidate(Game g)
    {
        if (g.System is not { } s || !Path.IsPathRooted(g.RomPath) || !File.Exists(g.FullPath) || NeedsFolder(g.FullPath)) return;
        var p = g.FullPath; g.RomPath = Library.Relative(await Task.Run(() => Store(p, s, true, false, null, CancellationToken.None))); Library.Save(g);
    }

    public static string Ext(string p) => Path.GetExtension(p).TrimStart('.').ToLowerInvariant();

    // ---- DOS ve Amiga ----
    static GameSystem? Dos => Systems.Get("openemu.system.dos");
    static readonly string[] LooseDos = { "exe", "com", "bat", "conf", "img", "ima", "vhd", "jrc" }, AmigaDisks = { "adf", "adz", "dms", "ipf", "fdi" };
    /// <summary>Tek başına bırakılan DOS programı yanındaki dosyalara ihtiyaç duyabilir; kopyalanmaz, yerinden çalışır.</summary>
    static bool NeedsFolder(string path) => Ext(path) is "exe" or "com" or "bat";
    /// <summary>DOS programı mı? Windows .exe dosyalarının (PE, NE) başında da MZ bulunur.</summary>
    static bool IsDos(string ext, byte[] h)
    {
        if (h.Length < 2 || h[0] != 'M' || h[1] != 'Z') return ext == "com" && h.Length > 0; if (h.Length < 0x40) return true;
        var n = BitConverter.ToInt32(h, 0x3C); return !(n > 0 && n + 1 < h.Length && (h[n] == 'P' || h[n] == 'N') && h[n + 1] == 'E');
    }
    /// <summary>Olduğu gibi açılan arşivler: içinde DOS programı olanlar ve birden çok Amiga disketi.</summary>
    static GameSystem? ComputerZip(ArchiveFile a, GameSystem? hint)
    {
        if (hint?.ShortId is "dos" or "amiga") return hint; if (hint is not null) return null; var files = a.Files;
        if (Systems.Get("openemu.system.amiga") is { Enabled: true } amiga && files.Count(f => AmigaDisks.Contains(Ext(f.Name))) > 1) return amiga;
        if (Systems.Get("openemu.system.c64") is { Enabled: true } c64 && files.Count(f => Ext(f.Name) is "d64" or "g64" or "d71" or "d81") > 1) return c64;
        // Disket boyunda görüntüler DOS'undur; CD görüntüsünün .img dosyası yüzlerce MB olur.
        if (Dos is { Enabled: true } floppy && files.Any(f => Ext(f.Name) is "img" or "ima") && files.All(f => Ext(f.Name) is not ("ccd" or "cue" or "sub")) && files.Where(f => Ext(f.Name) is "img" or "ima").All(f => f.Length is >= 163840 and <= 2949120)) return floppy;
        if (Dos is not { Enabled: true } dos || files.Any(f => ConsoleRoms.Contains(Ext(f.Name)))) return null;
        var hit = false; a.Each(f => Ext(f.Name) is "exe" or "com", (f, s) => { var b = new byte[4096]; var n = s.ReadAtLeast(b, b.Length, false); hit = IsDos(Ext(f.Name), b[..n]); return !hit; });
        return hit ? dos : null;
    }
    /// <summary>İçinde doğrudan DOS programı bulunan (ve Windows programı bulunmayan) klasörler.</summary>
    static IEnumerable<string> DosFolders(string dir, int depth)
    {
        var opt = new EnumerationOptions { IgnoreInaccessible = true }; var exes = Directory.EnumerateFiles(dir, "*", opt).Where(f => Ext(f) is "exe" or "com").Select(f => IsDos(Ext(f), Disc.ReadAt(f, 0, 4096))).ToList();
        if (exes.Count > 0 && exes.All(x => x))
        {
            long size = 0; foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true })) if ((size += f.Length) > 2L << 30) yield break;
            yield return dir; yield break;
        }
        if (depth < 3) foreach (var d in Directory.EnumerateDirectories(dir, "*", opt)) foreach (var x in DosFolders(d, depth + 1)) yield return x;
    }

    static List<string> ExpandFolder(string dir, List<string> skip)
    {
        var known = Systems.AllExtensions.Except(LooseDos).Concat(ArchiveFile.Extensions).Append("sbi").Append("ecm").ToHashSet();
        var files = Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
            .Where(f => known.Contains(Ext(f)) || BiosFiles.IsKnownName(Path.GetFileName(f))).ToList();
        if (skip.Count > 0) files.RemoveAll(f => skip.Any(s => f.StartsWith(s.TrimEnd('/', '\\') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)));
        // cue/gdi/m3u tarafından kullanılan parçalar ayrı oyun olarak eklenmesin.
        var referenced = files.Where(f => Ext(f) is "cue" or "gdi" or "m3u").SelectMany(Disc.References).Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return files.Where(f => !referenced.Contains(Path.GetFullPath(f)) && !LaterPart().IsMatch(f)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
    }

    [GeneratedRegex(@"\.part0*([2-9]|\d{2,})\.rar$", RegexOptions.IgnoreCase)] private static partial Regex LaterPart(); // bölünmüş rar: yalnız ilk parça açılır

    static string? ExtractRom(ArchiveFile a)
    {
        var known = Systems.Enabled.Where(s => s.ShortId != "arcade").SelectMany(s => s.Extensions).Except(new[] { "zip", "7z", "chd" }).Except(LooseDos).ToHashSet();
        var files = a.Files;
        // Disk görüntüsü içeren arşiv: tüm parçaları birlikte aç.
        var main = files.FirstOrDefault(e => Ext(e.Name) is "m3u" or "cue" or "gdi" && known.Contains(Ext(e.Name)));
        var disc = main is not null;
        main ??= files.Where(e => known.Contains(Ext(e.Name))).ToList() is { Count: > 0 } roms && !LooksArcade(files) ? roms.OrderByDescending(e => e.Length).First() : null;
        if (main is null) return null;
        var dir = Paths.Ensure(Path.Combine(TempDir, Guid.NewGuid().ToString("N")));
        try { foreach (var (f, sum) in a.Extract(dir, e => disc || e.Path == main.Path, true)) Sums[f] = sum; }
        catch { try { Directory.Delete(dir, true); } catch (IOException) { } throw; } // yarım kalan GB'lar uygulama kapanana dek yer kaplamasın
        return Path.GetFullPath(Path.Combine(dir, Paths.SafeName(main.Name)));
    }

    // Arcade setleri çok sayıda küçük .bin/.rom parçasından oluşur.
    static readonly HashSet<string> ConsoleRoms = new() { "nes", "sfc", "smc", "gb", "gbc", "gba", "md", "sms", "gg", "n64", "z64", "v64", "nds", "pce", "a26", "a78", "3ds", "3dsx", "cia", "wbfs", "rvz", "dol", "adf" };
    static readonly HashSet<string> NotRoms = new() { "exe", "dll", "msi", "apk", "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "odt", "jpg", "jpeg", "png", "gif", "psd", "svg", "mp3", "mp4", "mkv", "avi", "wav", "flac", "html", "css", "js", "json", "xml", "cs", "py", "java", "zip", "rar", "7z", "ttf", "otf" };
    /// <summary>İçinde belge, resim ya da program olan sıradan arşivler Arcade oyunu sanılmasın.</summary>
    static bool MaybeArcade(ArchiveFile a) => a.Files.Count > 0 && !a.Files.Any(e => NotRoms.Contains(Ext(e.Name)));
    static bool LooksArcade(IReadOnlyList<ArchiveFile.Entry> files) => files.Count > 3 && files.All(f => !ConsoleRoms.Contains(Ext(f.Name)) && Ext(f.Name) is not ("cue" or "gdi" or "iso"));

    static void TryDeleteTemp(string p)
    {
        try { if (Path.GetFullPath(p).StartsWith(Path.GetFullPath(TempDir))) Directory.Delete(Path.GetDirectoryName(p)!, true); } catch { }
    }

    public static void Cleanup() { try { if (Directory.Exists(TempDir)) Directory.Delete(TempDir, true); var root = Path.GetDirectoryName(TempDir)!; if (Directory.Exists(root) && !Directory.EnumerateFileSystemEntries(root).Any()) Directory.Delete(root); } catch { } }
    static void CleanTemp() { Sums.Clear(); }
    /// <summary>Çökme ya da elektrik kesintisinden kalan yarım kopyalar açılışta silinir.</summary>
    public static void CleanStale()
    {
        static bool Gone(string n) { if (!int.TryParse(n, out var id) || id == Environment.ProcessId) return false; try { using var p = System.Diagnostics.Process.GetProcessById(id); return !p.ProcessName.Contains("OpenEmu", StringComparison.OrdinalIgnoreCase); } catch (ArgumentException) { return true; } }
        var root = Path.Combine(Library.Root, TempRoot);
        try { if (Directory.Exists(root)) { foreach (var d in Directory.GetDirectories(root)) if (Gone(Path.GetFileName(d))) Directory.Delete(d, true); if (!Directory.EnumerateFileSystemEntries(root).Any()) Directory.Delete(root); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"geçici klasör: {e.Message}"); }
    }
    static bool InLibrary(string path) => Path.GetFullPath(path).StartsWith(Path.GetFullPath(Library.RomsDir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <param name="staged">Özeti çıkarılırken geçici klasöre kopyalanmış olan dosya; yalnızca yerine taşınır.</param>
    static string Store(string path, GameSystem system, bool copy, bool temp, string? staged, CancellationToken ct)
    {
        if (!copy) return Path.GetFullPath(path);
        var full = Path.GetFullPath(path);
        if (InLibrary(path)) return full;
        var dir = Paths.Ensure(Path.Combine(Library.RomsDir, Paths.SafeName(system.Name)));
        var refs = Disc.References(path).Where(File.Exists).ToList();
        if (refs.Count == 0)
        {
            var dst = Paths.Unique(Path.Combine(dir, Path.GetFileName(path)));
            if (staged is not null || temp) { File.Move(staged ?? path, dst); return dst; }
            var part = Path.Combine(Paths.Ensure(Path.Combine(TempDir, Guid.NewGuid().ToString("N"))), Path.GetFileName(path)); Transfer.NeedSpace(Library.Root, SizeOf(path)); Transfer.Begin(Transfer.Phase.Copying, SizeOf(path));
            Transfer.Copy(path, part, false, ct); File.Move(part, dst); TryDeleteTemp(part); return dst;
        }
        // Çok parçalı disk: hepsi geçici klasörde toplanır, tamamlanınca klasör yerine taşınır.
        var gameDir = Paths.Ensure(Path.Combine(TempDir, Guid.NewGuid().ToString("N"))); var all = refs.Append(full).Distinct().ToList(); var bytes = all.Sum(SizeOf);
        if (!temp) { Transfer.NeedSpace(Library.Root, bytes); Transfer.Begin(Transfer.Phase.Copying, bytes); }
        File.WriteAllText(Path.Combine(gameDir, ".oedisc"), "");
        var baseDir = Path.GetDirectoryName(full)!;
        try { foreach (var f in all)
        {
            var rel = Path.GetRelativePath(baseDir, f);
            if (rel.StartsWith("..") || Path.IsPathRooted(rel)) rel = Path.GetFileName(f);
            var dst = Path.Combine(gameDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            if (temp) File.Move(f, dst, true); else Transfer.Copy(f, dst, false, ct);
        } }
        catch { if (!temp) try { Directory.Delete(gameDir, true); } catch (IOException) { } throw; }
        var home = Paths.Unique(Path.Combine(dir, Paths.SafeName(Path.GetFileNameWithoutExtension(path)))); Directory.Move(gameDir, home); return Path.Combine(home, Path.GetFileName(path));
    }

    // ---- Sistem belirleme ----

    static List<GameSystem> Detect(string path, string ext)
    {
        var c = Systems.Enabled.Where(s => s.Extensions.Contains(ext)).ToList();
        if (ext == "com") { var kind = Disc.ReadAt(path, 0, 2) is [0xFF, 0xFF] ? "atari8bit" : "dos"; return c.FirstOrDefault(s => s.ShortId == kind) is { } one ? new() { one } : c; } // Atari programları FF FF ile başlar
        if (ext == "wad") return Disc.ReadAt(path, 0, 4) is [(byte)'I' or (byte)'P', (byte)'W', (byte)'A', (byte)'D'] ? new() : c; // Doom verisi
        if (c.Count <= 1 && ext is not ("cue" or "ccd" or "m3u" or "iso" or "gdi" or "cdi" or "rvz" or "gcz" or "ciso")) return c;

        if (ext is "cue" or "ccd" or "m3u" or "iso" or "ciso" or "gcm" or "rvz" or "gcz")
        {
            var found = Disc.Identify(path);
            if (found is not null) return Systems.Get("openemu.system." + found) is { Enabled: true } s ? new() { s } : new();
            return c;
        }
        var head = Disc.ReadAt(path, 0, 0x10100);
        string? id = ext switch
        {
            "bin" or "rom" or "md" or "gen" or "smd" => DetectCart(head, new FileInfo(path).Length),
            _ => null
        };
        if (id is not null && c.FirstOrDefault(s => s.ShortId == id) is { } hit) return new() { hit };
        return c;
    }

    static string? DetectCart(byte[] h, long size)
    {
        string At(int o, int n) => o + n <= h.Length ? Encoding.ASCII.GetString(h, o, n) : "";
        var sega = At(0x100, 16);
        if (sega.StartsWith("SEGA 32X")) return "32x";
        if (sega.StartsWith("SEGA") || sega.StartsWith(" SEGA")) return "sg";
        if (size > 1 && At(0, 11).Contains("GCE")) return "vectrex";
        if (h.Length > 2 && (h[0] == 0xAA && h[1] == 0x55 || h[0] == 0x55 && h[1] == 0xAA)) return "colecovision";
        if (h.Length > 2 && h[0] == (byte)'A' && h[1] == (byte)'B') return "msx";
        return null;
    }
}

/// <summary>CD/DVD görüntüsü yardımcıları.</summary>
public static class Disc
{
    /// <summary>Bozuk cue/gdi dosyaları ve ECM ile sıkıştırılmış parçalar (OEDiscDescriptor, OECUESheet, OEDreamcastGDI denetimleri).</summary>
    public static (Importer.FailKind Kind, string Detail)? Check(string path)
    {
        var ext = Importer.Ext(path); if (ext is not ("cue" or "gdi" or "m3u" or "bin" or "iso" or "img")) return null;
        byte[] head; try { using var f = File.OpenRead(path); head = new byte[(int)Math.Min(f.Length, 1 << 20)]; f.ReadExactly(head); } catch (UnauthorizedAccessException) { return (Importer.FailKind.NoPermission, ""); }
        if (IsEcm(head)) return (Importer.FailKind.Ecm, ""); if (ext is "bin" or "iso" or "img") return null;
        var utf16 = head is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..]; if (!utf16 && head.Contains((byte)0)) return (Importer.FailKind.NotText, "");
        var lines = File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0).ToList(); var refs = References(path).ToList();
        if (ext == "cue" && (refs.Count == 0 || !lines.Any(l => Regex.IsMatch(l, @"^TRACK\s+\d+\s+\S+", RegexOptions.IgnoreCase)) || !lines.Any(l => Regex.IsMatch(l, @"^INDEX\s+\d+\s+\d+:\d+:\d+", RegexOptions.IgnoreCase)))) return (Importer.FailKind.BadCue, "");
        if (ext == "gdi" && (lines.Count == 0 || !int.TryParse(lines[0], out var n) || n < 1 || refs.Count != n)) return (Importer.FailKind.BadGdi, "");
        if (ext != "m3u" && refs.FirstOrDefault(r => File.Exists(r) && (Importer.Ext(r) == "ecm" || IsEcm(ReadAt(r, 0, 4)))) is { } ecm) return (Importer.FailKind.Ecm, Path.GetFileName(ecm));
        return null;
    }
    // Bozuk satırlar (metin olmayan dosya) yol sayılmasın.
    static string[] Lines(string path) { try { return File.ReadAllLines(path).Where(l => !l.Contains('\0')).ToArray(); } catch { return Array.Empty<string>(); } }
    static bool IsEcm(byte[] h) => h is [(byte)'E', (byte)'C', (byte)'M', 0, ..];

    public static byte[] ReadAt(string path, long offset, int count)
    {
        try
        {
            using var f = File.OpenRead(path);
            if (offset >= f.Length) return Array.Empty<byte>();
            f.Seek(offset, SeekOrigin.Begin);
            var b = new byte[(int)Math.Min(count, f.Length - offset)]; f.ReadExactly(b); return b;
        }
        catch { return Array.Empty<byte>(); }
    }

    /// <summary>cue/gdi/m3u/ccd dosyasının bağlı olduğu diğer dosyalar.</summary>
    public static IEnumerable<string> References(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        string[] lines;
        switch (Importer.Ext(path))
        {
            case "cue":
                lines = Lines(path);
                foreach (var l in lines)
                {
                    var m = Regex.Match(l, "^\\s*FILE\\s+(?:\"([^\"]+)\"|(\\S+))", RegexOptions.IgnoreCase);
                    if (m.Success) yield return Resolve(dir, m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
                }
                break;
            case "gdi":
                lines = Lines(path);
                foreach (var l in lines.Skip(1))
                {
                    var m = Regex.Match(l.Trim(), "^\\d+\\s+\\d+\\s+\\d+\\s+\\d+\\s+(?:\"([^\"]+)\"|(\\S+))");
                    if (m.Success) yield return Resolve(dir, m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
                }
                break;
            case "m3u":
                lines = Lines(path);
                foreach (var l in lines.Select(x => x.Trim()).Where(x => x.Length > 0 && x[0] != '#'))
                {
                    var f = Resolve(dir, l);
                    yield return f;
                    if (Importer.Ext(f) is "cue" or "ccd") foreach (var r in References(f)) yield return r;
                }
                break;
            case "ccd":
                foreach (var e in new[] { ".img", ".sub" }) yield return Path.ChangeExtension(Path.GetFullPath(path), e);
                break;
        }
    }

    static string Resolve(string dir, string name)
    {
        var p = Path.Combine(dir, name.Replace('\\', Path.DirectorySeparatorChar));
        if (File.Exists(p)) return p;
        // Linux'ta büyük/küçük harf farkı.
        var hit = Directory.Exists(dir) ? Directory.EnumerateFiles(dir).FirstOrDefault(f => Path.GetFileName(f).Equals(Path.GetFileName(p), StringComparison.OrdinalIgnoreCase)) : null;
        return hit ?? p;
    }

    /// <summary>Listenin (m3u, cue, ccd, gdi) gösterdiği ilk parça; dosya liste değilse kendisi.</summary>
    public static string? FirstTrack(string path)
    {
        for (var depth = 0; depth < 3 && Importer.Ext(path) is "m3u" or "cue" or "ccd" or "gdi"; depth++) { if (References(path).FirstOrDefault(File.Exists) is not { } next) return null; path = next; }
        return path;
    }

    /// <summary>Diskteki kullanıcı verisi: 2048 baytlık sektörler ya da ham 2352 baytlık (kip 1/2) sektörler.</summary>
    static byte[] Sectors(FileStream f, int first, int bytes)
    {
        var head = new byte[16]; f.Seek(0, SeekOrigin.Begin); f.ReadAtLeast(head, 16, false); var raw = head[0] == 0 && head[1] == 0xFF && head[10] == 0xFF && head[11] == 0; int size = raw ? 2352 : 2048, skip = raw ? head[15] == 1 ? 16 : 24 : 0;
        var b = new byte[bytes]; for (var n = 0; n * 2048 < bytes; n++) { f.Seek((long)(first + n) * size + skip, SeekOrigin.Begin); f.ReadAtLeast(b.AsSpan(n * 2048, Math.Min(2048, bytes - n * 2048)), 1, false); } return b;
    }

    /// <summary>PlayStation diskinin kodu (SYSTEM.CNF'deki açılış dosyasından): "SLUS-00402".</summary>
    public static string? PlayStationSerial(string path)
    {
        if (FirstTrack(path) is not { } track || Importer.Ext(track) == "chd") return null; using var f = File.OpenRead(track); var pvd = Sectors(f, 16, 2048); if (Encoding.ASCII.GetString(pvd, 1, 5) != "CD001") return null;
        var dir = Sectors(f, BitConverter.ToInt32(pvd, 158), Math.Clamp(BitConverter.ToInt32(pvd, 166), 0, 1 << 18));
        for (var i = 0; i + 34 < dir.Length;)
        {
            int len = dir[i]; if (len == 0) { i = (i / 2048 + 1) * 2048; continue; } // kayıtlar sektör sınırını aşmaz
            int n = dir[i + 32]; if (i + 33 + n > dir.Length) return null;
            if (Encoding.ASCII.GetString(dir, i + 33, n).StartsWith("SYSTEM.CNF", StringComparison.OrdinalIgnoreCase))
            {
                var m = Regex.Match(Encoding.ASCII.GetString(Sectors(f, BitConverter.ToInt32(dir, i + 2), Math.Clamp(BitConverter.ToInt32(dir, i + 10), 0, 4096))), @"BOOT\s*=\s*cdrom:.*?([A-Z]{4})[_\-]?(\d{3})\.?(\d{2})", RegexOptions.IgnoreCase);
                return m.Success ? $"{m.Groups[1].Value.ToUpperInvariant()}-{m.Groups[2].Value}{m.Groups[3].Value}" : null;
            }
            i += len;
        }
        return null;
    }

    /// <summary>Saturn diskinin kodu (disk başlığından): "T-8109H-50".</summary>
    public static string? SaturnSerial(string path)
    {
        if (FirstTrack(path) is not { } track || Importer.Ext(track) == "chd") return null; using var f = File.OpenRead(track); var h = Encoding.ASCII.GetString(Sectors(f, 0, 64)); return h.StartsWith("SEGA SEGASATURN") ? h.Substring(32, 10).Trim() : null;
    }

    /// <summary>Disk içeriğinden sistemi bulur; bulunamazsa null.</summary>
    public static string? Identify(string path)
    {
        var ext = Importer.Ext(path);
        var data = path;
        for (var depth = 0; depth < 3 && ext is "m3u" or "cue" or "ccd"; depth++)
        {
            var refs = References(data).Where(File.Exists).ToList();
            // PC Engine CD'lerinde ilk parça ses olabilir: en büyük bin dosyasına da bakılır.
            var next = refs.FirstOrDefault();
            if (next is null) return null;
            if (ext == "cue" && refs.Count > 1)
                foreach (var r in refs) if (IdentifyData(r) is { } id) return id;
            data = next; ext = Importer.Ext(data);
            if (ext is "adf" or "adz" or "dms" or "ipf" or "fdi" or "hdf") return "amiga"; if (ext is "ima" or "vhd" || ext == "img" && Importer.Ext(path) == "m3u") return "dos";
        }
        return IdentifyData(data);
    }

    static string? IdentifyData(string file)
    {
        var h = ReadAt(file, 0, 0x20000);
        if (h.Length < 0x200) return null;
        // GameCube / Wii: disk imzası; sıkıştırılmış biçimlerde tür alanı.
        bool Sig(int o, uint v) => h.Length >= o + 4 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(o)) == v;
        foreach (var o in Sig(0, 0x4349534F) ? new[] { 0, 0x8000 } : new[] { 0 }) { if (Sig(o + 0x18, 0x5D1C9EA3)) return "wii"; if (Sig(o + 0x1C, 0xC2339F3D)) return "gc"; } // CISO: disk 0x8000'de başlar
        if (Sig(0, 0x52565A01) || Sig(0, 0x57494101)) return Sig(0x48, 2) ? "wii" : "gc"; if (Sig(0, 0x01C00BB1)) return h[4] == 1 ? "wii" : "gc"; // RVZ/WIA, GCZ
        var t = Encoding.Latin1.GetString(h);
        if (t.Contains("SEGADISCSYSTEM")) return "scd";
        if (t.Contains("SEGA SEGASATURN")) return "saturn";
        if (t.Contains("SEGA SEGAKATANA")) return "dc";
        if (t.Contains("PC-FX:Hu_CD-ROM")) return "pcfx";
        if (t.Contains("PC Engine CD-ROM SYSTEM")) return "pcecd";
        if (t.Contains("PSP GAME")) return "psp";
        // Opera dosya sistemi (3DO): 01 5A 5A 5A 5A 5A 01
        for (var o = 0; o <= 0x10; o += 0x10)
            if (h.Length > o + 7 && h[o] == 1 && h[o + 1] == 0x5A && h[o + 2] == 0x5A && h[o + 3] == 0x5A && h[o + 4] == 0x5A && h[o + 5] == 0x5A) return "3do";
        if (t.Contains("PLAYSTATION") || t.Contains("Sony Computer Entertainment"))
        {
            // PS2 diskleri 2048 baytlık sektörlü ISO/DVD'dir ve SYSTEM.CNF içinde BOOT2 geçer.
            var more = Encoding.Latin1.GetString(ReadAt(file, 0, 4 * 1024 * 1024));
            return more.Contains("BOOT2") ? "ps2" : "psx";
        }
        return null;
    }
}
