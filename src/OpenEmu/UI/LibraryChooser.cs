using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using OpenEmu.Core;

namespace OpenEmu.UI;

/// <summary>Kitaplık bulunamazsa ya da açılışta Alt basılıysa hangi kitaplığın açılacağı sorulur (AppDelegate.performDatabaseSelection).</summary>
static class LibraryChooser
{
    const string File_ = "Library.sqlite";
    static string Saved => Settings.Get("databasePath", Paths.DefaultLibrary);
    /// <summary>Varsayılan klasör ilk açılışta oluşturulur; kullanıcının seçtiği klasör ise yoksa sorulur (ör. takılı olmayan disk).</summary>
    public static bool Needed => AltDown() || !Path.GetFullPath(Saved).Equals(Path.GetFullPath(Paths.DefaultLibrary), StringComparison.OrdinalIgnoreCase) && !File.Exists(Path.Combine(Saved, File_));

    public static bool TryOpen(string? path, out string error)
    {
        try { Library.Open(path ?? Saved); if (path is not null) Settings.Set("databasePath", path); error = ""; return true; }
        catch (Exception e) { Log.Write($"kütüphane açılamadı ({path ?? Saved}): {e.Message}"); error = e.Message; return false; }
    }

    /// <summary>false: kullanıcı çıkmak istedi.</summary>
    public static async Task<bool> Run(string error)
    {
        while (true)
        {
            var text = L.T("OpenEmu needs a library to continue. You may choose an existing OpenEmu library or create a new one"); if (!File.Exists(Path.Combine(Saved, File_))) text += "\n\n" + L.F("Library Not Found", Saved);
            if (error.Length > 0) await Alert.Info_(L.T("Unreadable"), error);
            var dev = Environment.GetEnvironmentVariable("OPENEMU_ANSWER"); if (dev is not null) Log.Write($"TEST kitaplık sorusu: {L.T("Choose OpenEmu Library")} / {text.Replace("\n", "⏎")}");
            var r = dev is not null ? dev == "quit" ? 2 : 1 : await new Alert { Message = L.T("Choose OpenEmu Library"), Info = text, Ok = L.T("Choose Library…"), Cancel = L.T("Create Library…"), Other = L.T("Quit"), CancelResult = 3 }.Ask(null);
            if (r is 0 or 2) return false; var dir = dev ?? await Pick(r == 3); if (dir is null) { error = ""; continue; }
            if (TryOpen(dir, out error)) return true;
        }
    }

    static async Task<string?> Pick(bool create)
    {
        // Dosya penceresi bir pencereye bağlı açılır; ana pencere henüz olmadığı için görünmeyen küçük bir pencere kullanılır.
        var host = new Window { Width = 1, Height = 1, Opacity = 0, ShowInTaskbar = false, SystemDecorations = SystemDecorations.None, Background = Brushes.Transparent, TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent }, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        host.Show();
        try
        {
            var start = await host.StorageProvider.TryGetFolderFromPathAsync(Directory.Exists(Path.GetDirectoryName(Saved)) ? Path.GetDirectoryName(Saved)! : Paths.Home);
            if (!create)
            {
                var f = await host.StorageProvider.OpenFilePickerAsync(new() { Title = L.T("Choose Library…"), SuggestedStartLocation = start, FileTypeFilter = new FilePickerFileType[] { new(File_) { Patterns = new[] { File_ } } } });
                return f.Count == 0 ? null : Path.GetDirectoryName(f[0].TryGetLocalPath());
            }
            var s = await host.StorageProvider.SaveFilePickerAsync(new() { Title = L.T("Create Library…"), SuggestedFileName = "OpenEmu Library", SuggestedStartLocation = start }); if (s?.TryGetLocalPath() is not { } p) return null;
            if (new FileInfo(p) is { Exists: true, Length: 0 }) File.Delete(p); // kaydetme penceresinin açtığı boş dosya
            return File.Exists(p) ? Paths.Unique(p) : p;
        }
        finally { host.Close(); }
    }

    static unsafe bool AltDown()
    {
        if (Dev.Active) return false;
        try
        {
            if (OperatingSystem.IsWindows()) return (GetAsyncKeyState(0x12) & 0x8000) != 0;
            var d = XOpenDisplay(null); if (d == 0) return false; nuint r, c; int a, b, x, y; uint mask; XQueryPointer(d, XDefaultRootWindow(d), &r, &c, &a, &b, &x, &y, &mask); XCloseDisplay(d); return (mask & 8) != 0; // Mod1Mask
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }
    const string X = "libX11.so.6";
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport(X)] static extern unsafe nint XOpenDisplay(byte* name);
    [DllImport(X)] static extern int XCloseDisplay(nint d);
    [DllImport(X)] static extern nuint XDefaultRootWindow(nint d);
    [DllImport(X)] static extern unsafe int XQueryPointer(nint d, nuint w, nuint* root, nuint* child, int* rx, int* ry, int* wx, int* wy, uint* mask);
}