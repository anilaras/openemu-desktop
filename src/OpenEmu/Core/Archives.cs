using System.IO.Compression;
using SharpCompress.Archives;
using SharpCompress.Readers;

namespace OpenEmu.Core;

/// <summary>
/// Oyun arşivleri: zip, 7z, rar, tar, gz, tgz (orijinaldeki XADArchive listesi). Zip .NET ile, ötekiler SharpCompress ile okunur.
/// İçerik tek geçişte okunur; sıkıştırması bütün olan (solid) arşivlerde dosya dosya açmak her seferinde baştan çözmek demektir.
/// </summary>
public sealed class ArchiveFile : IDisposable
{
    public sealed record Entry(string Path, long Length) { public string Name => Path[(Path.LastIndexOf('/') + 1)..]; }

    public static readonly string[] Extensions = { "zip", "7z", "rar", "tar", "gz", "tgz" };
    public static bool Is(string ext) => Extensions.Contains(ext);
    /// <summary>"Oyun.tar.gz" → "Oyun"</summary>
    public static string BaseName(string path) { var n = Path.GetFileNameWithoutExtension(path); return Importer.Ext(n) == "tar" ? Path.GetFileNameWithoutExtension(n) : n; }

    readonly ZipArchive? _zip; readonly IArchive? _other; readonly string? _gz, _temp;
    public IReadOnlyList<Entry> Files { get; }
    public bool Encrypted { get; }

    public ArchiveFile(string path)
    {
        switch (Importer.Ext(path))
        {
            case "zip":
                _zip = ZipFile.OpenRead(path); var z = _zip.Entries.Where(e => e.Name.Length > 0).ToList();
                Files = z.Select(e => new Entry(Clean(e.FullName), e.Length)).ToList(); Encrypted = z.Any(e => e.IsEncrypted); return;
            case "gz" when Importer.Ext(Path.GetFileNameWithoutExtension(path)) != "tar":
                _gz = path; Files = new[] { new Entry(Path.GetFileNameWithoutExtension(path), GzLength(path)) }; return;
            case "gz" or "tgz": // sıkıştırılmış tar: geri sarılabilmesi için önce tar açılır
                _temp = Path.Combine(Paths.Ensure(Importer.TempDir), Guid.NewGuid().ToString("N") + ".tar");
                using (var i = new GZipStream(File.OpenRead(path), CompressionMode.Decompress)) using (var o = File.Create(_temp)) { Transfer.Begin(Transfer.Phase.Unpacking, 0); Transfer.Pump(i, o, false, Importer.Token); }
                path = _temp; break;
        }
        try
        {
            _other = Open(path); var l = _other.Entries.Where(e => !e.IsDirectory && e.Key is not null).ToList();
            Files = l.Select(e => new Entry(Clean(e.Key!), e.Size)).ToList(); Encrypted = l.Any(e => e.IsEncrypted);
        }
        catch { Dispose(); throw; }
    }

    /// <summary>Bozuk arşivde kitaplığın iç hatası yerine anlaşılır bir ileti verir.</summary>
    public static ArchiveFile Load(string path)
    {
        try { return new ArchiveFile(path); } catch (Exception e) when (e is not (UnauthorizedAccessException or OperationCanceledException) && !Transfer.IsFull(e)) { Log.Write($"arşiv {Path.GetFileName(path)}: {e.GetType().Name}: {e.Message}"); throw new InvalidDataException(L.T("Archive Damaged"), e); }
    }
    static IArchive Open(string path) => ArchiveFactory.Open(new FileInfo(path), new ReaderOptions());
    static string Clean(string p) => p.Replace('\\', '/').TrimStart('/');
    static long GzLength(string path) { using var f = File.OpenRead(path); if (f.Length < 18) return 0; f.Seek(-4, SeekOrigin.End); var b = new byte[4]; f.ReadExactly(b); return BitConverter.ToUInt32(b); }

    /// <summary>İstenen dosyaları arşivdeki sırayla okutur; <paramref name="read"/> false dönerse durur.</summary>
    public void Each(Func<Entry, bool> want, Func<Entry, Stream, bool> read)
    {
        // İstenen yoksa ya da hepsi okunduysa durulur: bütün (solid) arşivde bir dosyayı atlamak bile onu baştan sona açmak demektir.
        var left = Files.Count(want); if (left == 0) return; var inner = read; read = (e, s) => inner(e, s) && --left > 0;
        if (_zip is not null) { foreach (var e in _zip.Entries.Where(e => e.Name.Length > 0)) { var x = new Entry(Clean(e.FullName), e.Length); if (!want(x)) continue; using var s = e.Open(); if (!read(x, s)) return; } return; }
        if (_gz is not null) { if (!want(Files[0])) return; using var s = new GZipStream(File.OpenRead(_gz), CompressionMode.Decompress); read(Files[0], s); return; }
        if (_other!.IsSolid || _other.Type == SharpCompress.Common.ArchiveType.SevenZip)
        {
            using var r = _other.ExtractAllEntries();
            while (r.MoveToNextEntry()) { if (r.Entry.IsDirectory || r.Entry.Key is null) continue; var x = new Entry(Clean(r.Entry.Key), r.Entry.Size); if (!want(x)) continue; using var s = r.OpenEntryStream(); if (!read(x, s)) return; }
            return;
        }
        foreach (var e in _other.Entries.Where(e => !e.IsDirectory && e.Key is not null)) { var x = new Entry(Clean(e.Key!), e.Size); if (!want(x)) continue; using var s = e.OpenEntryStream(); if (!read(x, s)) return; }
    }

    /// <summary>Dosyaları klasöre çıkarır. flat: alt klasörler atılır. Klasörün dışına çıkan yollar atlanır.</summary>
    /// <returns>Çıkarılan dosyaların MD5'leri; sonradan yeniden okunmasınlar.</returns>
    public Dictionary<string, string> Extract(string dir, Func<Entry, bool> want, bool flat)
    {
        var sums = new Dictionary<string, string>(StringComparer.Ordinal); var size = Files.Where(want).Sum(f => f.Length); Transfer.NeedSpace(Paths.Ensure(dir), size); Transfer.Begin(Transfer.Phase.Unpacking, size);
        var root = Path.GetFullPath(Paths.Ensure(dir)) + Path.DirectorySeparatorChar;
        Each(want, (e, s) =>
        {
            var dst = Path.GetFullPath(Path.Combine(root, flat ? Paths.SafeName(e.Name) : string.Join('/', e.Path.Split('/').Where(p => p.Length > 0 && p != "." && p != "..").Select(Paths.SafeName))));
            if (!dst.StartsWith(root, StringComparison.Ordinal)) return true; Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            using var o = File.Create(dst); sums[dst] = Transfer.Pump(s, o, true, Importer.Token)!; return true;
        });
        return sums;
    }

    /// <summary>Çekirdeklerin tanıdığı biçime çevirir: zip olmayan arşiv, klasör yapısı korunarak zip olur.</summary>
    public static string ToZip(string path, string dir, string ext = ".zip")
    {
        var name = Paths.SafeName(BaseName(path)); var files = Path.Combine(dir, "files"); using (var a = Load(path)) a.Extract(files, _ => true, false);
        var zip = Path.Combine(dir, name + ext); ZipFile.CreateFromDirectory(files, zip, CompressionLevel.Fastest, false); Directory.Delete(files, true); return zip;
    }

    /// <summary>Oyun sürerken takılacak disk: içinde tek disk varsa kendisi, yoksa zip'i.</summary>
    public static string ForDrive(string path, ICollection<string> known)
    {
        if (Importer.Ext(path) is var x && (x == "zip" || !Is(x))) return path;
        var dir = Paths.Ensure(Path.Combine(Importer.TempDir, Guid.NewGuid().ToString("N"))); List<Entry> disks; using (var a = Load(path)) { disks = a.Files.Where(f => known.Contains(Importer.Ext(f.Name))).ToList(); if (disks.Count == 1) a.Extract(dir, e => e.Path == disks[0].Path, true); }
        return disks.Count == 1 ? Path.Combine(dir, Paths.SafeName(disks[0].Name)) : ToZip(path, dir);
    }

    public void Dispose() { _zip?.Dispose(); _other?.Dispose(); if (_temp is not null) try { File.Delete(_temp); } catch (IOException) { } }
}