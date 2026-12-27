using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using OpenEmu.Core;
using SDL;

namespace OpenEmu.Emulation;

/// <summary>
/// Çekirdeği çalıştıran yardımcı süreç (macOS'taki OpenEmuHelperApp karşılığı). Aynı çalıştırılabilir dosya "--core-host" ile açılır;
/// arayüz yüklenmez. Çekirdek, OpenGL, ses, zamanlama, geri sarma ve pil kaydı buradadır; süreç çökerse arayüz etkilenmez.
/// </summary>
static unsafe class CoreHost
{
    public const string Arg = "--core-host";
    static Channel _ch = null!; static InputBlock* _in; static readonly ConcurrentQueue<(byte Type, BinaryReader Body)> Queue = new(); static readonly AutoResetEvent Wake = new(false); static volatile bool _quit;

    public static int Run(string pipe, string input)
    {
        Quiet(); Prelink(); using var s = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly); s.Connect(10_000);
        _ch = new Channel(s); Log.Sink = m => _ch.Send((byte)FromHost.Log, w => w.Write(m));
        using var map = SharedMap.Open(input, sizeof(InputBlock)); _in = (InputBlock*)map.P;
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency; // çöp toplama kareyi geciktirmesin
        // Bazı çekirdekler (ör. PCSX, Dolphin) büyük yığın ister.
        var t = new Thread(Loop, 16 * 1024 * 1024) { Name = "Emulation", Priority = ThreadPriority.AboveNormal, IsBackground = true }; t.Start();
        while (_ch.Read() is { } m) { Queue.Enqueue(m); Wake.Set(); }
        // Boru kapandı: ya oyun kapatıldı ya da arayüz gitti. İkinci durumda döngü pil kaydını yazıp çıkar; takılı çekirdek beklenmez.
        // Olağan süreç çıkışı kullanılmaz: çekirdek iş parçacıkları (Dolphin, Azahar) DLL kapanışında kilitlenip süreci asılı bırakabiliyor.
        _quit = true; Wake.Set(); t.Join(3000); End();
        return 0;
    }

    // Yeni kod yüklenmeden çalışmalı: takılı bir çekirdek iş parçacığı yükleyici kilidini tutuyorsa Process.Kill da takılıyor.
    [DllImport("kernel32.dll")] static extern int TerminateProcess(nint h, uint code);
    [DllImport("libc", EntryPoint = "kill")] static extern int KillPid(int pid, int signal);
    static void Prelink() { foreach (var n in OperatingSystem.IsWindows() ? new[] { nameof(TerminateProcess), nameof(GetCurrentProcess) } : new[] { nameof(KillPid) }) Marshal.Prelink(typeof(CoreHost).GetMethod(n, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!); }
    static void End() { if (OperatingSystem.IsWindows()) TerminateProcess(GetCurrentProcess(), 0); else KillPid(Environment.ProcessId, 9); }

    [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint m);
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
    [DllImport("kernel32.dll")] static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern int SetProcessInformation(nint h, int cls, uint* info, int size);
    static void Quiet()
    {
        if (!OperatingSystem.IsWindows()) return;
        SetErrorMode(0x8003); // çökünce Windows'un kendi hata penceresi çıkmasın
        // Penceresiz süreçler enerji tasarrufuna alınıp yavaşlatılabiliyor; zamanlama için bundan muaf tut.
        try { var v = stackalloc uint[3] { 1, 1 | 4, 0 }; SetProcessInformation(GetCurrentProcess(), 4, v, 12); } catch (EntryPointNotFoundException) { }
    }

    // ---- Emülasyon iş parçacığı ----
    static LibretroCore? _core; static AudioOut? _audio; static bool _audioReady, _paused, _fastToggle, _ff, _audioRestart, _probe; static double _next, _nextBattery, _audioRate; static float _gain = 1; static string _device = "", _batteryFile = ""; static byte[]? _lastBattery;
    static SharedMap? _frames; static readonly int[] _mouseX = new int[8], _mouseY = new int[8]; static uint _gunRight; static bool _gunPad, _turbo, _anyPort;
    // Geri sarma: son durumların dairesel tamponu
    static readonly LinkedList<byte[]> _rewind = new(); static readonly Stack<byte[]> _pool = new(); static long _stateSize; static bool _canRewind; static int _slow, _diskNext = -1, _diskWait; const long RewindBudget = 96L * 1024 * 1024;
    static readonly bool Bench = Environment.GetEnvironmentVariable("OPENEMU_BENCH") == "1"; // hız ölçümü: kare hızı sınırsız
    static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    static void Loop()
    {
        try
        {
            SDL3.SDL_SetHint(SDL3.SDL_HINT_NO_SIGNAL_HANDLERS, "1"); _audioReady = SDL3.SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_AUDIO);
            if (!_audioReady) Log.Write($"SDL ses: {SDL3.SDL_GetError()}");
        }
        catch (Exception e) { Log.Write($"SDL yüklenemedi: {e.Message}"); }
        while (!_quit)
        {
            while (Queue.TryDequeue(out var m)) { try { Handle((ToHost)m.Type, m.Body); } catch (Exception e) { Log.Write($"emülasyon komutu {(ToHost)m.Type}: {e}"); } }
            if (_core is null || _paused) { Wake.WaitOne(50); _next = Now; continue; }
            try { Tick(); }
            catch (Exception e) { Log.Write($"emülasyon: {e}"); try { Unload(); } catch (Exception x) { Log.Write(x.Message); } _ch.Send((byte)FromHost.Failed, w => { w.Write(false); w.Write(e.Message); }); }
        }
        try { Unload(); } catch (Exception e) { Log.Write(e.Message); }
    }

    static void Reply(int id, byte[]? data) => _ch.Send((byte)FromHost.Reply, w => { w.Write(id); w.Write(data?.Length ?? -1); if (data is not null) w.Write(data); });

    static void Handle(ToHost type, BinaryReader r)
    {
        switch (type)
        {
            case ToHost.Load: Load(r); return;
            case ToHost.Close: { var id = r.ReadInt32(); try { Unload(); } finally { Reply(id, Array.Empty<byte>()); } return; }
            case ToHost.Save: { var id = r.ReadInt32(); byte[]? d = null; try { d = _core?.Serialize(); } finally { Reply(id, d); } return; }
            case ToHost.LoadState:
                {
                    var id = r.ReadInt32(); var ok = false; try { ok = _core?.Unserialize(r.ReadBytes(r.ReadInt32())) ?? false; if (ok) _rewind.Clear(); } finally { Reply(id, ok ? Array.Empty<byte>() : null); } return;
                }
            case ToHost.Gain: _gain = r.ReadSingle(); _audio?.Gain(_gain); return;
            case ToHost.FastForward: _fastToggle = r.ReadBoolean(); return;
        }
        if (_core is not { } c) return;
        switch (type)
        {
            case ToHost.Pause: _paused = r.ReadBoolean(); if (_paused) { _audio?.Clear(); SaveBattery(); } break;
            case ToHost.Reset: c.Reset(); _rewind.Clear(); break;
            case ToHost.Step:
                {
                    if (!r.ReadBoolean()) { if (_rewind.Last is not { } n) return; _rewind.RemoveLast(); c.Unserialize(n.Value); }
                    Silent(c); break;
                }
            case ToHost.AudioDevice: _device = r.ReadString(); _audioRate = 0; OpenAudio(); break;
            case ToHost.Option: c.SetOption(r.ReadString(), r.ReadString()); Info(); break;
            case ToHost.Port: { var p = r.ReadInt32(); c.SetPort(p, r.ReadUInt32()); Info(); break; }
            case ToHost.Disk:
                {
                    // Gerçek sürücüdeki gibi: eski disk çıkar, yaklaşık bir saniye sonra yenisi takılır; oyunlar değişimi böyle fark eder.
                    var i = r.ReadInt32(); var path = r.ReadString(); c.EjectDisk(); if (path.Length > 0 && (i = c.AddDisk(path)) < 0) { Log.Write("disk eklenemedi: " + path); i = c.DiskIndex; }
                    _diskNext = i; _diskWait = (int)c.Fps; break;
                }
            case ToHost.Cheats: c.SetCheats(Enumerable.Range(0, r.ReadInt32()).Select(_ => r.ReadString()).ToArray()); break;
        }
    }

    static void Silent(LibretroCore c) { var keep = _audio; _audio = null; try { c.Run(); } finally { _audio = keep; } }

    static void Load(BinaryReader r)
    {
        string id = r.ReadString(), rom = r.ReadString(), saveDir = r.ReadString(), lang = r.ReadString(), state = r.ReadString(); _batteryFile = r.ReadString(); _device = r.ReadString(); _gain = r.ReadSingle(); _probe = r.ReadBoolean();
        var ports = new uint[r.ReadInt32()]; for (var i = 0; i < ports.Length; i++) ports[i] = r.ReadUInt32(); var defaults = new Dictionary<string, string>(); for (var n = r.ReadInt32(); n > 0; n--) defaults[r.ReadString()] = r.ReadString();
        _gunRight = r.ReadUInt32(); _gunPad = r.ReadBoolean(); _turbo = r.ReadBoolean() && state.Length == 0; _anyPort = r.ReadBoolean(); var list = r.ReadString(); Array.Fill(_mouseX, _in->MouseX); Array.Fill(_mouseY, _in->MouseY);
        SdlGlContext.Newest = id == "dolphin";
        LibretroCore? core = null; Array.Clear(_keys);
        try
        {
            core = new LibretroCore(CoreStore.Get(id)!, saveDir) { Language = lang, HwContextFactory = SdlGlContext.Create, Ports = ports, LoadOption = k => Settings.Get<string?>($"coreOption.{id}.{k}", null) ?? defaults.GetValueOrDefault(k) };
            core.OnLabelsChanged = () => { if (_core is not null) Info(); };
            core.OnFrame = Frame; core.OnInput = Input; core.OnAudio = Audio; core.OnMessage = m => Log.Write($"[{id}] {m}"); core.OnTimingChanged = () => { _audioRestart = true; if (_core is not null) Info(); };
            core.OnRumble = (p, s, w) => _ch.Send((byte)FromHost.Rumble, b => { b.Write(p); b.Write(s); b.Write(w); });
            core.Load(list.Length > 0 && core.TakesPlaylists ? list : rom); if (File.Exists(_batteryFile)) core.SaveRam = File.ReadAllBytes(_batteryFile); _lastBattery = core.SaveRam;
            var t0 = Now; _stateSize = core.StateSize; _canRewind = _stateSize is > 0 and <= 4 * 1024 * 1024 && Now - t0 < 0.05; _slow = 0; _diskNext = -1;
            if (state.Length > 0)
            {
                // Bazı çekirdekler durum yüklemeden önce en az bir kare çalışmış olmayı bekler.
                core.Run(); if (!core.Unserialize(File.ReadAllBytes(state))) Log.Write("durum yüklenemedi: " + state);
            }
            _core = core; OpenAudio(); _next = Now; _nextBattery = Now + 5; Info(); _ch.Send((byte)FromHost.Ready);
        }
        catch (Exception e)
        {
            Log.Write($"{id}: {e.Message}"); _core = null; _audio?.Dispose(); _audio = null; _ch.Send((byte)FromHost.Failed, w => { w.Write(e is RomRejectedException); w.Write(e.Message); });
            try { core?.Dispose(); } catch (Exception x) { Log.Write(x.Message); }
        }
    }

    static void Info()
    {
        var c = _core!; _in->Fps = c.Fps; var names = c.Descriptors.Where(d => d.Key.Port == 0 && d.Key.Device == 1).ToList();
        _ch.Send((byte)FromHost.Info, w =>
        {
            w.Write(c.Width); w.Write(c.Height); w.Write(c.Aspect); w.Write(_canRewind); var disks = c.DiskCount; w.Write(disks); w.Write(c.DiskIndex); for (var i = 0; i < disks; i++) w.Write(c.DiskLabel(i)); w.Write(c.HasDisks);
            w.Write(c.Options.Count); foreach (var o in c.Options) { w.Write(o.Key); w.Write(o.Label); w.Write(o.Value); w.Write(o.Values.Length); foreach (var v in o.Values) w.Write(v); }
            w.Write(names.Count); foreach (var (k, v) in names) { w.Write((int)k.Id); w.Write(v); }
            w.Write(c.PortTypes.Count); foreach (var (n, t) in c.PortTypes) { w.Write(n); w.Write(t); }
        });
    }

    static void OpenAudio()
    {
        _audioRestart = false; if (_audio is not null && Math.Abs(_audioRate - _core!.SampleRate) < 1) return;
        _audio?.Dispose(); _audio = null; _audioRate = _core!.SampleRate; if (_audioReady) { _audio = new AudioOut(_audioRate, _device); _audio.Gain(_gain); }
        _in->AudioOk = _audio?.Ok == true ? 1 : 0; _in->AudioRate = (int)_audioRate;
    }

    static void Tick()
    {
        var core = _core!; if (core.ShutdownRequested) { Unload(); _ch.Send((byte)FromHost.Shutdown); return; } if (_audioRestart) OpenAudio();
        _ff = _fastToggle || _in->FastForward != 0; core.FastForwarding = _ff; Keyboard(core); if (_diskNext >= 0 && --_diskWait <= 0) { core.InsertDisk(_diskNext); _diskNext = -1; Info(); }
        if (_canRewind && _in->Rewind != 0) { if (_rewind.Last is { } n) { _rewind.RemoveLast(); core.Unserialize(n.Value); _pool.Push(n.Value); Silent(core); } }
        else
        {
            core.Run(); _in->Frames++;
            if (_canRewind && _in->Frames % 2 == 0)
            {
                // Durum kaydı pahalı olan çekirdeklerde (ör. Azahar: ~200 ms) geri sarma oyunu yavaşlatır; kapatılır.
                var t = Now; Record(core); _slow = Now - t > 0.006 ? _slow + 1 : 0;
                if (_slow >= 4 || Now - t > 0.15) { _canRewind = false; _rewind.Clear(); _pool.Clear(); Log.Write($"geri sarma kapatıldı: durum kaydı {(Now - t) * 1000:0} ms sürüyor"); Info(); }
            }
        }

        var now = Now;
        if (now >= _nextBattery) { _nextBattery = now + 5; SaveBattery(); if (OperatingSystem.IsWindows()) SetThreadExecutionState(3); } // oyun koluyla oynarken ekran kapanmasın
        if (_probe) _in->QueuedMs = (int)((_audio?.QueuedSec ?? 0) * 1000);
        _next += 1.0 / core.Fps / (_ff ? 5 : 1); if (_next < now - 0.1) _next = now; // geride kaldıysa yakalamaya çalışma
        if (Bench) return;
        if (_next - now is > 0 and var wait) SDL3.SDL_DelayPrecise((ulong)(wait * 1e9));
    }

    static readonly byte[] _keys = new byte[32]; static readonly bool[] _retro = new bool[512];
    static void Keyboard(LibretroCore core)
    {
        for (var i = 0; i < 32; i++)
        {
            var now = _in->Keys[i]; var diff = now ^ _keys[i]; if (diff == 0) continue; _keys[i] = now;
            for (var b = 0; b < 8; b++)
            {
                if ((diff >> b & 1) == 0 || OpenEmu.Input.Hid.Retro[i * 8 + b] is not (> 0 and var k)) continue; var down = (now >> b & 1) != 0; _retro[k] = down;
                var m = (_retro[303] || _retro[304] ? 1 : 0) | (_retro[305] || _retro[306] ? 2 : 0) | (_retro[307] || _retro[308] ? 4 : 0) | (_retro[311] || _retro[312] ? 8 : 0); core.Key(down, k, (ushort)m);
            }
        }
    }

    static void Record(LibretroCore core)
    {
        var size = core.StateSize; if (size != _stateSize) { _rewind.Clear(); _pool.Clear(); _stateSize = size; if (size is <= 0 or > 4 * 1024 * 1024) { _canRewind = false; return; } }
        byte[] b;
        if (_pool.Count > 0) b = _pool.Pop();
        else if ((_rewind.Count + 1) * size > RewindBudget) { b = _rewind.First!.Value; _rewind.RemoveFirst(); }
        else b = new byte[size];
        if (core.SerializeInto(b)) _rewind.AddLast(b); else _pool.Push(b);
    }

    static void SaveBattery()
    {
        if (_core?.SaveRam is not { } ram || _lastBattery is not null && ram.AsSpan().SequenceEqual(_lastBattery)) return;
        try { File.WriteAllBytes(_batteryFile + ".tmp", ram); File.Move(_batteryFile + ".tmp", _batteryFile, true); _lastBattery = ram; }
        catch (Exception e) { Log.Write($"pil kaydı: {e.Message}"); }
    }

    static void Unload() { if (_core is not { } c) return; SaveBattery(); _core = null; _audio?.Dispose(); _audio = null; _rewind.Clear(); _pool.Clear(); c.Dispose(); }

    // ---- Çekirdeğin çağırdıkları ----
    static void Frame(uint[] data, int w, int h)
    {
        if (_frames is null || w * h > FrameRing.Capacity(_frames)) { var old = _frames; _frames = FrameRing.Create(Math.Max(w * h, 640 * 480)); _ch.Send((byte)FromHost.Map, b => { b.Write(_frames.Name); b.Write(_frames.Size); }); old?.Dispose(); }
        FrameRing.Write(_frames, data, w, h); _ch.Send((byte)FromHost.Frame);
    }

    static void Audio(short[] d, int n)
    {
        _audio?.Push(d, n, _ff); if (!_probe) return; _in->Samples += n; var peak = _in->Peak; for (var i = 0; i < n; i++) peak = Math.Max(peak, Math.Abs((int)d[i])); _in->Peak = peak;
    }

    static short Input(uint port, uint device, uint index, uint id)
    {
        if (port > 7) return 0; var b = _in; bool Btn(uint i) => (b->Buttons[port] >> (int)i & 1) != 0;
        switch (device)
        {
            case 1: return id < 16 && Btn(id) ? (short)1 : (short)0;
            case 3: return port == 0 && id < 512 && _retro[id] ? (short)1 : (short)0;
            case 5: return index < 2 && id < 2 ? b->Analog[port * 4 + index * 2 + id] : index == 2 && id < 16 && Btn(id) ? (short)32767 : (short)0;
            case 2 when port == 0 || _anyPort: // her kapı kendi okuduğu yeri tutar: hareket paylaşılmaz
                switch (id)
                {
                    case 0: { var v = b->MouseX - _mouseX[port]; _mouseX[port] += v; return (short)v; }
                    case 1: { var v = b->MouseY - _mouseY[port]; _mouseY[port] += v; return (short)v; }
                    case 2: return (short)b->PtrDown; case 3: return (short)b->PtrRight;
                }
                return 0;
            case 4 when port == 0 || _anyPort: // ışın tabancası: fare nişan alır, sol tık ateşler; sağ tıkın görevi tabancaya göre değişir
                {
                    bool Pad(int i) => ((b->Buttons[0] | b->Buttons[port]) >> i & 1) != 0; var right = b->PtrRight != 0;
                    return id switch
                    {
                        13 => (short)b->PtrX, 14 => (short)b->PtrY, 2 => (short)b->PtrDown, 6 => On(right && _gunRight == 6 || Pad(3)), 7 => On(Pad(2)), 16 => On(right && _gunRight == 16),
                        3 => On(right && _gunRight == 3 || _gunPad && (Pad(8) || Pad(1))), 4 => On(_turbo && b->Frames is > 0 and < 10 || _gunPad && (Pad(0) || Pad(9) || Pad(3))), _ => 0
                    };
                    static short On(bool v) => v ? (short)1 : (short)0;
                }
            case 6 when (port == 0 || _anyPort) && index == 0: return id switch { 0 => (short)b->PtrX, 1 => (short)b->PtrY, 2 when _anyPort => (short)(b->PtrDown | b->PtrRight), 3 when _anyPort && b->PtrRight != 0 => 2, 2 or 3 => (short)b->PtrDown, _ => 0 }; // iki parmak: sağ tık
        }
        return 0;
    }
}
