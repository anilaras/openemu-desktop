using System.Diagnostics;
using System.Security.Cryptography;
using Avalonia.Threading;

namespace OpenEmu.Core;

public sealed class NoSpaceException : IOException { }

/// <summary>
/// Büyük dosyaların aktarımı: dosya bir kez okunur, kopyalanırken özeti de hesaplanır. Duraklatılabilir, vazgeçilebilir ve ilerlemesini bildirir.
/// Kopya önce kütüphanedeki geçici klasöre yazılır, bitince yerine taşınır; yarıda kalırsa kütüphanede eksik dosya olmaz.
/// </summary>
public static class Transfer
{
    public enum Phase { None, Checking, Unpacking, Copying }
    public static Phase Now { get; private set; }
    /// <summary>Şu anki dosyada işlenen ve toplam bayt.</summary>
    public static long Bytes { get; private set; }
    public static long Size { get; private set; }
    public static double Part => Size > 0 ? Math.Clamp(Bytes / (double)Size, 0, 1) : 0;
    public static event Action? Moved;
    static long _told; static readonly int Slow = int.TryParse(Environment.GetEnvironmentVariable("OPENEMU_SLOW"), out var ms) ? ms : 0; // sınama: yavaş disk, her MB için bekleme

    public static void Begin(Phase p, long size) { Now = p; Bytes = 0; Size = size; Tell(true); }
    public static void End() { Now = Phase.None; Bytes = Size = 0; }
    static void Tell(bool now) { var t = Environment.TickCount64; if (!now && t - _told < 120) return; _told = t; Dispatcher.UIThread.Post(() => Moved?.Invoke(), DispatcherPriority.Background); }

    /// <summary>s'yi sonuna kadar okur; istenirse yazar ve MD5'ini hesaplar.</summary>
    public static string? Pump(Stream s, Stream? to, bool hash, CancellationToken ct)
    {
        using var md5 = hash ? IncrementalHash.CreateHash(HashAlgorithmName.MD5) : null; var b = new byte[1 << 20];
        while (true)
        {
            while (Importer.Paused && !ct.IsCancellationRequested) Thread.Sleep(80); ct.ThrowIfCancellationRequested();
            var n = s.Read(b, 0, b.Length); if (n <= 0) break; md5?.AppendData(b, 0, n); to?.Write(b, 0, n); Bytes += n; Tell(false); if (Slow > 0) Thread.Sleep(Slow);
        }
        return md5 is null ? null : Convert.ToHexString(md5.GetHashAndReset()).ToLowerInvariant();
    }
    static FileStream Read(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);

    public static string Hash(string path, CancellationToken ct) { using var s = Read(path); Begin(Phase.Checking, s.Length); return Pump(s, null, true, ct)!; }

    /// <summary>Kopyalar; hash istenirse kopyalanan içeriğin MD5'ini döndürür. Yarıda kalırsa hedef silinir.</summary>
    public static string? Copy(string from, string to, bool hash, CancellationToken ct)
    {
        try { string? md5; using (var s = Read(from)) using (var o = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None, 1)) { if (s.Length > 0) o.SetLength(s.Length); md5 = Pump(s, o, hash, ct); } File.SetLastWriteTimeUtc(to, File.GetLastWriteTimeUtc(from)); return md5; }
        catch { try { File.Delete(to); } catch (IOException) { } throw; }
    }

    /// <summary>Yer yetmeyecekse saatlerce kopyaladıktan sonra değil, baştan söylenir.</summary>
    public static void NeedSpace(string dir, long bytes)
    {
        long free; try { free = new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(Path.GetFullPath(dir))! : Path.GetFullPath(dir)).AvailableFreeSpace; } catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return; }
        if (free < bytes + (64L << 20)) throw new NoSpaceException();
    }
    public static bool IsFull(Exception e) => e is NoSpaceException || e is IOException && (OperatingSystem.IsWindows() ? (e.HResult & 0xFFFF) is 0x70 or 0x27 : e.HResult == 28);
}