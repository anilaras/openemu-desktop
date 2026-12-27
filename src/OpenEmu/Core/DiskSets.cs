using System.Text;
using System.Text.RegularExpressions;

namespace OpenEmu.Core;

/// <summary>
/// Birden çok diskli oyunlar: kitaplıktaki "Oyun (Disk 1 of 3)", "Oyun (Disk 2 of 3)"… dosyaları tek listede (m3u) çekirdeğe verilir; böylece
/// oyun sürerken disk değiştirilebilir. Bilgisayarlarda ve macOS'ta disk değiştirebilen konsollarda (OEGameCoreSupportsMultipleDiscs) geçerlidir.
/// </summary>
public static class DiskSets
{
    /// <summary>Tek başına bir disket (ya da disket yüzü) olan dosyalar.</summary>
    public static readonly HashSet<string> Extensions = new() { "adf", "adz", "dms", "ipf", "fdi", "d64", "g64", "d71", "d81", "atr", "atx", "dsk", "di1", "di2", "img", "ima" };

    // "(Disk 2 of 11)", "Disk B", "[Side 2]", "_disk2"
    static readonly Regex Named = new(@"^(?<a>.*?)[\s_\-.]*[\(\[]?\s*(?:disk|disc|diskette|side)\s*[_\-]?\s*(?<n>\d{1,2}|[a-h])(?![a-z0-9])(?:\s*(?:of|/)\s*\d{1,2})?\s*[\)\]]?(?<b>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // "oyun-1", "oyun_2": ad açık olmadığı için devam oyunu da olabilir
    static readonly Regex Loose = new(@"^(?<a>.*[^\d\s_\-])\s*[_\-]\s*(?<n>\d{1,2})$", RegexOptions.CultureInvariant);

    static readonly HashSet<string> DiscExtensions = new() { "cue", "ccd", "chd" };
    static bool Fits(GameSystem s, string path) => s.IsComputer ? Extensions.Contains(Importer.Ext(path)) : s.ShortId is "psx" or "saturn" or "pcfx" && DiscExtensions.Contains(Importer.Ext(path));

    /// <summary>Addaki disk numarası ("Oyun (Disc 2)" → 2); yoksa 0.</summary>
    public static int Number(string name) => Parse(name) is { Sure: true } p ? p.Number : 0;

    sealed record Part(string Title, int Number, string Rest, bool Sure);
    static Part? Parse(string name)
    {
        static string Key(string s) => Regex.Replace(s, @"[\s_\-.]+", " ").Trim().ToLowerInvariant();
        if (Named.Match(name) is { Success: true } m && Key(m.Groups["a"].Value).Length > 0) { var n = m.Groups["n"].Value; return new(Key(m.Groups["a"].Value), char.IsDigit(n[0]) ? int.Parse(n) : char.ToLowerInvariant(n[0]) - 'a' + 1, m.Groups["b"].Value, true); }
        return Loose.Match(name) is { Success: true } l ? new(Key(l.Groups["a"].Value), int.Parse(l.Groups["n"].Value), "", false) : null;
    }

    /// <summary>Oyunun kitaplıktaki bütün disketleri, sırayla; tek disketse boş.</summary>
    public static List<Game> Of(Game g)
    {
        if (g.System is not { } sys || !Fits(sys, g.FullPath) || Parse(Path.GetFileNameWithoutExtension(g.FullPath)) is not { } me || !me.Sure && !sys.IsComputer) return new();
        var all = Library.Games.Where(x => x.SystemId == g.SystemId && x.SourceUrl is null && Fits(sys, x.FullPath) && File.Exists(x.FullPath))
            .Select(x => (Game: x, Part: Parse(Path.GetFileNameWithoutExtension(x.FullPath)))).Where(x => x.Part is { } p && p.Sure == me.Sure && p.Title == me.Title)
            // Aynı disketin birkaç sürümü varsa: önce açılan dosya, sonra eki ona uyan.
            .GroupBy(x => x.Part!.Number).Select(n => n.OrderByDescending(x => x.Game == g).ThenByDescending(x => x.Part!.Rest == me.Rest).First()).OrderBy(x => x.Part!.Number).Select(x => x.Game).ToList();
        if (all.Count < 2) return new();
        // "Oyun-2" ayrı bir oyun olabilir; konsolda da 2. diskten sürdüren onunla başlamalı: açılan dosya önce gelir.
        if (!me.Sure || !sys.IsComputer) { all.Remove(g); all.Insert(0, g); }
        return all;
    }

    /// <summary>Çekirdeğe verilecek dosya: disk takımında liste, yoksa oyunun kendisi.</summary>
    public static string Launchable(Game g)
    {
        var set = Of(g); if (set.Count == 0) return g.FullPath;
        try
        {
            var dir = Paths.Ensure(Path.Combine(Paths.Home, "Disk Sets")); var file = Path.Combine(dir, Paths.SafeName(Path.GetFileNameWithoutExtension(set[0].FullPath)) + ".m3u");
            File.WriteAllLines(file, set.Select(x => Path.GetFullPath(x.FullPath)), new UTF8Encoding(false)); return file;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"disk takımı: {e.Message}"); return g.FullPath; }
    }
}
