using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace OpenEmu.Emulation;

// Arayüz ile çekirdeği çalıştıran yardımcı süreç (CoreHost) arasındaki iletişim:
//  - komutlar ve yanıtlar adlandırılmış bir borudan (Channel),
//  - girdiler ve görüntü kareleri paylaşılan bellekten (SharedMap) geçer.

enum ToHost : byte { Load, Pause, Reset, Step, Gain, FastForward, AudioDevice, Option, Disk, Cheats, Save, LoadState, Close, Port }
enum FromHost : byte { Ready, Failed, Info, Frame, Map, Log, Reply, Rumble, Shutdown }

/// <summary>Uzunluk önekli iletiler; yazma her iş parçacığından yapılabilir.</summary>
sealed class Channel : IDisposable
{
    readonly Stream _s; readonly object _gate = new(); readonly byte[] _head = new byte[5];
    public Channel(Stream s) => _s = s;

    /// <summary>Karşı taraf kapanmışsa false; kopmanın kendisi okuyan tarafta ele alınır.</summary>
    public bool Send(byte type, Action<BinaryWriter>? body = null)
    {
        using var ms = new MemoryStream(); ms.SetLength(5); ms.Position = 5;
        if (body is not null) { using var w = new BinaryWriter(ms, Encoding.UTF8, true); body(w); }
        var b = ms.GetBuffer(); var n = (int)ms.Length; BitConverter.TryWriteBytes(b, n - 5); b[4] = type;
        try { lock (_gate) _s.Write(b, 0, n); return true; }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException) { return false; }
    }

    /// <summary>Sıradaki ileti; karşı taraf kapandıysa null.</summary>
    public (byte Type, BinaryReader Body)? Read()
    {
        try
        {
            _s.ReadExactly(_head); var b = new byte[BitConverter.ToInt32(_head)]; _s.ReadExactly(b);
            return (_head[4], new BinaryReader(new MemoryStream(b), Encoding.UTF8));
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException) { return null; }
    }
    public void Dispose() { try { _s.Dispose(); } catch { } }
}

/// <summary>İki sürecin de gördüğü bellek. Windows'ta adlandırılmış, Linux'ta /dev/shm üzerinde (açılınca adı silinen) dosya.</summary>
sealed unsafe class SharedMap : IDisposable
{
    readonly MemoryMappedFile _f; readonly MemoryMappedViewAccessor _v; readonly string? _file; bool _closed;
    public string Name { get; } public long Size { get; } public byte* P { get; }

    SharedMap(string name, long size, MemoryMappedFile f, string? file)
    {
        Name = name; Size = size; _f = f; _file = file; _v = f.CreateViewAccessor(0, size); byte* p = null; _v.SafeMemoryMappedViewHandle.AcquirePointer(ref p); P = p + _v.PointerOffset;
    }

    public static SharedMap Create(long size)
    {
        var id = "openemu-" + Guid.NewGuid().ToString("N");
        if (OperatingSystem.IsWindows()) return new(id, size, MemoryMappedFile.CreateNew(id, size), null);
        var path = Path.Combine(Directory.Exists("/dev/shm") ? "/dev/shm" : Path.GetTempPath(), id);
        using (var s = new FileStream(path, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite })) s.SetLength(size);
        return new(path, size, MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, size), path);
    }
    public static SharedMap Open(string name, long size)
    {
        if (OperatingSystem.IsWindows()) return new(name, size, MemoryMappedFile.OpenExisting(name), null);
        var m = new SharedMap(name, size, MemoryMappedFile.CreateFromFile(name, FileMode.Open, null, size), null);
        File.Delete(name); return m; // iki taraf da eşledi; ad gerekmez, süreçler ölünce bellek kendiliğinden boşalır
    }
    public void Dispose()
    {
        if (_closed) return; _closed = true; _v.SafeMemoryMappedViewHandle.ReleasePointer(); _v.Dispose(); _f.Dispose();
        if (_file is not null) try { File.Delete(_file); } catch { }
    }
}

/// <summary>Arayüzün her birkaç milisaniyede yazdığı girdiler ve yardımcı sürecin ölçümleri.</summary>
[StructLayout(LayoutKind.Sequential)]
unsafe struct InputBlock
{
    public fixed ushort Buttons[8]; public fixed short Analog[32]; // oyuncu × (sol x, sol y, sağ x, sağ y)
    public int FastForward, Rewind, PtrX, PtrY, PtrDown, PtrRight;
    /// <summary>Başlangıçtan beri toplam fare hareketi; okuyan taraf farkı alır.</summary>
    public int MouseX, MouseY;
    /// <summary>Klavyeli sistemlerde basılı tuşlar: HID kodu başına bir bit.</summary>
    public fixed byte Keys[32];
    // yardımcı süreç → arayüz
    public long Frames, Samples; public double Fps; public int Peak, AudioOk, AudioRate, QueuedMs;
}

/// <summary>
/// Üç yuvalı kare tamponu: yazan taraf ne son yayımlanan ne de okunmakta olan yuvaya dokunur; bu yüzden kare yırtılmaz ve
/// taraflar birbirini beklemez.
/// </summary>
static unsafe class FrameRing
{
    const int Head = 64; // int: son yuva, okunan yuva, 3×genişlik, 3×yükseklik
    public static SharedMap Create(int pixels) { var m = SharedMap.Create(Head + 12L * pixels); ((int*)m.P)[0] = ((int*)m.P)[1] = -1; return m; }
    public static int Capacity(SharedMap m) => (int)((m.Size - Head) / 12);
    static uint* Slot(SharedMap m, int i) => (uint*)(m.P + Head) + (long)i * Capacity(m);

    public static void Write(SharedMap m, uint[] src, int w, int h)
    {
        var p = (int*)m.P; Interlocked.MemoryBarrier(); int last = Volatile.Read(ref p[0]), busy = Volatile.Read(ref p[1]), s = 0; while (s == last || s == busy) s++;
        src.AsSpan(0, w * h).CopyTo(new Span<uint>(Slot(m, s), w * h)); p[2 + s] = w; p[5 + s] = h; Volatile.Write(ref p[0], s); Interlocked.MemoryBarrier();
    }
    public static bool Read(SharedMap m, ref uint[] dst, out int w, out int h)
    {
        var p = (int*)m.P; w = h = 0; int s;
        do { s = Volatile.Read(ref p[0]); if (s < 0) return false; Volatile.Write(ref p[1], s); Interlocked.MemoryBarrier(); } while (Volatile.Read(ref p[0]) != s);
        w = p[2 + s]; h = p[5 + s]; var n = w * h; if (n <= 0 || n > Capacity(m)) { Volatile.Write(ref p[1], -1); return false; }
        if (dst.Length < n) dst = new uint[n]; new Span<uint>(Slot(m, s), n).CopyTo(dst); Volatile.Write(ref p[1], -1); return true;
    }
}

/// <summary>Çekirdek süreci beklenmedik biçimde kapandı.</summary>
public sealed class CoreCrashedException : Exception { public CoreCrashedException() : base("çekirdek süreci kapandı") { } }
/// <summary>Çekirdek oyunu kabul etmedi.</summary>
public sealed class RomRejectedException : Exception { public RomRejectedException() : base("retro_load_game") { } }
