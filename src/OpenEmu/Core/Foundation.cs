using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia.Platform;

namespace OpenEmu.Core;

/// <summary>Uygulama klasörleri. OPENEMU_HOME ile taşınabilir / test amaçlı ayrı bir kök verilebilir.</summary>
public static class Paths
{
    public static string Home { get; } = Resolve();
    public static string Cores => Ensure(Path.Combine(Home, "Cores"));
    public static string Bios => Ensure(Path.Combine(Home, "BIOS"));
    public static string DefaultLibrary => Path.Combine(Home, "Game Library");

    static string Resolve()
    {
        var env = Environment.GetEnvironmentVariable("OPENEMU_HOME");
        var dir = !string.IsNullOrWhiteSpace(env)
            ? Path.GetFullPath(env)
            : OperatingSystem.IsWindows()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpenEmu")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "openemu");
        return Ensure(dir);
    }

    public static string Ensure(string dir) { Directory.CreateDirectory(dir); return dir; }

    public static string SafeName(string name)
    {
        var bad = "<>:\"/\\|?*".ToCharArray();
        var sb = new StringBuilder(name.Length);
        foreach (var c in name) sb.Append(c < 32 || Array.IndexOf(bad, c) >= 0 ? '-' : c);
        var s = sb.ToString().Trim().TrimEnd('.');
        return s.Length == 0 ? "Untitled" : s.Length > 120 ? s[..120] : s;
    }

    /// <summary>Var olan bir dosya/klasörle çakışmayan yol üretir.</summary>
    public static string Unique(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path)!; var stem = Path.GetFileNameWithoutExtension(path); var ext = Path.GetExtension(path);
        for (var i = 2; ; i++)
        {
            var p = Path.Combine(dir, $"{stem} {i}{ext}");
            if (!File.Exists(p) && !Directory.Exists(p)) return p;
        }
    }
}

public static class Log
{
    static readonly object Gate = new();
    static readonly string File = Path.Combine(Paths.Home, "openemu.log");
    static Log() { try { if (new FileInfo(File) is { Exists: true, Length: > 2_000_000 }) System.IO.File.Delete(File); } catch { } }
    /// <summary>Yardımcı süreçte satırlar dosyaya değil arayüz sürecine gönderilir; dosyaya yalnızca o yazar.</summary>
    public static Action<string>? Sink;
    public static void Write(string msg)
    {
        if (Sink is { } sink) { sink(msg); return; }
        var line = $"{DateTime.Now:HH:mm:ss.fff} {msg}";
        lock (Gate) { try { System.IO.File.AppendAllText(File, line + Environment.NewLine); } catch { } }
        Console.Error.WriteLine(line);
    }
}

/// <summary>Kalıcı ayarlar (macOS'taki UserDefaults karşılığı); anahtar adları orijinaliyle aynıdır.</summary>
public static class Settings
{
    static readonly string FilePath = Path.Combine(Paths.Home, "settings.json");
    static readonly object Gate = new();
    static readonly JsonObject Data = Load();
    public static event Action<string>? Changed;

    static JsonObject Load()
    {
        try { if (File.Exists(FilePath)) return JsonNode.Parse(File.ReadAllText(FilePath)) as JsonObject ?? new(); }
        catch (Exception e) { Log.Write($"settings: {e.Message}"); }
        return new();
    }

    public static T Get<T>(string key, T fallback)
    {
        lock (Gate)
        {
            if (Data[key] is not { } n) return fallback;
            try { return n.Deserialize<T>() ?? fallback; } catch { return fallback; }
        }
    }

    public static void Set<T>(string key, T value)
    {
        lock (Gate)
        {
            Data[key] = JsonSerializer.SerializeToNode(value);
            Save();
        }
        Changed?.Invoke(key);
    }

    public static void Remove(string key) { lock (Gate) { Data.Remove(key); Save(); } Changed?.Invoke(key); }

    public static void RemoveWhere(Func<string, bool> match)
    {
        List<string> gone; lock (Gate) { gone = Data.Select(p => p.Key).Where(match).ToList(); foreach (var k in gone) Data.Remove(k); if (gone.Count > 0) Save(); }
        foreach (var k in gone) Changed?.Invoke(k);
    }

    static void Save()
    {
        for (var n = 1; ; n++)
            try
            {
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, Data.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                File.Move(tmp, FilePath, true); return;
            }
            // Virüs tarayıcısı ya da yedekleme programı dosyayı kısa süre açık tutabilir.
            catch (Exception e) when (n < 6 && (e is IOException || e is UnauthorizedAccessException)) { Thread.Sleep(15 * n); }
            catch (Exception e) { Log.Write($"settings: {e.Message}"); return; }
    }

    // Orijinal varsayılanlar (AppDelegate.swift)
    public static bool CopyToLibrary { get => Get("copyToLibrary", true); set => Set("copyToLibrary", value); }
    public static bool AutoInfo { get => Get("automaticallyGetInfo", true); set => Set("automaticallyGetInfo", value); }
    public static double Volume { get => Get("volume", 0.5); set => Set("volume", value); }
    public static bool ForcePopout { get => Get("forcePopout", true); set => Set("forcePopout", value); }
    public static bool FullScreen { get => Get("fullScreen", false); set => Set("fullScreen", value); }
    public static bool IntegerScale { get => Get("OEPopoutGameWindowIntegerScalingOnly", true); set => Set("OEPopoutGameWindowIntegerScalingOnly", value); }
    public static bool OnTop { get => Get("OEPopoutGameWindowAlwaysOnTop", false); set => Set("OEPopoutGameWindowAlwaysOnTop", value); }
    public static bool BackgroundPause { get => Get("backgroundPause", true); set => Set("backgroundPause", value); }
    public static bool BackgroundControllers { get => Get("backgroundControllerPlay", true); set => Set("backgroundControllerPlay", value); }
    public static string Shader { get => Get("videoShader", "Pixellate"); set => Set("videoShader", value); }
    /// <summary>false: oyunlar dosya adıyla gösterilir ("Show ROM Names").</summary>
    public static bool ShowTitles { get => Get("displayGameTitle", true); set => Set("displayGameTitle", value); }

    // "Secrets" sayfasındaki ayarlar (PrefDebugController.swift)
    public static bool Debug { get => Get("debug", false); set => Set("debug", value); }
    public static bool ManualSystems => Get("OEImportManualSystems", false);
    public static bool ShowAutoSaves => Get("OEDBSavedGamesMediaShowsAutoSaves", true);
    public static bool ShowQuickSaves => Get("OEDBSavedGamesMediaShowsQuickSaves", true);
    public static bool ShowNotifications => Get("OEShowNotifications", true);
    public static bool QuickSlots => Get("UseQuickSaveSlots", false);
    public static bool QuickInMenu => Get("HUDBarShowQuicksaveState", false);
    public static bool AutoInMenu => Get("HUDBarShowAutosaveState", false);
    public static bool AudioInMenu => Get("HUDBarShowAudioOutput", false);
    public static bool NativeShots => Get("takeNativeScreenshots", false);
    public static bool RawAspectShots => Get("disableScreenshotAspectRatioCorrection", false);
    public static bool ScaleInPixels => Get("OEPopoutGameWindowTreatScaleFactorAsPixels", false);
    public static bool DarkHud => Get("OEHUDBarAppearance", 0) == 1;
    public static bool RollOver => Get("controlsButtonHighlightRollsOver", false);
    public static double AdcThreshold => Math.Clamp(Get("OESystemResponderADCThreshold", 0.5), 0.01, 0.99);
}

/// <summary>Uygulama içine gömülü varlıklara erişim.</summary>
public static class Res
{
    static readonly Uri Base = new("avares://OpenEmu/Assets/");
    static Uri U(string p) => new(Base, string.Join('/', p.Split('/').Select(Uri.EscapeDataString)));
    public static bool Exists(string p) => AssetLoader.Exists(U(p));
    public static Stream Open(string p) => AssetLoader.Open(U(p));
    public static string Text(string p) { using var r = new StreamReader(Open(p), true); return r.ReadToEnd(); }
    public static IEnumerable<string> List(string prefix)
    {
        var root = Base.AbsolutePath;
        foreach (var u in AssetLoader.GetAssets(Base, null))
        {
            var p = Uri.UnescapeDataString(u.AbsolutePath);
            if (p.StartsWith(root + prefix, StringComparison.Ordinal)) yield return p[root.Length..];
        }
    }
}

/// <summary>Orijinal .strings dosyalarını kullanan çeviri katmanı.</summary>
public static partial class L
{
    static readonly Dictionary<string, Dictionary<string, string>> Tables = new();
    public static string Lang { get; } = PickLanguage();

    [GeneratedRegex("\"((?:\\\\.|[^\"\\\\])*)\"\\s*=\\s*\"((?:\\\\.|[^\"\\\\])*)\"\\s*;", RegexOptions.Singleline)]
    private static partial Regex Pair();

    static string PickLanguage()
    {
        var forced = Environment.GetEnvironmentVariable("OPENEMU_LANG") ?? Settings.Get("language", "");
        var name = forced.Length > 0 ? forced : CultureInfo.CurrentUICulture.Name;
        foreach (var c in new[] { name, name.StartsWith("zh") ? (name.Contains("TW") || name.Contains("HK") || name.Contains("Hant") ? "zh-Hant" : "zh-Hans") : name.Split('-')[0] })
            if (c.Length > 0 && Res.Exists($"Strings/{c}.Localizable.strings")) return c;
        return "en";
    }

    static Dictionary<string, string> Table(string lang, string table)
    {
        var key = $"{lang}.{table}";
        lock (Tables)
        {
            if (Tables.TryGetValue(key, out var d)) return d;
            d = new();
            var path = $"Strings/{key}.strings";
            if (Res.Exists(path))
                foreach (Match m in Pair().Matches(Res.Text(path))) d[Un(m.Groups[1].Value)] = Un(m.Groups[2].Value);
            return Tables[key] = d;
        }
    }

    static string Un(string s) => s.Replace("\\n", "\n").Replace("\\\"", "\"").Replace("\\\\", "\\");

    public static string T(string key, string table = "Localizable")
    {
        if (Own.TryGetValue(key, out var own))
        {
            // Öteki dillerin çevirileri <dil>.Own.strings dosyalarında; metin orijinalde de varsa oradaki çeviri kullanılır.
            if (Lang == "tr") return own.Tr; if (Lang.StartsWith("en")) return own.En; var mine = Table(Lang, "Own");
            if (key == "Show in Finder" && !OperatingSystem.IsWindows() && mine.TryGetValue(key + " (Linux)", out var alt)) return alt;
            return mine.TryGetValue(key, out var o) || Table(Lang, "Localizable").TryGetValue(own.En, out o) && o.Length > 0 ? o : own.En;
        }
        if (Table(Lang, table).TryGetValue(key, out var v) && v.Length > 0) return v;
        return Table("en", table).TryGetValue(key, out v) && v.Length > 0 ? v : key;
    }

    /// <summary>%@, %ld, %1$@ gibi yer tutucuları doldurur.</summary>
    public static string F(string key, params object[] args)
    {
        var i = 0;
        return Placeholder().Replace(T(key), m =>
        {
            var idx = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) - 1 : i++;
            return idx < args.Length ? Convert.ToString(args[idx], CultureInfo.CurrentCulture) ?? "" : m.Value;
        });
    }

    /// <summary>Çevirilerdeki HTML işaretlerini düz metne çevirir.</summary>
    public static string Html(string key)
    {
        var s = Regex.Replace(T(key), "<li>", "\n• "); s = Regex.Replace(s, "<br\\s*/?>|</p>", "\n"); s = System.Net.WebUtility.HtmlDecode(Regex.Replace(s, "<[^>]+>", "")); return Regex.Replace(s, "\n{3,}", "\n\n").Trim();
    }

    /// <summary>"Bugün" / "Dün" (NSDateFormatter doesRelativeDateFormatting karşılığı); diğer günlerde null.</summary>
    public static string? Relative(DateTime t)
    {
        var days = (DateTime.Today - t.Date).Days; if (days is not (0 or 1)) return null;
        var (today, yesterday) = Lang.Split('-')[0] switch
        {
            "tr" => ("Bugün", "Dün"), "de" => ("Heute", "Gestern"), "fr" => ("Aujourd’hui", "Hier"), "es" => ("Hoy", "Ayer"), "it" => ("Oggi", "Ieri"), "pt" => ("Hoje", "Ontem"), "nl" => ("Vandaag", "Gisteren"),
            "ca" => ("Avui", "Ahir"), "ru" => ("Сегодня", "Вчера"), "ja" => ("今日", "昨日"), "zh" => ("今天", "昨天"), "ar" => ("اليوم", "أمس"), _ => ("Today", "Yesterday")
        };
        return days == 0 ? today : yesterday;
    }

    [GeneratedRegex(@"%(?:(\d)\$)?(?:@|ld|lu|u|d)")]
    private static partial Regex Placeholder();

    // Yalnızca bu sürüme ait metinler (macOS'a özgü ifadelerin karşılıkları ve yeni özellikler).
    static readonly Dictionary<string, (string En, string Tr)> Own = new()
    {
        ["Show in Finder"] = OperatingSystem.IsWindows() ? ("Show in Explorer", "Dosya Gezgini'nde Göster") : ("Show in File Manager", "Dosya Yöneticisinde Göster"),
        ["Preferences…"] = ("Preferences…", "Tercihler…"),
        ["Edit Core Options"] = ("Core Options", "Çekirdek Ayarları"),
        ["No core options"] = ("No options available", "Kullanılabilir ayar yok"),
        ["Restart required"] = ("Some options take effect after restarting the game.", "Bazı ayarlar oyun yeniden başlatılınca etkinleşir."),
        ["Choose System Title"] = ("Which system is this game for?", "Bu oyun hangi sisteme ait?"),
        ["Choose System Info"] = ("“{0}” can belong to more than one system.", "“{0}” birden fazla sisteme ait olabilir."),
        ["Skip"] = ("Skip", "Atla"),
        ["Core Failed"] = ("The game could not be started.", "Oyun başlatılamadı."),
        ["Games Files"] = ("Games", "Oyunlar"),
        ["All Files"] = ("All Files", "Tüm Dosyalar"),
        ["Images"] = ("Images", "Resimler"),
        ["Import Finished None"] = ("No games were found in the selected files.", "Seçilen dosyalarda oyun bulunamadı."),
        ["Screenshot Hint"] = ("Create your personal collection of screenshots. To take a screenshot, you can use the keyboard shortcut Ctrl + T while playing a game.",
                               "Kendi ekran görüntüsü koleksiyonunuzu oluşturun. Oyun oynarken Ctrl + T kısayoluyla ekran görüntüsü alabilirsiniz."),
        ["Region:"] = ("Region:", "Bölge:"),
        ["Language:"] = ("Language:", "Dil:"),
        ["Automatic"] = ("Automatic", "Otomatik"),
        ["Restart App Hint"] = ("Changes take effect after restarting OpenEmu.", "Değişiklikler OpenEmu yeniden başlatıldığında etkinleşir."),
        ["Installed"] = ("Installed", "Yüklü"),
        ["Reinstall"] = ("Update", "Güncelle"),
        ["Remove Core"] = ("Remove Core", "Çekirdeği Kaldır"),
        ["Download Failed"] = ("The core could not be downloaded.", "Çekirdek indirilemedi."),
        ["BIOS Drop Hint"] = ("Drag and drop BIOS files here to install them.", "Yüklemek için BIOS dosyalarını buraya sürükleyip bırakın."),
        ["Move Library Failed"] = ("The library could not be moved.", "Kütüphane taşınamadı."),
        ["Menu"] = ("Menu", "Menü"),
        ["Add Folder to Library…"] = ("Add Folder to Library…", "Kitaplığa Klasör Ekle…"),
        ["New Preset…"] = ("New Preset…", "Yeni Ön Ayar…"),
        ["Rename Preset…"] = ("Rename Preset…", "Ön Ayarı Yeniden Adlandır…"),
        ["Reset Parameters"] = ("Reset Parameters", "Parametreleri Sıfırla"),
        ["Copy Parameters"] = ("Copy Parameters", "Parametreleri Kopyala"),
        ["Paste Parameters"] = ("Paste Parameters", "Parametreleri Yapıştır"),
        ["Pointer: Mouse"] = ("Pointer: Mouse", "İşaretçi: Fare"), ["Pointer: Right Stick"] = ("Pointer: Right Stick", "İşaretçi: Sağ Çubuk"), ["Select Wii Controller"] = ("Select Wii Controller", "Wii Kumandasını Seç"),
        ["Mouse Captured"] = ("Press Ctrl+F10 to release the mouse", "Fareyi bırakmak için Ctrl+F10"), ["Capture Mouse on Click"] = ("Capture Mouse on Click", "Tıklayınca Fareyi Kilitle"),
        ["Missing system library: %@"] = ("This core needs a system library that is not installed: %@\n\nInstall it with your package manager and try again.", "Bu çekirdek, kurulu olmayan bir sistem kütüphanesi istiyor: %@\n\nPaket yöneticinle kurup yeniden dene."),
        ["Update Available"] = ("OpenEmu %@ is available", "OpenEmu %@ çıktı"), ["Download"] = ("Download", "İndir"), ["Skip This Version"] = ("Skip This Version", "Bu Sürümü Atla"), ["Later"] = ("Later", "Daha Sonra"),
        ["Update Available Info"] = ("You have version %@. The installer is downloaded with your browser; run it to update. Your games and saves stay as they are.", "Sende %@ sürümü var. Kurulum dosyası tarayıcınla iner; çalıştırınca güncellenir. Oyunların ve kayıtların olduğu gibi kalır."),
        ["Update Available Info Page"] = ("You have version %@. The download page opens in your browser. Your games and saves stay as they are.", "Sende %@ sürümü var. İndirme sayfası tarayıcında açılır. Oyunların ve kayıtların olduğu gibi kalır."),
        ["Up To Date"] = ("You have the latest version.", "En son sürümü kullanıyorsun."), ["Up To Date Info"] = ("OpenEmu %@", "OpenEmu %@"), ["Update Check Failed"] = ("Could not check for updates.", "Güncellemeler denetlenemedi."),
        ["Automatically check for updates"] = ("Automatically check for updates", "Güncellemeleri kendiliğinden denetle"),
        ["Insert Cart/Disk/Tape…"] = ("Insert Cart/Disk/Tape…", "Kartuş/Disk/Kaset Tak…"),
        ["Vibrant"] = ("Vibrant", "Şeffaf"), ["Vibrant Wood"] = ("Vibrant Wood", "Şeffaf Ahşap"),
        ["About Thanks"] = ("Special thanks to everyone that made\nOpenEmu possible. To find out more\nabout our contributors, emulator cores,\ndocumentation, licenses and to issue\nbugs please visit us on our GitHub.", "OpenEmu'yu mümkün kılan herkese\nteşekkürler. Katkıda bulunanlar, çekirdekler,\nbelgeler ve lisanslar için OpenEmu'nun\nGitHub sayfasına bakabilirsin."),
        ["Unofficial Port"] = ("This is an unofficial fan port for Windows and Linux.\nIt is not affiliated with or endorsed by the OpenEmu Team.", "Bu, Windows ve Linux için resmî olmayan bir hayran portudur.\nOpenEmu ekibiyle bağlantısı yoktur ve onların onayını taşımaz."),
        ["This Port on GitHub"] = ("This Port on GitHub", "Bu Port GitHub'da"),
        ["Add Cover Art from File…"] = ("Add Cover Art from File…", "Dosyadan Kapak Resmi Ekle…"),
        ["Paste Cover Art"] = ("Paste Cover Art", "Kapak Resmini Yapıştır"), ["Find Cover on Google…"] = ("Find Cover on Google…", "Kapağı Google'da Ara…"), ["Find Cover Art"] = ("Find Cover Art", "Kapak Bul"), ["Cover for %@"] = ("Cover for %@", "Kapak: %@"),
        ["Cover Search Hint"] = ("Google Images opens in your browser. Copy the picture you like there (right click → Copy image); it becomes the cover by itself. You can also drag it here.", "Google Görseller tarayıcında açılır. Beğendiğin resmi orada kopyala (sağ tık → Resmi kopyala); kendiliğinden kapak olur. Resmi buraya sürükleyebilirsin de."),
        ["Search on Google"] = ("Search", "Ara"), ["Cover Loading"] = ("Getting the picture…", "Resim alınıyor…"), ["Cover Set"] = ("Cover set. Copy another picture to change it, or press Done.", "Kapak ayarlandı. Değiştirmek için başka bir resim kopyala ya da Bitti'ye bas."),
        ["Cover Failed"] = ("The cover could not be set.", "Kapak ayarlanamadı."), ["Cover Failed Info"] = ("The picture could not be read. In the browser, open the picture in full size and choose Copy image.", "Resim okunamadı. Tarayıcıda resmi büyük hâliyle açıp Resmi kopyala'yı seç."),
        ["No Picture"] = ("There is no picture on the clipboard.", "Panoda resim yok."), ["No Picture Info"] = ("Copy a picture first, for example with Copy image in your browser.", "Önce bir resim kopyala; örneğin tarayıcıda Resmi kopyala ile."), ["Select Game First"] = ("Select a game first.", "Önce bir oyun seç."), ["Select Game First Info"] = ("The picture on the clipboard becomes the cover of the selected games.", "Panodaki resim seçili oyunların kapağı olur."),
        ["Copy Picture"] = ("Copy Picture", "Resmi Kopyala"), ["Save a Copy…"] = ("Save a Copy…", "Kopyasını Kaydet…"), ["E-mail…"] = ("E-mail…", "E-posta…"), ["Done"] = ("Done", "Bitti"),
        ["Show Touch Bar"] = ("Show Touch Bar", "Touch Bar'ı Göster"), ["Touch Bar Check"] = ("Show the Touch Bar buttons at the bottom of the window", "Touch Bar düğmelerini pencerenin altında göster"),
        ["Customize Toolbar…"] = ("Customize Toolbar…", "Araç Çubuğunu Özelleştir…"), ["Toolbar Hint"] = ("Tick the items you want. Drag them to change their order.", "İstediğin öğeleri işaretle. Sıralarını değiştirmek için sürükle."), ["Default Set"] = ("Default Set", "Varsayılan"), ["Flexible Space"] = ("Flexible Space", "Esnek Boşluk"), ["Move Up"] = ("Move Up", "Yukarı Taşı"), ["Move Down"] = ("Move Down", "Aşağı Taşı"),
        ["Appearance"] = ("Appearance", "Görünüm"), ["Advanced"] = ("Advanced", "Gelişmiş"), ["Application:"] = ("Application:", "Uygulama:"), ["Controls Page:"] = ("Controls Page:", "Kontroller Sayfası:"), ["Game Control Bar:"] = ("Game Control Bar:", "Oyun Çubuğu:"), ["Toolbar:"] = ("Toolbar:", "Araç Çubuğu:"),
        ["Restart Now"] = ("Restart Now", "Şimdi Yeniden Başlat"), ["Later"] = ("Later", "Sonra"),
        ["Searching for Wiimotes…"] = ("Searching for Wiimotes…", "Wiimote aranıyor…"), ["Wiimote Added"] = ("The Wiimote was added.", "Wiimote eklendi."), ["Wiimote Added Info"] = ("It appears in the Input menu when it is ready.", "Hazır olunca Girdi menüsünde görünür."), ["No Wiimote Found"] = ("No Wiimote was found.", "Wiimote bulunamadı."), ["No Wiimote Found Info"] = ("Press the red button again just before you start scanning and keep the Wiimote close to the computer.", "Taramayı başlatmadan hemen önce kırmızı düğmeye yeniden bas ve Wiimote'u bilgisayara yakın tut."),
        ["Discs Missing"] = ("This game has %ld discs.", "Bu oyun %ld diskli."), ["Discs Missing Info"] = ("Add the other discs to your library too. Then you can switch between them under Discs in the gear menu while playing.\n\nThe file names must end with the disc number, for example “Game (Disc 1)” and “Game (Disc 2)”.", "Öteki diskleri de kitaplığına ekle. Böylece oynarken dişli menüsündeki Diskler'den aralarında geçebilirsin.\n\nDosya adları disk numarasıyla bitmeli, örneğin “Oyun (Disc 1)” ve “Oyun (Disc 2)”."),
        ["Sbi Missing"] = ("Required SBI file missing.", "Gerekli SBI dosyası eksik."), ["Sbi Missing Info"] = ("This game has copy protection. To run it correctly you need an SBI file for:\n\n%@\n\nDrag and drop the file onto the game library window and try again.", "Bu oyunda kopya koruması var. Doğru çalışması için şu diskin SBI dosyası gerekiyor:\n\n%@\n\nDosyayı kitaplık penceresine sürükleyip bırak ve yeniden dene."), ["Play Anyway"] = ("Play Anyway", "Yine de Oyna"),
        ["Update All"] = ("Update All", "Tümünü Güncelle"),
        ["Starting Game"] = ("Starting %@…", "%@ başlatılıyor…"),
        ["Core Crashed Info"] = ("Only the game was closed; OpenEmu keeps running. Your in-game saves and save states are kept.\n\nIf it keeps happening, try another core or start the game without loading a save state. Details are in openemu.log.",
                                 "Yalnızca oyun kapandı, OpenEmu çalışmaya devam ediyor. Oyun içi kayıtların ve kayıt durumların duruyor.\n\nTekrarlarsa başka bir çekirdek dene ya da oyunu kayıt yüklemeden başlat. Ayrıntılar openemu.log dosyasında."),
        ["Cleaned"] = ("Done. Items affected: %ld", "Tamam. Etkilenen öğe: %ld"),
        ["Unreadable"] = ("Unexpected error:", "Beklenmeyen hata:"),
        ["Adaptive Sync"] = ("Enable adaptive sync for supported displays (full screen)", "Destekleyen ekranlarda uyarlanır yenilemeyi aç (tam ekran)"),
        ["Animate Interface"] = ("Animate transitions and lists", "Geçişleri ve listeleri canlandır"),
        ["Import Checking"] = ("Checking", "Denetleniyor"), ["Import Unpacking"] = ("Unpacking", "Arşiv açılıyor"), ["Import Copying"] = ("Copying", "Kopyalanıyor"), ["Import Estimating"] = ("Estimating time left…", "Kalan süre hesaplanıyor…"),
        ["Import Minutes Left"] = ("About %ld min left", "Yaklaşık %ld dk kaldı"), ["Import Almost Done"] = ("Less than a minute left", "Bir dakikadan az kaldı"), ["No Space"] = ("Not enough disk space:", "Diskte yeterli yer yok:"),
        ["Library Not Found"] = ("The library at “%@” was not found. If it is on another drive, connect the drive and choose the library again.", "“%@” konumundaki kütüphane bulunamadı. Başka bir sürücüdeyse sürücüyü takıp kütüphaneyi yeniden seç."),
        ["Archive Damaged"] = ("The archive is damaged or its format is not supported.", "Arşiv bozuk ya da biçimi desteklenmiyor."),
        ["Name"] = ("Name", "Ad"),
        ["Unknown"] = ("Unknown", "Bilinmiyor"),
    };
}

/// <summary>Apple XML plist okuyucu.</summary>
public static class Plist
{
    public static Dictionary<string, object> Dict(string text)
        => Parse(text) as Dictionary<string, object> ?? new();

    static object? Parse(string text)
    {
        var start = text.IndexOf("<plist", StringComparison.Ordinal);
        if (start < 0) return null;
        var first = XElement.Parse(text[start..]).Elements().FirstOrDefault();
        return first is null ? null : Value(first);
    }

    /// <summary>Düz (iç içe olmayan) bir sözlüğü XML plist olarak yazar.</summary>
    public static string Write(Dictionary<string, object> d)
    {
        var e = new XElement("dict");
        foreach (var (k, v) in d) { e.Add(new XElement("key", k)); e.Add(v is DateTime t ? new XElement("date", t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)) : new XElement("string", v.ToString())); }
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n" + new XElement("plist", new XAttribute("version", "1.0"), e) + "\n";
    }

    static object Value(XElement e)
    {
        switch (e.Name.LocalName)
        {
            case "dict":
                var d = new Dictionary<string, object>();
                var items = e.Elements().ToList();
                for (var i = 0; i + 1 < items.Count; i += 2) d[items[i].Value] = Value(items[i + 1]);
                return d;
            case "array": return e.Elements().Select(Value).ToList();
            case "integer": return long.TryParse(e.Value, out var l) ? l : 0L;
            case "real": return double.TryParse(e.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : 0d;
            case "true": return true;
            case "false": return false;
            default: return e.Value;
        }
    }
}
