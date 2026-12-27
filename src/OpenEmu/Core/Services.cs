using System.IO.Compression;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia.Threading;
using Microsoft.Data.Sqlite;

namespace OpenEmu.Core;

public static class Net
{
    public static readonly HttpClient Http = Create();
    static HttpClient Create()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        h.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("OpenEmu", "0.1"));
        return h;
    }

    public static async Task Download(string url, string dest, IProgress<double>? progress, CancellationToken ct = default)
    {
        using var r = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        r.EnsureSuccessStatusCode();
        var total = r.Content.Headers.ContentLength ?? 0;
        var tmp = dest + ".part";
        await using (var src = await r.Content.ReadAsStreamAsync(ct))
        await using (var dst = File.Create(tmp))
        {
            var buf = new byte[81920]; long done = 0; int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct); done += n;
                if (total > 0) progress?.Report((double)done / total);
            }
            if (total > 0 && done != total) throw new IOException("eksik indirme");
        }
        File.Move(tmp, dest, true);
    }
}

/// <summary>Bir libretro çekirdeği. Orijinalde her sistem için kullanılan çekirdeğin karşılığı ilk sırada durur.</summary>
public sealed class CoreInfo
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string[] SystemIds { get; init; }
    public string Project { get; init; } = "";
    /// <summary>Çekirdeğin yanında istediği dosya paketi (libretro "assets/system") ve kurulu olduğunu gösteren dosya.</summary>
    public (string Zip, string Probe)? Assets => Id switch
    {
        "dolphin" => ("Dolphin.zip", "dolphin-emu/Sys/codehandler.bin"), "ppsspp" => ("PPSSPP.zip", "PPSSPP/ppge_atlas.zim"),
        "bluemsx" => ("blueMSX.zip", "Databases/msxromdb.xml"), "pcsx2" => ("LRPS2.zip", "pcsx2/resources"), _ => null
    };
    public bool AssetsReady => Assets is not { } a || Path.Exists(Path.Combine(Paths.Bios, a.Probe));
    public double? Downloading { get; set; }
    public bool HasUpdate { get; set; }
    /// <summary>Yerine bakımı süren bir çekirdek geçti: yalnızca kuruluysa listelenir, eski kayıtlar açılmaya devam eder.</summary>
    public bool Legacy { get; init; }
    static string Suffix => OperatingSystem.IsWindows() ? ".dll" : OperatingSystem.IsMacOS() ? ".dylib" : ".so";
    public string FileName => $"{Id}_libretro{Suffix}";
    public string FilePath
    {
        get
        {
            // Uygulamayla birlikte dağıtılan çekirdekler de desteklenir.
            var bundled = Path.Combine(AppContext.BaseDirectory, "cores", FileName);
            var user = Path.Combine(Paths.Cores, FileName);
            return File.Exists(user) || !File.Exists(bundled) ? user : bundled;
        }
    }
    public bool Installed => File.Exists(FilePath);
    public string Version { get => Settings.Get($"coreVersion.{Id}", ""); set => Settings.Set($"coreVersion.{Id}", value); }
    public IEnumerable<GameSystem> SystemList => SystemIds.Select(s => Systems.Get("openemu.system." + s)).OfType<GameSystem>();

    public string DownloadUrl
    {
        get
        {
            var arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? (OperatingSystem.IsWindows() ? "arm64" : "aarch64") : "x86_64";
            var os = OperatingSystem.IsWindows() ? "windows" : "linux";
            return $"https://buildbot.libretro.com/nightly/{os}/{arch}/latest/{FileName}.zip";
        }
    }
}

public static class CoreStore
{
    static CoreInfo C(string id, string name, string systems, string repo, bool legacy = false) =>
        new() { Id = id, Name = name, SystemIds = systems.Split(' '), Project = "https://github.com/" + repo, Legacy = legacy };

    public static readonly IReadOnlyList<CoreInfo> All = new[]
    {
        C("opera", "4DO", "3do", "libretro/opera-libretro"),
        C("fbneo", "FinalBurn Neo", "arcade", "libretro/FBNeo"),
        C("mame2003_plus", "MAME 2003-Plus", "arcade", "libretro/mame2003-plus-libretro"),
        C("stella", "Stella", "2600", "stella-emu/stella"),
        C("a5200", "a5200", "5200", "libretro/a5200"),
        C("atari800", "Atari800", "atari8bit 5200", "libretro/libretro-atari800"),
        C("prosystem", "ProSystem", "7800", "libretro/prosystem-libretro"),
        C("gearcoleco", "Gearcoleco", "colecovision", "drhelius/Gearcoleco"),
        C("bluemsx", "blueMSX", "msx colecovision sg1000", "libretro/blueMSX-libretro"),
        C("vice_x64", "VICE", "c64", "libretro/vice-libretro"),
        C("flycast", "Flycast", "dc", "flyinghead/flycast"),
        C("gambatte", "Gambatte", "gb", "libretro/gambatte-libretro"),
        C("sameboy", "SameBoy", "gb", "LIJI32/SameBoy"),
        C("mgba", "mGBA", "gba gb", "libretro/mgba"),
        C("dolphin", "Dolphin", "gc wii", "libretro/dolphin"),
        C("azahar", "Azahar", "3ds", "azahar-emu/azahar"),
        C("dosbox_pure", "DOSBox Pure", "dos", "schellingb/dosbox-pure"),
        C("puae", "PUAE", "amiga", "libretro/libretro-uae"),
        C("genesis_plus_gx", "Genesis Plus GX", "sg sms gg scd sg1000", "libretro/Genesis-Plus-GX"),
        C("gearsystem", "Gearsystem", "sms gg sg1000", "drhelius/Gearsystem"),
        C("picodrive", "picodrive", "32x sg scd sms", "libretro/picodrive"),
        C("freeintv", "FreeIntv", "intellivision", "libretro/FreeIntv"),
        C("virtualjaguar", "Virtual Jaguar", "jaguar", "libretro/virtualjaguar-libretro"),
        C("mednafen_lynx", "Mednafen Lynx", "lynx", "libretro/beetle-lynx-libretro"),
        C("gearlynx", "Gearlynx", "lynx", "drhelius/Gearlynx"),
        C("geargrafx", "Geargrafx", "pce pcecd", "drhelius/Geargrafx"),
        C("handy", "Handy", "lynx", "libretro/libretro-handy"),
        C("mupen64plus_next", "Mupen64Plus", "n64", "libretro/mupen64plus-libretro-nx"),
        C("parallel_n64", "ParaLLEl N64", "n64", "libretro/parallel-n64"),
        C("desmume", "DeSmuME", "nds", "libretro/desmume"),
        C("melonds", "melonDS (old)", "nds", "libretro/melonDS", true),
        C("melondsds", "melonDS", "nds", "JesseTG/melonds-ds"),
        C("mednafen_ngp", "Mednafen NeoPop", "ngp", "libretro/beetle-ngp-libretro"),
        C("nestopia", "Nestopia", "nes fds", "libretro/nestopia"),
        C("fceumm", "FCEUmm", "nes fds", "libretro/libretro-fceumm"),
        C("mesen", "Mesen", "nes fds", "libretro/Mesen"),
        C("quicknes", "QuickNES", "nes", "libretro/QuickNES_Core"),
        C("o2em", "O2EM", "odyssey2", "libretro/libretro-o2em"),
        C("mednafen_pce", "Mednafen PCE", "pce pcecd", "libretro/beetle-pce-libretro"),
        C("mednafen_pce_fast", "Mednafen PCE Fast", "pce pcecd", "libretro/beetle-pce-fast-libretro"),
        C("mednafen_pcfx", "Mednafen PC-FX", "pcfx", "libretro/beetle-pcfx-libretro"),
        C("mednafen_psx", "Mednafen PSX", "psx", "libretro/beetle-psx-libretro"),
        C("mednafen_psx_hw", "Mednafen PSX HW", "psx", "libretro/beetle-psx-libretro"),
        C("swanstation", "SwanStation", "psx", "libretro/swanstation"),
        C("pcsx_rearmed", "PCSX ReARMed", "psx", "libretro/pcsx_rearmed"),
        C("pcsx2", "LRPS2", "ps2", "libretro/ps2"),
        C("pokemini", "PokeMini", "pokemonmini", "libretro/PokeMini"),
        C("ppsspp", "PPSSPP", "psp", "hrydgard/ppsspp"),
        C("mednafen_saturn", "Mednafen Saturn", "saturn", "libretro/beetle-saturn-libretro"),
        C("yabause", "Yabause (old)", "saturn", "libretro/yabause", true),
        C("yabasanshiro", "YabaSanshiro", "saturn", "libretro/yabause"),
        C("kronos", "Kronos", "saturn", "libretro/yabause"),
        C("snes9x", "SNES9x", "snes", "libretro/snes9x"),
        C("bsnes", "BSNES", "snes", "libretro/bsnes-libretro"),
        C("potator", "Potator", "sv", "libretro/potator"),
        C("vecx", "VecXGL", "vectrex", "libretro/libretro-vecx"),
        C("mednafen_vb", "Mednafen VB", "vb", "libretro/beetle-vb-libretro"),
        C("vemulator", "VeMUlator", "vmu", "libretro/vemulator-libretro"),
        C("mednafen_wswan", "Mednafen WonderSwan", "ws", "libretro/beetle-wswan-libretro"),
    }.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToArray();

    // Tercih sırası (yukarıdaki listede sisteme göre ilk yazılan).
    static readonly Dictionary<string, string> Preferred = new()
    {
        ["sg"] = "genesis_plus_gx", ["sms"] = "genesis_plus_gx", ["gg"] = "genesis_plus_gx", ["scd"] = "genesis_plus_gx", ["sg1000"] = "genesis_plus_gx", ["32x"] = "picodrive",
        ["gb"] = "gambatte", ["gba"] = "mgba", ["nes"] = "nestopia", ["fds"] = "nestopia", ["snes"] = "snes9x", ["n64"] = "mupen64plus_next", ["nds"] = "desmume",
        ["psx"] = "mednafen_psx", ["saturn"] = "mednafen_saturn", ["pce"] = "mednafen_pce", ["pcecd"] = "mednafen_pce", ["lynx"] = "mednafen_lynx", ["arcade"] = "fbneo",
        ["5200"] = "a5200", ["colecovision"] = "gearcoleco",
    };

    public static event Action<CoreInfo>? Changed;
    public static CoreInfo? Get(string id) => All.FirstOrDefault(c => c.Id == id);
    /// <summary>Tercihlerde gösterilenler: eskiler yalnızca kuruluysa.</summary>
    public static IEnumerable<CoreInfo> Listed => All.Where(c => !c.Legacy || c.Installed);
    public static IEnumerable<CoreInfo> For(GameSystem s) => Listed.Where(c => c.SystemIds.Contains(s.ShortId)).OrderBy(c => Preferred.GetValueOrDefault(s.ShortId) == c.Id ? 0 : 1);

    public static CoreInfo? DefaultFor(GameSystem s)
    {
        var chosen = Settings.Get($"defaultCore.{s.Id}", "");
        var list = For(s).ToList();
        return list.FirstOrDefault(c => c.Id == chosen && c.Installed) ?? list.FirstOrDefault(c => c.Installed) ?? list.FirstOrDefault();
    }
    public static void SetDefault(GameSystem s, CoreInfo c) => Settings.Set($"defaultCore.{s.Id}", c.Id);

    /// <summary>libretro'nun resmi derleme sunucusundan indirip kurar.</summary>
    public static async Task Install(CoreInfo core)
    {
        if (core.Downloading is not null) return;
        core.Downloading = 0; Changed?.Invoke(core); Pend(core, true);
        var zip = Path.Combine(Paths.Cores, core.Id + ".zip");
        try
        {
            await Net.Download(core.DownloadUrl, zip, new Progress<double>(p => { if (core.Downloading is not null) { core.Downloading = p; Changed?.Invoke(core); } }));
            var target = Path.Combine(Paths.Cores, core.FileName);
            await Task.Run(() =>
            {
                using var z = ZipFile.OpenRead(zip);
                var e = z.Entries.FirstOrDefault(x => x.Name.Equals(core.FileName, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidDataException("çekirdek dosyası arşivde yok");
                e.ExtractToFile(target + ".new", true);
                File.Move(target + ".new", target, true);
            });
            await InstallAssets(core);
            core.Version = DateTime.Now.ToString("yyyy.MM.dd"); core.HasUpdate = false; Pend(core, false);
        }
        catch (HttpRequestException e) when (e.StatusCode is not null) { Pend(core, false); throw; } // sunucuda yok: yeniden deneme
        finally
        {
            try { File.Delete(zip); } catch { }
            core.Downloading = null; Changed?.Invoke(core);
        }
    }

    /// <summary>Çekirdeğin ek dosyalarını (ör. Dolphin'in Sys klasörü) aynı sunucudan sistem dosyaları klasörüne kurar.</summary>
    public static Task InstallAssets(CoreInfo core)
    {
        // Açılıştaki onarım ile oyun başlatma aynı anda isteyebilir: süren kurulum paylaşılır.
        lock (AssetJobs) { if (AssetJobs.TryGetValue(core.Id, out var t) && !t.IsCompleted) return t; return core.AssetsReady ? Task.CompletedTask : AssetJobs[core.Id] = Task.Run(() => FetchAssets(core)); }
    }
    static readonly Dictionary<string, Task> AssetJobs = new();
    static async Task FetchAssets(CoreInfo core)
    {
        var a = core.Assets!.Value; var zip = Path.Combine(Paths.Cores, core.Id + "-assets.zip");
        try
        {
            await Net.Download("https://buildbot.libretro.com/assets/system/" + a.Zip, zip, null); var root = Path.GetFullPath(Paths.Ensure(Paths.Bios)) + Path.DirectorySeparatorChar;
            using var z = ZipFile.OpenRead(zip);
            // Kurulduğunu gösteren dosya en son açılır; yarıda kalan kurulum hazır sayılmaz.
            foreach (var e in z.Entries.Where(e => e.Name.Length > 0).OrderBy(e => e.FullName.StartsWith(a.Probe, StringComparison.OrdinalIgnoreCase)))
            {
                var dst = Path.GetFullPath(Path.Combine(root, e.FullName)); if (!dst.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!); e.ExtractToFile(dst, true);
            }
        }
        finally { try { File.Delete(zip); } catch { } }
    }

    /// <summary>
    /// libretro dizinindeki derleme tarihlerini kurulu çekirdeklerle karşılaştırır; yenisi olanlarda "Update" düğmesi çıkar.
    /// Orijinal güncellemeyi kendiliğinden kurar; gecelik libretro derlemeleri kayıtları bozabildiği için burada kullanıcı onaylar.
    /// </summary>
    public static async Task CheckForUpdates()
    {
        var installed = All.Where(c => c.Installed && c.Version.Length > 0).ToList(); if (installed.Count == 0) return;
        try
        {
            var url = installed[0].DownloadUrl; var text = await Net.Http.GetStringAsync(url[..(url.LastIndexOf('/') + 1)] + ".index-extended");
            var dates = text.Split('\n').Select(l => l.Trim().Split(' ')).Where(p => p.Length >= 3).GroupBy(p => p[2]).ToDictionary(g => g.Key, g => g.First()[0].Replace('-', '.'));
            foreach (var c in installed) { var up = dates.TryGetValue(c.FileName + ".zip", out var d) && string.CompareOrdinal(d, c.Version) > 0; if (up != c.HasUpdate) { c.HasUpdate = up; Changed?.Invoke(c); } }
        }
        catch (Exception e) { Log.Write($"çekirdek güncellemeleri: {e.Message}"); }
    }

    // Başlayıp bitmemiş kurulumlar: uygulama indirme sırasında kapanırsa sonraki açılışta sürer.
    static void Pend(CoreInfo c, bool on) { var l = Settings.Get("pendingCores", new List<string>()); if (on == l.Contains(c.Id)) return; if (on) l.Add(c.Id); else l.Remove(c.Id); Settings.Set("pendingCores", l); }
    public static Task ResumePending()
    {
        var ids = Settings.Get("pendingCores", new List<string>());
        foreach (var f in Directory.GetFiles(Paths.Cores, "*.zip.part")) { ids.Add(Path.GetFileName(f)[..^".zip.part".Length]); try { File.Delete(f); } catch (IOException) { } }
        _ = Task.Run(async () => { foreach (var c in All.Where(c => c.Installed && !c.AssetsReady)) try { await InstallAssets(c); } catch (Exception e) { Log.Write($"{c.Id} ek dosyaları: {e.Message}"); } });
        var todo = ids.Distinct().Select(Get).OfType<CoreInfo>().ToList(); if (todo.Count == 0) return Task.CompletedTask;
        Log.Write("yarım kalan çekirdek kurulumları: " + string.Join(", ", todo.Select(c => c.Id))); return InstallMany(todo);
    }
    public static Task UpdateAll() => InstallMany(All.Where(c => c.HasUpdate).ToList());

    /// <summary>Birden çok çekirdeği aynı anda en fazla üçü inecek şekilde kurar; hatalar günlüğe yazılır.</summary>
    public static async Task InstallMany(IReadOnlyList<CoreInfo> cores)
    {
        foreach (var c in cores) Pend(c, true);
        using var gate = new SemaphoreSlim(3);
        await Task.WhenAll(cores.Select(async c => { await gate.WaitAsync(); try { await Install(c); } catch (Exception e) { Log.Write($"{c.Id}: {e.Message}"); } finally { gate.Release(); } }));
    }

    public static void Remove(CoreInfo core)
    {
        var p = Path.Combine(Paths.Cores, core.FileName);
        if (File.Exists(p)) File.Delete(p);
        Settings.Remove($"coreVersion.{core.Id}"); Changed?.Invoke(core);
    }
}

public record BiosFile(string System, string File, string Description, string Md5)
{
    /// <summary>Dosyanın beklenen boyutu (bayt).</summary>
    public int Size => System switch
    {
        "amiga" => File is "kick33180.A500" or "kick34005.A500" ? 262144 : 524288, "3do" or "pcfx" => 1 << 20, "5200" => 2048, "lynx" => 512, "odyssey2" => 1024, "dc" => 2 << 20, "gba" => 16384, "pcecd" => 262144, "psx" or "saturn" => 524288, "scd" => 131072,
        "nds" => File switch { "bios9.bin" => 4096, "firmware.bin" => 262144, _ => 16384 }, "intellivision" => File == "grom.bin" ? 2048 : 8192, _ => 8192
    };
}

/// <summary>Çekirdeklerin ihtiyaç duyduğu sistem dosyaları.</summary>
public static class BiosFiles
{
    public static readonly BiosFile[] All =
    {
        new("3do", "panafz10.bin", "3DO Panasonic FZ-10 BIOS", "51f2f43ae2f3508a14d9f56597e2d3ce"),
        new("5200", "5200.rom", "Atari 5200 BIOS", "281f20ea4320404ec820fb7ec0693b38"),
        // Amiga: hiçbiri zorunlu değil; yoksa PUAE yerleşik AROS ROM'unu kullanır (birçok oyun onunla açılmaz).
        new("amiga", "kick34005.A500", "Amiga 500 Kickstart v1.3", "82a21c1890cae844b3df741f2762d48d"),
        new("amiga", "kick40063.A600", "Amiga 600 Kickstart v3.1", "e40a5dfb3d017ba8779faba30cbd1c8e"),
        new("amiga", "kick40068.A1200", "Amiga 1200 Kickstart v3.1", "646773759326fbac3b2311fd8c8793ee"),
        new("lynx", "lynxboot.img", "Atari Lynx Boot ROM", "fcd403db69f54290b51035d82f835e7b"),
        new("colecovision", "colecovision.rom", "ColecoVision BIOS", "2c66f5911e5b42b8ebe113403548eee7"),
        new("dc", "dc/dc_boot.bin", "Dreamcast BIOS", "e10c53c2f8b90bab96ead2d368858623"),
        new("fds", "disksys.rom", "Famicom Disk System BIOS", "ca30b50f880eb660a320674ed365ef7a"),
        new("gba", "gba_bios.bin", "Game Boy Advance BIOS", "a860e8c0b6d573d191e4ec7db1b1e4f6"),
        new("intellivision", "exec.bin", "Intellivision Executive ROM", "62e761035cb657903761800f4437b8af"),
        new("intellivision", "grom.bin", "Intellivision Graphics ROM", "0cd5946c6473e42e8e4c2137785e427f"),
        new("nds", "bios7.bin", "Nintendo DS ARM7 BIOS", "df692a80a5b1bc90728bc3dfc76cd948"),
        new("nds", "bios9.bin", "Nintendo DS ARM9 BIOS", "a392174eb3e572fed6447e956bde4b25"),
        new("nds", "firmware.bin", "Nintendo DS Firmware", "145eaef5bd3037cbc247c213bb3da1b3"),
        new("odyssey2", "o2rom.bin", "Odyssey² BIOS", "562d5ebf9e030a40d6fabfc2f33139fd"),
        new("pcecd", "syscard3.pce", "Super CD-ROM2 System V3.00 BIOS", "38179df8f4ac870017db21ebcbf53114"),
        new("pcfx", "pcfx.rom", "PC-FX BIOS v1.00", "08e36edbea28a017f79f8d4f7ff9b6d7"),
        new("psx", "scph5500.bin", "PlayStation (JP) SCPH-5500 BIOS", "8dd7d5296a650fac7319bce665a6a53c"),
        new("psx", "scph5501.bin", "PlayStation (US) SCPH-5501 BIOS", "490f666e1afb15b7362b406ed1cea246"),
        new("psx", "scph5502.bin", "PlayStation (EU) SCPH-5502 BIOS", "32736f17079d0b2b7024407c39bd3050"),
        new("scd", "bios_CD_U.bin", "Sega CD (US) BIOS", "2efd74e3232ff260e371b99f84024f7f"),
        new("scd", "bios_CD_E.bin", "Mega-CD (EU) BIOS", "e66fa1dc5820d254611fdcdba0662372"),
        new("scd", "bios_CD_J.bin", "Mega-CD (JP) BIOS", "278a9397d192149e84e820ac621a8edd"),
        new("saturn", "sega_101.bin", "Saturn (JP) BIOS", "85ec9ca47d8f6807718151cbcca8b964"),
        new("saturn", "mpr-17933.bin", "Saturn (US/EU) BIOS", "3240872c70984b6cbfda1586cab68dbe"),
    };

    // Bu dosyalar olmadan oyun açamayan çekirdekler. PSX, Sega CD ve Saturn'de bölge dosyalarından birinin bulunması yeterlidir.
    static readonly HashSet<string> Needs = new()
    {
        "mednafen_psx_hw/psx", "swanstation/psx", "kronos/saturn", "yabasanshiro/saturn", "gearlynx/lynx", "geargrafx/pcecd",
        "opera/3do", "mednafen_lynx/lynx", "handy/lynx", "gearcoleco/colecovision", "nestopia/fds", "fceumm/fds", "mesen/fds", "freeintv/intellivision", "o2em/odyssey2", "mednafen_pce/pcecd", "mednafen_pce_fast/pcecd",
        "mednafen_pcfx/pcfx", "mednafen_psx/psx", "genesis_plus_gx/scd", "picodrive/scd", "mednafen_saturn/saturn",
    };
    /// <summary>Oyunu açmadan önce eksik olan zorunlu dosyalar (BIOSFile.requiredFilesAvailable).</summary>
    public static List<BiosFile> Missing(CoreInfo core, GameSystem s)
    {
        if (!Needs.Contains($"{core.Id}/{s.ShortId}")) return new();
        var files = All.Where(b => b.System == s.ShortId).ToList(); var lost = files.Where(b => !Found(b)).ToList();
        return s.ShortId is "psx" or "scd" or "saturn" && lost.Count < files.Count ? new() : lost;
    }
    public static bool Delete(BiosFile b)
    {
        if (!Found(b)) return false;
        try { Trash.Move(PathOf(b)); } catch (Exception e) { Log.Write($"BIOS: {e.Message}"); return false; }
        Changed?.Invoke(); return true;
    }

    public static event Action? Changed;
    public static string PathOf(BiosFile b) => Path.Combine(Paths.Bios, b.File);
    public static bool Found(BiosFile b) => File.Exists(PathOf(b));
    public static bool IsKnownName(string name) => All.Any(b => Path.GetFileName(b.File).Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Dosya bilinen bir BIOS ise (özet ya da ad eşleşmesiyle) kurar.</summary>
    public static bool TryInstall(string path)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists || fi.Length > 8 * 1024 * 1024) return false;
        var md5 = Convert.ToHexString(MD5.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        var hit = All.FirstOrDefault(b => b.Md5 == md5) ?? All.FirstOrDefault(b => Path.GetFileName(b.File).Equals(fi.Name, StringComparison.OrdinalIgnoreCase));
        if (hit is null) return false;
        var dst = PathOf(hit);
        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
        File.Copy(path, dst, true);
        Changed?.Invoke();
        return true;
    }
}

/// <summary>OpenVGDB üzerinden oyun adı, açıklaması ve kapağı (GameInfoHelper + OpenVGDB karşılığı).</summary>
public static class GameInfo
{
    const string ReleasesUrl = "https://api.github.com/repos/OpenVGDB/OpenVGDB/releases?page=1&per_page=1";
    static readonly string DbPath = Path.Combine(Paths.Home, "openvgdb.sqlite");
    static readonly SemaphoreSlim Gate = new(1, 1);
    static Task? _update;
    public static double? DownloadProgress { get; private set; }
    public static event Action? ProgressChanged;
    static readonly HashSet<long> Cancelled = new();

    /// <summary>Veritabanı yoksa ya da bir günden eskiyse arka planda günceller.</summary>
    public static Task EnsureDatabase()
    {
        if (_update is { IsCompleted: false }) return _update;
        var last = Settings.Get("OpenVGDBUpdatesChecked", DateTime.MinValue);
        if (File.Exists(DbPath) && DateTime.Now - last < TimeSpan.FromDays(1)) return Task.CompletedTask;
        return _update = Update();
    }

    static async Task Update()
    {
        try
        {
            using var doc = JsonDocument.Parse(await Net.Http.GetStringAsync(ReleasesUrl));
            Settings.Set("OpenVGDBUpdatesChecked", DateTime.Now);
            var tag = doc.RootElement.EnumerateArray().FirstOrDefault() is { ValueKind: JsonValueKind.Object } r ? r.GetProperty("tag_name").GetString() : null;
            if (tag is null || File.Exists(DbPath) && Settings.Get("OpenVGDBVersion", "") == tag) return;
            var zip = DbPath + ".zip";
            await Net.Download($"https://github.com/OpenVGDB/OpenVGDB/releases/download/{tag}/openvgdb.zip", zip,
                new Progress<double>(p => { DownloadProgress = p; ProgressChanged?.Invoke(); }));
            await Gate.WaitAsync();
            try
            {
                await Task.Run(() =>
                {
                    using var z = ZipFile.OpenRead(zip);
                    z.Entries.First(e => e.Name.EndsWith(".sqlite")).ExtractToFile(DbPath + ".new", true);
                    File.Move(DbPath + ".new", DbPath, true);
                });
                Settings.Set("OpenVGDBVersion", tag);
            }
            finally { Gate.Release(); File.Delete(zip); }
        }
        catch (Exception e) { Log.Write($"OpenVGDB: {e.Message}"); }
        finally { DownloadProgress = null; ProgressChanged?.Invoke(); }
    }

    public static void Cancel(Game g) { Cancelled.Add(g.Id); g.Downloading = false; }
    /// <summary>Veritabanını günlük beklemeyi yok sayarak yeniden denetler.</summary>
    public static Task ForceUpdate() { Settings.Remove("OpenVGDBUpdatesChecked"); Settings.Remove("OpenVGDBVersion"); return EnsureDatabase(); }

    public static async void Request(Game game)
    {
        if (game.Downloading) return;
        Cancelled.Remove(game.Id);
        game.Downloading = true; Library.NotifyChanged();
        try
        {
            await EnsureDatabase();
            var info = File.Exists(DbPath) ? await Lookup(game) : null;
            if (Cancelled.Contains(game.Id) || !Library.Games.Contains(game)) return;
            if (info is not null)
            {
                if (!string.IsNullOrEmpty(info.Title)) game.Title = info.Title;
                game.Description = info.Description ?? game.Description;
                Library.Save(game); Library.NotifyChanged();
            }
            await FindCover(game, info);
        }
        catch (Exception e) { Log.Write($"oyun bilgisi ({game.Name}): {e.Message}"); }
        finally { game.Downloading = false; Library.NotifyChanged(); }
    }

    static async Task<bool> FindCover(Game game, Info? info)
    {
        if (game.System is not { } sys) return false; var hit = await BoxArt.Find(sys.ShortId, new[] { game.RawName, info?.File, info?.Title });
        if (hit is not { } c || Cancelled.Contains(game.Id) || !Library.Games.Contains(game)) return false; SetBox(game, c.Image, c.Ext); return true;
    }

    /// <summary>Kapağı olmayan oyunlar için, her oyuna bir kez: önceki sürümler kapakları indiremiyordu.</summary>
    public static async Task FillMissing()
    {
        var tried = Settings.Get("coversTried", new HashSet<long>()); var todo = Library.Games.Where(g => g.BoxPath is null && g.SourceUrl is null && !g.Downloading && !tried.Contains(g.Id)).ToList(); if (todo.Count == 0) return;
        await EnsureDatabase(); int found = 0, failed = 0; string? error = null; var next = new Queue<Game>(todo);
        async Task Worker()
        {
            while (next.TryDequeue(out var g))
            {
                if (failed >= 5) return; // bağlantı yok: sonraki açılışta sürdürülür
                if (g.BoxPath is not null || !Library.Games.Contains(g)) continue; g.Downloading = true; Library.NotifyChanged();
                try { if (await FindCover(g, File.Exists(DbPath) ? await Lookup(g) : null)) found++; tried.Add(g.Id); } catch (Exception e) { failed++; error = e.Message; } finally { g.Downloading = false; Library.NotifyChanged(); }
            }
        }
        await Task.WhenAll(Worker(), Worker(), Worker(), Worker()); Settings.Set("coversTried", tried); Log.Write($"eksik kapaklar: {todo.Count} oyundan {found} tanesi bulundu" + (error is null ? "" : $", {failed} hata: {error}"));
    }

    public static async Task SetBoxFromUrl(Game game, string url)
    {
        var bytes = await Net.Http.GetByteArrayAsync(url);
        if (Cancelled.Contains(game.Id) || !Library.Games.Contains(game)) return;
        SetBox(game, bytes, Path.GetExtension(new Uri(url).AbsolutePath));
    }

    public static void SetBox(Game game, byte[] image, string ext)
    {
        if (ext is not (".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp")) ext = ".img";
        var name = $"{game.Id}-{Guid.NewGuid():N}{ext}";
        File.WriteAllBytes(Path.Combine(Library.ArtworkDir, name), image);
        var old = game.BoxPath;
        game.Box = name; Library.Save(game);
        try { if (old is not null) File.Delete(old); } catch { }
    }

    sealed record Info(string? Title, string? File, string? Description, string? Region);

    static async Task<Info?> Lookup(Game game)
    {
        var path = game.FullPath; var sys = game.SystemId; var md5 = game.Md5;
        await Gate.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DbPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
                db.Open();
                long header = 0;
                using (var c = db.CreateCommand())
                {
                    c.CommandText = "SELECT systemHeaderSizeBytes FROM SYSTEMS WHERE systemOEID=$s"; c.Parameters.AddWithValue("$s", sys);
                    if (c.ExecuteScalar() is { } v and not DBNull) long.TryParse(v.ToString(), out header);
                }
                var hash = md5;
                if (header > 0 && File.Exists(path))
                {
                    using var f = File.OpenRead(path);
                    if (f.Length > header) { f.Seek(header, SeekOrigin.Begin); hash = Convert.ToHexString(MD5.HashData(f)); }
                }
                return Query(db, "romHashMD5=$v", hash.ToUpperInvariant(), sys)
                    ?? Query(db, "romHashMD5=$v", md5.ToUpperInvariant(), sys)
                    ?? Query(db, "romExtensionlessFileName=$v COLLATE NOCASE", Path.GetFileNameWithoutExtension(path), sys);
            });
        }
        finally { Gate.Release(); }
    }

    static Info? Query(SqliteConnection db, string where, string value, string system)
    {
        using var c = db.CreateCommand();
        c.CommandText = $"""
            SELECT DISTINCT releaseTitleName, romExtensionlessFileName, releaseDescription, regionName
            FROM ROMs rom LEFT JOIN RELEASES release USING (romID) LEFT JOIN REGIONS region ON (regionLocalizedID=region.regionID)
            WHERE {where} AND rom.systemID=(SELECT systemID FROM SYSTEMS WHERE systemOEID=$s)
            """;
        c.Parameters.AddWithValue("$v", value); c.Parameters.AddWithValue("$s", system);
        var list = new List<Info>();
        using (var r = c.ExecuteReader())
            while (r.Read()) list.Add(new(S(r, 0), S(r, 1), S(r, 2), S(r, 3)));
        var want = Systems.Region switch { Region.Japan => "Japan", Region.Europe => "Europe", _ => "USA" };
        return list.FirstOrDefault(i => i.Region == want) ?? list.FirstOrDefault(i => i.Region == "USA") ?? list.LastOrDefault();
    }
    static string? S(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}

public sealed class Cheat { public string Name = ""; public string Code = ""; public bool Enabled; }

public static class CheatDb
{
    static XElement? _doc;
    /// <summary>Orijinal cheats-database.xml içinden oyunun MD5'ine uyan hileler + kullanıcının ekledikleri.</summary>
    public static List<Cheat> For(Game g)
    {
        var list = new List<Cheat>();
        try
        {
            _doc ??= XElement.Parse(Res.Text("cheats-database.xml").TrimStart('\uFEFF'));
            var games = _doc.Elements("system").Where(s => (string?)s.Attribute("id") == g.SystemId).Elements("game")
                .Where(x => x.Descendants("hash").Any(h => string.Equals((string?)h.Attribute("md5"), g.Md5, StringComparison.OrdinalIgnoreCase)));
            foreach (var c in games.Descendants("cheat")) list.Add(new() { Name = (string?)c.Attribute("description") ?? "", Code = (string?)c.Attribute("code") ?? "" });
        }
        catch (Exception e) { Log.Write($"hileler: {e.Message}"); }
        foreach (var c in Settings.Get<List<string[]>>($"cheats.{g.Md5}", new())) if (c.Length == 2) list.Add(new() { Name = c[0], Code = c[1] });
        return list;
    }
    public static void AddCustom(Game g, Cheat c)
    {
        var l = Settings.Get<List<string[]>>($"cheats.{g.Md5}", new()); l.Add(new[] { c.Name, c.Code }); Settings.Set($"cheats.{g.Md5}", l);
    }
}

public sealed record HomebrewGame(string Name, string SystemId, string Developer, string Website, string Description, string FileUrl, string Md5, DateTime? Released, List<string> Images);

public static class Homebrew
{
    const string Url = "https://raw.githubusercontent.com/OpenEmu/OpenEmu-Update/master/games.xml";
    static List<(string System, List<HomebrewGame> Games)>? _cache;
    public static async Task<List<(string System, List<HomebrewGame> Games)>> Fetch()
    {
        if (_cache is not null) return _cache;
        return _cache = Parse(await Net.Http.GetStringAsync(Url));
    }

    public static List<(string System, List<HomebrewGame> Games)> Parse(string xml)
    {
        // Alanlar orijinal HomebrewViewController ile aynı: bilgiler <game> öznitelikleri, açıklama ve resimler alt öğe.
        var games = XElement.Parse(xml.TrimStart('\uFEFF')).DescendantsAndSelf("game").Select(g =>
        {
            string A(string n) => ((string?)g.Attribute(n) ?? "").Trim();
            return new HomebrewGame(A("name"), A("system"), A("developer"), A("website"), ((string?)g.Element("description") ?? "").Trim(), A("file"), A("md5"),
                long.TryParse(A("released"), out var t) && t > 0 ? DateTimeOffset.FromUnixTimeSeconds(t).DateTime : null,
                (g.Element("images")?.Elements("image") ?? Enumerable.Empty<XElement>()).Select(i => (string?)i.Attribute("src") ?? "").Where(u => u.StartsWith("http")).ToList());
        }).Where(g => g.Name.Length > 0 && g.FileUrl.StartsWith("http") && Systems.Get(g.SystemId) is not null).ToList();
        var res = games.GroupBy(g => g.SystemId).Select(g => (g.Key, g.ToList())).ToList();
        return res;
    }

    /// <summary>Oyunu kütüphaneye ekler; dosya ilk oynayışta indirilir.</summary>
    public static Game AddToLibrary(HomebrewGame h)
    {
        var g = Library.Games.FirstOrDefault(x => x.SystemId == h.SystemId && (x.SourceUrl == h.FileUrl || h.Md5.Length > 0 && x.Md5.Equals(h.Md5, StringComparison.OrdinalIgnoreCase)));
        if (g is not null) return g;
        g = new Game { SystemId = h.SystemId, RawName = h.Name, Md5 = h.Md5.ToLowerInvariant(), SourceUrl = h.FileUrl, Description = h.Description };
        Library.Add(g);
        if (h.Images.Count > 0) _ = Cover(g, h.Images[0]);
        Library.NotifyChanged();
        return g;
    }
    static async Task Cover(Game g, string url)
    {
        try { await GameInfo.SetBoxFromUrl(g, url); Library.NotifyChanged(); } catch (Exception e) { Log.Write($"homebrew kapağı: {e.Message}"); }
    }

    public static async Task Materialize(Game g, IProgress<double>? p)
    {
        var dir = Paths.Ensure(Path.Combine(Library.RomsDir, Paths.SafeName(g.System?.Name ?? g.SystemId)));
        var name = Uri.UnescapeDataString(Path.GetFileName(new Uri(g.SourceUrl!).AbsolutePath));
        var tmp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + Path.GetExtension(name));
        await Net.Download(g.SourceUrl!, tmp, p);
        try
        {
            string dst;
            if (Importer.Ext(name) == "zip" && g.SystemId != "openemu.system.arcade")
            {
                using var z = ZipFile.OpenRead(tmp);
                var e = z.Entries.Where(e => g.System!.Extensions.Contains(Importer.Ext(e.Name))).OrderByDescending(e => e.Length).FirstOrDefault() ?? throw new InvalidDataException(L.T("No valid system detected:") + " " + name);
                dst = Paths.Unique(Path.Combine(dir, Paths.SafeName(e.Name))); e.ExtractToFile(dst);
            }
            else { dst = Paths.Unique(Path.Combine(dir, Paths.SafeName(name))); File.Copy(tmp, dst); }
            g.RomPath = Library.Relative(dst); g.SourceUrl = null; Library.Save(g);
        }
        finally { File.Delete(tmp); }
    }
}
