using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Text;
using OpenEmu.Core;

namespace OpenEmu.Emulation;

public sealed record CoreOption(string Key, string Label, string[] Values) { public string Value = Values.Length > 0 ? Values[0] : ""; }

/// <summary>
/// libretro API sarmalayıcısı. libretro geri çağrıları bağlam göstergesi taşımadığı için aynı anda tek çekirdek yüklenir.
/// Bütün üyeler yalnızca emülasyon iş parçacığından çağrılmalıdır.
/// </summary>
public sealed unsafe class LibretroCore : IDisposable
{
    // ---- C yapıları ----
    [StructLayout(LayoutKind.Sequential)] struct SystemInfo { public byte* Name, Version, Extensions; public byte NeedFullPath, BlockExtract; }
    [StructLayout(LayoutKind.Sequential)] struct Geometry { public uint BaseW, BaseH, MaxW, MaxH; public float Aspect; }
    [StructLayout(LayoutKind.Sequential)] struct AvInfo { public Geometry Geo; public double Fps, SampleRate; }
    [StructLayout(LayoutKind.Sequential)] struct GameInfoC { public byte* Path; public void* Data; public nuint Size; public byte* Meta; }
    [StructLayout(LayoutKind.Sequential)] struct Variable { public byte* Key, Value; }
    [StructLayout(LayoutKind.Sequential)] struct InputDescriptor { public uint Port, Device, Index, Id; public byte* Description; }
    [StructLayout(LayoutKind.Sequential)]
    public struct HwRender
    {
        public uint ContextType; public delegate* unmanaged[Cdecl]<void> ContextReset; public nint GetFramebuffer, GetProcAddress;
        public byte Depth, Stencil, BottomLeftOrigin; public uint VersionMajor, VersionMinor; public byte CacheContext;
        public delegate* unmanaged[Cdecl]<void> ContextDestroy; public byte DebugContext;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct DiskControl
    {
        public delegate* unmanaged[Cdecl]<byte, byte> SetEject; public delegate* unmanaged[Cdecl]<byte> GetEject;
        public delegate* unmanaged[Cdecl]<uint> GetIndex; public delegate* unmanaged[Cdecl]<uint, byte> SetIndex; public delegate* unmanaged[Cdecl]<uint> GetCount;
        public delegate* unmanaged[Cdecl]<uint, GameInfoC*, byte> Replace; public delegate* unmanaged[Cdecl]<byte> Add;
        // Yalnızca genişletilmiş arayüzde (komut 58)
        public delegate* unmanaged[Cdecl]<uint, byte*, byte> SetInitial; public delegate* unmanaged[Cdecl]<uint, byte*, nuint, byte> GetPath, GetLabel;
    }
    [StructLayout(LayoutKind.Sequential)] struct ControllerDesc { public byte* Name; public uint Id; }
    [StructLayout(LayoutKind.Sequential)] struct ControllerInfoC { public ControllerDesc* Types; public uint Count; }
    [StructLayout(LayoutKind.Sequential)] struct FrameTime { public delegate* unmanaged[Cdecl]<long, void> Callback; public long Reference; }

    /// <summary>Eksik sistem kütüphanesi hatasının ön eki; iletiyi arayüz süreci çevirir (çeviriler yalnızca orada yüklü).</summary>
    public const string MissingLib = "missing-library:";
    static LibretroCore? _cur;
    static readonly nint HwFrame = -1;

    readonly nint _lib;
    readonly List<nint> _strings = new();
    readonly Dictionary<string, nint> _valueCache = new();
    readonly nint _systemDir, _saveDir, _corePath, _userName;
    nint _gameData, _gamePath;
    bool _initialized, _gameLoaded, _optionsDirty;
    int _pixelFormat; // 0: 0RGB1555, 1: XRGB8888, 2: RGB565
    HwRender _hw; bool _hasHw;
    DiskControl _disk; bool _hasDisk;
    FrameTime _frameTime;

    public string Name { get; }
    public string Version { get; }
    public bool NeedFullPath { get; }
    /// <summary>Çekirdek disk listesi (m3u) açabiliyor mu?</summary>
    public bool TakesPlaylists { get; }
    public string CoreId { get; }
    public double Fps { get; private set; } = 60;
    public double SampleRate { get; private set; } = 44100;
    public double Aspect { get; private set; } = 4.0 / 3;
    public int Width { get; private set; }
    public int Height { get; private set; }
    int _maxW, _maxH;
    public readonly List<CoreOption> Options = new();
    public readonly Dictionary<(uint Port, uint Device, uint Index, uint Id), string> Descriptors = new();
    /// <summary>1. oyuncunun yerine takılabilecek kumanda türleri.</summary>
    public readonly List<(string Name, uint Id)> PortTypes = new();
    /// <summary>Kapılara takılacak kumandalar (libretro aygıt kodu); Load'dan önce verilir.</summary>
    public uint[] Ports = { 1, 1 };
    delegate* unmanaged[Cdecl]<byte, uint, uint, ushort, void> _keyboard;
    public bool ShutdownRequested { get; private set; }
    public bool HasDisks => _hasDisk;
    public bool FastForwarding { get; set; }
    public string Language { get; init; } = "en";

    // ---- Ana uygulamaya çıkan kancalar ----
    /// <summary>BGRA kareler; (tampon, genişlik, yükseklik).</summary>
    public Action<uint[], int, int>? OnFrame;
    public Action<short[], int>? OnAudio;
    public Func<uint, uint, uint, uint, short>? OnInput;
    public Action<string>? OnMessage;
    public Action? OnTimingChanged, OnLabelsChanged;
    public Action<int, ushort, ushort>? OnRumble;
    public IHwContext? Hw;
    public Func<string, string?>? LoadOption;

    uint[] _frame = Array.Empty<uint>();
    // Ses yalnızca retro_run içinde gelmez: Dolphin gibi çekirdekler onu kendi iş parçacığından, kareler arasında da gönderir.
    short[] _audio = new short[8192], _heard = new short[8192]; int _audioCount; readonly object _audioGate = new(); bool _retime, _shared, _offThread; int _runThread;

    // ---- İşlev göstergeleri ----
    readonly delegate* unmanaged[Cdecl]<void> _run, _reset, _deinit, _unload;
    readonly delegate* unmanaged[Cdecl]<nuint> _serializeSize;
    readonly delegate* unmanaged[Cdecl]<void*, nuint, byte> _serialize, _unserialize;
    readonly delegate* unmanaged[Cdecl]<uint, void*> _memData; readonly delegate* unmanaged[Cdecl]<uint, nuint> _memSize;
    readonly delegate* unmanaged[Cdecl]<uint, byte, byte*, void> _cheatSet; readonly delegate* unmanaged[Cdecl]<void> _cheatReset;

    public LibretroCore(CoreInfo info, string saveDir)
    {
        if (_cur is not null) throw new InvalidOperationException("Başka bir çekirdek zaten çalışıyor.");
        CoreId = info.Id;
        // Windows'ta bağımlı DLL'ler çekirdeğin yanından da bulunabilsin.
        try { _lib = NativeLibrary.Load(info.FilePath); }
        catch (DllNotFoundException e) when (System.Text.RegularExpressions.Regex.Match(e.Message, @"(\S+\.so[\.\d]*): cannot open shared object") is { Success: true } m && !m.Groups[1].Value.Contains("_libretro"))
        {
            Log.Write($"{info.Id}: {e.Message}"); throw new InvalidOperationException(MissingLib + m.Groups[1].Value); // Linux: ör. Dolphin → libusb-1.0.so.0
        }
        _cur = this;
        _systemDir = Str(Paths.Bios); _saveDir = Str(Paths.Ensure(saveDir)); _corePath = Str(info.FilePath); _userName = Str("OpenEmu");

        _run = (delegate* unmanaged[Cdecl]<void>)Fn("retro_run"); _reset = (delegate* unmanaged[Cdecl]<void>)Fn("retro_reset");
        _deinit = (delegate* unmanaged[Cdecl]<void>)Fn("retro_deinit"); _unload = (delegate* unmanaged[Cdecl]<void>)Fn("retro_unload_game");
        _serializeSize = (delegate* unmanaged[Cdecl]<nuint>)Fn("retro_serialize_size");
        _serialize = (delegate* unmanaged[Cdecl]<void*, nuint, byte>)Fn("retro_serialize"); _unserialize = (delegate* unmanaged[Cdecl]<void*, nuint, byte>)Fn("retro_unserialize");
        _memData = (delegate* unmanaged[Cdecl]<uint, void*>)Fn("retro_get_memory_data"); _memSize = (delegate* unmanaged[Cdecl]<uint, nuint>)Fn("retro_get_memory_size");
        _cheatSet = (delegate* unmanaged[Cdecl]<uint, byte, byte*, void>)Fn("retro_cheat_set"); _cheatReset = (delegate* unmanaged[Cdecl]<void>)Fn("retro_cheat_reset");

        SystemInfo si; ((delegate* unmanaged[Cdecl]<SystemInfo*, void>)Fn("retro_get_system_info"))(&si);
        Name = Utf8(si.Name) ?? info.Name; Version = Utf8(si.Version) ?? ""; NeedFullPath = si.NeedFullPath != 0; TakesPlaylists = (Utf8(si.Extensions) ?? "").Split('|').Contains("m3u", StringComparer.OrdinalIgnoreCase);
    }

    nint Fn(string name) => NativeLibrary.GetExport(_lib, name);
    nint Str(string s) { var p = Marshal.StringToCoTaskMemUTF8(s); _strings.Add(p); return p; }
    static string? Utf8(byte* p) => p == null ? null : Marshal.PtrToStringUTF8((nint)p);

    public void Load(string romPath)
    {
        ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<uint, void*, byte>, void>)Fn("retro_set_environment"))(&Environment);
        ((delegate* unmanaged[Cdecl]<void>)Fn("retro_init"))();
        _initialized = true;
        ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<void*, uint, uint, nuint, void>, void>)Fn("retro_set_video_refresh"))(&VideoRefresh);
        ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<short, short, void>, void>)Fn("retro_set_audio_sample"))(&AudioSample);
        ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<short*, nuint, nuint>, void>)Fn("retro_set_audio_sample_batch"))(&AudioBatch);
        ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<void>, void>)Fn("retro_set_input_poll"))(&InputPoll);
        ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<uint, uint, uint, uint, short>, void>)Fn("retro_set_input_state"))(&InputState);

        var gi = new GameInfoC();
        _gamePath = Str(romPath); gi.Path = (byte*)_gamePath;
        if (!NeedFullPath)
        {
            var data = File.ReadAllBytes(romPath);
            _gameData = (nint)NativeMemory.Alloc((nuint)Math.Max(1, data.Length)); // unload'a kadar geçerli kalmalı
            Marshal.Copy(data, 0, _gameData, data.Length);
            gi.Data = (void*)_gameData; gi.Size = (nuint)data.Length;
        }
        if (((delegate* unmanaged[Cdecl]<GameInfoC*, byte>)Fn("retro_load_game"))(&gi) == 0) throw new RomRejectedException();
        _gameLoaded = true;

        AvInfo av; ((delegate* unmanaged[Cdecl]<AvInfo*, void>)Fn("retro_get_system_av_info"))(&av);
        ApplyAv(av);
        if (_hasHw)
        {
            if (Hw is null) throw new InvalidOperationException("OpenGL");
            Hw.Prepare(_maxW, _maxH, _hw.Depth != 0, _hw.Stencil != 0);
            if (_hw.ContextReset != null) _hw.ContextReset();
        }
        for (var p = 0; p < Ports.Length; p++) SetPort(p, Ports[p]);
    }

    public void SetPort(int port, uint device) { if (device != Accessories.Leave) Plug(port, device); }
    void Plug(int port, uint device) => ((delegate* unmanaged[Cdecl]<uint, uint, void>)Fn("retro_set_controller_port_device"))((uint)port, device);
    /// <summary>Klavye olayını dinleyen çekirdeğe iletir; dinlemeyenler tuşları OnInput ile sorar.</summary>
    public void Key(bool down, ushort key, ushort mods) { if (_keyboard != null) _keyboard(down ? (byte)1 : (byte)0, key, key < 128 ? key : 0u, mods); }

    void ApplyAv(AvInfo av)
    {
        if (av.Fps is > 1 and < 1000) Fps = av.Fps;
        if (av.SampleRate is > 1000 and < 400000) SampleRate = av.SampleRate;
        _maxW = (int)Math.Max(av.Geo.MaxW, av.Geo.BaseW); _maxH = (int)Math.Max(av.Geo.MaxH, av.Geo.BaseH);
        ApplyGeo(av.Geo);
    }
    void ApplyGeo(Geometry g)
    {
        if (g.BaseW > 0 && g.BaseH > 0) { Width = (int)g.BaseW; Height = (int)g.BaseH; }
        Aspect = g.Aspect > 0.1f && float.IsFinite(g.Aspect) ? g.Aspect : Height > 0 ? (double)Width / Height : 4.0 / 3;
    }

    public void Run()
    {
        _runThread = System.Environment.CurrentManagedThreadId;
        if (_frameTime.Callback != null) _frameTime.Callback(_frameTime.Reference);
        if (_hasHw) Hw!.Bind();
        _run();
        // Dolphin açılışta 119,88 Hz bildirir, oyun ekranı kurunca 59,94'e iner; bunu yalnızca görüntü ölçüsü iletisiyle duyurur.
        if (_retime) { _retime = false; AvInfo av; ((delegate* unmanaged[Cdecl]<AvInfo*, void>)Fn("retro_get_system_av_info"))(&av); if (av.Fps is > 1 and < 1000 && Math.Abs(av.Fps - Fps) > 0.001) { Fps = av.Fps; OnTimingChanged?.Invoke(); } }
        int n; lock (_audioGate) { n = _audioCount; (_audio, _heard) = (_heard, _audio); _audioCount = 0; if (_audio.Length < _heard.Length) _audio = new short[_heard.Length]; }
        if (n > 0) OnAudio?.Invoke(_heard, n);
    }

    public void Reset() => _reset();

    public byte[]? Serialize()
    {
        var n = _serializeSize(); if (n == 0) return null;
        var b = new byte[(int)n];
        fixed (byte* p = b) return _serialize(p, n) != 0 ? b : null;
    }
    public long StateSize => (long)_serializeSize();
    public bool SerializeInto(byte[] b) { fixed (byte* p = b) return _serialize(p, (nuint)b.Length) != 0; }
    public bool Unserialize(byte[] b) { fixed (byte* p = b) return _unserialize(p, (nuint)b.Length) != 0; }

    public byte[]? SaveRam
    {
        get
        {
            var n = _memSize(0); var p = _memData(0); if (n == 0 || p == null) return null;
            return new Span<byte>(p, (int)n).ToArray();
        }
        set
        {
            var n = _memSize(0); var p = _memData(0); if (n == 0 || p == null || value is null) return;
            value.AsSpan(0, Math.Min(value.Length, (int)n)).CopyTo(new Span<byte>(p, (int)n));
        }
    }

    public void SetCheats(IEnumerable<string> codes)
    {
        _cheatReset(); uint i = 0;
        foreach (var c in codes) { var b = Encoding.UTF8.GetBytes(c + "\0"); fixed (byte* p = b) _cheatSet(i++, 1, p); }
    }

    public int DiskCount => _hasDisk ? (int)_disk.GetCount() : 0;
    public int DiskIndex => _hasDisk ? (int)_disk.GetIndex() : 0;
    public void EjectDisk() { if (_hasDisk) _disk.SetEject(1); }
    /// <summary>Diski takar; önce EjectDisk çağrılmış olmalıdır.</summary>
    public void InsertDisk(int index) { if (!_hasDisk) return; _disk.SetIndex((uint)index); _disk.SetEject(0); }
    /// <summary>Listeye yeni bir disk dosyası ekler; sırası, eklenemezse -1. Disk çıkarılmışken çağrılır.</summary>
    public int AddDisk(string path)
    {
        // Zaten listede mi? Her çekirdek yolu geri bildirmez (DOSBox Pure boş döner); eklenenler burada da tutulur.
        if (!_hasDisk) return -1; for (var k = 0; k < DiskCount; k++) if (string.Equals(_added.GetValueOrDefault(k) ?? DiskPath(k), path, StringComparison.OrdinalIgnoreCase)) return k;
        if (_disk.Add == null || _disk.Replace == null || _disk.Add() == 0) return -1;
        var i = DiskCount - 1; var gi = new GameInfoC { Path = (byte*)Str(path) }; if (i < 0 || _disk.Replace((uint)i, &gi) == 0) return -1; _added[i] = path; return i;
    }
    readonly Dictionary<int, string> _added = new();
    static string? DiskText(delegate* unmanaged[Cdecl]<uint, byte*, nuint, byte> f, int index) { var b = stackalloc byte[1024]; b[0] = 0; return f != null && f((uint)index, b, 1023) != 0 && Utf8(b) is { Length: > 0 } s ? s : null; }
    string? DiskPath(int index) => DiskText(_disk.GetPath, index);
    public string DiskLabel(int index) => !_hasDisk ? "" : DiskText(_disk.GetLabel, index) ?? (DiskPath(index) is { } p ? Path.GetFileNameWithoutExtension(p) : "");

    public void SetOption(string key, string value)
    {
        if (Options.FirstOrDefault(o => o.Key == key) is not { } opt || !opt.Values.Contains(value)) return;
        opt.Value = value; _optionsDirty = true;
    }

    public void Dispose()
    {
        try
        {
            if (_gameLoaded)
            {
                if (_hasHw && _hw.ContextDestroy != null) { Hw?.Bind(); _hw.ContextDestroy(); }
                _unload();
            }
            if (_initialized) _deinit();
        }
        finally
        {
            _gameLoaded = _initialized = false;
            Hw?.Dispose(); Hw = null;
            // Kütüphane boşaltılmaz: süreç az sonra kapanır, Dolphin'in geride kalan iş parçacıkları ise boşaltılan kodda kilitlenir.
            _cur = null;
            foreach (var s in _strings.Concat(_valueCache.Values)) Marshal.FreeCoTaskMem(s);
            if (_gameData != 0) NativeMemory.Free((void*)_gameData);
        }
    }

    // ---- Geri çağrılar ----

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void VideoRefresh(void* data, uint w, uint h, nuint pitch)
    {
        var c = _cur; if (c is null || data == null || w == 0 || h == 0) return; // null = önceki kareyi tekrarla
        try
        {
            var n = (int)(w * h);
            if (c._frame.Length < n) c._frame = new uint[n];
            fixed (uint* dst = c._frame)
            {
                if ((nint)data == HwFrame) c.Hw?.ReadFrame(dst, (int)w, (int)h, c._hw.BottomLeftOrigin != 0);
                else c.Convert((byte*)data, dst, (int)w, (int)h, (int)pitch);
            }
            c.Width = (int)w; c.Height = (int)h;
            c.OnFrame?.Invoke(c._frame, (int)w, (int)h);
        }
        catch (Exception e) { Log.Write($"video: {e.Message}"); }
    }

    /// <summary>32 bit pikselleri kopyalarken saydamlığı kapatır.</summary>
    internal static void Opaque(uint* s, uint* d, int n)
    {
        var i = 0; if (Vector256.IsHardwareAccelerated) for (var a = Vector256.Create(0xFF000000u); i <= n - 8; i += 8) (Vector256.Load(s + i) | a).Store(d + i);
        for (; i < n; i++) d[i] = s[i] | 0xFF000000u;
    }

    void Convert(byte* src, uint* dst, int w, int h, int pitch)
    {
        for (var y = 0; y < h; y++, src += pitch, dst += w)
        {
            switch (_pixelFormat)
            {
                case 1:
                    Opaque((uint*)src, dst, w); break;
                case 2:
                    var s565 = (ushort*)src; var x = 0;
                    if (Vector256.IsHardwareAccelerated) for (var a = Vector256.Create(0xFF000000u); x <= w - 8; x += 8)
                    {
                        var q = Vector128.Load(s565 + x); var p = Vector256.Create(Vector128.WidenLower(q), Vector128.WidenUpper(q)); var r = p >>> 11; var g = p >>> 5 & Vector256.Create(63u); var b = p & Vector256.Create(31u);
                        (a | (r << 3 | r >>> 2) << 16 | (g << 2 | g >>> 4) << 8 | b << 3 | b >>> 2).Store(dst + x);
                    }
                    for (; x < w; x++)
                    {
                        uint p = s565[x], r = p >> 11, g = p >> 5 & 63, b = p & 31;
                        dst[x] = 0xFF000000u | (r << 3 | r >> 2) << 16 | (g << 2 | g >> 4) << 8 | (b << 3 | b >> 2);
                    }
                    break;
                default:
                    var s555 = (ushort*)src;
                    for (x = 0; x < w; x++)
                    {
                        uint p = s555[x], r = p >> 10 & 31, g = p >> 5 & 31, b = p & 31;
                        dst[x] = 0xFF000000u | (r << 3 | r >> 2) << 16 | (g << 3 | g >> 2) << 8 | (b << 3 | b >> 2);
                    }
                    break;
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void AudioSample(short l, short r) { var s = stackalloc short[2] { l, r }; _cur?.PushAudio(s, 1); }
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static nuint AudioBatch(short* data, nuint frames) { if (data != null) _cur?.PushAudio(data, (int)frames); return frames; }

    void PushAudio(short* data, int frames)
    {
        if (!_offThread && System.Environment.CurrentManagedThreadId != _runThread) { _offThread = true; Log.Write($"{CoreId}: sesi kendi iş parçacığından gönderiyor"); }
        lock (_audioGate)
        {
            if (_audioCount > 200_000) _audioCount = 0; // kimse okumuyorsa (duraklatılmış) birikmesin
            var need = _audioCount + frames * 2; if (need > _audio.Length) Array.Resize(ref _audio, Math.Max(need, _audio.Length * 2));
            new Span<short>(data, frames * 2).CopyTo(_audio.AsSpan(_audioCount)); _audioCount = need;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void InputPoll() { }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static short InputState(uint port, uint device, uint index, uint id)
    {
        var f = _cur?.OnInput; if (f is null) return 0;
        device &= 0xFF;
        if (device == 1 && id == 256) // RETRO_DEVICE_ID_JOYPAD_MASK
        {
            var mask = 0; for (uint i = 0; i < 16; i++) if (f(port, 1, 0, i) != 0) mask |= 1 << (int)i;
            return (short)mask;
        }
        return f(port, device, index, id);
    }

    // retro_log_printf_t değişken argümanlıdır. Tamsayı ve işaretçi argümanlar x64/arm64'te sırayla yazmaçlardan gelir; ilk dördü
    // okunur. Ondalık argümanların yeri platforma göre değiştiği için onlardan sonrası biçimlenmez.
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void CoreLog(int level, byte* fmt, nint a, nint b, nint c, nint d)
    {
        if (level < 2 || Utf8(fmt) is not { } text) return;
        // NVIDIA sürücüsü her gölgelendirici için yüzlerce satır uyarı yazar; bunlar günlüğe alınmaz.
        try { var line = Format(text, stackalloc nint[] { a, b, c, d }).TrimEnd(); if (!line.Contains("linked with warnings")) Log.Write($"[çekirdek] {line}"); } catch (Exception e) { Log.Write($"[çekirdek] {text.TrimEnd()} ({e.Message})"); }
    }
    static string Format(string f, ReadOnlySpan<nint> args)
    {
        var o = new System.Text.StringBuilder(); var n = 0;
        for (var i = 0; i < f.Length; i++)
        {
            if (f[i] != '%') { o.Append(f[i]); continue; }
            if (i + 1 < f.Length && f[i + 1] == '%') { o.Append('%'); i++; continue; }
            var start = i++; while (i < f.Length && "-+ #0123456789.lhzjt".Contains(f[i])) i++;
            if (i >= f.Length || n >= args.Length || !"sduixXpc".Contains(f[i])) return o.Append(f, start, f.Length - start).ToString();
            var v = args[n++]; var wide = f.AsSpan(start, i - start).IndexOfAny("lzj") >= 0 && (!OperatingSystem.IsWindows() || f.AsSpan(start, i - start).IndexOf("ll") >= 0 || f.AsSpan(start, i - start).IndexOfAny("zj") >= 0);
            o.Append(f[i] switch
            {
                's' => v == 0 ? "(null)" : Utf8((byte*)v), 'c' => ((char)(byte)v).ToString(), 'p' => $"0x{v:x}",
                'u' => wide ? ((ulong)v).ToString() : ((uint)v).ToString(), 'x' or 'X' => wide ? $"{v:x}" : $"{(uint)v:x}", _ => wide ? ((long)v).ToString() : ((int)v).ToString()
            });
        }
        return o.ToString();
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static byte SetRumble(uint port, uint effect, ushort strength) { _cur?.Rumble((int)port, effect, strength); return 1; }
    readonly ushort[] _strong = new ushort[16], _weak = new ushort[16];
    void Rumble(int port, uint effect, ushort s)
    {
        if (port is < 0 or > 15) return;
        if (effect == 0) _strong[port] = s; else _weak[port] = s;
        OnRumble?.Invoke(port, _strong[port], _weak[port]);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static nuint CurrentFramebuffer() => _cur?.Hw?.Framebuffer ?? 0;
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static nint ProcAddress(byte* name) => _cur?.Hw?.GetProc(Utf8(name) ?? "") ?? 0;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static byte Environment(uint cmd, void* data)
    {
        try { return _cur is { } c && c.Env(cmd & 0xFFFF, data) ? (byte)1 : (byte)0; }
        catch (Exception e) { Log.Write($"env {cmd & 0xFFFF}: {e.Message}"); return 0; }
    }

    bool Env(uint cmd, void* data)
    {
        switch (cmd)
        {
            case 2 or 3: *(byte*)data = 1; return true;                      // GET_OVERSCAN / GET_CAN_DUPE
            case 6: if (Utf8(*(byte**)data) is { } msg) OnMessage?.Invoke(msg); return true; // SET_MESSAGE
            case 7: ShutdownRequested = true; return true;                   // SHUTDOWN
            case 8 or 16 when cmd == 8: return true;                         // SET_PERFORMANCE_LEVEL
            case 9: *(nint*)data = _systemDir; return true;
            case 10: _pixelFormat = *(int*)data; return _pixelFormat is >= 0 and <= 2;
            case 11:
                Descriptors.Clear();
                for (var d = (InputDescriptor*)data; d->Description != null; d++) Descriptors[(d->Port, d->Device, d->Index, d->Id)] = Utf8(d->Description) ?? "";
                OnLabelsChanged?.Invoke(); return true;
            case 12: _keyboard = *(delegate* unmanaged[Cdecl]<byte, uint, uint, ushort, void>*)data; return true; // SET_KEYBOARD_CALLBACK
            case 35:                                                         // SET_CONTROLLER_INFO
                {
                    PortTypes.Clear(); var ci = (ControllerInfoC*)data;
                    if (ci->Types != null) for (uint i = 0; i < ci->Count && ci->Types[i].Name != null; i++) PortTypes.Add((Utf8(ci->Types[i].Name)!, ci->Types[i].Id));
                    OnLabelsChanged?.Invoke(); return true;
                }
            case 13 or 58 when data == null: _disk = default; _hasDisk = false; return true; // çekirdek "bu oyunda disk yok" diyor (Genesis Plus GX)
            case 13: _disk = default; Buffer.MemoryCopy(data, Unsafe.AsPointer(ref _disk), 7 * sizeof(nint), 7 * sizeof(nint)); _hasDisk = _disk.GetCount != null; return true;
            case 58: _disk = *(DiskControl*)data; _hasDisk = _disk.GetCount != null; return true;
            case 57: *(uint*)data = 1; return true;
            case 14:                                                         // SET_HW_RENDER
                {
                    var hw = (HwRender*)data;
                    if (hw->ContextType is not (1 or 3)) return false;       // yalnızca OpenGL / OpenGL Core
                    Hw?.Dispose(); Hw = HwContextFactory?.Invoke(hw->ContextType == 3, (int)hw->VersionMajor, (int)hw->VersionMinor);
                    if (Hw is null) return false; Hw.KeepState = _shared || CoreId == "dolphin"; // Dolphin, OpenGL Core ile açılınca bunu istemeyi unutuyor
                    delegate* unmanaged[Cdecl]<nuint> fb = &CurrentFramebuffer; delegate* unmanaged[Cdecl]<byte*, nint> pa = &ProcAddress;
                    hw->GetFramebuffer = (nint)fb; hw->GetProcAddress = (nint)pa;
                    _hw = *hw; _hasHw = true; return true;
                }
            case 56: *(uint*)data = 3; return true;                          // GET_PREFERRED_HW_RENDER → OpenGL Core
            case 15:                                                         // GET_VARIABLE
                {
                    var v = (Variable*)data; var key = Utf8(v->Key);
                    var opt = Options.FirstOrDefault(o => o.Key == key);
                    if (opt is null) { v->Value = null; return false; }
                    if (!_valueCache.TryGetValue(opt.Value, out var p)) _valueCache[opt.Value] = p = Marshal.StringToCoTaskMemUTF8(opt.Value);
                    v->Value = (byte*)p; return true;
                }
            case 16:                                                         // SET_VARIABLES: "Açıklama; varsayılan|seçenek|..."
                {
                    Options.Clear();
                    for (var v = (Variable*)data; v->Key != null; v++)
                    {
                        var key = Utf8(v->Key)!; var text = Utf8(v->Value) ?? ""; var i = text.IndexOf(';');
                        var opt = new CoreOption(key, i < 0 ? key : text[..i], text[(i + 1)..].Trim().Split('|', StringSplitOptions.RemoveEmptyEntries));
                        if (LoadOption?.Invoke(key) is { } saved && opt.Values.Contains(saved)) opt.Value = saved;
                        Options.Add(opt);
                    }
                    _optionsDirty = true; return true;
                }
            case 17: *(byte*)data = _optionsDirty ? (byte)1 : (byte)0; _optionsDirty = false; return true;
            case 18: return true;                                            // SET_SUPPORT_NO_GAME
            case 19: *(nint*)data = _corePath; return true;
            case 21: _frameTime = *(FrameTime*)data; return true;
            case 23: { delegate* unmanaged[Cdecl]<uint, uint, ushort, byte> f = &SetRumble; *(nint*)data = (nint)f; return true; }
            case 24: *(ulong*)data = 1 << 1 | 1 << 2 | 1 << 3 | 1 << 4 | 1 << 5 | 1 << 6; return true; // joypad, mouse, keyboard, lightgun, analog, pointer
            case 27: { delegate* unmanaged[Cdecl]<int, byte*, nint, nint, nint, nint, void> f = &CoreLog; *(nint*)data = (nint)f; return true; }
            case 30: *(nint*)data = _systemDir; return true;                 // GET_CORE_ASSETS_DIRECTORY
            case 31: *(nint*)data = _saveDir; return true;
            case 32: ApplyAv(*(AvInfo*)data); if (_hasHw && _gameLoaded) Hw?.Prepare(_maxW, _maxH, _hw.Depth != 0, _hw.Stencil != 0); OnTimingChanged?.Invoke(); return true;
            case 37: ApplyGeo(*(Geometry*)data); _retime = CoreId == "dolphin"; OnTimingChanged?.Invoke(); return true;
            case 44: if (!_shared) Log.Write($"{CoreId}: OpenGL durumunu kendi yönetiyor"); _shared = true; if (Hw is not null) Hw.KeepState = true; return true; // SET_HW_SHARED_CONTEXT
            case 34 or 36 or 42 or 55 or 65 or 69: return cmd is 36 or 55;   // bilgi amaçlı
            case 38: *(nint*)data = _userName; return true;
            case 39: *(uint*)data = Language switch { "ja" => 1u, "fr" => 2u, "es" => 3u, "de" => 4u, "it" => 5u, "nl" => 6u, "pt" => 7u, "ru" => 9u, "zh-Hant" => 11u, "zh-Hans" => 12u, "ar" => 16u, "tr" => 18u, _ => 0u }; return true;
            case 47: *(int*)data = 3; return true;                           // ses ve görüntü açık
            case 49: *(byte*)data = FastForwarding ? (byte)1 : (byte)0; return true;
            case 51: return true;                                            // GET_INPUT_BITMASKS
            case 52: *(uint*)data = 0; return true;                          // seçenek sürümü 0 → SET_VARIABLES
            case 59: *(uint*)data = 0; return true;
            case 61: *(uint*)data = 8; return true;
            case 70: { var v = (Variable*)data; if (data == null) return true; if (Utf8(v->Key) is { } k && Utf8(v->Value) is { } val) SetOption(k, val); return true; }
            default: return false;
        }
    }

    public Func<bool, int, int, IHwContext?>? HwContextFactory;
}

/// <summary>Donanım (OpenGL) ile çizen çekirdekler için ekran dışı hedef.</summary>
public unsafe interface IHwContext : IDisposable
{
    nuint Framebuffer { get; }
    nint GetProc(string name);
    void Prepare(int width, int height, bool depth, bool stencil);
    void Bind();
    /// <summary>Çekirdek kendi OpenGL durumuna dokunulmamasını istedi.</summary>
    bool KeepState { get; set; }
    void ReadFrame(uint* dst, int w, int h, bool bottomLeft);
}
