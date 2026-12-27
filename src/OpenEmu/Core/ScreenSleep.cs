using Tmds.DBus.Protocol;

namespace OpenEmu.Core;

/// <summary>
/// Oyun oynanırken ekranın kararmasını önler (OEGameDocument.disableOSSleep). Linux'ta masaüstünün org.freedesktop.ScreenSaver hizmetiyle yapılır;
/// Windows'ta bunu çekirdek süreci yapar. Uygulama kapanınca ya da çökünce engel kendiliğinden kalkar.
/// </summary>
public static class ScreenSleep
{
    const string Service = "org.freedesktop.ScreenSaver", ObjPath = "/org/freedesktop/ScreenSaver";
    static bool _want, _failed; static Task _work = Task.CompletedTask; static Connection? _bus; static uint? _cookie;

    /// <summary>Durum değişmediyse hiçbir şey yapmaz; tek iş parçacığından çağrılır.</summary>
    public static void Playing(bool on)
    {
        if (!OperatingSystem.IsLinux() || on == _want || _failed) return; _want = on;
        _work = _work.ContinueWith(_ => Apply(on), TaskScheduler.Default).Unwrap();
    }

    static async Task Apply(bool on)
    {
        try
        {
            if (on)
            {
                if (_cookie is not null) return; if (_bus is null) { var b = new Connection(Address.Session ?? throw new InvalidOperationException("oturum veri yolu yok")); await b.ConnectAsync(); _bus = b; }
                _cookie = await _bus.CallMethodAsync(Inhibit(_bus), static (Message m, object? _) => m.GetBodyReader().ReadUInt32()).WaitAsync(TimeSpan.FromSeconds(5));
            }
            else if (_cookie is { } c && _bus is not null) { _cookie = null; await _bus.CallMethodAsync(UnInhibit(_bus, c)).WaitAsync(TimeSpan.FromSeconds(5)); }
        }
        catch (Exception e) { _failed = true; Log.Write($"ekran uykusu engellenemedi: {e.Message}"); }
    }

    static MessageBuffer Inhibit(Connection bus)
    {
        using var w = bus.GetMessageWriter(); w.WriteMethodCallHeader(destination: Service, path: ObjPath, @interface: Service, member: "Inhibit", signature: "ss"); w.WriteString("OpenEmu"); w.WriteString("Playing a game"); return w.CreateMessage();
    }
    static MessageBuffer UnInhibit(Connection bus, uint cookie)
    {
        using var w = bus.GetMessageWriter(); w.WriteMethodCallHeader(destination: Service, path: ObjPath, @interface: Service, member: "UnInhibit", signature: "u"); w.WriteUInt32(cookie); return w.CreateMessage();
    }
}