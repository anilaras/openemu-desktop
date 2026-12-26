using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using OpenEmu.Core;

namespace OpenEmu.UI;

/// <summary>
/// Yeni sürüm haberi (orijinaldeki Sparkle karşılığı). GitHub'daki son sürümün numarasına bakılır; indirme ve kurma kullanıcıya bırakılır.
/// </summary>
public static class Updates
{
    const string Api = "https://api.github.com/repos/anilaras/openemu-desktop/releases/latest", Page = "https://github.com/anilaras/openemu-desktop/releases/latest", Setup = Page + "/download/OpenEmu-Setup.exe";
    static readonly TimeSpan Every = TimeSpan.FromDays(1);
    sealed record Release(Version Version, string Url);

    public static Version Current { get; } = Trim(typeof(Updates).Assembly.GetName().Version ?? new(0, 0, 0));
    static Version Trim(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));
    public static bool Automatic { get => Settings.Get("checkForUpdates", true); set => Settings.Set("checkForUpdates", value); }
    /// <summary>Kurulum dosyasıyla mı kuruldu? Öyleyse yenisi doğrudan indirilir; zip ve Linux'ta sürüm sayfası açılır.</summary>
    static bool ByInstaller => OperatingSystem.IsWindows() && Directory.EnumerateFiles(AppContext.BaseDirectory, "unins*.exe").Any();

    static async Task<Release?> Fetch()
    {
        // Otomatik testte sunucu yerine dosyadan okunur.
        var fake = Dev.Active ? Environment.GetEnvironmentVariable("OPENEMU_UPDATE_JSON") : null;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20)); using var d = JsonDocument.Parse(fake is not null ? await File.ReadAllTextAsync(fake) : await Net.Http.GetStringAsync(Api, limit.Token));
        var url = d.RootElement.TryGetProperty("html_url", out var u) ? u.GetString() : null;
        return Version.TryParse(d.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v'), out var v) ? new(Trim(v), url is not null && url.StartsWith("https://github.com/") ? url : Page) : null;
    }

    /// <summary>Uygulama açıkken günde bir kez sessizce bakar; oyun oynanırken ya da başka pencere açıkken bekler.</summary>
    public static async Task Watch()
    {
        await Task.Delay(TimeSpan.FromSeconds(4));
        for (; ; await Task.Delay(TimeSpan.FromMinutes(1)))
        {
            if (!Automatic || !Idle || DateTime.UtcNow - Settings.Get("updateChecked", DateTime.MinValue) is { } age && age >= TimeSpan.Zero && age < Every) continue;
            try
            {
                var r = await Fetch(); Settings.Set("updateChecked", DateTime.UtcNow);
                if (r is not null && r.Version > Current && Settings.Get("updateSkipped", "") != r.Version.ToString() && Idle) await Offer(r);
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or IOException or InvalidOperationException)
            {
                Log.Write($"güncelleme denetimi: {e.Message}"); await Task.Delay(TimeSpan.FromHours(1)); // çevrimdışı olabilir
            }
        }
    }
    static bool Idle => App.MainWin is { Busy: false, IsVisible: true } && Games.Current is null && !Importer.Active && (Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Windows.Count == 1;

    /// <summary>Menüdeki "Check for Updates…".</summary>
    public static async Task Check()
    {
        try
        {
            var r = await Fetch(); Settings.Set("updateChecked", DateTime.UtcNow);
            if (r is not null && r.Version > Current) await Offer(r); else await Alert.Info_(L.T("Up To Date"), L.F("Up To Date Info", Current), App.MainWin);
        }
        catch (Exception e) { Log.Write($"güncelleme denetimi: {e.Message}"); await Alert.Info_(L.T("Update Check Failed"), e.Message, App.MainWin); }
    }

    static async Task Offer(Release r)
    {
        var a = new Alert { Message = L.F("Update Available", r.Version), Info = L.F(ByInstaller ? "Update Available Info" : "Update Available Info Page", Current), Ok = L.T("Download"), Other = L.T("Skip This Version"), Cancel = L.T("Later") };
        switch (await a.Ask(App.MainWin)) { case 1: App.OpenUrl(ByInstaller ? Setup : r.Url); break; case 2: Settings.Set("updateSkipped", r.Version.ToString()); break; }
    }
}
