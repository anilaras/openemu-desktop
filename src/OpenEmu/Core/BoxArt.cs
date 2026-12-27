using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OpenEmu.Core;

/// <summary>
/// Kapak resimleri libretro-thumbnails arşivinden (GitHub) gelir. OpenVGDB'deki adresler GameFAQs'indir ve orası uygulamalara kapalıdır (403).
/// Her sistem için dosya adlarının listesi indirilip saklanır; oyun, bölgesine ve sürümüne en yakın kapakla eşleştirilir.
/// </summary>
public static partial class BoxArt
{
    const string Api = "https://api.github.com/repos/libretro-thumbnails/", Raw = "https://raw.githubusercontent.com/libretro-thumbnails/";
    static readonly Dictionary<string, string[]> Repos = new()
    {
        ["3do"] = new[] { "The_3DO_Company_-_3DO" }, ["3ds"] = new[] { "Nintendo_-_Nintendo_3DS", "Nintendo_-_Nintendo_3DS_Digital" }, ["amiga"] = new[] { "Commodore_-_Amiga" }, ["arcade"] = new[] { "FBNeo_-_Arcade_Games", "MAME" },
        ["2600"] = new[] { "Atari_-_2600" }, ["5200"] = new[] { "Atari_-_5200" }, ["7800"] = new[] { "Atari_-_7800" }, ["atari8bit"] = new[] { "Atari_-_8-bit_Family" }, ["colecovision"] = new[] { "Coleco_-_ColecoVision" }, ["c64"] = new[] { "Commodore_-_64" },
        ["dos"] = new[] { "DOS" }, ["dc"] = new[] { "Sega_-_Dreamcast" }, ["gb"] = new[] { "Nintendo_-_Game_Boy", "Nintendo_-_Game_Boy_Color" }, ["gba"] = new[] { "Nintendo_-_Game_Boy_Advance" }, ["gc"] = new[] { "Nintendo_-_GameCube" }, ["gg"] = new[] { "Sega_-_Game_Gear" },
        ["sg"] = new[] { "Sega_-_Mega_Drive_-_Genesis" }, ["intellivision"] = new[] { "Mattel_-_Intellivision" }, ["jaguar"] = new[] { "Atari_-_Jaguar" }, ["lynx"] = new[] { "Atari_-_Lynx" }, ["msx"] = new[] { "Microsoft_-_MSX", "Microsoft_-_MSX2" }, ["n64"] = new[] { "Nintendo_-_Nintendo_64" },
        ["nds"] = new[] { "Nintendo_-_Nintendo_DS" }, ["ngp"] = new[] { "SNK_-_Neo_Geo_Pocket_Color", "SNK_-_Neo_Geo_Pocket" }, ["nes"] = new[] { "Nintendo_-_Nintendo_Entertainment_System" }, ["fds"] = new[] { "Nintendo_-_Family_Computer_Disk_System" }, ["odyssey2"] = new[] { "Magnavox_-_Odyssey2", "Philips_-_Videopac" },
        ["pce"] = new[] { "NEC_-_PC_Engine_-_TurboGrafx_16", "NEC_-_PC_Engine_SuperGrafx" }, ["pcecd"] = new[] { "NEC_-_PC_Engine_CD_-_TurboGrafx-CD" }, ["pcfx"] = new[] { "NEC_-_PC-FX" }, ["psx"] = new[] { "Sony_-_PlayStation" }, ["ps2"] = new[] { "Sony_-_PlayStation_2" }, ["pokemonmini"] = new[] { "Nintendo_-_Pokemon_Mini" }, ["psp"] = new[] { "Sony_-_PlayStation_Portable" },
        ["saturn"] = new[] { "Sega_-_Saturn" }, ["32x"] = new[] { "Sega_-_32X" }, ["scd"] = new[] { "Sega_-_Mega-CD_-_Sega_CD" }, ["sms"] = new[] { "Sega_-_Master_System_-_Mark_III" }, ["sg1000"] = new[] { "Sega_-_SG-1000" }, ["snes"] = new[] { "Nintendo_-_Super_Nintendo_Entertainment_System", "Nintendo_-_Satellaview" },
        ["sv"] = new[] { "Watara_-_Supervision" }, ["vectrex"] = new[] { "GCE_-_Vectrex" }, ["vb"] = new[] { "Nintendo_-_Virtual_Boy" }, ["wii"] = new[] { "Nintendo_-_Wii" }, ["ws"] = new[] { "Bandai_-_WonderSwan_Color", "Bandai_-_WonderSwan" },
    };

    sealed class Shelf { public string Repo = ""; public readonly Dictionary<string, List<string>> ByKey = new(StringComparer.Ordinal); }
    static readonly Dictionary<string, Task<Shelf>> Shelves = new(); static readonly SemaphoreSlim Lines = new(4);
    static readonly HttpClient Http = Client();
    static HttpClient Client() { var h = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(60) }; h.DefaultRequestHeaders.UserAgent.ParseAdd("OpenEmu/0.1"); return h; }

    /// <summary>Oyunun kapağı; arşivde yoksa null. Bağlantı kurulamazsa hata verir (sonra yeniden denenebilsin).</summary>
    /// <param name="names">Denenecek adlar: dosya adı, veritabanındaki özgün dosya adı, oyunun adı.</param>
    public static async Task<(byte[] Image, string Ext, string Name)?> Find(string system, IEnumerable<string?> names)
    {
        if (!Repos.TryGetValue(system, out var repos)) return null; var tries = names.OfType<string>().Where(n => n.Length > 0).Distinct().ToList();
        var shelves = new List<Shelf>(); foreach (var r in repos) shelves.Add(await Open(r));
        foreach (var fuzzy in new[] { false, true })
            foreach (var n in tries) foreach (var s in shelves) if (Match(s, n, tries[0], fuzzy) is { } hit) return await Get(s.Repo, hit);
        return null;
    }

    static async Task<(byte[], string, string)?> Get(string repo, string name)
    {
        await Lines.WaitAsync();
        try
        {
            // Depodaki sembolik bağlar, gösterdikleri dosyanın adını içeren kısa bir metin olarak gelir.
            for (var hop = 0; hop < 3; hop++)
            {
                var b = await Http.GetByteArrayAsync(Raw + repo + "/HEAD/Named_Boxarts/" + Uri.EscapeDataString(name) + ".png");
                if (b is [0x89, (byte)'P', (byte)'N', (byte)'G', ..]) return (b, ".png", name); if (b is [0xFF, 0xD8, ..]) return (b, ".jpg", name); if (b.Length > 400) return null; name = Path.GetFileNameWithoutExtension(Encoding.UTF8.GetString(b).Trim());
            }
            return null;
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound) { return null; }
        finally { Lines.Release(); }
    }

    // ---- Dosya adları listesi: sistem başına bir istek, 30 gün saklanır ----
    static Task<Shelf> Open(string repo)
    {
        lock (Shelves) { if (Shelves.TryGetValue(repo, out var t) && !t.IsFaulted && !t.IsCanceled) return t; return Shelves[repo] = Task.Run(() => Load(repo)); }
    }
    static async Task<Shelf> Load(string repo)
    {
        var file = Path.Combine(Paths.Ensure(Path.Combine(Paths.Home, "Cover Index")), repo + ".txt"); string[]? names = null;
        if (!File.Exists(file) || DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromDays(30))
            try
            {
                using var doc = JsonDocument.Parse(await Http.GetStringAsync(Api + repo + "/git/trees/HEAD:Named_Boxarts"));
                names = doc.RootElement.GetProperty("tree").EnumerateArray().Select(e => e.GetProperty("path").GetString()!).Where(p => p.EndsWith(".png", StringComparison.OrdinalIgnoreCase)).Select(p => p[..^4]).ToArray();
                await File.WriteAllLinesAsync(file + ".new", names); File.Move(file + ".new", file, true);
            }
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound) { names = Array.Empty<string>(); }
            catch (Exception e) when (File.Exists(file)) { Log.Write($"kapak listesi {repo}: {e.Message}"); } // eskisi kullanılır
        names ??= await File.ReadAllLinesAsync(file); var s = new Shelf { Repo = repo };
        foreach (var n in names) foreach (var k in Keys(n)) { if (!s.ByKey.TryGetValue(k, out var l)) s.ByKey[k] = l = new(); l.Add(n); }
        return s;
    }

    // ---- Eşleştirme ----
    /// <summary>"Legend of Zelda, The - A Link to the Past (USA)" ile "The Legend of Zelda: A Link to the Past" aynı anahtarı verir.</summary>
    internal static string Key(string title)
    {
        var sb = new StringBuilder(); foreach (var ch in title.Normalize(NormalizationForm.FormD)) { if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark || ch is '\'' or '’' or '.') continue; sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' '); }
        return string.Concat(sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w switch { "the" or "a" or "an" or "and" => "", "ii" => "2", "iii" => "3", "iv" => "4", "vi" => "6", "vii" => "7", "viii" => "8", "ix" => "9", _ => w }));
    }
    // "Lode Runner (USA) 2": kütüphanede aynı adda dosya varken sona eklenen numara adın parçası değildir.
    static string Bare(string name) => Tags().Replace(Copy().Replace(Inner().Replace(name, ""), "$1"), " ").Trim();
    [GeneratedRegex(@"\.(nkit|iso|gcm|wbfs|rvz|cue|bin|decrypted|trimmed)$", RegexOptions.IgnoreCase)] private static partial Regex Inner(); // "Oyun (USA).nkit.iso"
    [GeneratedRegex(@"([\)\]])\s+\d{1,2}$")] private static partial Regex Copy();
    static IEnumerable<string> Keys(string name)
    {
        var bare = Bare(name); var l = new List<string> { Key(bare) }; if (bare.Contains(" ~ ")) l.AddRange(bare.Split(" ~ ").Select(Key));
        return l.Where(k => k.Length > 0).Distinct();
    }
    static List<string> TagsOf(string name) => Tags().Matches(name).SelectMany(m => m.Value.Trim('(', ')', '[', ']').Split(',')).Select(t => t.Trim()).Where(t => t.Length > 0).ToList();

    static string? Match(Shelf s, string name, string file, bool fuzzy)
    {
        // Koleksiyonlarda ad sıra numarasıyla başlayabilir: "0003 - WipEout Pure (USA)".
        foreach (var n in new[] { name, Numbered().Replace(name, "") }.Distinct())
        {
            var key = Key(Bare(n)); if (key.Length == 0) continue;
            if (!fuzzy) { if (s.ByKey.TryGetValue(key, out var l)) return Best(l, Numbered().Replace(file, "")); continue; }
            // Küçük yazım farkları; sayılar (2, 3, 64…) tutmak zorundadır ki devam oyunuyla karışmasın.
            if (key.Length < 8) continue; var digits = string.Concat(key.Where(char.IsDigit)); var max = Math.Min(2, key.Length / 9);
            if (s.ByKey.Where(p => p.Key[0] == key[0] && Math.Abs(p.Key.Length - key.Length) <= max && string.Concat(p.Key.Where(char.IsDigit)) == digits).Select(p => (p.Value, D: Distance(p.Key, key))).Where(p => p.D <= max).OrderBy(p => p.D).FirstOrDefault() is { Value: { } near }) return Best(near, file);
        }
        return null;
    }

    static readonly string[] Odd = { "beta", "proto", "demo", "promo", "sample", "kiosk", "pirate", "unl", "aftermarket", "hack", "virtual console", "switch online" };
    static string Best(List<string> names, string file)
    {
        var mine = TagsOf(file).Select(t => t.ToLowerInvariant()).ToHashSet(); var home = Systems.Region switch { Region.Japan => "japan", Region.Europe => "europe", _ => "usa" };
        return names.OrderByDescending(n =>
        {
            if (n.Equals(file, StringComparison.OrdinalIgnoreCase)) return 10_000; var tags = TagsOf(n).Select(t => t.ToLowerInvariant()).ToList(); var p = 0;
            foreach (var t in tags) p += mine.Contains(t) ? t is "usa" or "europe" or "japan" or "world" ? 100 : 12 : Odd.Any(t.Contains) ? -90 : -3;
            return p + (tags.Contains(home) ? 40 : 0) + (tags.Contains("usa") || tags.Contains("world") ? 20 : tags.Contains("europe") ? 10 : 0);
        }).ThenBy(n => n.Length).First();
    }

    static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++) { var prev = row[0]; row[0] = i; for (var j = 1; j <= b.Length; j++) { var keep = row[j]; row[j] = Math.Min(Math.Min(row[j], row[j - 1]) + 1, prev + (a[i - 1] == b[j - 1] ? 0 : 1)); prev = keep; } }
        return row[b.Length];
    }

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*[\)\]]")] private static partial Regex Tags();
    [GeneratedRegex(@"^\s*\d{1,5}\s*[-.]\s+")] private static partial Regex Numbered();
}