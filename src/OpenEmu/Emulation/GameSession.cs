using System.Diagnostics;
using System.IO.Pipes;
using Avalonia.Threading;
using OpenEmu.Core;
using OpenEmu.Input;
using SkiaSharp;

namespace OpenEmu.Emulation;

public enum Notice { QuickSave, Screenshot, FastForward, Rewind, StepForward, StepBackward }

/// <summary>
/// Çalışan tek oyunun arayüz tarafı. Çekirdek ayrı bir süreçtedir (<see cref="CoreHost"/>); burada yalnızca komut gönderilir, girdiler
/// yazılır ve gelen kareler okunur. Dışarıdan çağrılan üyeler ve olaylar UI iş parçacığındadır.
/// </summary>
public sealed class GameSession
{
    public Game Game { get; }
    public GameSystem System { get; }
    public CoreInfo CoreInfo { get; }

    public bool Paused { get; private set; }
    public bool Closed { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    public double Aspect { get; private set; } = 4.0 / 3;
    public IReadOnlyList<CoreOption> Options { get; private set; } = Array.Empty<CoreOption>();
    public IReadOnlyList<(string Name, uint Id)> PortTypes { get; private set; } = Array.Empty<(string, uint)>();
    public int DiskCount { get; private set; }
    public int DiskIndex { get; private set; }
    /// <summary>Disk listesi (adlarıyla) ve oyun sürerken disk takılıp takılamayacağı.</summary>
    public IReadOnlyList<string> Disks { get; private set; } = Array.Empty<string>(); public bool TakesDisks { get; private set; }
    public bool Muted { get; private set; }
    public List<Cheat> Cheats { get; }

    public event Action? FrameReady, StateChanged, GeometryChanged;
    public event Action<Notice, bool>? Notify;
    public event Action<string>? SpecialKey;
    /// <summary>Çekirdek süreci çöktü (ileti boş) ya da hata bildirdi. Oturum bu sırada kapanmıştır.</summary>
    public event Action<string>? Failed;
    public event Action? Ended;

    // ---- Yardımcı süreç ----
    Process? _proc; Channel? _ch; readonly SharedMap _input; readonly unsafe InputBlock* _in; SharedMap? _frames; readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Dictionary<int, TaskCompletionSource<byte[]?>> _asks = new(); int _askId; bool _gone; volatile bool _closing; bool _canRewind; Dictionary<string, int> _labels = new(StringComparer.OrdinalIgnoreCase);
    public int HostPid { get; private set; }
    /// <summary>Çekirdek süreci gitti; çökme uyarısı zaten gösterilecek, ayrıca hata göstermeye gerek yok.</summary>
    public bool Lost => _gone || Closed;

    readonly object _frameGate = new(); uint[] _front = Array.Empty<uint>(); int _fw, _fh, _framePending;
    readonly Stopwatch _play = new(); DateTime _stateAt;
    /// <summary>Son birkaç saniyede kayıt durumu yüklendi mi? Çökme uyarısı buna göre değişir.</summary>
    public bool JustLoadedState => DateTime.Now - _stateAt < TimeSpan.FromSeconds(15);

    unsafe GameSession(Game g, GameSystem s, CoreInfo c) { Game = g; System = s; CoreInfo = c; Cheats = CheatDb.For(g); _input = SharedMap.Create(sizeof(InputBlock)); _in = (InputBlock*)_input.P; }

    /// <summary>Yardımcı süreci açar, oyunu yükletir ve başlatır; hata olursa istisna fırlatır.</summary>
    public static async Task<GameSession> Launch(Game game, CoreInfo core, SaveState? state, CancellationToken ct = default, Accessories? fit = null)
    {
        var s = new GameSession(game, game.System!, core) { Fit = fit ?? await Task.Run(() => Accessories.For(game, core)) };
        try { await s.Start(game.FullPath, state?.StateFile ?? "", ct); }
        catch { s._closing = true; s.Kill(); s._input.Dispose(); throw; }
        if (state is not null) s._stateAt = DateTime.Now;
        s._play.Start(); await EmuThread.Ask(() => { s.Rebind(); EmuThread.Attach(s); return 0; }); Bindings.Changed += s.RebindLater;
        return s;
    }

    async Task Start(string rom, string state, CancellationToken ct)
    {
        var name = "openemu-" + Guid.NewGuid().ToString("N"); var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 1 << 18, 1 << 18); _ch = new Channel(pipe);
        var exe = Environment.ProcessPath!; var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        if (Path.GetFileNameWithoutExtension(exe) == "dotnet") psi.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "OpenEmu.dll")); // "dotnet OpenEmu.dll" ile çalıştırma
        foreach (var a in new[] { CoreHost.Arg, name, _input.Name }) psi.ArgumentList.Add(a);
        _proc = Process.Start(psi) ?? throw new CoreCrashedException(); HostPid = _proc.Id;
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            limit.CancelAfter(TimeSpan.FromSeconds(20)); var conn = pipe.WaitForConnectionAsync(limit.Token); var exit = _proc.WaitForExitAsync(limit.Token);
            if (await Task.WhenAny(conn, exit) != conn) { ct.ThrowIfCancellationRequested(); throw new CoreCrashedException(); }
            try { await conn; } catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new CoreCrashedException(); }
        }
        new Thread(Listen) { IsBackground = true, Name = "CoreHost" }.Start();
        // Stella, SaveKey (skor kaydı) klasörünü kendisi oluşturmaz; yoksa kayıt sessizce kaybolur.
        if (CoreInfo.Id == "stella") Directory.CreateDirectory(Path.Combine(Library.BatteryDir, "stella", "nvram"));
        Send(ToHost.Load, w =>
        {
            w.Write(CoreInfo.Id); w.Write(rom); w.Write(Library.BatteryDir); w.Write(L.Lang); w.Write(state); w.Write(Path.Combine(Library.BatteryDir, Paths.SafeName(System.ShortId + "-" + Path.GetFileNameWithoutExtension(Game.FullPath)) + ".srm"));
            w.Write(Settings.Get("audioOutput", "")); w.Write((float)Settings.Volume); w.Write(Environment.GetEnvironmentVariable("OPENEMU_SCRIPT") is { Length: > 0 });
            var ports = Ports(); w.Write(ports.Length); foreach (var p in ports) w.Write(p); var defaults = Defaults(); w.Write(defaults.Count); foreach (var (k, v) in defaults) { w.Write(k); w.Write(v); }
            w.Write(Fit.GunRight); w.Write(Fit.GunPad); w.Write(Fit.Turbo); w.Write(Fit.AnyPort); w.Write(DiskSets.Launchable(Game) is var list && list != rom ? list : "");
        });
        await _ready.Task.WaitAsync(ct);
    }

    // ---- Wii: takılı kumanda ve işaretçi ----
    /// <summary>Dolphin'in aygıt kodu; varsayılan Wii Remote + Nunchuk.</summary>
    public uint WiiRemote { get => Settings.Get("wiiRemote", 3u << 8 | 1); private set => Settings.Set("wiiRemote", value); }
    public const string WiiPointer = "dolphin_ir_mode"; // 1: sağ çubuk, 2: fare
    /// <summary>Oyuna göre takılan aksesuarlar.</summary>
    public Accessories Fit { get; private init; } = null!;
    bool IsWii => System.ShortId == "wii";
    uint[] Ports() => CoreInfo.Id == "a5200" ? new uint[] { 257, 1 } : IsWii ? Enumerable.Range(0, 4).Select(p => p < EmuThread.Connected.Select(c => c.Player).Append(1).Max() ? WiiRemote : 0).ToArray() : Fit.Ports;
    // Oyun kolu yoksa Wii işaretçisini fare yönetir.
    Dictionary<string, string> Defaults() => CoreInfo.Id == "virtualjaguar" ? new() { ["virtualjaguar_p1_numpad_to_kb"] = "numbers" }
        // Yerleşik AROS ROM'u ikiden çok sürücüyle açılmıyor; Kickstart yoksa disketler tek sürücüde değiştirilir.
        : CoreInfo.Id == "puae" && !File.Exists(Path.Combine(Paths.Bios, "kick34005.A500")) ? new() { ["puae_floppy_multidrive"] = "disabled" } : IsWii ? WiiAim(EmuThread.Connected.Count == 0) : Fit.Options;
    // Çekirdeğin varsayılanında işaretçi ekranın altına kayık başlar; farede görüş açısı da ekranla örtüşsün diye daraltılır (oyundaki el, imlecin altında durur).
    public void SetWiiPointer(bool mouse) { var angle = mouse ? "19" : "25"; SetOption(WiiPointer, mouse ? "2" : "1"); SetOption("dolphin_ir_yaw", angle); SetOption("dolphin_ir_pitch", angle); }
    static Dictionary<string, string> WiiAim(bool mouse) => mouse ? new() { [WiiPointer] = "2", ["dolphin_ir_yaw"] = "19", ["dolphin_ir_pitch"] = "19", ["dolphin_ir_offset"] = "14" } : new() { ["dolphin_ir_offset"] = "14" };
    public void SetWiiRemote(uint id) { WiiRemote = id; var ports = Ports(); for (var i = 0; i < ports.Length; i++) { var p = i; Send(ToHost.Port, w => { w.Write(p); w.Write(ports[p]); }); } RebindLater(); }

    void Send(ToHost t, Action<BinaryWriter>? body = null) => _ch?.Send((byte)t, body);

    /// <summary>Yanıt beklenen komut; süreç öldüyse ya da süre dolduysa null.</summary>
    async Task<byte[]?> Ask(ToHost t, double seconds, Action<BinaryWriter>? body = null)
    {
        var c = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously); int id;
        lock (_asks) { if (_gone) return null; id = ++_askId; _asks[id] = c; }
        _ = Task.Run(() => Send(t, w => { w.Write(id); body?.Invoke(w); }));
        try { return await c.Task.WaitAsync(TimeSpan.FromSeconds(seconds)); }
        catch (TimeoutException) { Log.Write($"çekirdek yanıt vermiyor: {t}"); lock (_asks) _asks.Remove(id); return null; }
    }

    // ---- Yardımcı süreçten gelenler (kendi iş parçacığında) ----
    void Listen()
    {
        while (_ch!.Read() is { } m)
        {
            try { Receive((FromHost)m.Type, m.Body); } catch (Exception e) { Log.Write($"çekirdek iletisi {(FromHost)m.Type}: {e}"); }
        }
        List<TaskCompletionSource<byte[]?>> open; lock (_asks) { _gone = true; open = _asks.Values.ToList(); _asks.Clear(); }
        foreach (var o in open) o.TrySetResult(null);
        if (!_closing)
        {
            var code = "?"; try { if (_proc!.WaitForExit(2000)) code = $"0x{_proc.ExitCode:X}"; } catch (InvalidOperationException) { }
            Log.Write($"{CoreInfo.Id}: çekirdek süreci beklenmedik biçimde kapandı (kod {code})");
            if (!_ready.TrySetException(new CoreCrashedException())) Dispatcher.UIThread.Post(() => Crash(""));
        }
        lock (_frameGate) { _frames?.Dispose(); _frames = null; }
    }

    void Receive(FromHost t, BinaryReader r)
    {
        switch (t)
        {
            case FromHost.Ready: _ready.TrySetResult(); break;
            case FromHost.Failed:
                {
                    var rom = r.ReadBoolean(); var msg = r.ReadString(); if (msg.StartsWith(LibretroCore.MissingLib)) msg = L.F("Missing system library: %@", msg[LibretroCore.MissingLib.Length..]);
                    if (!_ready.TrySetException(rom ? new InvalidOperationException(L.T("The emulator could not load ROM.")) : new InvalidOperationException(msg))) Dispatcher.UIThread.Post(() => Crash(msg)); break;
                }
            case FromHost.Info: Info(r); break;
            case FromHost.Map: { var n = r.ReadString(); var size = r.ReadInt64(); lock (_frameGate) { _frames?.Dispose(); _frames = SharedMap.Open(n, size); } break; }
            case FromHost.Frame: Frame(); break;
            case FromHost.Log: Log.Write(r.ReadString()); break;
            case FromHost.Reply: { TaskCompletionSource<byte[]?>? c; var id = r.ReadInt32(); var n = r.ReadInt32(); lock (_asks) _asks.Remove(id, out c); c?.TrySetResult(n < 0 ? null : r.ReadBytes(n)); break; }
            case FromHost.Rumble: { int p = r.ReadInt32(); ushort s = r.ReadUInt16(), w = r.ReadUInt16(); EmuThread.Post(() => EmuThread.Rumble(p, s, w)); break; }
            case FromHost.Shutdown: Dispatcher.UIThread.Post(() => _ = Close(false)); break;
        }
    }

    void Info(BinaryReader r)
    {
        int w = r.ReadInt32(), h = r.ReadInt32(); var a = r.ReadDouble(); var rw = r.ReadBoolean(); int dc = r.ReadInt32(), di = r.ReadInt32(); var disks = new string[dc]; for (var i = 0; i < dc; i++) disks[i] = r.ReadString(); var takes = r.ReadBoolean();
        var opts = new CoreOption[r.ReadInt32()];
        for (var i = 0; i < opts.Length; i++) { string key = r.ReadString(), label = r.ReadString(), value = r.ReadString(); var vals = new string[r.ReadInt32()]; for (var k = 0; k < vals.Length; k++) vals[k] = r.ReadString(); opts[i] = new CoreOption(key, label, vals) { Value = value }; }
        var labels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); for (var n = r.ReadInt32(); n > 0; n--) { var id = r.ReadInt32(); labels[r.ReadString()] = id; } _labels = labels; var types = new (string, uint)[r.ReadInt32()]; for (var i = 0; i < types.Length; i++) types[i] = (r.ReadString(), r.ReadUInt32());

        void Set() { Options = opts; PortTypes = types; DiskCount = dc; DiskIndex = di; Disks = disks; TakesDisks = takes; _canRewind = rw; if (_fw == 0) { Width = w; Height = h; } Aspect = a; }
        if (!_ready.Task.IsCompleted) { Set(); return; } // Launch bitmeden önce: UI henüz okumuyor
        Dispatcher.UIThread.Post(() => { if (Closed) return; Set(); StateChanged?.Invoke(); GeometryChanged?.Invoke(); });
    }

    void Frame()
    {
        lock (_frameGate)
        {
            if (_frames is null || !FrameRing.Read(_frames, ref _front, out var w, out var h)) return;
            if (w != _fw || h != _fh) { _fw = w; _fh = h; Dispatcher.UIThread.Post(() => { Width = w; Height = h; GeometryChanged?.Invoke(); }); }
        }
        if (Interlocked.Exchange(ref _framePending, 1) == 0)
            Dispatcher.UIThread.Post(() => { Interlocked.Exchange(ref _framePending, 0); FrameReady?.Invoke(); }, DispatcherPriority.Render);
    }

    /// <summary>Son kareyi Skia görüntüsü olarak kopyalar (herhangi bir iş parçacığından).</summary>
    public unsafe SKImage? Snapshot()
    {
        lock (_frameGate)
        {
            if (_fw == 0) return null;
            var info = new SKImageInfo(_fw, _fh, SKColorType.Bgra8888, SKAlphaType.Opaque);
            fixed (uint* p = _front) return SKImage.FromPixelCopy(info, (nint)p, _fw * 4);
        }
    }

    /// <summary>En-boy oranı düzeltilmiş ekran görüntüsü; raw: çekirdeğin ürettiği piksellerle.</summary>
    public byte[]? Png(bool raw = false)
    {
        using var img = Snapshot(); if (img is null) return null;
        var scale = img.Height < 480 && !raw ? 2 : 1; int h = img.Height * scale, w = raw ? img.Width : Math.Max(1, (int)Math.Round(h * Aspect));
        using var surf = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.None };
        surf.Canvas.DrawImage(img, new SKRect(0, 0, w, h), paint);
        using var outImg = surf.Snapshot(); using var data = outImg.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    // Yalnızca otomatik testte (OPENEMU_SCRIPT) okunan ölçümler
    public unsafe long FrameCounter => Closed ? 0 : _in->Frames;
    internal string BindInfo => string.Join(" ", _binds[0].Select(b => $"{b.Name}→{(b.T.IsAnalog ? $"çubuk{b.T.Stick}{(b.T.Axis == 0 ? "x" : "y")}{(b.T.Sign > 0 ? "+" : "-")}" : b.T.Key > 0 ? "tuş " + Hid.Name(b.T.Key) : b.T.Button)}")) + $" | sol tık→{_wiiA} sağ tık→{_wiiB} | türler: {string.Join(", ", PortTypes.Select(t => $"{t.Name}={t.Id}"))}";
    internal string ColorAt(double x, double y) { lock (_frameGate) return _fw == 0 ? "kare yok" : (_front[(int)(y * (_fh - 1)) * _fw + (int)(x * (_fw - 1))] & 0xFFFFFF).ToString("X6"); }
    internal unsafe double CoreFps => Closed ? 0 : _in->Fps;
    internal unsafe string AudioInfo { get { if (Closed) return "kapalı"; var r = $"{_in->Samples} örnek, tepe {_in->Peak}, aygıt {(_in->AudioOk != 0 ? $"açık {_in->AudioRate} Hz, kuyruk {_in->QueuedMs} ms" : "yok")}"; _in->Peak = 0; return r; } }

    // ---- Girdi: EmuThread birkaç milisaniyede bir çağırır ----
    sealed class Bind { public string Name = ""; public Target T; public int Key; public Pad? Pad; public long Until; }
    readonly List<Bind>[] _binds = Enumerable.Range(0, 8).Select(_ => new List<Bind>()).ToArray(); readonly List<(string Name, int Player, int Key, Pad? Pad)> _special = new(); readonly HashSet<string> _specialDown = new(); readonly HashSet<int> _bound = new(); int _wiiA = -1, _wiiB = -1; float _threshold = 0.5f; volatile bool _focused = true;
    void RebindLater() => EmuThread.Post(Rebind);

    void Rebind()
    {
        _threshold = (float)Settings.AdcThreshold; _special.Clear(); _bound.Clear(); _wiiA = IsWii ? RetroMap.Wii(WiiRemote, "ButtonA")?.Button ?? -1 : -1; _wiiB = IsWii ? RetroMap.Wii(WiiRemote, "ButtonB")?.Button ?? -1 : -1;
        for (var pl = 1; pl <= 8; pl++)
        {
            var list = _binds[pl - 1] = new();
            if (pl > System.Players) continue;
            var keys = Bindings.Keyboard(System, pl); var pads = Bindings.Gamepad(System, pl);
            foreach (var row in System.Controls.SelectMany(c => c.Groups).SelectMany(g => g).Where(r => r.Key is not null))
            {
                var k = keys.GetValueOrDefault(row.Key!); Pad? p = pads.TryGetValue(row.Key!, out var pv) ? pv : null;
                if (k == 0 && p is null) continue; if (k != 0) _bound.Add(k);
                if (SpecialKeys.IsSpecial(row.Key!)) { _special.Add((row.Key!, pl, k, p)); continue; }
                if ((IsWii && row.Key!.Contains("Button") ? RetroMap.Wii(WiiRemote, row.Key) : RetroMap.ForCore(CoreInfo.Id, System, row.Key!) ?? RetroMap.For(System, row.Key!) ?? ByLabel(row.Label)) is { } t) list.Add(new Bind { Name = row.Key!, T = t, Key = k, Pad = p });
            }
        }
    }

    /// <summary>Tabloda olmayan tuşlar için (ör. sayı takımı) çekirdeğin kendi düğme açıklamalarına bakar.</summary>
    Target? ByLabel(string label)
    {
        if (_labels.TryGetValue(label, out var exact)) return new Target(exact);
        // "1", "Fire 1" düğmesi değil sayı takımının 1'idir.
        if (label.Length == 1 && char.IsDigit(label[0])) return null;
        foreach (var (text, id) in _labels) if (text.EndsWith(" " + label, StringComparison.OrdinalIgnoreCase)) return new Target(id);
        return null;
    }

    internal unsafe void ReadInput()
    {
        var padsOn = _focused || Settings.BackgroundControllers; var typed = stackalloc byte[32]; new Span<byte>(typed, 32).Clear();
        for (var p = 0; p < 8; p++)
        {
            int mask = 0; float lx = 0, ly = 0, rx = 0, ry = 0;
            foreach (var b in _binds[p])
            {
                var v = Math.Max(EmuThread.Key(b.Key) ? 1f : 0f, padsOn && b.Pad is { } pad ? EmuThread.PadValue(p + 1, pad) : 0f);
                if (b.T.Hold != 0) { if (v >= _threshold) b.Until = Environment.TickCount64 + 1300; if (Environment.TickCount64 < b.Until) mask |= b.T.Hold; continue; }
                if (v <= 0) continue; if (b.T.Key > 0) { if (v >= _threshold) typed[b.T.Key >> 3] |= (byte)(1 << (b.T.Key & 7)); continue; }
                if (!b.T.IsAnalog) { if (v >= _threshold) mask |= 1 << b.T.Button; }
                else if (b.T.Stick == 0) { if (b.T.Axis == 0) lx += v * b.T.Sign; else ly += v * b.T.Sign; }
                else { if (b.T.Axis == 0) rx += v * b.T.Sign; else ry += v * b.T.Sign; }
            }
            if (p == 0 && _wiiA >= 0) { if (_in->PtrDown != 0) mask |= 1 << _wiiA; if (_in->PtrRight != 0 && _wiiB >= 0) mask |= 1 << _wiiB; } // Wii: sol tık A, sağ tık B
            static short S(float f) => (short)(Math.Clamp(f, -1, 1) * 32767);
            _in->Buttons[p] = (ushort)mask; _in->Analog[p * 4] = S(lx); _in->Analog[p * 4 + 1] = S(ly); _in->Analog[p * 4 + 2] = S(rx); _in->Analog[p * 4 + 3] = S(ry);
        }
        if (System.UsesMouse) { var (dx, dy) = MouseLock.Poll(); if (!Paused) { _in->MouseX += dx; _in->MouseY += dy; } }
        // Bilgisayarlarda kontrole atanmamış her tuş oyunun klavyesine gider.
        for (var i = 0; i < 32; i++) { int bits = typed[i]; if (System.IsComputer) for (var b = 0; b < 8; b++) if (EmuThread.Key(i * 8 + b) && !_bound.Contains(i * 8 + b)) bits |= 1 << b; _in->Keys[i] = (byte)bits; }
        foreach (var g in _special.GroupBy(s => s.Name))
        {
            var down = g.Any(s => EmuThread.Key(s.Key) || padsOn && s.Pad is { } pad && EmuThread.PadValue(s.Player, pad) >= _threshold);
            if (down && _specialDown.Add(g.Key)) Special(g.Key, true);
            else if (!down && _specialDown.Remove(g.Key)) Special(g.Key, false);
        }
        _in->FastForward = _specialDown.Contains(SpecialKeys.FastForward) ? 1 : 0; _in->Rewind = _specialDown.Contains(SpecialKeys.Rewind) ? 1 : 0;
    }

    void Special(string key, bool down) => Dispatcher.UIThread.Post(() =>
    {
        if (Closed) return;
        switch (key)
        {
            case SpecialKeys.FastForward: Notify?.Invoke(Notice.FastForward, down); return;
            case SpecialKeys.Rewind: if (_canRewind) Notify?.Invoke(Notice.Rewind, down); return;
        }
        if (!down) return;
        switch (key)
        {
            case SpecialKeys.QuickSave: QuickSave(); break;
            case SpecialKeys.QuickLoad: QuickLoad(); break;
            case SpecialKeys.StepForward: Step(true); break;
            case SpecialKeys.StepBackward: Step(false); break;
            case SpecialKeys.Pause: SetPaused(!Paused); break;
            case SpecialKeys.Mute: SetMuted(!Muted); break;
            case SpecialKeys.VolumeUp: SetVolume(Settings.Volume + 0.1); break;
            case SpecialKeys.VolumeDown: SetVolume(Settings.Volume - 0.1); break;
            default: SpecialKey?.Invoke(key); break; // Kaydet, sıfırla, tam ekran: pencere halleder
        }
    });

    bool _wasLocked;
    /// <summary>İşaretçi (NDS dokunmatik ekranı, ışın tabancası, fare). x, y: görüntü alanında 0–1.</summary>
    public unsafe void Pointer(double x, double y, bool down, bool right)
    {
        if (Closed) return; if (MouseLock.Active) { _in->PtrDown = down ? 1 : 0; _in->PtrRight = right ? 1 : 0; _wasLocked = true; return; } // hareketi ReadInput okur
        int nx = (int)(Math.Clamp(x * 2 - 1, -1, 1) * 32767), ny = (int)(Math.Clamp(y * 2 - 1, -1, 1) * 32767);
        if (_wasLocked) { _wasLocked = false; _in->PtrX = nx; _in->PtrY = ny; }
        _in->MouseX += (nx - _in->PtrX) * Width / 65534; _in->MouseY += (ny - _in->PtrY) * Height / 65534;
        _in->PtrX = nx; _in->PtrY = ny; _in->PtrDown = down ? 1 : 0; _in->PtrRight = right ? 1 : 0;
    }

    // ---- UI komutları ----
    public void SetFocused(bool f) { if (!f) EmuThread.ReleaseKeys(); _focused = f; }
    public void SetPaused(bool p) { if (Paused == p || Closed) return; Paused = p; if (p) _play.Stop(); else _play.Start(); Send(ToHost.Pause, w => w.Write(p)); StateChanged?.Invoke(); }
    public void Reset() { Send(ToHost.Reset); SetPaused(false); }
    public void Step(bool forward) { SetPaused(true); Notify?.Invoke(forward ? Notice.StepForward : Notice.StepBackward, true); Send(ToHost.Step, w => w.Write(forward)); }
    void SendGain() => Send(ToHost.Gain, w => w.Write(Muted ? 0f : (float)Settings.Volume));
    public void SetVolume(double v) { Settings.Volume = Math.Clamp(v, 0, 1); Muted = false; SendGain(); StateChanged?.Invoke(); }
    public void SetMuted(bool m) { Muted = m; SendGain(); StateChanged?.Invoke(); }
    public void SetFastForward(bool on) => Send(ToHost.FastForward, w => w.Write(on));
    public void ReopenAudio() => Send(ToHost.AudioDevice, w => w.Write(Settings.Get("audioOutput", "")));
    public void SetOption(string key, string value) { Settings.Set($"coreOption.{CoreInfo.Id}.{key}", value); Send(ToHost.Option, w => { w.Write(key); w.Write(value); }); }
    internal void SetPort(int port, uint device) => Send(ToHost.Port, w => { w.Write(port); w.Write(device); });
    public void SetDisk(int i) => Send(ToHost.Disk, w => { w.Write(i); w.Write(""); });
    /// <summary>Listede olmayan bir diski takar.</summary>
    public void InsertDisk(string path) => Send(ToHost.Disk, w => { w.Write(-1); w.Write(path); });
    public void ApplyCheats() { var codes = Cheats.Where(c => c.Enabled).Select(c => c.Code).ToArray(); Send(ToHost.Cheats, w => { w.Write(codes.Length); foreach (var c in codes) w.Write(c); }); }

    public async Task<SaveState?> Save(string name, double seconds = 20)
    {
        if (await Ask(ToHost.Save, seconds) is not { Length: > 0 } data) return null;
        var st = Library.WriteState(Game, name, CoreInfo.Id, data, Png()); UI.Thumbs.Forget(st.ShotFile);
        Library.NotifyChanged();
        return st;
    }

    public async Task<bool> Load(SaveState s)
    {
        var data = File.ReadAllBytes(s.StateFile); _stateAt = DateTime.Now;
        if (await Ask(ToHost.LoadState, 20, w => { w.Write(data.Length); w.Write(data); }) is null) return false;
        SetPaused(false); return true;
    }

    public async void QuickSave(int slot) { try { if (await Save(SaveState.Quick(slot)) is not null) Notify?.Invoke(Notice.QuickSave, true); } catch (Exception e) { Log.Write($"hızlı kayıt: {e.Message}"); } }
    public void QuickSave() => QuickSave(0);
    public async void QuickLoad(int slot) { try { if (Library.Special(Game, SaveState.Quick(slot)) is { } s) await Load(s); } catch (Exception e) { Log.Write($"hızlı yükleme: {e.Message}"); } }
    public void QuickLoad() => QuickLoad(0);
    /// <summary>Verilen PNG'yi (yoksa çekirdeğin kendi karesini) kütüphaneye ekler.</summary>
    public void TakeScreenshot(byte[]? png = null)
    {
        if ((png ?? Png(Settings.RawAspectShots)) is not { } data) return;
        Library.AddShot(Game, data); Library.NotifyChanged(); Notify?.Invoke(Notice.Screenshot, true);
    }

    // ---- Kapanış ----
    Task? _close;
    /// <summary>Oyunu kapatır; istenirse otomatik kayıt oluşturur. Donmuş çekirdek birkaç saniye beklenir, sonra süreci sonlandırılır.</summary>
    public Task Close(bool autoSave) => _close ??= CloseCore(autoSave);
    async Task CloseCore(bool autoSave)
    {
        if (Closed) return; bool stuck = false;
        if (autoSave) { var t = Stopwatch.StartNew(); try { stuck = await Save(SaveState.AutoName, 6) is null && t.Elapsed.TotalSeconds > 5; } catch (Exception e) { Log.Write($"otomatik kayıt: {e.Message}"); } }
        if (Closed) return; // kayıt sırasında çöktü
        _closing = true; if (stuck || await Ask(ToHost.Close, 4) is null) Kill(); else Release(); Finish();
    }

    void Crash(string message) { if (Closed || _closing) return; _closing = true; Kill(); Finish(); Failed?.Invoke(message); }

    void Finish()
    {
        if (Closed) return;
        Closed = true; Bindings.Changed -= RebindLater; _play.Stop();
        // Girdi iş parçacığı belleğe yazmayı bıraktıktan sonra serbest bırakılır.
        EmuThread.Post(() => { EmuThread.Attach(null); _input.Dispose(); });
        Game.PlayTime += _play.Elapsed.TotalSeconds;
        if (Library.Games.Contains(Game)) Library.Save(Game);
        Library.NotifyChanged();
        Ended?.Invoke();
    }

    /// <summary>Boruyu kapatır; yardımcı süreç kendiliğinden çıkar. Uygulama beklenmedik biçimde kapanırsa da pil kaydını böyle yazar.</summary>
    internal void Release() { _closing = true; _ch?.Dispose(); if (_proc is { } p) Task.Run(() => { try { if (!p.WaitForExit(4000)) p.Kill(); } catch (Exception e) { Log.Write($"çekirdek süreci: {e.Message}"); } }); }
    void Kill() { try { if (_proc is { HasExited: false } p) p.Kill(); } catch (Exception e) { Log.Write($"çekirdek süreci: {e.Message}"); } _ch?.Dispose(); }
}
