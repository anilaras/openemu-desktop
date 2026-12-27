using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenEmu.Core;

namespace OpenEmu.UI;

/// <summary>
/// Linux'ta başka uygulamalardan (dosya yöneticisi, tarayıcı) sürükleyip bırakma. Avalonia 11.3'ün X11 katmanı bunu hiç desteklemez; burada
/// XDND protokolünün alıcı tarafı uygulanır ve olaylar Avalonia'nın <see cref="DragDrop"/> olaylarına çevrilir. GNOME/Wayland'da pencere
/// XWayland üzerinden çalışır, masaüstü aynı iletileri gönderir. İletiler Avalonia'nın kendi X bağlantısına geldiği için oradan
/// <c>XESetWireToEvent</c> ile okunur; veri aktarımı ve yanıtlar ayrı bir bağlantı ve iş parçacığındadır.
/// </summary>
static unsafe partial class Xdnd
{
    const string X = "libX11.so.6"; const int ClientMessage = 33, SelectionNotify = 31, PropertyNotify = 28;
    [DllImport(X)] static extern nint XOpenDisplay(byte* name);
    [DllImport(X)] static extern nuint XInternAtom(nint d, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int onlyIfExists);
    [DllImport(X)] static extern nint XGetAtomName(nint d, nuint atom);
    [DllImport(X)] static extern nuint XDefaultRootWindow(nint d);
    [DllImport(X)] static extern nuint XCreateSimpleWindow(nint d, nuint parent, int x, int y, uint w, uint h, uint border, nuint borderColor, nuint background);
    [DllImport(X)] static extern int XChangeProperty(nint d, nuint w, nuint prop, nuint type, int format, int mode, void* data, int n);
    [DllImport(X)] static extern int XDeleteProperty(nint d, nuint w, nuint prop);
    [DllImport(X)] static extern int XGetWindowProperty(nint d, nuint w, nuint prop, nint offset, nint length, int delete, nuint reqType, nuint* type, int* format, nuint* n, nuint* left, byte** data);
    [DllImport(X)] static extern int XConvertSelection(nint d, nuint sel, nuint target, nuint prop, nuint requestor, nuint time);
    [DllImport(X)] static extern int XSelectInput(nint d, nuint w, nint mask);
    [DllImport(X)] static extern int XSendEvent(nint d, nuint w, int propagate, nint mask, byte* ev);
    [DllImport(X)] static extern int XPending(nint d);
    [DllImport(X)] static extern int XNextEvent(nint d, byte* ev);
    [DllImport(X)] static extern int XFlush(nint d);
    [DllImport(X)] static extern int XFree(void* p);
    [DllImport(X)] static extern nint XESetWireToEvent(nint d, int number, nint proc);

    static nint _own; static nuint _win, _prop, _selection, _incr; static readonly Dictionary<string, nuint> Atoms = new(); static readonly ConcurrentDictionary<nuint, string> Names = new();
    static readonly BlockingCollection<Action> Work = new(); static bool _failed; static delegate* unmanaged[Cdecl]<nint, byte*, byte*, int> _next; static nuint _enter, _position, _leave, _drop;
    static readonly Dictionary<nuint, Window> Windows = new();

    /// <summary>Pencereyi bırakma hedefi yapar; yalnızca UI iş parçacığından.</summary>
    public static void Attach(Window w)
    {
        if (!OperatingSystem.IsLinux() || _failed || w.TryGetPlatformHandle() is not { Handle: var h, HandleDescriptor: "XID" }) return;
        try
        {
            if (_own == 0) Start(w); if (_own == 0) return; var id = (nuint)h; Windows[id] = w; w.Closed += (_, _) => Windows.Remove(id);
            Work.Add(() => { nint v = 5; XChangeProperty(_own, id, Atoms["XdndAware"], 4 /*ATOM*/, 32, 0, &v, 1); XFlush(_own); });
        }
        catch (Exception e) { _failed = true; Log.Write($"sürükle-bırak açılamadı: {e.Message}"); }
    }

    static void Start(Window w)
    {
        // Avalonia'nın X bağlantısı dışarı açılmıyor: X11Window._x11.Display
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic; var impl = typeof(TopLevel).GetProperty("PlatformImpl", all)?.GetValue(w); var info = impl?.GetType().GetField("_x11", all)?.GetValue(impl);
        if (info?.GetType().GetProperty("Display", all)?.GetValue(info) is not nint display || display == 0) throw new InvalidOperationException("X11 bağlantısı bulunamadı");
        var d = XOpenDisplay(null); if (d == 0) throw new InvalidOperationException("XOpenDisplay");
        foreach (var n in new[] { "XdndAware", "XdndEnter", "XdndPosition", "XdndStatus", "XdndLeave", "XdndDrop", "XdndFinished", "XdndTypeList", "XdndSelection", "XdndActionCopy", "INCR", "OPENEMU_DND" }) Atoms[n] = XInternAtom(d, n, 0);
        (_enter, _position, _leave, _drop, _selection, _incr, _prop) = (Atoms["XdndEnter"], Atoms["XdndPosition"], Atoms["XdndLeave"], Atoms["XdndDrop"], Atoms["XdndSelection"], Atoms["INCR"], Atoms["OPENEMU_DND"]);
        _win = XCreateSimpleWindow(d, XDefaultRootWindow(d), -10, -10, 1, 1, 0, 0, 0); XSelectInput(d, _win, 1 << 22 /*PropertyChange*/); XFlush(d); _own = d;
        new Thread(() => { foreach (var a in Work.GetConsumingEnumerable()) try { a(); } catch (Exception e) { Log.Write($"sürükle-bırak: {e.Message}"); } }) { IsBackground = true, Name = "Xdnd" }.Start();
        new Thread(() => { foreach (var (type, to, m) in Inbox.GetConsumingEnumerable()) Dispatcher.UIThread.Post(() => { try { Handle(type, to, m); } catch (Exception e) { Log.Write($"sürükle-bırak: {e}"); } }, DispatcherPriority.Input); }) { IsBackground = true, Name = "Xdnd in" }.Start();
        _next = (delegate* unmanaged[Cdecl]<nint, byte*, byte*, int>)XESetWireToEvent(display, ClientMessage, (nint)(delegate* unmanaged[Cdecl]<nint, byte*, byte*, int>)&OnWire);
    }

    static readonly BlockingCollection<(nuint, nuint, (nint, nint, nint, nint, nint))> Inbox = new();
    /// <summary>
    /// Sunucudan gelen her ClientMessage buradan geçer. X kilidi tutulurken çağrılır: burada Dispatcher.Post bile kullanılamaz (Avalonia o sırada
    /// XPending ile aynı kilidi ister ve arayüz donar). İleti yalnızca kopyalanır, arayüze ayrı bir iş parçacığı taşır.
    /// </summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static int OnWire(nint display, byte* ev, byte* wire)
    {
        var r = _next(display, ev, wire); if (r == 0) return 0; var type = *(nuint*)(ev + 40); if (type != _enter && type != _position && type != _leave && type != _drop) return r;
        var to = *(nuint*)(ev + 32); var l = (nint*)(ev + 56); var m = (l[0], l[1], l[2], l[3], l[4]); Inbox.Add((type, to, m)); return 0;
    }

    // ---- X iş parçacığı ----
    static string NameOf(nuint a) => Names.GetOrAdd(a, k => { var p = XGetAtomName(_own, k); var s = Marshal.PtrToStringUTF8(p) ?? ""; XFree((void*)p); return s; });
    static nuint[] AtomList(nuint w, nuint prop) { nuint t, n, left; int f; byte* p = null; if (XGetWindowProperty(_own, w, prop, 0, 1024, 0, 0, &t, &f, &n, &left, &p) != 0 || p == null) return Array.Empty<nuint>(); var r = f == 32 ? new Span<nuint>(p, (int)n).ToArray() : Array.Empty<nuint>(); XFree(p); return r; }
    static void Reply(Drag g, string type, bool ok) => Work.Add(() =>
    {
        var ev = stackalloc byte[192]; new Span<byte>(ev, 192).Clear(); *(int*)ev = ClientMessage; *(nuint*)(ev + 32) = g.Source; *(nuint*)(ev + 40) = Atoms[type]; *(int*)(ev + 48) = 32; var l = (nuint*)(ev + 56); l[0] = g.Target; var copy = Atoms["XdndActionCopy"];
        if (type == "XdndStatus") { l[1] = ok ? 3u : 2u; l[4] = ok ? copy : 0; } else { l[1] = ok ? 1u : 0u; l[2] = ok ? copy : 0; }
        XSendEvent(_own, g.Source, 0, 0, ev); XFlush(_own);
    });

    static Task<byte[]?> Ask(string type, nuint time) { var t = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously); Work.Add(() => { byte[]? b = null; try { b = Convert(type, time); } finally { t.TrySetResult(b); } }); return t.Task; }
    static byte[]? Convert(string type, nuint time)
    {
        var target = XInternAtom(_own, type, 0); XDeleteProperty(_own, _win, _prop); while (Next(0, e => true)) { } XConvertSelection(_own, _selection, target, _prop, _win, time); XFlush(_own); nuint got = 0;
        if (!Next(3000, e => { if (*(int*)e != SelectionNotify || *(nuint*)(e + 48) != target) return false; got = *(nuint*)(e + 56); return true; }) || got == 0) return null;
        var (kind, data) = Read(); if (kind != _incr) return data;
        using var all = new MemoryStream(); // büyük veri parça parça gelir
        while (Next(3000, e => *(int*)e == PropertyNotify && *(nuint*)(e + 40) == _prop && *(int*)(e + 56) == 0)) { var (_, part) = Read(); if (part is not { Length: > 0 }) return all.ToArray(); all.Write(part); if (all.Length > 64 << 20) return null; }
        return null;
    }
    delegate bool Want(byte* e);
    static bool Next(int ms, Want want)
    {
        var ev = stackalloc byte[192]; var end = Environment.TickCount64 + ms;
        while (true) { while (XPending(_own) > 0) { XNextEvent(_own, ev); if (want(ev)) return true; } if (Environment.TickCount64 >= end) return false; Thread.Sleep(2); }
    }
    static (nuint Type, byte[]? Data) Read()
    {
        nuint t = 0, n = 0, left = 0; int f = 0; byte* p = null; if (XGetWindowProperty(_own, _win, _prop, 0, 32 << 20, 1, 0, &t, &f, &n, &left, &p) != 0) return (0, null);
        var b = p == null ? null : new Span<byte>(p, (int)n * (f == 32 ? 8 : f / 8)).ToArray(); if (p != null) XFree(p); XFlush(_own); return (t, b);
    }
}

static partial class Xdnd
{
    // ---- UI iş parçacığı ----
    sealed class Drag { public nuint Source, Target; public Window W = null!; public List<string> Types = new(); public bool Known; public Task<DataTransfer?>? Data; public DataTransfer? Ready; public PixelPoint At; public Interactive? Over; public DragDropEffects Effect; public nuint Time; public bool Done; }
    static Drag? _drag;

    static void Handle(nuint type, nuint to, (nint, nint, nint, nint, nint) l)
    {
        var src = (nuint)l.Item1;
        if (type == _enter)
        {
            if (_drag is { } old) Leave(old); if (!Windows.TryGetValue(to, out var w)) return; var d = _drag = new Drag { Source = src, Target = to, W = w }; var more = (l.Item2 & 1) != 0; var three = new[] { (nuint)l.Item3, (nuint)l.Item4, (nuint)l.Item5 };
            Work.Add(() => { var atoms = more ? AtomList(src, Atoms["XdndTypeList"]) : three.Where(a => a != 0).ToArray(); var names = atoms.Select(NameOf).ToList(); Dispatcher.UIThread.Post(() => { d.Types = names; d.Known = true; if (d.Time != 0) Fetch(d); }, DispatcherPriority.Input); });
            return;
        }
        if (_drag is not { } g || g.Source != src) return;
        if (type == _leave) { Leave(g); _drag = null; }
        else if (type == _position)
        {
            g.At = new((short)(l.Item3 >> 16 & 0xFFFF), (short)(l.Item3 & 0xFFFF)); g.Time = (nuint)l.Item4; if (g.Known) Fetch(g); if (g.Ready is not null) Move(g);
            // Veri gelene kadar: türler uygunsa kabul edilir, sonraki konum iletisinde kesinleşir.
            Reply(g, "XdndStatus", g.Ready is not null ? g.Effect != DragDropEffects.None : !g.Known || Wanted(g.Types).Any());
        }
        else { if (l.Item3 != 0) g.Time = (nuint)l.Item3; _drag = null; _ = Finish(g); }
    }

    static IEnumerable<string> Wanted(List<string> types) => new[] { "text/uri-list", "text/x-moz-url", "text/html" }.Where(types.Contains).Concat(types.Where(t => t.StartsWith("image/")).Take(1));
    static void Fetch(Drag g) { if (g.Data is not null) return; g.Data = Load(g); g.Data.ContinueWith(t => Dispatcher.UIThread.Post(() => { if (t.IsCompletedSuccessfully && t.Result is { } d) { g.Ready = d; if (_drag == g) Move(g); } }, DispatcherPriority.Input)); }

    static async Task<DataTransfer?> Load(Drag g)
    {
        var raw = new Dictionary<string, byte[]>(); var files = new List<string>(); var time = g.Time;
        foreach (var t in Wanted(g.Types))
        {
            if (t.StartsWith("image/") && raw.Count > 0) break; // tarayıcı adresini de verdi: büyük resmi aktarmaya gerek yok
            if (await Ask(t, time) is not { Length: > 0 } b) continue; if (t != "text/uri-list") { raw[t] = b; continue; }
            foreach (var s in Covers.Text(b).Split('\n', '\r').Where(s => s.Length > 0 && s[0] != '#')) if (Uri.TryCreate(s.Trim(), UriKind.Absolute, out var u) && u.IsFile) files.Add(u.LocalPath); if (files.Count > 0) break; raw[t] = b;
        }
        return await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var d = new DataTransfer(); var sp = g.W.StorageProvider;
            foreach (var f in files) { IStorageItem? i = Directory.Exists(f) ? await sp.TryGetFolderFromPathAsync(f) : await sp.TryGetFileFromPathAsync(f); if (i is not null) d.Add(DataTransferItem.CreateFile(i)); }
            foreach (var (t, b) in raw) d.Add(DataTransferItem.Create(DataFormat.CreateBytesPlatformFormat(t), b)); return d.Items.Count > 0 ? d : null;
        });
    }

    static KeyModifiers Keys => KeyModifiers.None;
    static DragDropEffects Raise(RoutedEvent<DragEventArgs> ev, Interactive to, Drag g) { var p = to is Visual v ? g.W.TranslatePoint(g.W.PointToClient(g.At), v) ?? default : default; var e = new DragEventArgs(ev, g.Ready!, to, p, Keys) { DragEffects = DragDropEffects.Copy }; to.RaiseEvent(e); return e.DragEffects; }
    static void Move(Drag g)
    {
        if (g.Done) return; var hit = g.W.InputHitTest(g.W.PointToClient(g.At)) as Visual; var to = hit?.GetSelfAndVisualAncestors().OfType<Interactive>().FirstOrDefault(DragDrop.GetAllowDrop); // DragDropDevice ile aynı kural
        if (!ReferenceEquals(to, g.Over)) { if (g.Over is { } o) Raise(DragDrop.DragLeaveEvent, o, g); g.Over = to; if (to is not null) Raise(DragDrop.DragEnterEvent, to, g); }
        g.Effect = to is null ? DragDropEffects.None : Raise(DragDrop.DragOverEvent, to, g);
    }
    static void Leave(Drag g) { if (g.Over is { } o && g.Ready is not null) Raise(DragDrop.DragLeaveEvent, o, g); g.Over = null; g.Done = true; }
    static async Task Finish(Drag g)
    {
        var ok = false;
        try
        {
            for (var i = 0; i < 40 && !g.Known; i++) await Task.Delay(25); Fetch(g); await Task.WhenAny(g.Data!, Task.Delay(8000)); if (g.Data!.IsCompletedSuccessfully) g.Ready ??= g.Data.Result;
            if (g.Ready is not null) { Move(g); if (g.Over is { } o && g.Effect != DragDropEffects.None) { g.W.Activate(); Raise(DragDrop.DropEvent, o, g); ok = true; } else if (g.Over is { } x) Raise(DragDrop.DragLeaveEvent, x, g); }
        }
        catch (Exception e) { Log.Write($"bırakma: {e}"); }
        g.Done = true; Reply(g, "XdndFinished", ok);
    }
}
