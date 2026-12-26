using System.Globalization;
using Microsoft.Data.Sqlite;

namespace OpenEmu.Core;

public sealed class Game
{
    public long Id;
    public string SystemId = "";
    /// <summary>Dosya adından gelen ad; "Show ROM Names" açıkken gösterilir.</summary>
    public string RawName = "";
    /// <summary>OpenVGDB'den gelen gerçek oyun adı.</summary>
    public string? Title;
    /// <summary>Görünen ad (OEDBGame.displayName).</summary>
    public string Name { get => Library.ShowTitles ? Title ?? RawName : RawName; set { if (Library.ShowTitles && Title is not null) Title = value; else RawName = value; } }
    static readonly string[] Articles = { "A ", "An ", "Das ", "Der ", "Gli ", "L'", "La ", "Las ", "Le ", "Les ", "Los ", "The ", "Un " };
    /// <summary>Sıralamada baştaki tanımlık yok sayılır (OEDBGame.cleanDisplayName): The Legend of Zelda → L.</summary>
    public string SortName { get { var n = Name; foreach (var a in Articles) if (n.Length > a.Length && n.StartsWith(a, StringComparison.Ordinal)) return n[a.Length..]; return n; } }
    public string RomPath = "";       // kütüphane içindeyse köke göreli
    public string Md5 = "";
    public string? SourceUrl;         // homebrew: ilk oynayışta indirilir
    public string? Box;               // Artwork klasörüne göreli dosya adı
    public string? Description;
    public int Rating;
    public int PlayCount;
    public double PlayTime;
    public DateTime Added = DateTime.Now;
    public DateTime? LastPlayed;
    public bool Downloading;          // kapak indiriliyor göstergesi

    public GameSystem? System => Systems.Get(SystemId);
    public string FullPath => Library.Absolute(RomPath);
    public bool FileMissing => SourceUrl is null && !File.Exists(FullPath);
    public string? BoxPath => Box is null ? null : Path.Combine(Library.ArtworkDir, Box);
}

public sealed class SaveState
{
    public const string AutoName = "OESpecialState_auto", QuickName = "OESpecialState_quick";
    public long Id; public long GameId; public string Name = ""; public string Dir = ""; public string CoreId = ""; public DateTime Time;
    public string FullDir => Library.Absolute(Dir);
    public string StateFile => Path.Combine(FullDir, "State");
    public string ShotFile => Path.Combine(FullDir, "ScreenShot.png");
    public const string Prefix = "OESpecialState_", Extension = ".oesavestate";
    public static string Quick(int slot) => slot == 0 ? QuickName : QuickName + slot;
    public string InfoFile => Path.Combine(FullDir, "Info.plist");
    public bool IsSpecial => Name.StartsWith(Prefix);
    public bool IsQuick => Name.StartsWith(QuickName);
    public string DisplayName => Name == AutoName ? L.T("Auto Save State") : Name == QuickName ? L.T("Quick Save State") : IsQuick ? L.F("Quick Save, Slot %@", Name[QuickName.Length..]) : Name;
}

public sealed class Screenshot
{
    public long Id; public long GameId; public string Name = ""; public string File = ""; public DateTime Time;
    public string FullPath => Library.Absolute(File);
}

public enum CollectionKind { AllGames, RecentlyAdded, Normal }

public sealed class Collection
{
    public long Id; public string Name = ""; public CollectionKind Kind = CollectionKind.Normal; public HashSet<long> GameIds = new();
    public bool Editable => Kind == CollectionKind.Normal;
}

/// <summary>SQLite üzerinde duran oyun kütüphanesi. Tüm erişim UI iş parçacığındandır.</summary>
public static class Library
{
    static SqliteConnection _db = null!;
    public static string Root { get; private set; } = "";
    public static string RomsDir => Path.Combine(Root, "roms");
    public static string ArtworkDir => Path.Combine(Root, "Artwork");
    public static string StatesDir => Path.Combine(Root, "Save States");
    public static string ShotsDir => Path.Combine(Root, "Screenshots");
    public static string BatteryDir => Path.Combine(Root, "Battery Saves");

    public static readonly List<Game> Games = new();
    public static readonly List<SaveState> States = new();
    public static readonly List<Screenshot> Shots = new();
    public static readonly List<Collection> UserCollections = new();
    public static readonly Collection AllGames = new() { Kind = CollectionKind.AllGames, Id = -1 };
    public static readonly Collection Recent = new() { Kind = CollectionKind.RecentlyAdded, Id = -2 };

    /// <summary>Oyunlar, kayıtlar veya koleksiyonlar değiştiğinde tetiklenir.</summary>
    public static event Action? Changed;
    public static void NotifyChanged() => Changed?.Invoke();
    /// <summary>Ayarın önbelleği: sıralama sırasında binlerce kez okunur.</summary>
    public static bool ShowTitles { get; private set; } = Settings.ShowTitles;
    static Library() => Settings.Changed += k => { if (k == "displayGameTitle") { ShowTitles = Settings.ShowTitles; NotifyChanged(); } };

    public static string Absolute(string p) => Path.IsPathRooted(p) ? p : Path.GetFullPath(Path.Combine(Root, p));
    public static string Relative(string p)
    {
        var r = Path.GetRelativePath(Root, p);
        return r.StartsWith("..") || Path.IsPathRooted(r) ? p : r.Replace('\\', '/');
    }

    public static void Open()
    {
        Root = Settings.Get("databasePath", Paths.DefaultLibrary);
        try { Paths.Ensure(Root); }
        catch (Exception e) { Log.Write($"kütüphane açılamadı ({Root}): {e.Message}"); Root = Paths.Ensure(Paths.DefaultLibrary); }
        foreach (var d in new[] { RomsDir, ArtworkDir, StatesDir, ShotsDir, BatteryDir }) Paths.Ensure(d);
        AllGames.Name = L.T("All Games"); Recent.Name = L.T("Recently Added");

        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(Root, "Library.sqlite"), Pooling = false }.ToString());
        _db.Open();
        Exec("PRAGMA journal_mode=WAL");
        Exec("PRAGMA synchronous=NORMAL");
        Exec("""
            CREATE TABLE IF NOT EXISTS games(id INTEGER PRIMARY KEY, system TEXT NOT NULL, name TEXT NOT NULL, path TEXT NOT NULL, md5 TEXT NOT NULL, url TEXT, box TEXT,
                description TEXT, rating INTEGER NOT NULL DEFAULT 0, playCount INTEGER NOT NULL DEFAULT 0, playTime REAL NOT NULL DEFAULT 0, added TEXT NOT NULL, lastPlayed TEXT);
            CREATE INDEX IF NOT EXISTS games_md5 ON games(md5);
            CREATE TABLE IF NOT EXISTS states(id INTEGER PRIMARY KEY, game INTEGER NOT NULL REFERENCES games(id) ON DELETE CASCADE, name TEXT NOT NULL, dir TEXT NOT NULL, core TEXT NOT NULL, time TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS screenshots(id INTEGER PRIMARY KEY, game INTEGER NOT NULL REFERENCES games(id) ON DELETE CASCADE, name TEXT NOT NULL, file TEXT NOT NULL, time TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS collections(id INTEGER PRIMARY KEY, name TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS collection_games(collection INTEGER NOT NULL REFERENCES collections(id) ON DELETE CASCADE, game INTEGER NOT NULL REFERENCES games(id) ON DELETE CASCADE, PRIMARY KEY(collection, game));
            PRAGMA foreign_keys=ON;
            """);
        using (var c = Cmd("SELECT COUNT(*) FROM pragma_table_info('games') WHERE name='title'")) if ((long)c.ExecuteScalar()! == 0) Exec("ALTER TABLE games ADD COLUMN title TEXT");
        Load();
    }

    public static void Close() { _db?.Dispose(); }

    static string D(DateTime t) => t.ToString("O", CultureInfo.InvariantCulture);
    static DateTime D(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    static SqliteCommand Cmd(string sql, params object?[] args)
    {
        var c = _db.CreateCommand(); c.CommandText = sql;
        for (var i = 0; i < args.Length; i++) c.Parameters.AddWithValue($"${i}", args[i] ?? DBNull.Value);
        return c;
    }
    static void Exec(string sql, params object?[] args) { using var c = Cmd(sql, args); c.ExecuteNonQuery(); }
    static long Insert(string sql, params object?[] args) { using var c = Cmd(sql + " RETURNING id", args); return (long)c.ExecuteScalar()!; }

    static void Load()
    {
        Games.Clear(); States.Clear(); Shots.Clear(); UserCollections.Clear();
        using (var r = Cmd("SELECT id,system,name,path,md5,url,box,description,rating,playCount,playTime,added,lastPlayed,title FROM games").ExecuteReader())
            while (r.Read())
                Games.Add(new Game
                {
                    Id = r.GetInt64(0), SystemId = r.GetString(1), RawName = r.GetString(2), Title = r.IsDBNull(13) ? null : r.GetString(13), RomPath = r.GetString(3), Md5 = r.GetString(4),
                    SourceUrl = r.IsDBNull(5) ? null : r.GetString(5), Box = r.IsDBNull(6) ? null : r.GetString(6), Description = r.IsDBNull(7) ? null : r.GetString(7),
                    Rating = r.GetInt32(8), PlayCount = r.GetInt32(9), PlayTime = r.GetDouble(10), Added = D(r.GetString(11)), LastPlayed = r.IsDBNull(12) ? null : D(r.GetString(12))
                });
        using (var r = Cmd("SELECT id,game,name,dir,core,time FROM states").ExecuteReader())
            while (r.Read()) States.Add(new SaveState { Id = r.GetInt64(0), GameId = r.GetInt64(1), Name = r.GetString(2), Dir = r.GetString(3), CoreId = r.GetString(4), Time = D(r.GetString(5)) });
        using (var r = Cmd("SELECT id,game,name,file,time FROM screenshots").ExecuteReader())
            while (r.Read()) Shots.Add(new Screenshot { Id = r.GetInt64(0), GameId = r.GetInt64(1), Name = r.GetString(2), File = r.GetString(3), Time = D(r.GetString(4)) });
        using (var r = Cmd("SELECT id,name FROM collections ORDER BY name COLLATE NOCASE").ExecuteReader())
            while (r.Read()) UserCollections.Add(new Collection { Id = r.GetInt64(0), Name = r.GetString(1) });
        using (var r = Cmd("SELECT collection,game FROM collection_games").ExecuteReader())
            while (r.Read()) UserCollections.FirstOrDefault(c => c.Id == r.GetInt64(0))?.GameIds.Add(r.GetInt64(1));
        // Klasörü elle silinmiş kayıtlar görünmesin.
        States.RemoveAll(s => !File.Exists(s.StateFile));
        Shots.RemoveAll(s => !File.Exists(s.FullPath));
    }

    public static Game? Find(long id) => Games.FirstOrDefault(g => g.Id == id);
    public static Game? FindMd5(string md5, string system) => Games.FirstOrDefault(g => g.Md5 == md5 && g.SystemId == system);

    public static IEnumerable<Game> GamesIn(object? source) => source switch
    {
        GameSystem s => Games.Where(g => g.SystemId == s.Id),
        Collection { Kind: CollectionKind.AllGames } => Games.Where(g => g.System is not null),
        Collection { Kind: CollectionKind.RecentlyAdded } => Games.Where(g => g.System is not null).OrderByDescending(g => g.Added).Take(30),
        Collection c => Games.Where(g => c.GameIds.Contains(g.Id)),
        _ => Enumerable.Empty<Game>()
    };

    public static void Add(Game g)
    {
        g.Id = Insert("INSERT INTO games(system,name,path,md5,url,box,description,rating,playCount,playTime,added,lastPlayed,title) VALUES($0,$1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12)",
            g.SystemId, g.RawName, g.RomPath, g.Md5, g.SourceUrl, g.Box, g.Description, g.Rating, g.PlayCount, g.PlayTime, D(g.Added), g.LastPlayed is { } t ? D(t) : null, g.Title);
        Games.Add(g);
    }

    public static void Save(Game g) => Exec(
        "UPDATE games SET system=$0,name=$1,path=$2,md5=$3,url=$4,box=$5,description=$6,rating=$7,playCount=$8,playTime=$9,added=$10,lastPlayed=$11,title=$12 WHERE id=$13",
        g.SystemId, g.RawName, g.RomPath, g.Md5, g.SourceUrl, g.Box, g.Description, g.Rating, g.PlayCount, g.PlayTime, D(g.Added), g.LastPlayed is { } t ? D(t) : null, g.Title, g.Id);

    /// <summary>Oyunu kütüphaneden çıkarır. Yalnızca kütüphane klasörü içindeki dosyalar silinir.</summary>
    public static void Delete(Game g)
    {
        foreach (var s in States.Where(s => s.GameId == g.Id).ToList()) DeleteState(s);
        foreach (var s in Shots.Where(s => s.GameId == g.Id).ToList()) DeleteShot(s);
        if (g.RomPath.Length > 0 && !Path.IsPathRooted(g.RomPath)) DeleteRomFiles(g);
        if (g.BoxPath is { } b) TryDelete(b);
        Exec("DELETE FROM games WHERE id=$0", g.Id);
        foreach (var c in UserCollections) c.GameIds.Remove(g.Id);
        Games.Remove(g);
    }

    static void DeleteRomFiles(Game g)
    {
        var path = g.FullPath;
        // Diskli oyunlar kendi alt klasöründe tutulur (roms/<sistem>/<oyun>/...).
        var dir = Path.GetDirectoryName(path)!; var systemDir = Path.GetDirectoryName(dir);
        if (systemDir is not null && string.Equals(Path.GetDirectoryName(systemDir), Path.GetFullPath(RomsDir), StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(dir, ".oedisc")))
        {
            try { Trash.Move(dir); } catch (Exception e) { Log.Write($"silinemedi {dir}: {e.Message}"); }
        }
        else TryDelete(path);
    }

    static void TryDelete(string p)
    {
        try { if (File.Exists(p)) Trash.Move(p); } catch (Exception e) { Log.Write($"silinemedi {p}: {e.Message}"); }
    }

    public static Collection AddCollection(string? name, IEnumerable<Game>? games = null)
    {
        var baseName = name ?? L.T("New Collection"); var n = baseName;
        for (var i = 1; UserCollections.Any(c => c.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase)); i++) n = $"{baseName} {i}";
        var col = new Collection { Name = n };
        col.Id = Insert("INSERT INTO collections(name) VALUES($0)", n);
        UserCollections.Add(col);
        if (games is not null) AddTo(col, games);
        SortCollections();
        return col;
    }

    static void SortCollections() => UserCollections.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
    public static void Rename(Collection c, string name) { c.Name = name; Exec("UPDATE collections SET name=$0 WHERE id=$1", name, c.Id); SortCollections(); }
    public static void Delete(Collection c) { Exec("DELETE FROM collections WHERE id=$0", c.Id); UserCollections.Remove(c); }
    public static void AddTo(Collection c, IEnumerable<Game> games)
    {
        foreach (var g in games) if (c.GameIds.Add(g.Id)) Exec("INSERT OR IGNORE INTO collection_games VALUES($0,$1)", c.Id, g.Id);
    }
    public static void RemoveFrom(Collection c, IEnumerable<Game> games)
    {
        foreach (var g in games) if (c.GameIds.Remove(g.Id)) Exec("DELETE FROM collection_games WHERE collection=$0 AND game=$1", c.Id, g.Id);
    }

    public static IEnumerable<SaveState> StatesFor(Game g) => States.Where(s => s.GameId == g.Id).OrderBy(s => s.Time);
    public static SaveState? Special(Game g, string name) => States.FirstOrDefault(s => s.GameId == g.Id && s.Name == name);

    public static SaveState WriteState(Game g, string name, string coreId, byte[] data, byte[]? png)
    {
        var existing = name.StartsWith("OESpecialState_") ? Special(g, name) : null;
        var st = existing ?? new SaveState { GameId = g.Id, Name = name };
        if (existing is null)
            st.Dir = Relative(Paths.Unique(Path.Combine(StatesDir, Paths.SafeName(g.System?.Name ?? g.SystemId), Paths.SafeName(g.Name), Paths.SafeName(name) + ".oesavestate")));
        Directory.CreateDirectory(st.FullDir);
        var tmp = st.StateFile + ".tmp";
        File.WriteAllBytes(tmp, data); File.Move(tmp, st.StateFile, true);
        if (png is not null) File.WriteAllBytes(st.ShotFile, png);
        st.CoreId = coreId; st.Time = DateTime.Now;
        if (existing is null)
        {
            st.Id = Insert("INSERT INTO states(game,name,dir,core,time) VALUES($0,$1,$2,$3,$4)", g.Id, name, st.Dir, coreId, D(st.Time));
            States.Add(st);
        }
        else Exec("UPDATE states SET core=$0,time=$1 WHERE id=$2", coreId, D(st.Time), st.Id);
        WriteInfo(st); return st;
    }

    /// <summary>Kayıt klasörünü tek başına taşınabilir yapan bilgi dosyası (orijinal .oesavestate biçimi).</summary>
    static void WriteInfo(SaveState s)
    {
        try { File.WriteAllText(s.InfoFile, Plist.Write(new() { ["Name"] = s.Name, ["Core Identifier"] = s.CoreId, ["Core Version"] = CoreStore.Get(s.CoreId)?.Version ?? "", ["ROM MD5"] = Find(s.GameId)?.Md5 ?? "", ["Version"] = "1.0", ["Timestamp"] = s.Time })); }
        catch (Exception e) { Log.Write($"kayıt bilgisi: {e.Message}"); }
    }

    /// <summary>Dışarıdan bırakılan .oesavestate klasörünü kütüphaneye kopyalar. Oyunu kütüphanede yoksa null.</summary>
    public static SaveState? ImportState(string dir)
    {
        var info = Path.Combine(dir, "Info.plist"); if (!File.Exists(Path.Combine(dir, "State")) || !File.Exists(info)) return null;
        if (States.FirstOrDefault(s => string.Equals(Path.GetFullPath(s.FullDir), Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase)) is { } known) return known;
        var p = Plist.Dict(File.ReadAllText(info)); string V(string k) => p.GetValueOrDefault(k)?.ToString() ?? "";
        if (V("Name").Length == 0 || Games.FirstOrDefault(g => g.Md5.Equals(V("ROM MD5"), StringComparison.OrdinalIgnoreCase)) is not { } game) return null;
        // Aynı adlı özel kayıt (otomatik/hızlı) varsa üzerine yazma, düz ada çevir.
        var name = V("Name"); if (name.StartsWith(SaveState.Prefix) && Special(game, name) is { } sp) name = sp.DisplayName;
        var shot = new[] { "ScreenShot.png", "ScreenShot" }.Select(n => Path.Combine(dir, n)).FirstOrDefault(File.Exists);
        var st = WriteState(game, name, V("Core Identifier"), File.ReadAllBytes(Path.Combine(dir, "State")), shot is null ? null : File.ReadAllBytes(shot));
        // Kaydın kendi tarihi korunur.
        if (DateTime.TryParse(V("Timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t)) { st.Time = t.ToLocalTime(); Exec("UPDATE states SET time=$0 WHERE id=$1", D(st.Time), st.Id); WriteInfo(st); }
        return st;
    }

    public static void Rename(SaveState s, string name) { s.Name = name; Exec("UPDATE states SET name=$0 WHERE id=$1", name, s.Id); WriteInfo(s); }
    public static void DeleteState(SaveState s)
    {
        try { if (Directory.Exists(s.FullDir)) Trash.Move(s.FullDir); } catch (Exception e) { Log.Write(e.Message); }
        Exec("DELETE FROM states WHERE id=$0", s.Id); States.Remove(s);
    }

    public static Screenshot AddShot(Game g, byte[] png)
    {
        var name = $"{g.Name} {DateTime.Now:yyyy-MM-dd HH.mm.ss}";
        var path = Paths.Unique(Path.Combine(ShotsDir, Paths.SafeName(name) + ".png"));
        File.WriteAllBytes(path, png);
        var s = new Screenshot { GameId = g.Id, Name = name, File = Relative(path), Time = DateTime.Now };
        s.Id = Insert("INSERT INTO screenshots(game,name,file,time) VALUES($0,$1,$2,$3)", g.Id, name, s.File, D(s.Time));
        Shots.Add(s);
        return s;
    }
    public static void Rename(Screenshot s, string name) { s.Name = name; Exec("UPDATE screenshots SET name=$0 WHERE id=$1", name, s.Id); }
    public static void DeleteShot(Screenshot s) { TryDelete(s.FullPath); Exec("DELETE FROM screenshots WHERE id=$0", s.Id); Shots.Remove(s); }

    // ---- Bakım (OELibraryDatabase+Maintenance.swift) ----
    /// <summary>Hiçbir oyunun kullanmadığı kapak dosyalarını çöpe taşır.</summary>
    public static int RemoveUntrackedArtwork()
    {
        var used = Games.Where(g => g.Box is not null).Select(g => g.Box!).ToHashSet(StringComparer.OrdinalIgnoreCase); var n = 0;
        foreach (var f in Directory.GetFiles(ArtworkDir)) if (!used.Contains(Path.GetFileName(f))) { TryDelete(f); n++; }
        return n;
    }
    /// <summary>Aynı içeriği ve aynı dosyayı gösteren fazladan kütüphane kayıtlarını kaldırır.</summary>
    public static int RemoveDuplicates()
    {
        var extra = Games.Where(g => g.Md5.Length > 0).GroupBy(g => (g.Md5, g.SystemId)).SelectMany(g => g.OrderByDescending(x => x.PlayTime).ThenBy(x => x.Added).Skip(1)).ToList();
        foreach (var g in extra) Delete(g);
        return extra.Count;
    }
    /// <summary>Dosyası artık bulunmayan kayıt durumlarını ve ekran görüntülerini listeden çıkarır.</summary>
    public static int RemoveBroken()
    {
        var states = new List<long>(); var shots = new List<long>();
        using (var c = Cmd("SELECT id,dir FROM states")) using (var r = c.ExecuteReader()) while (r.Read()) if (!File.Exists(Path.Combine(Absolute(r.GetString(1)), "State"))) states.Add(r.GetInt64(0));
        using (var c = Cmd("SELECT id,file FROM screenshots")) using (var r = c.ExecuteReader()) while (r.Read()) if (!File.Exists(Absolute(r.GetString(1)))) shots.Add(r.GetInt64(0));
        foreach (var id in states) { Exec("DELETE FROM states WHERE id=$0", id); States.RemoveAll(s => s.Id == id); }
        foreach (var id in shots) { Exec("DELETE FROM screenshots WHERE id=$0", id); Shots.RemoveAll(s => s.Id == id); }
        return states.Count + shots.Count;
    }
    public static int RemoveAutoSaves() { var a = States.Where(s => s.Name == SaveState.AutoName).ToList(); foreach (var s in a) DeleteState(s); return a.Count; }

    /// <summary>Kütüphaneyi yeni klasöre kopyalar, doğrular ve oraya geçer. Eski klasör yerinde bırakılır.</summary>
    public static async Task MoveTo(string newRoot, IProgress<double>? progress)
    {
        newRoot = Path.GetFullPath(newRoot);
        var old = Path.GetFullPath(Root);
        if (string.Equals(newRoot, old, StringComparison.OrdinalIgnoreCase)) return;
        if ((newRoot + Path.DirectorySeparatorChar).StartsWith(old + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(L.T("You can't move your library into one of its subfolders."));
        if (Directory.Exists(newRoot) && Directory.EnumerateFileSystemEntries(newRoot).Any())
            newRoot = Paths.Unique(Path.Combine(newRoot, "Game Library"));
        Exec("PRAGMA wal_checkpoint(TRUNCATE)");
        _db.Dispose();
        try
        {
            await Task.Run(() =>
            {
                var files = Directory.GetFiles(old, "*", SearchOption.AllDirectories);
                for (var i = 0; i < files.Length; i++)
                {
                    var dst = Path.Combine(newRoot, Path.GetRelativePath(old, files[i]));
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    File.Copy(files[i], dst, true);
                    progress?.Report((i + 1.0) / files.Length);
                }
            });
            Settings.Set("databasePath", newRoot);
        }
        finally { Open(); NotifyChanged(); }
    }
}

/// <summary>Dosyaları kalıcı silmek yerine çöp kutusuna taşır.</summary>
public static partial class Trash
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    struct SHFILEOPSTRUCT { public IntPtr hwnd; public uint wFunc; public string pFrom; public string? pTo; public ushort fFlags; public int fAnyOperationsAborted; public IntPtr hNameMappings; public string? lpszProgressTitle; }
    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int SHFileOperationW(ref SHFILEOPSTRUCT op);

    public static void Move(string path)
    {
        path = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows())
        {
            // FO_DELETE + FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI
            var op = new SHFILEOPSTRUCT { wFunc = 3, pFrom = path + "\0\0", fFlags = 0x40 | 0x10 | 0x4 | 0x400 };
            var r = SHFileOperationW(ref op);
            if (r != 0) throw new IOException($"SHFileOperation {r}");
            return;
        }
        // freedesktop.org çöp kutusu belirtimi
        var data = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } x ? x : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share");
        var files = Paths.Ensure(Path.Combine(data, "Trash/files")); var info = Paths.Ensure(Path.Combine(data, "Trash/info"));
        var dst = Paths.Unique(Path.Combine(files, Path.GetFileName(path)));
        File.WriteAllText(Path.Combine(info, Path.GetFileName(dst) + ".trashinfo"), $"[Trash Info]\nPath={Uri.EscapeDataString(path).Replace("%2F", "/")}\nDeletionDate={DateTime.Now:yyyy-MM-ddTHH:mm:ss}\n");
        if (Directory.Exists(path)) Directory.Move(path, dst); else File.Move(path, dst);
    }
}
