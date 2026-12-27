using System.Runtime.InteropServices;
using Avalonia;
using OpenEmu.Core;
using OpenEmu.UI;

namespace OpenEmu;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is [Emulation.CoreHost.Arg, var pipe, var input]) return Emulation.CoreHost.Run(pipe, input); // çekirdeği çalıştıran yardımcı süreç
        if (Instance.HandOver(args)) return 0; App.Args = args;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"beklenmeyen hata: {e.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write($"görev hatası: {e.Exception}"); e.SetObserved(); };
        if (OperatingSystem.IsLinux()) UseSessionFallback();
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AdaptiveSync.Configure(AppBuilder.Configure<App>()).UsePlatformDetect().WithInterFont().With(new X11PlatformOptions { WmClass = "openemu" }).LogToTrace();

    /// <summary>
    /// Avalonia, X11 oturum yönetimi kapalı olsa bile libICE/libSM ister. Bu kütüphaneler sistemde yoksa
    /// (sade kurulumlar) boş bir yedek yüklenir; varsa sistemdekiler kullanılır.
    /// </summary>
    static void UseSessionFallback() => NativeLibrary.SetDllImportResolver(typeof(X11PlatformOptions).Assembly, (name, asm, path) =>
    {
        if (name is not ("libICE.so.6" or "libSM.so.6")) return 0; // 0: olağan arama
        return NativeLibrary.TryLoad(name, out var h) || NativeLibrary.TryLoad(Path.Combine(AppContext.BaseDirectory, "libxsession-stub.so"), out h) ? h : 0;
    });
}