using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using OpenEmu.Core;

namespace OpenEmu.UI;

/// <summary>
/// Windows'un kendi paylaşma penceresi (Windows.ApplicationModel.DataTransfer). Uygulama iki platform için tek derlendiğinden WinRT
/// kitaplıkları eklenmez; gereken birkaç arayüz, yöntem sırasıyla (vtable) doğrudan çağrılır. Sıralar Windows.*.winmd dosyalarından alınmıştır.
/// </summary>
static unsafe partial class WinShare
{
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(nint name, Guid* iid, nint* factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int length, nint* h);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(nint h);

    static nint Factory(string name, string iid) { nint h = 0, f = 0; var g = new Guid(iid); WindowsCreateString(name, name.Length, &h); var r = RoGetActivationFactory(h, &g, &f); WindowsDeleteString(h); Marshal.ThrowExceptionForHR(r); return f; }
    static nint Slot(nint o, int n) => (*(nint**)o)[n];
    static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);

    static nint _manager, _picture, _title; static nint* _handler;

    /// <summary>StorageFile.GetFileFromPathAsync</summary>
    static nint Open(string file)
    {
        var f = Factory("Windows.Storage.StorageFile", "5984c710-daf2-43c8-8bb4-a4d3eacfd03f"); nint path = 0, op = 0; WindowsCreateString(file, file.Length, &path);
        try { Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(f, 6))(f, path, &op)); return op; } finally { WindowsDeleteString(path); Marshal.Release(f); }
    }
    static bool Pending(nint op) { var iid = new Guid("00000036-0000-0000-c000-000000000046"); Check(Marshal.QueryInterface(op, in iid, out var info)); var s = 0; ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(info, 7))(info, &s); Marshal.Release(info); return s == 0; }

    static void Present(nint window, nint op, string title)
    {
        nint file = 0; try { Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(op, 8))(op, &file)); } finally { Marshal.Release(op); } // GetResults
        var refs = Factory("Windows.Storage.Streams.RandomAccessStreamReference", "857309dc-3fbf-4e7d-986f-ef3b1a07a964"); nint picture = 0;
        try { Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(refs, 6))(refs, file, &picture)); } finally { Marshal.Release(refs); Marshal.Release(file); } // CreateFromFile
        if (_picture != 0) Marshal.Release(_picture); _picture = picture; if (_title != 0) WindowsDeleteString(_title); nint t = 0; WindowsCreateString(title, title.Length, &t); _title = t;

        var interop = Factory("Windows.ApplicationModel.DataTransfer.DataTransferManager", "3a3dcd6c-3eab-43dc-bcde-45671ce800c8"); // IDataTransferManagerInterop
        try
        {
            if (_manager == 0)
            {
                var iid = new Guid("a5caee9b-8708-49d1-8d36-67d25a8da00c"); nint m = 0; Check(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)Slot(interop, 3))(interop, window, &iid, &m)); long token;
                Check(((delegate* unmanaged[Stdcall]<nint, nint, long*, int>)Slot(m, 6))(m, Handler(), &token)); _manager = m; // add_DataRequested
            }
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(interop, 4))(interop, window)); // ShowShareUIForWindow
        }
        finally { Marshal.Release(interop); }
    }

    // ---- TypedEventHandler<DataTransferManager, DataRequestedEventArgs>; uygulama boyunca yaşar ----
    static nint Handler()
    {
        if (_handler == null)
        {
            var v = (nint*)NativeMemory.Alloc(4, (nuint)sizeof(nint)); v[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&Query; v[1] = v[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Ref; v[3] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, nint, int>)&Requested;
            _handler = (nint*)NativeMemory.Alloc((nuint)sizeof(nint)); *_handler = (nint)v;
        }
        return (nint)_handler;
    }
    static readonly Guid Unknown = new("00000000-0000-0000-c000-000000000046"), Agile = new("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), HandlerId = new("ec6f9cc8-46d0-5e0e-b4d2-7d7773ae37a0");
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })] static int Query(nint self, Guid* iid, nint* o) { if (*iid == Unknown || *iid == Agile || *iid == HandlerId) { *o = self; return 0; } *o = 0; return unchecked((int)0x80004002); }
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })] static uint Ref(nint self) => 1;
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int Requested(nint self, nint sender, nint args)
    {
        nint request = 0, data = 0, props = 0;
        try
        {
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(args, 6))(args, &request)); Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(request, 6))(request, &data)); Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(data, 7))(data, &props));
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(props, 7))(props, _title)); Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(data, 21))(data, _picture)); return 0; // Title, SetBitmap
        }
        catch (Exception e) { Log.Write($"paylaşılan veri: {e.Message}"); return e.HResult; }
        finally { foreach (var p in new[] { props, data, request }) if (p != 0) Marshal.Release(p); }
    }
}

static partial class WinShare
{
    /// <summary>Resmi paylaşma penceresinde açar; olmazsa false.</summary>
    public static async Task<bool> Show(nint window, string file, string title)
    {
        try { var op = Open(file); for (var i = 0; i < 200 && Pending(op); i++) await Task.Delay(10); Present(window, op, title); return true; }
        catch (Exception e) { Log.Write($"paylaş: {e.Message}"); return false; }
    }
}
