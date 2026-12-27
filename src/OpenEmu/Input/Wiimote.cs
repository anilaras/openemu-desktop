using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using OpenEmu.Core;

namespace OpenEmu.Input;

/// <summary>
/// Wii Remote / Wii U Pro Controller eşleştirme (OEDeviceManager.startWiimoteSearch). Windows'ta Bluetooth araması yapılıp bulunan
/// kumandanın HID hizmeti açılır (PIN gerekmez); Linux'ta BlueZ'in <c>bluetoothctl</c> aracı kullanılır, PIN'i BlueZ'in wiimote eklentisi verir.
/// Eşleşen kumandayı SDL'nin Wii sürücüsü oyun kolu olarak tanır.
/// </summary>
public static unsafe class Wiimote
{
    static bool IsWii(string name) => name.StartsWith("Nintendo RVL-", StringComparison.OrdinalIgnoreCase);

    // ---- Windows ----
    [StructLayout(LayoutKind.Sequential)] struct Radio { public int Size; }
    [StructLayout(LayoutKind.Sequential)] struct Search { public int Size, Authenticated, Remembered, Unknown, Connected, Inquiry; public byte Timeout; public nint Radio; }
    [StructLayout(LayoutKind.Sequential)] struct Device { public int Size; public ulong Address; public uint Class; public int Connected, Remembered, Authenticated; public fixed ushort Seen[8], Used[8]; public fixed char Name[248]; }
    [DllImport("BluetoothAPIs.dll")] static extern nint BluetoothFindFirstRadio(Radio* p, nint* radio);
    [DllImport("BluetoothAPIs.dll")] static extern int BluetoothFindRadioClose(nint h);
    [DllImport("BluetoothAPIs.dll")] static extern nint BluetoothFindFirstDevice(Search* s, Device* d);
    [DllImport("BluetoothAPIs.dll")] static extern int BluetoothFindNextDevice(nint h, Device* d);
    [DllImport("BluetoothAPIs.dll")] static extern int BluetoothFindDeviceClose(nint h);
    [DllImport("BluetoothAPIs.dll")] static extern uint BluetoothSetServiceState(nint radio, Device* d, Guid* service, uint flags);
    [DllImport("BluetoothAPIs.dll")] static extern uint BluetoothRemoveDevice(ulong* address);
    [DllImport("kernel32.dll")] static extern int CloseHandle(nint h);
    static readonly Guid Hid = new("00001124-0000-1000-8000-00805F9B34FB");

    static nint OpenRadio() { var p = new Radio { Size = sizeof(Radio) }; nint r = 0; var f = BluetoothFindFirstRadio(&p, &r); if (f != 0) BluetoothFindRadioClose(f); return r; }

    /// <summary>Çalışan bir Bluetooth bağdaştırıcısı var mı?</summary>
    public static bool BluetoothOn()
    {
        try
        {
            if (OperatingSystem.IsWindows()) { var r = OpenRadio(); if (r == 0) return false; CloseHandle(r); return true; }
            return Ctl(5, "show")?.Contains("Powered: yes") == true;
        }
        catch (Exception e) { Log.Write($"bluetooth: {e.Message}"); return false; }
    }

    /// <summary>Yaklaşık 10–15 saniye arar; bağlanan kumanda sayısını verir. Arka planda çağrılmalı.</summary>
    public static int Pair(CancellationToken ct) => OperatingSystem.IsWindows() ? PairWindows(ct) : PairLinux(ct);

    static int PairWindows(CancellationToken ct)
    {
        var radio = OpenRadio(); if (radio == 0) return 0; var n = 0;
        try
        {
            for (var round = 0; round < 2 && n == 0 && !ct.IsCancellationRequested; round++)
            {
                var s = new Search { Size = sizeof(Search), Authenticated = 1, Remembered = 1, Unknown = 1, Connected = 1, Inquiry = 1, Timeout = 5 /* × 1,28 sn */, Radio = radio }; var d = new Device { Size = sizeof(Device) };
                var h = BluetoothFindFirstDevice(&s, &d); if (h == 0) continue;
                do
                {
                    var name = new string(d.Name); if (!IsWii(name) || d.Connected != 0) continue;
                    // Daha önce eklenip kopmuş kayıt yeniden bağlanmayı engeller.
                    if (d.Remembered != 0) { var a = d.Address; BluetoothRemoveDevice(&a); }
                    var hid = Hid; var r = BluetoothSetServiceState(radio, &d, &hid, 1); Log.Write($"wiimote: {name} → {r}"); if (r == 0) n++;
                } while (BluetoothFindNextDevice(h, &d) != 0 && !ct.IsCancellationRequested);
                BluetoothFindDeviceClose(h);
            }
        }
        finally { CloseHandle(radio); }
        return n;
    }

    static int PairLinux(CancellationToken ct)
    {
        Ctl(16, "--timeout", "12", "scan", "on"); var n = 0;
        foreach (Match m in Regex.Matches(Ctl(5, "devices") ?? "", @"^Device ([0-9A-F:]{17}) (.+)$", RegexOptions.Multiline))
        {
            if (ct.IsCancellationRequested) break; var mac = m.Groups[1].Value; var name = m.Groups[2].Value.Trim(); if (!IsWii(name) || Ctl(5, "info", mac)?.Contains("Connected: yes") == true) continue;
            Ctl(15, "pair", mac); Ctl(5, "trust", mac); var o = Ctl(15, "connect", mac) ?? ""; var ok = o.Contains("successful") || Ctl(5, "info", mac)?.Contains("Connected: yes") == true; Log.Write($"wiimote: {name} → {(ok ? "bağlandı" : o.Trim())}"); if (ok) n++;
        }
        return n;
    }
    static string? Ctl(int seconds, params string[] args)
    {
        try
        {
            var i = new ProcessStartInfo("bluetoothctl") { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false }; foreach (var a in args) i.ArgumentList.Add(a); using var p = Process.Start(i)!; p.StandardInput.Close(); _ = p.StandardError.ReadToEndAsync(); var o = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(seconds * 1000)) { p.Kill(); return o.Wait(500) ? o.Result : null; } return o.Result;
        }
        catch (System.ComponentModel.Win32Exception) { return null; } // bluetoothctl kurulu değil
    }
}
