using System.Text;
using System.Text.RegularExpressions;

namespace OpenEmu.Core;

/// <summary>
/// Oyuna göre takılan aksesuarlar: ışın tabancası, fare, çoklayıcı (multitap), 6 düğmeli ya da analog kol. macOS'ta bunu çekirdeklerin
/// OpenEmu katmanı yapar (SNESGameCore.mm, GenPlusGameCore.m, MednafenGameCore.mm); oyun listeleri oradan alınmıştır (Assets/game-accessories.txt).
/// </summary>
public sealed class Accessories
{
    /// <summary>Kapıya dokunulmaz; çekirdek aksesuarı kendisi tanır (Genesis Plus GX: Light Phaser, Menacer, Justifier, kürek…).</summary>
    public const uint Leave = uint.MaxValue;
    /// <summary>RETRO_DEVICE_ID_LIGHTGUN_*: sağ tıkın karşılığı.</summary>
    public const uint Reload = 16, AuxA = 3, Start = 6;

    /// <summary>Kapılara takılacak aygıtlar (libretro kodları).</summary>
    public uint[] Ports { get; private set; } = { 1, 1 };
    /// <summary>Kullanıcı değiştirmediyse kullanılacak çekirdek ayarları.</summary>
    public Dictionary<string, string> Options { get; } = new();
    public uint GunRight { get; private set; } = Reload;
    /// <summary>GunCon/Justifier'ın yan düğmeleri oyun kolundan okunur.</summary>
    public bool GunPad { get; private set; }
    /// <summary>Super Scope'un seri atışı açık başlar.</summary>
    public bool Turbo { get; private set; }
    /// <summary>Fare ve tabanca 2. kapıdan da okunabilir.</summary>
    public bool AnyPort { get; private set; }
    /// <summary>Oyunun disk sayısı (biliniyorsa) ve alt kanal (.sbi) dosyası isteyip istemediği.</summary>
    public int Discs { get; private set; } = 1; public bool NeedsSbi { get; private set; }
    public string Tags { get; private set; } = "";

    static readonly HashSet<string> PointerAnywhere = new() { "nestopia", "fceumm", "mesen", "genesis_plus_gx", "snes9x", "bsnes", "stella", "mednafen_psx", "mednafen_psx_hw", "mednafen_saturn" };

    static readonly Lazy<Dictionary<string, List<string>>> Table = new(() =>
    {
        var d = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in Res.Text("game-accessories.txt").Split('\n'))
        {
            var i = l.IndexOf(": ", StringComparison.Ordinal); if (l.StartsWith('#') || i < 0) continue; var head = l[..i].Split(' ', 2);
            foreach (var k in l[(i + 2)..].Split('|')) { var key = head[0] + " " + k.Trim(); if (!d.TryGetValue(key, out var v)) d[key] = v = new(); v.Add(head[1]); }
        }
        return d;
    });

    /// <summary>Dosya okur; arayüz iş parçacığında çağrılmamalı.</summary>
    public static Accessories For(Game g, CoreInfo core)
    {
        var a = new Accessories { AnyPort = PointerAnywhere.Contains(core.Id) }; var sys = g.System!.ShortId;
        try
        {
            var key = sys switch { "snes" => Crc(g.FullPath), "sg" or "32x" => g.Md5, "psx" => Disc.PlayStationSerial(g.FullPath), "saturn" => Disc.SaturnSerial(g.FullPath), _ => null };
            var tags = key is { Length: > 0 } ? Table.Value.GetValueOrDefault((sys == "32x" ? "sg" : sys) + " " + key) ?? new() : new(); a.Tags = $"{key} {string.Join(",", tags)}".Trim(); a.Apply(sys, core.Id, tags, g);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { Log.Write($"aksesuar: {e.Message}"); }
        return a;
    }

    static int Number(List<string> tags, string name) => tags.FirstOrDefault(t => t.StartsWith(name + "=")) is { } t ? int.Parse(t[(name.Length + 1)..]) : 0;

    void Apply(string sys, string core, List<string> tags, Game g)
    {
        bool Has(string t) => tags.Contains(t); int tap = Number(tags, "tap"); Discs = Math.Max(1, Number(tags, "discs")); NeedsSbi = Has("sbi");
        switch (core)
        {
            case "snes9x" or "bsnes":
                if (Has("justifier")) Ports = new uint[] { 1, 516 };
                else if (Has("superscope")) { Ports = new uint[] { 1, 260 }; GunRight = AuxA; Turbo = core == "snes9x"; }
                else if (Has("mouse")) Ports = new uint[] { 2, 1 };
                else if (Has("tap")) Ports = new uint[] { 1, 257 };
                else if (Has("tap8")) Ports = new uint[] { 257, 257 };
                break;
            case "genesis_plus_gx":
                {
                    Ports = new[] { Leave, Leave }; GunRight = AuxA; if (sys is not ("sg" or "scd")) break; var head = Header(g); if (head.Contains("LETHAL ENFORCERS", StringComparison.OrdinalIgnoreCase)) GunRight = Start;
                    var six = Has("pad6") || sys == "sg" && head.Length >= 0x1A0 && head[0x190..0x1A0].Contains('6'); uint team = six ? 1793u : 1537u;
                    if (Has("tap1")) Ports = new[] { team, Leave }; else if (Has("tap2")) Ports = new[] { Leave, team }; else if (Has("tap12")) Ports = new[] { team, team }; else if (Has("wayplay")) Ports = new[] { six ? 1281u : 1025u, Leave }; else if (Has("pad6")) Ports = new uint[] { 513, 513 };
                    break;
                }
            case "picodrive":
                if (sys is "32x" or "sg")
                {
                    var head = Header(g); var pad = sys == "32x" || Has("pad6") || head.Length >= 0x1A0 && head[0x190..0x1A0].Contains('6') ? "6 button pad" : "3 button pad";
                    Options["picodrive_input1"] = Has("tap1") || Has("tap12") ? "team player" : Has("wayplay") ? "4way play" : pad; Options["picodrive_input2"] = Has("tap2") || Has("tap12") ? "team player" : Has("wayplay") ? "4way play" : pad;
                }
                break;
            case "mednafen_psx" or "mednafen_psx_hw":
                {
                    var p = core == "mednafen_psx" ? "beetle_psx_" : "beetle_psx_hw_"; Pads(517, 8); Gun(tags, 260, 516);
                    // DualShock gerçek konsoldaki gibi dijital başlar; destekleyen oyun analogu kendisi açar, "Analog Mode" tuşu L3+R3 birleşimini gönderir.
                    Options[p + "analog_toggle"] = "enabled"; Options[p + "analog_toggle_combo"] = "l3+r3"; if (Has("onecard")) Options[p + "enable_memcard1"] = "disabled";
                    if (tap > 0 && (!Has("tapport2") || tap > 5)) Options[p + "enable_multitap_port1"] = "enabled"; if (tap > 0 && (Has("tapport2") || tap > 5)) Options[p + "enable_multitap_port2"] = "enabled"; break;
                }
            case "swanstation":
                Pads(261, 8); Gun(tags, 260, 0); if (tap > 0) Options["swanstation_ControllerPorts_MultitapMode"] = Has("tapport2") ? "Port2Only" : tap > 5 ? "BothPorts" : "Port1Only"; break;
            case "pcsx_rearmed":
                Pads(517, 8); Gun(tags, 260, 516); if (tap > 0) Options["pcsx_rearmed_multitap"] = Has("tapport2") ? "port 2" : tap > 5 ? "ports 1 and 2" : "port 1"; break;
            case "mednafen_saturn":
                Pads(Has("pad3d") ? 261u : 1u, Math.Max(2, tap)); if (Has("gun") && !Has("pad3d")) Ports = new uint[] { 516, 1 };
                if (tap > 0) Options["beetle_saturn_multitap_port2"] = "enabled"; if (tap >= 8) Options["beetle_saturn_multitap_port1"] = "enabled"; break;
            case "nestopia": Ports = new uint[] { 1, 1, 1, 1 }; Options["nestopia_arkanoid_device"] = "pointer"; break; // 1: veritabanından seç (Zapper, kürek, dörtlü adaptör)
            case "vice_x64": if (Systems.Region != Region.Europe) Options["vice_c64_model"] = "C64 NTSC auto"; break;
        }
    }
    void Pads(uint device, int count) => Ports = Enumerable.Repeat(device, count).ToArray();
    void Gun(List<string> tags, uint guncon, uint justifier) { var d = tags.Contains("justifier") ? justifier : tags.Contains("guncon") ? guncon : 0; if (d != 0) { Ports[0] = d; GunPad = true; } }

    static string Header(Game g) => Encoding.Latin1.GetString(Disc.ReadAt(Disc.FirstTrack(g.FullPath) ?? g.FullPath, 0, 0x400));

    /// <summary>Kopyalayıcı başlığı atlanmış dosyanın CRC32'si, sekiz haneli.</summary>
    static string? Crc(string path)
    {
        var b = File.ReadAllBytes(path); var c = uint.MaxValue; for (var i = b.Length % 1024 == 512 ? 512 : 0; i < b.Length; i++) c = CrcTable[(byte)(c ^ b[i])] ^ c >> 8; return (~c).ToString("x8");
    }
    static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n => { var c = (uint)n; for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ c >> 1 : c >> 1; return c; }).ToArray();

    /// <summary>Yanında .sbi dosyası bulunmayan diskler (macOS yalnızca .cue dosyalarına bakar).</summary>
    public List<string> MissingSbi(Game g)
    {
        if (!NeedsSbi) return new(); var set = DiskSets.Of(g).Select(x => x.FullPath).DefaultIfEmpty(g.FullPath);
        return set.SelectMany(p => Importer.Ext(p) == "m3u" ? Disc.References(p) : new[] { p }).Where(p => Importer.Ext(p) == "cue" && !File.Exists(Path.ChangeExtension(p, ".sbi")) && !File.Exists(Path.ChangeExtension(p, ".SBI"))).Select(p => Path.GetFileNameWithoutExtension(p)!).ToList();
    }

    /// <summary>Uyumluluk sorunları olduğu bilinen çekirdekler (Info.plist: OEGameCoreHasGlitches).</summary>
    public static bool HasGlitches(CoreInfo c, GameSystem s) => $"{c.Id}/{s.ShortId}" is "opera/3do" or "dolphin/gc" or "dolphin/wii" or "flycast/dc" or "mupen64plus_next/n64" or "virtualjaguar/jaguar";
}
