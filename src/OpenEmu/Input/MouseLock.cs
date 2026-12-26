using System.Runtime.InteropServices;
using OpenEmu.Core;

namespace OpenEmu.Input;

/// <summary>
/// DOS ve Amiga için fare kilidi: imleç oyun görüntüsünün içinde tutulur, oyuna yalnızca hareket miktarı gider. İmleç merkezden uzaklaşınca
/// geri çekilir; çekmenin işlemediği masaüstlerinde (bazı Wayland oturumları) fare kilitsizmiş gibi, ekran kenarına kadar çalışır.
/// Poll girdi iş parçacığından, ötekiler arayüzden çağrılır.
/// </summary>
public static class MouseLock
{
    internal interface IPointer { (int X, int Y)? Get(); void Set(int x, int y); bool Focused(nint window); }

    static readonly object Gate = new();
    static IPointer? _os; static nint _window; static (int X, int Y) _center, _last, _home; static int _slack; static bool _on;
    public static bool Active { get { lock (Gate) return _on; } }

    /// <param name="window">Windows'ta pencere tutamacı: başka pencere öne geçerse hareket okunmaz.</param>
    /// <param name="center">Görüntünün ortası, ekran pikseli.</param>
    /// <param name="slack">İmlecin geri çekilmeden önce merkezden uzaklaşabileceği piksel.</param>
    public static bool Start(nint window, (int X, int Y) center, int slack)
    {
        lock (Gate)
        {
            if (_on) return true;
            _os ??= OperatingSystem.IsWindows() ? new WinPointer() : OperatingSystem.IsLinux() ? X11Pointer.Open() : null;
            if (_os?.Get() is not { } p) return false;
            _window = window; _home = p; _center = center; _slack = Math.Clamp(slack, 8, 80); Pull(); return _on = true;
        }
    }

    /// <summary>Pencere taşındı ya da boyutlandı.</summary>
    public static void Move((int X, int Y) center, int slack) { lock (Gate) { if (!_on || center == _center) return; _center = center; _slack = Math.Clamp(slack, 8, 80); Pull(); } }

    /// <param name="restore">İmleç kilitlendiği yere döner; pencere değiştirirken bulunduğu yerde bırakılır.</param>
    public static void Stop(bool restore) { lock (Gate) { if (!_on) return; _on = false; if (restore) _os!.Set(_home.X, _home.Y); } }

    static void Pull() { _os!.Set(_center.X, _center.Y); _last = _os.Get() ?? _center; }

    /// <summary>Son çağrıdan beri fare hareketi (ekran pikseli).</summary>
    public static (int X, int Y) Poll()
    {
        lock (Gate)
        {
            if (!_on || !_os!.Focused(_window) || _os.Get() is not { } p) return default;
            var d = (p.X - _last.X, p.Y - _last.Y); _last = p;
            if (Math.Abs(p.X - _center.X) > _slack || Math.Abs(p.Y - _center.Y) > _slack) Pull();
            return d;
        }
    }

    /// <summary>Yalnızca otomatik test: imleci gerçek bir hareketmiş gibi kaydırır.</summary>
    internal static void Nudge(int dx, int dy) { lock (Gate) if (_on && _os!.Get() is { } p) _os.Set(p.X + dx, p.Y + dy); }

    sealed class WinPointer : IPointer
    {
        [StructLayout(LayoutKind.Sequential)] struct Pt { public int X, Y; }
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Pt p);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern nint GetForegroundWindow();
        public (int X, int Y)? Get() => GetCursorPos(out var p) ? (p.X, p.Y) : null;
        public void Set(int x, int y) => SetCursorPos(x, y);
        public bool Focused(nint w) => w == 0 || GetForegroundWindow() == w;
    }

    /// <summary>X11 (Wayland'de XWayland). Avalonia'nınkinden ayrı bir bağlantı kullanır; hep Gate altında çağrılır.</summary>
    sealed class X11Pointer : IPointer
    {
        const string Lib = "libX11.so.6";
        [DllImport(Lib)] static extern nint XOpenDisplay(nint name);
        [DllImport(Lib)] static extern nint XDefaultRootWindow(nint d);
        [DllImport(Lib)] static extern int XQueryPointer(nint d, nint w, out nint root, out nint child, out int rx, out int ry, out int wx, out int wy, out uint mask);
        [DllImport(Lib)] static extern int XWarpPointer(nint d, nint src, nint dst, int sx, int sy, uint sw, uint sh, int x, int y);
        [DllImport(Lib)] static extern int XFlush(nint d);
        nint _d, _root;
        public static X11Pointer? Open()
        {
            try { var d = XOpenDisplay(0); return d == 0 ? null : new X11Pointer { _d = d, _root = XDefaultRootWindow(d) }; }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { Log.Write($"fare kilidi: {e.Message}"); return null; }
        }
        public (int X, int Y)? Get() => XQueryPointer(_d, _root, out _, out _, out var x, out var y, out _, out _, out _) != 0 ? (x, y) : null;
        public void Set(int x, int y) { XWarpPointer(_d, 0, _root, 0, 0, 0, 0, x, y); XFlush(_d); }
        public bool Focused(nint w) => true; // odak kaybını pencere olayı bildirir
    }
}
