using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using OpenEmu.Core;

namespace OpenEmu.UI;

/// <summary>
/// "Enable adaptive sync for supported displays" (OEAdaptiveSyncEnabled). Windows'ta çizim, değişken yenilemeye uygun bir takas zincirine geçer
/// (pencere kurulurken seçilir, yeniden başlatma ister); Linux'ta (X11) tam ekran pencere _VARIABLE_REFRESH ile işaretlenir.
/// </summary>
static class AdaptiveSync
{
    public static bool Enabled { get => Settings.Get("OEAdaptiveSyncEnabled", false); set => Settings.Set("OEAdaptiveSyncEnabled", value); }

    public static AppBuilder Configure(AppBuilder b) => OperatingSystem.IsWindows() && Enabled
        ? b.With(new Win32PlatformOptions { CompositionMode = new[] { Win32CompositionMode.LowLatencyDxgiSwapChain, Win32CompositionMode.WinUIComposition, Win32CompositionMode.DirectComposition, Win32CompositionMode.RedirectionSurface } }) : b;

    public static unsafe void FullScreen(Window w, bool on)
    {
        if (!OperatingSystem.IsLinux() || on && !Enabled || w.TryGetPlatformHandle() is not { HandleDescriptor: "XID" } h) return;
        var d = XOpenDisplay(null); if (d == 0) return;
        try
        {
            var atom = XInternAtom(d, "_VARIABLE_REFRESH", 0); nint one = 1; const nuint cardinal = 6;
            if (on) XChangeProperty(d, (nuint)h.Handle, atom, cardinal, 32, 0, &one, 1); else XDeleteProperty(d, (nuint)h.Handle, atom);
        }
        finally { XCloseDisplay(d); }
    }

    const string X = "libX11.so.6";
    [DllImport(X)] static extern unsafe nint XOpenDisplay(byte* name);
    [DllImport(X)] static extern int XCloseDisplay(nint d);
    [DllImport(X)] static extern nuint XInternAtom(nint d, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int onlyIfExists);
    [DllImport(X)] static extern unsafe int XChangeProperty(nint d, nuint w, nuint prop, nuint type, int format, int mode, void* data, int n);
    [DllImport(X)] static extern int XDeleteProperty(nint d, nuint w, nuint prop);
}