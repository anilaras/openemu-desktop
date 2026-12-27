using System.Collections.Concurrent;
using System.Diagnostics;
using OpenEmu.Core;
using OpenEmu.Input;
using SDL;
using static SDL.SDL3;

namespace OpenEmu.Emulation;

/// <summary>Bağlı oyun kolu (UI için anlık görüntü).</summary>
public sealed record PadInfo(uint Id, string Name, int Player);

/// <summary>
/// Arayüz sürecinde oyun kollarının sahibi olan tek iş parçacığı; çalışan oyunun girdilerini de o yazar.
/// Çekirdek, ses ve OpenGL ayrı süreçtedir (<see cref="CoreHost"/>).
/// </summary>
public static unsafe class EmuThread
{
    sealed class PadState { public required nint Handle; public uint Id; public string Name = "", Key = ""; public int Player; public bool LowWarned; public readonly float[] Values = new float[(int)Pad.Count]; }

    static readonly ConcurrentQueue<Action> Commands = new();
    static readonly List<PadState> Pads = new();
    static readonly bool[] Keys = new bool[256];
    static Thread? _thread;
    static volatile bool _quit;
    static GameSession? _session;

    /// <summary>Bir kol girdisi eşik değerini yeni aştığında (emülasyon iş parçacığında) tetiklenir.</summary>
    public static event Action<int, Pad>? PadPressed;
    public static event Action? PadsChanged;
    /// <summary>Kol koptu / pili azaldı (emülasyon iş parçacığında).</summary>
    public static event Action<PadInfo>? PadLost, PadBatteryLow;
    public static volatile IReadOnlyList<PadInfo> Connected = Array.Empty<PadInfo>();

    public static void Start()
    {
        if (_thread is not null) return;
        _thread = new Thread(Loop) { IsBackground = true, Name = "Input", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    public static void Stop() { _quit = true; _thread?.Join(5000); }

    public static void Post(Action a) => Commands.Enqueue(a);
    public static Task<T> Ask<T>(Func<T> f)
    {
        var t = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Commands.Enqueue(() => { try { t.SetResult(f()); } catch (Exception e) { t.SetException(e); } });
        return t.Task;
    }

    internal static void Attach(GameSession? s) => _session = s;

    public static void SetKey(int usage, bool down) { if (usage is > 0 and < 256) Keys[usage] = down; }
    public static void ReleaseKeys() => Array.Clear(Keys);
    internal static bool Key(int usage) => usage is > 0 and < 256 && Keys[usage];
    internal static float PadValue(int player, Pad p) { foreach (var s in Pads) if (s.Player == player) return s.Values[(int)p]; return 0; }
    internal static void Rumble(int port, ushort strong, ushort weak) { if (Owner(port + 1) is { } s) SDL_RumbleGamepad((SDL_Gamepad*)s.Handle, strong, weak, 5000); }

    // ---- Oyuncu numaraları ----
    // Kol, bağlı kaldıkça numarasını korur; kopan kol geri gelince boşsa eski numarasını alır. Kontroller sayfasında yapılan seçim kalıcıdır.
    static readonly Dictionary<string, int> LastPlayer = new();
    static Dictionary<string, int> Chosen => Settings.Get("padPlayers", new Dictionary<string, int>());
    static PadState? Owner(int player) => Pads.FirstOrDefault(p => p.Player == player);
    static int FreePlayer() { var n = 1; while (Owner(n) is not null) n++; return n; }

    static void Seat(PadState pad)
    {
        if (Chosen.TryGetValue(pad.Key, out var want) && want > 0)
        {
            var other = Owner(want); pad.Player = want; Pads.Add(pad);
            if (other is not null) { if (Chosen.ContainsKey(other.Key)) { pad.Player = 0; pad.Player = FreePlayer(); } else { other.Player = 0; other.Player = FreePlayer(); } }
            return;
        }
        pad.Player = LastPlayer.TryGetValue(pad.Key, out var last) && Owner(last) is null ? last : FreePlayer(); Pads.Add(pad);
    }

    /// <summary>Kolu bir oyuncuya verir; o oyuncunun kolu varsa ikisi yer değiştirir (setDeviceHandler:forPlayer:).</summary>
    public static void Assign(uint id, int player) => Post(() =>
    {
        if (player < 1 || Pads.FirstOrDefault(p => p.Id == id) is not { } pad || pad.Player == player) return;
        var chosen = Chosen; if (Owner(player) is { } other) { other.Player = pad.Player; if (chosen.ContainsKey(other.Key)) chosen[other.Key] = other.Player; }
        pad.Player = player; chosen[pad.Key] = player; Settings.Set("padPlayers", chosen); Publish();
    });

    /// <summary>Aynı kolu yeniden tanımak için: model kimliği, varsa seri numarası; aynısından birkaç tane varsa sıra numarası.</summary>
    static string KeyOf(SDL_Gamepad* g, SDL_JoystickID id)
    {
        var guid = SDL_GetGamepadGUIDForID(id); var raw = new ReadOnlySpan<byte>(&guid, sizeof(SDL_GUID)); var key = Convert.ToHexString(raw); if (SDL_GetGamepadSerial(g) is { Length: > 0 } serial) key += ":" + serial;
        var k = key; for (var n = 2; Pads.Any(p => p.Key == k); n++) k = $"{key}#{n}"; return k;
    }

    // ---- Pil ----
    const int BatteryLow = 15, BatteryFine = 30; static long _batteryAt; internal static int? DevBattery;
    static void CheckBattery()
    {
        var now = Environment.TickCount64; if (now < _batteryAt) return; _batteryAt = now + 10_000;
        foreach (var p in Pads.ToArray())
        {
            int percent = -1; var state = SDL_GetGamepadPowerInfo((SDL_Gamepad*)p.Handle, &percent); if (DevBattery is { } d) (state, percent) = (SDL_PowerState.SDL_POWERSTATE_ON_BATTERY, d);
            if (state != SDL_PowerState.SDL_POWERSTATE_ON_BATTERY || percent > BatteryFine) { if (state is not (SDL_PowerState.SDL_POWERSTATE_ERROR or SDL_PowerState.SDL_POWERSTATE_UNKNOWN)) p.LowWarned = false; continue; }
            if (percent is < 0 or > BatteryLow || p.LowWarned) continue; p.LowWarned = true; PadBatteryLow?.Invoke(new(p.Id, p.Name, p.Player));
        }
    }

    // Yalnızca otomatik testte: gerçek kol olmadan bağlama, koparma ve düğme.
    static readonly List<(SDL_JoystickID Id, nint Joy)> DevPads = new();
    internal static void DevPad(string what, int n, int button = 0) => Post(() =>
    {
        switch (what)
        {
            case "add": { SDL_VirtualJoystickDesc desc = default; desc.version = (uint)sizeof(SDL_VirtualJoystickDesc); desc.type = (ushort)SDL_JoystickType.SDL_JOYSTICK_TYPE_GAMEPAD; desc.naxes = 6; desc.nbuttons = 15; desc.vendor_id = 0x7777; desc.product_id = (ushort)n; var id = SDL_AttachVirtualJoystick(&desc); if (id == 0) { Log.Write($"TEST kol: {SDL_GetError()}"); break; } DevPads.Add((id, (nint)SDL_OpenJoystick(id))); break; }
            case "remove": { var (id, joy) = DevPads[n]; DevPads.RemoveAt(n); SDL_CloseJoystick((SDL_Joystick*)joy); SDL_DetachVirtualJoystick(id); break; }
            case "down" or "up": SDL_SetJoystickVirtualButton((SDL_Joystick*)DevPads[n].Joy, button, what == "down"); break;
            case "battery": DevBattery = n; _batteryAt = 0; break;
        }
    });

    static void Loop()
    {
        try
        {
            SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1");
            SDL_SetHint(SDL_HINT_NO_SIGNAL_HANDLERS, "1"); SDL_SetHint("SDL_JOYSTICK_HIDAPI_WII"u8, "1"u8); // Wii Remote / Wii U Pro (varsayılan kapalı)
            SDL_SetHint("SDL_JOYSTICK_THREAD"u8, "1"u8);
            if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_GAMEPAD)) Log.Write($"SDL gamepad: {SDL_GetError()}");

        }
        catch (Exception e) { Log.Write($"SDL yüklenemedi: {e.Message}"); }

        while (!_quit)
        {
            while (Commands.TryDequeue(out var c)) { try { c(); } catch (Exception e) { Log.Write($"emülasyon komutu: {e}"); } }
            try { Pump(); CheckBattery(); } catch (Exception e) { Log.Write($"girdi: {e.Message}"); }
            var s = _session; ScreenSleep.Playing(s is { Paused: false, Closed: false });
            if (s is null) { Thread.Sleep(8); continue; }
            try { s.ReadInput(); } catch (Exception e) { Log.Write($"girdi: {e.Message}"); }
            SDL_DelayNS(2_000_000);
        }
        _session?.Release();
        SDL_Quit();
    }

    static void Pump()
    {
        SDL_Event ev;
        while (SDL_PollEvent(&ev))
        {
            if (ev.Type == SDL_EventType.SDL_EVENT_GAMEPAD_ADDED)
            {
                var id = ev.gdevice.which;
                if (Pads.Any(p => p.Id == (uint)id)) continue;
                var h = SDL_OpenGamepad(id);
                if (h == null) { Log.Write($"oyun kolu: {SDL_GetError()}"); continue; }
                Seat(new PadState { Handle = (nint)h, Id = (uint)id, Name = SDL_GetGamepadName(h) ?? "Gamepad", Key = KeyOf(h, id) }); _batteryAt = Math.Max(_batteryAt, Environment.TickCount64 + 3000); // pil bilgisi biraz sonra gelir
                Publish();
            }
            else if (ev.Type == SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED)
            {
                var id = (uint)ev.gdevice.which;
                if (Pads.FirstOrDefault(p => p.Id == id) is not { } pad) continue;
                SDL_CloseGamepad((SDL_Gamepad*)pad.Handle); Pads.Remove(pad); LastPlayer[pad.Key] = pad.Player; Publish(); PadLost?.Invoke(new(pad.Id, pad.Name, pad.Player));
            }
        }
        foreach (var p in Pads) Read(p.Player, p);
    }

    static void Publish() { Connected = Pads.OrderBy(p => p.Player).Select(p => new PadInfo(p.Id, p.Name, p.Player)).ToArray(); PadsChanged?.Invoke(); }

    static void Read(int player, PadState s)
    {
        var g = (SDL_Gamepad*)s.Handle;
        float A(SDL_GamepadAxis a) => SDL_GetGamepadAxis(g, a) / 32767f;
        void Set(Pad p, float v)
        {
            v = Math.Clamp(v, 0, 1); var old = s.Values[(int)p]; s.Values[(int)p] = v;
            if (old < 0.5f && v >= 0.5f) PadPressed?.Invoke(player, p);
        }
        void B(Pad p, SDL_GamepadButton b) => Set(p, SDL_GetGamepadButton(g, b) ? 1 : 0);
        B(Pad.ButtonA, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH); B(Pad.ButtonB, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST);
        B(Pad.ButtonX, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST); B(Pad.ButtonY, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH);
        B(Pad.ButtonBack, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK); B(Pad.ButtonHome, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_GUIDE); B(Pad.ButtonStart, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START);
        B(Pad.ButtonLeftAnalog, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_STICK); B(Pad.ButtonRightAnalog, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_STICK);
        B(Pad.ButtonLeftShoulder, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER); B(Pad.ButtonRightShoulder, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER);
        B(Pad.DPadUp, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP); B(Pad.DPadDown, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN);
        B(Pad.DPadLeft, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT); B(Pad.DPadRight, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT);
        Set(Pad.ButtonLeftTrigger, A(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER)); Set(Pad.ButtonRightTrigger, A(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER));
        float lx = A(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX), ly = A(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY), rx = A(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX), ry = A(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY);
        Set(Pad.LeftAnalogLeft, -lx); Set(Pad.LeftAnalogRight, lx); Set(Pad.LeftAnalogUp, -ly); Set(Pad.LeftAnalogDown, ly);
        Set(Pad.RightAnalogLeft, -rx); Set(Pad.RightAnalogRight, rx); Set(Pad.RightAnalogUp, -ry); Set(Pad.RightAnalogDown, ry);
    }

    static bool _audioInit;
    public static List<(uint Id, string Name)> AudioDevices()
    {
        var list = new List<(uint, string)>(); if (!_audioInit) { if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_AUDIO)) return list; _audioInit = true; }
        int n; var ids = SDL_GetAudioPlaybackDevices(&n);
        if (ids == null) return list;
        for (var i = 0; i < n; i++) list.Add(((uint)ids[i], SDL_GetAudioDeviceName(ids[i]) ?? $"#{i}"));
        SDL_free(ids);
        return list;
    }
}

/// <summary>SDL ses akışı: kuyruk doluluğuna göre çok küçük hız düzeltmesiyle (±%0,5) kopmasız ses.</summary>
public sealed unsafe class AudioOut : IDisposable
{
    SDL_AudioStream* _s; readonly int _rate; float _gain = 1;
    const double TargetSec = 0.070;

    public AudioOut(double rate, string device)
    {
        _rate = (int)Math.Round(rate);
        var spec = new SDL_AudioSpec { channels = 2, format = SDL_AudioFormat.SDL_AUDIO_S16LE, freq = _rate };
        var dev = SDL_AUDIO_DEVICE_DEFAULT_PLAYBACK;
        if (device.Length > 0 && EmuThread.AudioDevices().FirstOrDefault(d => d.Name == device) is { Name: not null } hit) dev = (SDL_AudioDeviceID)hit.Id;
        _s = SDL_OpenAudioDeviceStream(dev, &spec, null, 0);
        if (_s == null) { Log.Write($"ses aygıtı: {SDL_GetError()}"); return; }
        Prime(); SDL_ResumeAudioStreamDevice(_s);
    }

    void Prime()
    {
        var silence = new byte[(int)(_rate * TargetSec) * 4];
        fixed (byte* p = silence) SDL_PutAudioStreamData(_s, (nint)p, silence.Length);
    }

    public bool Ok => _s != null;
    public double QueuedSec => _s == null ? 0 : SDL_GetAudioStreamQueued(_s) / 4.0 / _rate;
    public void Gain(float g) { if (_s != null && g != _gain) { _gain = g; SDL_SetAudioStreamGain(_s, g); } }
    public void Clear() { if (_s != null) SDL_ClearAudioStream(_s); }

    public void Push(short[] data, int count, bool fast)
    {
        if (_s == null) return;
        var q = QueuedSec;
        if (q > (fast ? TargetSec : 0.25)) return; // hızlı sarmada fazla ses atılır
        if (q < 0.004) Prime();
        SDL_SetAudioStreamFrequencyRatio(_s, (float)Math.Clamp(1 + (q - TargetSec) * 0.08, 0.995, 1.005));
        fixed (short* p = data) SDL_PutAudioStreamData(_s, (nint)p, count * 2);
    }

    public void Dispose() { if (_s != null) { SDL_DestroyAudioStream(_s); _s = null; } }
}
