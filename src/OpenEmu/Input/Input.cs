using System.Text.RegularExpressions;
using Avalonia.Input;
using OpenEmu.Core;

namespace OpenEmu.Input;

/// <summary>Xbox 360 yerleşimindeki oyun kolu girdileri; adlar orijinal Controller-Mappings.plist ile aynıdır.</summary>
public enum Pad
{
    ButtonA, ButtonB, ButtonX, ButtonY, ButtonBack, ButtonHome, ButtonStart, ButtonLeftAnalog, ButtonRightAnalog, ButtonLeftShoulder, ButtonRightShoulder,
    DPadUp, DPadDown, DPadLeft, DPadRight, ButtonLeftTrigger, ButtonRightTrigger,
    LeftAnalogLeft, LeftAnalogRight, LeftAnalogUp, LeftAnalogDown, RightAnalogLeft, RightAnalogRight, RightAnalogUp, RightAnalogDown,
    Count
}

public static class PadNames
{
    public static string Label(Pad p) => p switch
    {
        Pad.ButtonA => "Button A", Pad.ButtonB => "Button B", Pad.ButtonX => "Button X", Pad.ButtonY => "Button Y",
        Pad.ButtonBack => "Back", Pad.ButtonHome => "Home", Pad.ButtonStart => "Start",
        Pad.ButtonLeftAnalog => "Left Stick Click", Pad.ButtonRightAnalog => "Right Stick Click",
        Pad.ButtonLeftShoulder => "Left Shoulder", Pad.ButtonRightShoulder => "Right Shoulder",
        Pad.ButtonLeftTrigger => "Left Trigger", Pad.ButtonRightTrigger => "Right Trigger",
        Pad.DPadUp => "D-Pad ↑", Pad.DPadDown => "D-Pad ↓", Pad.DPadLeft => "D-Pad ←", Pad.DPadRight => "D-Pad →",
        Pad.LeftAnalogUp => "Left Stick ↑", Pad.LeftAnalogDown => "Left Stick ↓", Pad.LeftAnalogLeft => "Left Stick ←", Pad.LeftAnalogRight => "Left Stick →",
        Pad.RightAnalogUp => "Right Stick ↑", Pad.RightAnalogDown => "Right Stick ↓", Pad.RightAnalogLeft => "Right Stick ←", Pad.RightAnalogRight => "Right Stick →",
        _ => p.ToString()
    };
}

/// <summary>Avalonia fiziksel tuşları ↔ USB HID kullanım kodları (orijinal eşlemeler HID koduyla tutulur).</summary>
public static class Hid
{
    static readonly Dictionary<PhysicalKey, int> Map = Build();
    static readonly Dictionary<int, string> Names = BuildNames();

    static Dictionary<PhysicalKey, int> Build()
    {
        var d = new Dictionary<PhysicalKey, int>();
        for (var i = 0; i < 26; i++) d[Enum.Parse<PhysicalKey>(((char)('A' + i)).ToString())] = 4 + i;
        for (var i = 1; i <= 9; i++) d[Enum.Parse<PhysicalKey>($"Digit{i}")] = 29 + i;
        d[PhysicalKey.Digit0] = 39;
        for (var i = 1; i <= 12; i++) d[Enum.Parse<PhysicalKey>($"F{i}")] = 57 + i;
        for (var i = 1; i <= 9; i++) d[Enum.Parse<PhysicalKey>($"NumPad{i}")] = 88 + i;
        d[PhysicalKey.NumPad0] = 98;
        foreach (var (k, u) in new[]
        {
            (PhysicalKey.Enter, 40), (PhysicalKey.Escape, 41), (PhysicalKey.Backspace, 42), (PhysicalKey.Tab, 43), (PhysicalKey.Space, 44), (PhysicalKey.Minus, 45),
            (PhysicalKey.Equal, 46), (PhysicalKey.BracketLeft, 47), (PhysicalKey.BracketRight, 48), (PhysicalKey.Backslash, 49), (PhysicalKey.Semicolon, 51),
            (PhysicalKey.Quote, 52), (PhysicalKey.Backquote, 53), (PhysicalKey.Comma, 54), (PhysicalKey.Period, 55), (PhysicalKey.Slash, 56), (PhysicalKey.CapsLock, 57),
            (PhysicalKey.PrintScreen, 70), (PhysicalKey.ScrollLock, 71), (PhysicalKey.Pause, 72), (PhysicalKey.Insert, 73), (PhysicalKey.Home, 74), (PhysicalKey.PageUp, 75),
            (PhysicalKey.Delete, 76), (PhysicalKey.End, 77), (PhysicalKey.PageDown, 78), (PhysicalKey.ArrowRight, 79), (PhysicalKey.ArrowLeft, 80), (PhysicalKey.ArrowDown, 81),
            (PhysicalKey.ArrowUp, 82), (PhysicalKey.NumLock, 83), (PhysicalKey.NumPadDivide, 84), (PhysicalKey.NumPadMultiply, 85), (PhysicalKey.NumPadSubtract, 86),
            (PhysicalKey.NumPadAdd, 87), (PhysicalKey.NumPadEnter, 88), (PhysicalKey.NumPadDecimal, 99), (PhysicalKey.IntlBackslash, 100), (PhysicalKey.ContextMenu, 101),
            (PhysicalKey.ControlLeft, 224), (PhysicalKey.ShiftLeft, 225), (PhysicalKey.AltLeft, 226), (PhysicalKey.MetaLeft, 227),
            (PhysicalKey.ControlRight, 228), (PhysicalKey.ShiftRight, 229), (PhysicalKey.AltRight, 230), (PhysicalKey.MetaRight, 231),
        }) d[k] = u;
        return d;
    }

    static Dictionary<int, string> BuildNames()
    {
        var d = new Dictionary<int, string>
        {
            [40] = "↩", [41] = "Esc", [42] = "⌫", [43] = "⇥", [44] = "Space", [45] = "-", [46] = "=", [47] = "[", [48] = "]", [49] = "\\", [51] = ";", [52] = "'", [53] = "`",
            [54] = ",", [55] = ".", [56] = "/", [57] = "Caps Lock", [70] = "Print Screen", [71] = "Scroll Lock", [72] = "Pause", [73] = "Insert", [74] = "Home", [75] = "Page Up",
            [76] = "Delete", [77] = "End", [78] = "Page Down", [79] = "→", [80] = "←", [81] = "↓", [82] = "↑", [83] = "Num Lock", [84] = "Keypad /", [85] = "Keypad *", [86] = "Keypad -",
            [87] = "Keypad +", [88] = "Keypad ↩", [99] = "Keypad .", [100] = "<", [101] = "Menu",
            [224] = "Left Ctrl", [225] = "Left ⇧", [226] = "Left Alt", [227] = "Left Super", [228] = "Right Ctrl", [229] = "Right ⇧", [230] = "Right Alt", [231] = "Right Super",
        };
        for (var i = 0; i < 26; i++) d[4 + i] = ((char)('A' + i)).ToString();
        for (var i = 1; i <= 9; i++) d[29 + i] = i.ToString();
        d[39] = "0";
        for (var i = 1; i <= 12; i++) d[57 + i] = $"F{i}";
        for (var i = 1; i <= 9; i++) d[88 + i] = $"Keypad {i}";
        d[98] = "Keypad 0";
        return d;
    }

    /// <summary>HID kullanım kodu → libretro klavye kodu (RETROK_*).</summary>
    public static readonly ushort[] Retro = BuildRetro();
    static ushort[] BuildRetro()
    {
        var r = new ushort[256];
        for (var i = 0; i < 26; i++) r[4 + i] = (ushort)(97 + i);
        for (var i = 0; i < 9; i++) { r[30 + i] = (ushort)(49 + i); r[89 + i] = (ushort)(257 + i); }
        for (var i = 0; i < 12; i++) r[58 + i] = (ushort)(282 + i);
        foreach (var (u, k) in new (int, int)[]
        {
            (39, 48), (98, 256), (40, 13), (41, 27), (42, 8), (43, 9), (44, 32), (45, 45), (46, 61), (47, 91), (48, 93), (49, 92), (51, 59), (52, 39), (53, 96), (54, 44), (55, 46), (56, 47),
            (57, 301), (70, 316), (71, 302), (72, 19), (73, 277), (74, 278), (75, 280), (76, 127), (77, 279), (78, 281), (79, 275), (80, 276), (81, 274), (82, 273), (83, 300), (84, 267), (85, 268),
            (86, 269), (87, 270), (88, 271), (99, 266), (100, 323), (101, 319), (224, 306), (225, 304), (226, 308), (227, 311), (228, 305), (229, 303), (230, 307), (231, 312),
        }) r[u] = (ushort)k;
        return r;
    }

    public static int Usage(PhysicalKey k) => Map.GetValueOrDefault(k);
    public static string Name(int usage) => Names.TryGetValue(usage, out var n) ? n : $"0x{usage:X}";
}

/// <summary>Sistem + oyuncu başına klavye ve oyun kolu atamaları.</summary>
public static class Bindings
{
    public static event Action? Changed;
    static string Key(GameSystem s, int player, bool pad) => $"bindings.{s.Id}.{player}.{(pad ? "pad" : "keyboard")}";

    public static Dictionary<string, int> Keyboard(GameSystem s, int player)
    {
        var stored = Settings.Get<Dictionary<string, int>?>(Key(s, player, false), null);
        if (stored is not null) return stored;
        if (player != 1) return new();
        var d = new Dictionary<string, int>(s.KeyboardDefaults); if (s.IsComputer) return d; // boşluk, F5… oyunun klavyesine gider
        foreach (var (k, v) in SpecialKeys.Defaults) if (!d.ContainsValue(v)) d[k] = v;
        return d;
    }

    public static Dictionary<string, Pad> Gamepad(GameSystem s, int player)
    {
        var stored = Settings.Get<Dictionary<string, string>?>(Key(s, player, true), null) ?? s.PadDefaults;
        var d = new Dictionary<string, Pad>();
        foreach (var (k, v) in stored) if (Enum.TryParse<Pad>(v, out var p)) d[k] = p;
        return d;
    }

    /// <summary>Bir kontrole tuş atar. Aynı tuş başka kontroldeyse oradan kaldırılır (orijinal davranış).</summary>
    public static void SetKey(GameSystem s, int player, string control, int? usage)
    {
        var d = Keyboard(s, player);
        if (usage is { } u) { foreach (var k in d.Where(p => p.Value == u).Select(p => p.Key).ToList()) d.Remove(k); d[control] = u; }
        else d.Remove(control);
        Settings.Set(Key(s, player, false), d); Changed?.Invoke();
    }

    public static void SetPad(GameSystem s, int player, string control, Pad? input)
    {
        var d = Gamepad(s, player);
        if (input is { } u) { foreach (var k in d.Where(p => p.Value == u).Select(p => p.Key).ToList()) d.Remove(k); d[control] = u; }
        else d.Remove(control);
        Settings.Set(Key(s, player, true), d.ToDictionary(p => p.Key, p => p.Value.ToString())); Changed?.Invoke();
    }
}

/// <summary>Libretro hedefi: joypad düğmesi, analog eksen yönü ya da çekirdeğin klavyeden okuduğu tuş (HID kodu).</summary>
public readonly record struct Target(int Button, int Stick = -1, int Axis = 0, int Sign = 0, int Key = 0, int Hold = 0) // Hold: bir basışta kısa süre basılı tutulan düğmeler
{
    public bool IsAnalog => Stick >= 0;
}

/// <summary>OpenEmu kontrol adlarını RetroPad düzenine çevirir.</summary>
public static class RetroMap
{
    static readonly Dictionary<string, int> Ids = new()
    {
        ["B"] = 0, ["Y"] = 1, ["SEL"] = 2, ["ST"] = 3, ["U"] = 4, ["D"] = 5, ["L"] = 6, ["R"] = 7, ["A"] = 8, ["X"] = 9,
        ["L1"] = 10, ["R1"] = 11, ["L2"] = 12, ["R2"] = 13, ["L3"] = 14, ["R3"] = 15,
    };
    const string Dirs = "Up:U Down:D Left:L Right:R Start:ST Select:SEL ";
    const string Ps = "Triangle:X Circle:A Cross:B Square:Y L1:L1 R1:R1 L2:L2 R2:R2 L3:L3 R3:R3 ";

    static readonly Dictionary<string, string> Table = new()
    {
        ["nes"] = "A:A B:B", ["fds"] = "A:A B:B ChangeSide:L1", ["gb"] = "A:A B:B", ["gba"] = "A:A B:B L:L1 R:R1", ["sv"] = "A:A B:B",
        ["snes"] = "A:A B:B X:X Y:Y TriggerLeft:L1 TriggerRight:R1",
        ["sg"] = "A:Y B:B C:A X:L1 Y:X Z:R1 Mode:SEL", ["32x"] = "A:Y B:B C:A X:L1 Y:X Z:R1 Mode:SEL", ["scd"] = "A:Y B:B C:A X:L1 Y:X Z:R1 Mode:SEL",
        ["sms"] = "A:B B:A", ["gg"] = "A:B B:A", ["sg1000"] = "1:B 2:A Pause:ST",
        ["pce"] = "1:A 2:B 3:Y 4:X 5:L1 6:R1 Run:ST Mode:L2", ["pcecd"] = "1:A 2:B 3:Y 4:X 5:L1 6:R1 Run:ST Mode:L2", ["pcfx"] = "1:A 2:B 3:X 4:Y 5:L1 6:R1 Run:ST",
        ["psx"] = Ps, ["ps2"] = Ps, ["psp"] = Ps, ["saturn"] = "A:B B:A C:R1 X:Y Y:X Z:L1 L:L2 R:R2 AnalogL:L2 AnalogR:R2",
        ["n64"] = "DPadUp:U DPadDown:D DPadLeft:L DPadRight:R A:B B:Y Z:L2 L:L1 R:R1 CUp:RS- CDown:RS+ CLeft:RL CRight:RR",
        ["nds"] = "A:A B:B X:X Y:Y L:L1 R:R1 Microphone:L3 Lid:R3",
        ["vb"] = "LeftUp:U LeftDown:D LeftLeft:L LeftRight:R RightUp:RS- RightDown:RS+ RightLeft:RL RightRight:RR A:A B:B L:L1 R:R1",
        ["ws"] = "X1:U X2:R X3:D X4:L A:A B:B Sound:SEL Y1:RS- Y2:RR Y3:RS+ Y4:RL", ["ngp"] = "A:B B:A Option:ST", ["lynx"] = "A:A B:B Option1:L1 Option2:R1",
        ["2600"] = "Fire1:B Reset:ST LeftDiffA:L1 LeftDiffB:L2 RightDiffA:R1 RightDiffB:R2 TVTypeColor:L3 TVTypeBlackAndWhite:R3",
        ["7800"] = "Fire1:B Fire2:A Reset:X Pause:ST LeftDiff:L1 RightDiff:R1", ["5200"] = "Fire1:B Fire2:A Pause:SEL", ["atari8bit"] = "Fire:B OEA8JoystickUp:U OEA8JoystickDown:D OEA8JoystickLeft:L OEA8JoystickRight:R",
        ["colecovision"] = "LeftAction:B RightAction:A", ["intellivision"] = "TopAction:Y BottomLeftAction:B BottomRightAction:A",
        ["vectrex"] = "1:A 2:B 3:X 4:Y", ["odyssey2"] = "Action:B", ["jaguar"] = "A:A B:B C:Y Pause:ST Option:SEL",
        ["3do"] = "A:Y B:B C:A L:L1 R:R1 P:ST X:SEL", ["gc"] = "A:A B:B X:X Y:Y L:L2 R:R2 Z:R1", ["dc"] = "A:B B:A X:Y Y:X AnalogL:L2 AnalogR:R2",
        ["arcade"] = "1:B 2:A 3:Y 4:X 5:L1 6:R1 P1Start:ST InsertCoin:SEL Service:L3 UIConfigure:R3",
        ["pokemonmini"] = "A:A B:B C:R1 Power:SEL Menu:ST Shake:L1", ["vmu"] = "A:A B:B Sleep:SEL Mode:ST", ["msx"] = "A:A B:B", ["c64"] = "Fire:B Jump:A OEC64JoystickUp:U OEC64JoystickDown:D OEC64JoystickLeft:L OEC64JoystickRight:R",

        ["3ds"] = "A:A B:B X:X Y:Y L:L1 R:R1 ZL:L2 ZR:R2 Home:L3", ["dos"] = "A:A B:B X:X Y:Y L1:L1 R1:R1 L2:L2 R2:R2 L3:L3",
        ["amiga"] = "Fire1:B Fire2:A Green:Y Yellow:X Rewind:L1 Forward:R1 Play:ST",
    };
    // Aynı konsolun çekirdekleri özellikle sayı takımını farklı yerlerden okur (çekirdeklerin kendi kaynaklarından). K: klavye tuşu.
    const string Digits = "1:K30 2:K31 3:K32 4:K33 5:K34 6:K35 7:K36 8:K37 9:K38 0:K39 ";
    static readonly Dictionary<string, string> CoreTable = new()
    {
        ["a5200/5200"] = "Fire1:A Fire2:B 1:R2 2:RS- 3:L2 4:RL 5:R3 6:RR 7:L3 8:RS+ 9:L1 0:R1 Asterisk:Y Pound:X", // kapı türü 257 (GameSession.Ports)
        ["atari800/5200"] = Digits, ["virtualjaguar/jaguar"] = Digits + "Asterisk:K45 Pound:K46", ["vice_x64/c64"] = "OEC64SwapJoysticks:K228",
        ["gearcoleco/colecovision"] = "1:Y 2:X 3:L1 4:R1 5:L2 6:R2 7:L3 8:R3 9:LS+ 0:LR Asterisk:ST Pound:SEL",
        ["freeintv/intellivision"] = Digits + "Clear:K47 Enter:K48 BottomLeftAction:A BottomRightAction:B",
        ["mednafen_psx/psx"] = "AnalogMode:L3R3", ["mednafen_psx_hw/psx"] = "AnalogMode:L3R3", ["mednafen_saturn/saturn"] = "AnalogMode:SEL",
    };
    public static Target? ForCore(string core, GameSystem s, string control)
    {
        if (!CoreTable.TryGetValue($"{core}/{s.ShortId}", out var t)) return null; var suffix = Suffix(control);
        foreach (var p in t.Split(' ', StringSplitOptions.RemoveEmptyEntries)) { var kv = p.Split(':'); if (kv[0] == suffix) return Parse(kv[1]); }
        return null;
    }

    static readonly Dictionary<string, Dictionary<string, Target>> Cache = new();

    static string Suffix(string control)
    {
        var a = Regex.Match(control, @"(Left|Right)?Analog.*$"); // OEPSXLeftAnalogUp, OEN64AnalogUp, OEDCAnalogL
        if (a.Success && !control.Contains("Button")) return a.Value;
        var i = control.IndexOf("Button", StringComparison.Ordinal);
        if (i >= 0) return control[(i + 6)..];
        return control.EndsWith("UIConfigure") ? "UIConfigure" : control;
    }

    static Target? Parse(string t) => t switch
    {
        "RS-" => new(-1, 1, 1, -1), "RS+" => new(-1, 1, 1, 1), "RL" => new(-1, 1, 0, -1), "RR" => new(-1, 1, 0, 1), "LS+" => new(-1, 0, 1, 1), "LR" => new(-1, 0, 0, 1),
        ['K', .. var k] when int.TryParse(k, out var u) => new(-1, Key: u), "L3R3" => new(-1, Hold: 1 << 14 | 1 << 15),
        _ => Ids.TryGetValue(t, out var id) ? new Target(id) : null
    };

    // Wii: düğmelerin yeri takılı kumandaya göre değişir (Dolphin libretro, Input.cpp: descWiimote*). Kumandada olmayan düğme eşlenmez.
    const string WiiAll = "Up:U Down:D Left:L Right:R Home:R3 ";
    static readonly Dictionary<uint, string> WiiTable = new()
    {
        [0] = WiiAll + "A:A B:B 1:X 2:Y Plus:ST Minus:SEL Shake:R2", [2] = WiiAll + "1:B 2:A A:X B:Y Plus:ST Minus:SEL Shake:R2",
        [3] = WiiAll + "A:A B:B C:X Z:Y Minus:L1 Plus:R1 Shake:R2 ShakeNunchuk:L2 1:ST 2:SEL",
        [4] = WiiAll + "A:A B:B X:X Y:Y L:L2 R:R2 ZL:L1 ZR:R1 Plus:ST Minus:SEL", [5] = WiiAll + "A:A B:B X:X Y:Y L:L1 R:R1 ZL:L2 ZR:R2 Plus:ST Minus:SEL",
        [6] = "Up:U Down:D Left:L Right:R A:A B:B X:X Y:Y L:L2 R:R2 Z:R1 Plus:ST",
    };
    /// <summary>Wii düğmesinin verilen kumanda türündeki yeri. device: Dolphin'in libretro aygıt kodu.</summary>
    public static Target? Wii(uint device, string control)
    {
        var i = control.IndexOf("Button", StringComparison.Ordinal); if (i < 0) return null; var kind = device >> 8; if (kind >= 7) kind = kind == 7 ? 0 : kind - 6; // 7–11: MotionPlus'lı ikizleri
        foreach (var p in WiiTable.GetValueOrDefault(kind, "").Split(' ', StringSplitOptions.RemoveEmptyEntries)) { var kv = p.Split(':'); if (kv[0] == control[(i + 6)..]) return Parse(kv[1]); }
        return null;
    }

    public static Target? For(GameSystem s, string control)
    {
        if (!Cache.TryGetValue(s.ShortId, out var map))
        {
            map = new();
            foreach (var p in (Dirs + Table.GetValueOrDefault(s.ShortId, "")).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = p.Split(':'); if (Parse(kv[1]) is { } t) map[kv[0]] = t;
            }
            Cache[s.ShortId] = map;
        }
        var suffix = Suffix(control);
        if (map.TryGetValue(suffix, out var hit)) return hit;
        // Analog yönler
        var m = Regex.Match(suffix, @"^(?:(Left|Right)?Analog|CStick|AnalogC)(Up|Down|Left|Right)$");
        if (m.Success)
        {
            var stick = m.Groups[1].Value == "Right" || suffix.StartsWith("CStick") || suffix.StartsWith("AnalogC") ? 1 : 0;
            return m.Groups[2].Value switch { "Up" => new(-1, stick, 1, -1), "Down" => new(-1, stick, 1, 1), "Left" => new(-1, stick, 0, -1), _ => new(-1, stick, 0, 1) };
        }
        return null;
    }
}
