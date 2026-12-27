using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OpenEmu.Core;

/// <summary>
/// Tek kopya: OpenEmu açıkken çift tıklanan oyun, yeni bir kopya açmak yerine çalışan pencereye gönderilir.
/// Aynı veri klasörünü kullanan kopyalar bir kilit dosyasıyla tanınır, dosya adları adlandırılmış kanaldan iletilir.
/// </summary>
public static class Instance
{
    static FileStream? _lock; static NamedPipeServerStream? _server; static volatile bool _stop;
    static readonly object Gate = new(); static readonly List<string[]> Waiting = new(); static Action<string[]>? _handler;

    static bool Enabled => Environment.GetEnvironmentVariable("OPENEMU_SCRIPT") is not { Length: > 0 } || Environment.GetEnvironmentVariable("OPENEMU_SINGLE") == "1";
    static string PipeName => "openemu-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Environment.UserName + "|" + (OperatingSystem.IsWindows() ? Paths.Home.ToLowerInvariant() : Paths.Home))))[..16];

    /// <summary>true: dosyalar çalışan kopyaya verildi, bu süreç kapanmalı.</summary>
    public static bool HandOver(string[] args)
    {
        if (!Enabled) return false;
        // Öteki kopya tam kapanıyorsa (ya da yeniden başlatılıyorsa) kilidi bırakması beklenir; hiç yanıt yoksa yine de açılır.
        for (var until = Environment.TickCount64 + 15_000; Environment.TickCount64 < until; Thread.Sleep(100))
        {
            if (TryLock()) { new Thread(Listen) { IsBackground = true, Name = "Instance" }.Start(); return false; }
            try { if (Send(args)) return true; } catch (UnauthorizedAccessException) { return false; } // yönetici olarak açılmış kopya
        }
        return false;
    }

    static bool TryLock()
    {
        try { _lock = new FileStream(Path.Combine(Paths.Home, "openemu.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return true; }
    }

    static bool Send(string[] args)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly); c.Connect(300);
            if (OperatingSystem.IsWindows()) AllowSetForegroundWindow(-1); // çalışan pencere öne gelebilsin
            var data = JsonSerializer.SerializeToUtf8Bytes(args.Where(a => File.Exists(a) || Directory.Exists(a)).Select(Path.GetFullPath).ToArray());
            c.Write(BitConverter.GetBytes(data.Length)); c.Write(data); c.Flush(); return c.ReadByte() == 1;
        }
        catch (Exception e) when (e is TimeoutException or IOException) { return false; }
    }

    static void Listen()
    {
        while (!_stop)
        {
            try
            {
                using var s = _server = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly); s.WaitForConnection(); if (_stop) return;
                var n = new byte[4]; s.ReadExactly(n); var data = new byte[Math.Clamp(BitConverter.ToInt32(n), 0, 8 << 20)]; s.ReadExactly(data); var files = JsonSerializer.Deserialize<string[]>(data) ?? Array.Empty<string>();
                s.WriteByte(1); s.Flush(); Action<string[]>? h; lock (Gate) { h = _handler; if (h is null) Waiting.Add(files); } h?.Invoke(files);
            }
            catch (Exception e) { if (_stop) return; Log.Write($"tek kopya: {e.Message}"); Thread.Sleep(200); }
        }
    }

    /// <summary>Pencere hazır olunca bağlanır; o ana kadar gelenler hemen iletilir.</summary>
    public static void Attach(Action<string[]> handler) { string[][] early; lock (Gate) { _handler = handler; early = Waiting.ToArray(); Waiting.Clear(); } foreach (var f in early) handler(f); }

    /// <summary>Kapanırken: yeni istek alınmaz, kilit bırakılır.</summary>
    public static void Release() { _stop = true; try { _server?.Dispose(); } catch { } _lock?.Dispose(); _lock = null; }

    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
}