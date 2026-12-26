using System.Globalization;

namespace OpenEmu.Core;

public enum Region { NorthAmerica, Europe, Japan }

public record ControlRow(string? Key, string Label)
{
    public bool IsHeadline => Key is null && Label != "-";
    public bool IsSeparator => Key is null && Label == "-";
}
public record ControlSection(string Title, List<List<ControlRow>> Groups);

/// <summary>Orijinal bir OpenEmu sistem eklentisinin (SystemPlugins/*) karşılığı.</summary>
public sealed class GameSystem
{
    public required string Folder { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string IconPath { get; init; }
    public required HashSet<string> Extensions { get; init; }
    public int Players { get; init; } = 1;
    public double? CoverAspect { get; init; }
    public bool UsesDiscs { get; init; }
    public bool Shipped { get; init; }
    /// <summary>Klavyesi olan bilgisayarlar (OESystemTypeComputer): tuşlar doğrudan çekirdeğe gider, uygulama kısayolları Ctrl+Shift ister.</summary>
    public bool IsComputer { get; init; }
    /// <summary>Oyun görüntüsüne tıklayınca fare oyuna kilitlenir.</summary>
    public bool UsesMouse => ShortId is "dos" or "amiga";
    public required List<ControlSection> Controls { get; init; }
    public required Dictionary<string, int> KeyboardDefaults { get; init; }
    /// <summary>Kontrol adı → Xbox 360 düğme adı (SDL standart oyun kolu eşlemesine çevrilir).</summary>
    public required Dictionary<string, string> PadDefaults { get; init; }
    public string? ControllerImage { get; init; }
    public string? ControllerMask { get; init; }
    public required Dictionary<string, (double X, double Y)> KeyPositions { get; init; }
    public string ShortId => Id["openemu.system.".Length..];

    public bool Enabled
    {
        get => Settings.Get($"systemEnabled.{Id}", Shipped);
        set => Settings.Set($"systemEnabled.{Id}", value);
    }
}

public static class Systems
{
    // 2.4.1 kararlı sürümünde gelen sistemler varsayılan olarak açık. (All'dan önce tanımlı olmalı: alanlar sırayla kurulur.)
    static readonly HashSet<string> ShippedIds = new[]
    {
        "2600", "5200", "7800", "colecovision", "gba", "gb", "gc", "gg", "sg", "intellivision", "lynx", "n64", "nds", "ngp", "nes", "fds",
        "odyssey2", "pcecd", "pce", "pcfx", "psx", "psp", "saturn", "32x", "scd", "sms", "sg1000", "snes", "vectrex", "vb", "ws",
        "wii", "3ds", "dos", "amiga" // OpenEmu'da yok, bu sürümde eklendi (tools/new-systems)
    }.Select(s => "openemu.system." + s).ToHashSet();

    public static Region Region { get; } = PickRegion();
    public static IReadOnlyList<GameSystem> All { get; } = LoadAll();
    static readonly Dictionary<string, GameSystem> ById = All.ToDictionary(s => s.Id);
    public static GameSystem? Get(string id) => ById.GetValueOrDefault(id);
    public static IEnumerable<GameSystem> Enabled => All.Where(s => s.Enabled);
    public static IEnumerable<string> AllExtensions => All.SelectMany(s => s.Extensions).Distinct();



    static Region PickRegion()
    {
        var o = Settings.Get("region", "");
        if (Enum.TryParse<Region>(o, out var r)) return r;
        string code;
        try { code = RegionInfo.CurrentRegion.TwoLetterISORegionName; } catch { code = "US"; }
        return code switch { "JP" => Region.Japan, "US" or "CA" or "MX" or "BR" => Region.NorthAmerica, _ => Region.Europe };
    }

    static List<GameSystem> LoadAll()
    {
        var folders = Res.List("Systems/").Where(p => p.EndsWith("/Info.plist")).Select(p => p.Split('/')[1]).Distinct();
        var list = new List<GameSystem>();
        foreach (var f in folders)
        {
            try { list.Add(LoadSystem(f)); }
            catch (Exception e) { Log.Write($"sistem {f}: {e}"); }
        }
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return list;
    }

    static string? Str(Dictionary<string, object> d, string k) => d.GetValueOrDefault(k) as string;

    static GameSystem LoadSystem(string folder)
    {
        var dir = $"Systems/{folder}/";
        var info = Plist.Dict(Res.Text(dir + "Info.plist"));
        var id = Str(info, "OESystemIdentifier")!;
        var name = Str(info, "OESystemName")!;
        if (info.GetValueOrDefault("OERegionalizedSystemNames") is Dictionary<string, object> regional)
            name = Str(regional, Region switch { Region.Japan => "jp", Region.Europe => "eu", _ => "na" }) ?? name;

        Dictionary<string, object> Opt(string file) => Res.Exists(dir + file) ? Plist.Dict(Res.Text(dir + file)) : new();
        var prefs = Region switch
        {
            Region.Japan => Opt("Controller-Preferences-JAP.plist"),
            Region.NorthAmerica => Opt("Controller-Preferences-NA.plist"),
            _ => new()
        };
        // Bölgesel dosya yalnızca farkları içerir; gerisi temel dosyadan gelir.
        foreach (var (k, v) in Opt("Controller-Preferences.plist")) prefs.TryAdd(k, v);

        var positions = new Dictionary<string, (double, double)>();
        if (prefs.GetValueOrDefault("OEControllerKeyPositionKey") is Dictionary<string, object> pos)
            foreach (var (k, v) in pos)
            {
                var p = ((v as string) ?? "").Trim('{', '}', ' ').Split(',');
                if (p.Length == 2 && double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
                    positions[k] = (x, y);
            }

        var keyboard = new Dictionary<string, int>();
        foreach (var (k, v) in Opt("Keyboard-Mappings.plist")) if (v is long usage) keyboard[k] = (int)usage;

        return new GameSystem
        {
            Folder = folder,
            Id = id,
            Name = name,
            IconPath = Icon(folder, dir, info),
            Extensions = ((info.GetValueOrDefault("OEFileSuffixes") as List<object>) ?? new()).OfType<string>().Select(s => s.ToLowerInvariant()).ToHashSet(),
            Players = (int)(info.GetValueOrDefault("OENumberOfPlayersKey") as long? ?? 1),
            CoverAspect = Cover(id, info),
            UsesDiscs = ((info.GetValueOrDefault("OEFileSuffixes") as List<object>) ?? new()).OfType<string>().Any(s => s is "cue" or "ccd" or "gdi" or "iso"),
            Shipped = ShippedIds.Contains(id),
            IsComputer = Str(info, "OESystemType") == "OESystemTypeComputer",
            Controls = ParseControls(info.GetValueOrDefault("OEControlListKey") as List<object> ?? new()),
            KeyboardDefaults = keyboard,
            PadDefaults = ParsePad(Opt("Controller-Mappings.plist"), info),
            ControllerImage = Str(prefs, "OEControllerImageKey") is { } img ? dir + img + ".png" : null,
            ControllerMask = Str(prefs, "OEControllerImageMaskKey") is { } mask ? dir + mask + ".png" : null,
            KeyPositions = positions,
        };
    }

    static double? Cover(string id, Dictionary<string, object> info)
    {
        var jp = Region == Region.Japan;
        double? v = info.GetValueOrDefault("OESystemCoverAspectRatio") switch
        {
            string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
            double d => d,
            long l => l,
            _ => null
        };
        return id["openemu.system.".Length..] switch
        {
            "gb" => jp ? 1.2 : 1,
            "gba" => jp ? 0.64 : 1,
            "n64" => jp ? 1.37 : 0.7,
            "nes" => jp ? 0.7 : 1.43,
            "snes" => jp ? 1.8 : 0.73,
            _ => v
        };
    }

    static string Icon(string folder, string dir, Dictionary<string, object> info)
    {
        var n = folder switch
        {
            "Genesis" => Region == Region.NorthAmerica ? "genesis_library" : "megadrive_library",
            "NES" => "nes_library",
            "PC Engine" => Region == Region.Japan ? "pcengine_library" : "tg16_library",
            "PC Engine CD" => Region == Region.Japan ? "pcenginecd_library" : "tgcd_library",
            "Sega 32X" => Region switch { Region.Japan => "32x_jp_library", Region.Europe => "32x_eu_library", _ => "32x_na_library" },
            "SuperNES" => Region == Region.NorthAmerica ? "snes_usa_library" : "snes_eujap_library",
            "Vectrex" => Region switch { Region.Japan => "vectrex_library_jp", Region.Europe => "vectrex_library_eu", _ => "vectrex_library" },
            "Saturn" => Region == Region.Japan ? "saturn_library_jp" : "saturn_library",
            _ => Str(info, "OESystemIcon")
        };
        if (n is not null && Res.Exists($"{dir}{n}.png")) return $"{dir}{n}.png";
        return Res.List(dir).FirstOrDefault(p => p.Contains("_library") && !p.Contains('@')) ?? "Images/appicon.png";
    }

    static List<ControlSection> ParseControls(List<object> raw)
    {
        // Info.plist grupları düz bir liste halinde tutar; OpenEmuKit bunları "Gameplay Buttons" başlığı altına alıp
        // ardından ortak "Special Keys" bölümünü ekler.
        var groups = new List<List<ControlRow>>();
        foreach (var g in raw.OfType<List<object>>())
        {
            var rows = new List<ControlRow>();
            foreach (var r in g)
            {
                if (r is string s) rows.Add(new(null, s));
                else if (r is Dictionary<string, object> d) rows.Add(new(Str(d, "OEControlListKeyNameKey"), Str(d, "OEControlListKeyLabelKey") ?? ""));
            }
            groups.Add(rows);
        }
        return new() { new("Gameplay Buttons", groups), new("Special Keys", SpecialKeys.Groups) };
    }

    static Dictionary<string, string> ParsePad(Dictionary<string, object> maps, Dictionary<string, object> info)
    {
        const string prefix = "OEControllerMicrosoftXbox360";
        var res = new Dictionary<string, string>();
        if (maps.GetValueOrDefault(prefix) is Dictionary<string, object> x)
            foreach (var (k, v) in x) if (v is string s && s.StartsWith(prefix)) res[k] = s[prefix.Length..];

        // Eksen çiftlerinde yalnızca bir yön yazılıdır (ör. LeftAnalogLeft); karşı yönü tamamla.
        if (info.GetValueOrDefault("OEControlTypesKey") is Dictionary<string, object> types && types.GetValueOrDefault("OEAxisControlsKey") is List<object> axes)
            foreach (var pair in axes.OfType<List<object>>().Select(p => p.OfType<string>().ToArray()).Where(p => p.Length == 2))
                for (var i = 0; i < 2; i++)
                    if (res.TryGetValue(pair[i], out var a) && a.Contains("Analog") && !a.StartsWith("Button") && !res.ContainsKey(pair[1 - i]))
                        res[pair[1 - i]] = Opposite(a);
        return res;
    }

    static string Opposite(string s) => s switch
    {
        _ when s.EndsWith("AnalogLeft") => s[..^4] + "Right",
        _ when s.EndsWith("AnalogRight") => s[..^5] + "Left",
        _ when s.EndsWith("AnalogUp") => s[..^2] + "Down",
        _ when s.EndsWith("AnalogDown") => s[..^4] + "Up",
        _ => s
    };
}

/// <summary>Tüm sistemlerde ortak özel tuşlar (OpenEmuKit "Special Keys").</summary>
public static class SpecialKeys
{
    public const string QuickSave = "OEGlobalButtonQuickSave", QuickLoad = "OEGlobalButtonQuickLoad", Screenshot = "OEGlobalButtonScreenshot",
        FastForward = "OEGlobalButtonFastForward", Rewind = "OEGlobalButtonRewind", StepForward = "OEGlobalButtonStepFrameForward",
        StepBackward = "OEGlobalButtonStepFrameBackward", Pause = "OEGlobalButtonPause", Reset = "OEGlobalButtonReset", Mute = "OEGlobalButtonMute",
        VolumeUp = "OEGlobalButtonVolumeUp", VolumeDown = "OEGlobalButtonVolumeDown", FullScreen = "OEGlobalButtonFullScreen", Save = "OEGlobalButtonSaveState";

    public static readonly List<List<ControlRow>> Groups = new()
    {
        new() { new(Save, "Save"), new(QuickSave, "Quick Save"), new(QuickLoad, "Quick Load"), new(Screenshot, "Screenshot") },
        new() { new(null, "-"), new(FastForward, "Fast Forward"), new(Rewind, "Rewind"), new(StepForward, "Step Forward"), new(StepBackward, "Step Backward") },
        new() { new(null, "-"), new(Pause, "Pause/Resume"), new(Reset, "Reset"), new(Mute, "Mute"), new(VolumeUp, "Volume Up"), new(VolumeDown, "Volume Down"), new(FullScreen, "Fullscreen") },
    };

    /// <summary>USB HID kullanım kodlarıyla varsayılanlar.</summary>
    public static readonly Dictionary<string, int> Defaults = new()
    {
        [QuickSave] = 62 /*F5*/, [QuickLoad] = 66 /*F9*/, [Screenshot] = 69 /*F12*/, [FastForward] = 44 /*Space*/, [Rewind] = 42 /*Backspace*/,
    };
    public static bool IsSpecial(string key) => key.StartsWith("OEGlobalButton");
}
