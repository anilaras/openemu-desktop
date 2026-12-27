# Windows ve Linux için OpenEmu

[English](README.md) · **Türkçe**

**[Web sitesi](https://anilaras.com.tr/openemu-desktop/) · [İndir](https://github.com/anilaras/openemu-desktop/releases/latest)**

[OpenEmu](https://github.com/OpenEmu/OpenEmu)'nun gönüllülerce hazırlanan, gayriresmî Windows ve Linux sürümü. OpenEmu ekibiyle bağlantılı
değildir ve onlar tarafından onaylanmamıştır.

![Kütüphane](docs/img/grid.png)

macOS'teki OpenEmu'nun arayüzünü Windows ve Linux'a taşıyan uygulama. Tek kod tabanı: .NET 10 + Avalonia.
Oyunlar [libretro](https://www.libretro.com) çekirdekleriyle çalışır; ses ve oyun kolları SDL3 üzerinden gelir.

## Çalıştırma

| | |
|---|---|
| Windows | [OpenEmu-Setup.exe](https://github.com/anilaras/openemu-desktop/releases/latest/download/OpenEmu-Setup.exe) dosyasını indirip çalıştır. Yalnızca senin hesabına kurulur, yönetici izni istemez; yeni sürüm üzerine kurularak güncellenir, Windows Ayarları'ndan kaldırılır (oyunların ve kayıtların kalır). Kurmadan kullanmak için [OpenEmu-win-x64.zip](https://github.com/anilaras/openemu-desktop/releases/latest/download/OpenEmu-win-x64.zip) dosyasını aç, `OpenEmu.exe`'yi çalıştır. Paketler imzalı değildir; Windows uyarı gösterebilir (Ek bilgi → Yine de çalıştır) |
| Linux | [OpenEmu-linux-x64.tar.gz](https://github.com/anilaras/openemu-desktop/releases/latest/download/OpenEmu-linux-x64.tar.gz) dosyasını indir; `tar xf OpenEmu-linux-x64.tar.gz && sh OpenEmu-linux-x64/install.sh`, sonra uygulama menüsünden OpenEmu |

.NET kurulu olması gerekmez. Oyunları pencereye sürükleyip bırak; gereken çekirdek, oyunu ilk açtığında onayınla
libretro sunucusundan indirilir (Tercihler → Çekirdekler'den de kurulabilir). BIOS isteyen sistemler için dosyaları
Tercihler → Sistem Dosyaları sayfasına bırak. Uygulama oyun ya da BIOS içermez.

46 sistemin hepsi açık gelir. Kullanmadıklarını "Konsollar" başlığının yanındaki Düzenle'den gizleyebilirsin. Uygulama günde bir kez yeni sürüm
olup olmadığına bakar ve varsa haber verir; Tercihler → Kütüphane'den kapatılabilir.

Wii, Nintendo 3DS, DOS ve Amiga bu sürüme eklenmiştir (orijinal OpenEmu'da yoktur):

- **DOS:** oyunun klasörünü ya da zip dosyasını sürükle. Tek bir `.exe`/`.com` bırakırsan kopyalanmaz, bulunduğu yerden çalışır.
- **Amiga:** Kickstart olmadan yerleşik AROS ile açılır; oyunların çoğu Kickstart ister (Tercihler → Sistem Dosyaları).
- **Disk değiştirme (Amiga, DOS, Commodore 64):** oyun başka disk isteyince oyun çubuğundaki dişli menüsünde Diskler'den seç.
  `Oyun (Disk 1 of 3).adf` gibi adlandırılmış disketler, tek zip içindeyken de, birlikte listelenir. Başka bir disk, kaset ya da kartuş için dişli menüsündeki Kartuş/Disk/Kaset Tak….
- **Aksesuarlar:** Mac çekirdeklerindeki gibi, ışın tabancası, fare, çoklayıcı, altı düğmeli ya da 3D kol isteyen oyunlara bunlar kendiliğinden
  takılır (NES, SNES, Mega Drive, Master System, 32X, PlayStation, Saturn). Fare nişan alır, sol tık ateşler, sağ tık şarjör ya da ikinci düğmedir.
- **Birden çok diskli PlayStation ve Saturn oyunları:** bütün diskleri ekle (`Oyun (Disc 1).cue`, `Oyun (Disc 2).cue`…); dişli menüsündeki Diskler'den değiştir.
- **Kapaklar:** oyuna sağ tıklayıp Kapağı Google'da Ara…'yı seç; arama tarayıcında açılır, orada kopyaladığın resim kapak olur. Kopyaladığın bir resmi
  Ctrl+V ile yapıştırabilir ya da klasörden, tarayıcıdan kapağın üstüne sürükleyebilirsin.
- **Wii Remote:** Tercihler → Kontroller sayfasındaki Girdi menüsünden Wiimote ekle… ile eşleştirilir (Bluetooth gerekir; Linux'ta `bluetoothctl`).
- **Arşivler:** oyunlar zip, 7z, rar, tar, gz ve tgz içinde olabilir. Cue/gdi dosyası bozuk ya da ECM ile sıkıştırılmış diskler nedeniyle birlikte bildirilir.
- **Çift tıklayıp açma:** Windows kurulumu (kutuyu işaretle) ve Linux'taki `install.sh`, `.nes`, `.sfc` gibi oyun dosyalarını, başka bir program açmıyorsa
  OpenEmu'ya bağlar. Yalnızca oyunlarda kullanılmayan dosyalara (zip, iso, bin…) dokunulmaz; Windows'ta bunların Birlikte aç listesinde OpenEmu da bulunur.
- **Birden çok kol:** her kol, başkası çıkarılsa da oyuncu numarasını korur. Bir kolu başka oyuncuya vermek için Tercihler → Kontroller'de oyuncuyu, sonra
  Girdi menüsünden kolu seç. Kol koparsa ya da pili azalırsa oyun durur ve haber verir.
- **Birden çok kitaplık:** OpenEmu açılırken Alt'a basılı tutarsan kitaplık seçebilir ya da yenisini oluşturabilirsin. Kitaplığın sürücüsü takılı değilse de aynı soru çıkar.
- **Hareketler:** sayfalar, kapaklar, menüler ve kaydırma yumuşak ilerler. Tercihler → Görünüm'den kapatılabilir; Windows'ta animasyonlar kapalıysa kendiliğinden kapanır.
- **Otomatik kapaklar** [libretro-thumbnails](https://github.com/libretro-thumbnails) arşivinden gelir ve dosya adına göre eşleştirilir. Kapağı olmayan oyunlar güncellemeden sonra bir kez aranır; yeniden denemek için oyuna sağ tıklayıp Kapak resmini indir'i seç.
- **Büyük dosyalar:** büyük bir oyun eklenirken kenar çubuğunun altındaki panelde adı, ne kadarının kopyalandığı ve kalan süre yazar. Oradan duraklatabilir ya da vazgeçebilirsin.
- **3DS:** yalnızca şifresi çözülmüş oyunlar açılır. Dokunmatik ekran faredir.
- **Wii:** varsayılan kumanda Wii Remote + Nunchuk; oyun menüsünden değiştirilir. Oyun kolu yoksa işaretçi faredir, sol tık A, sağ tık B.
  Linux'ta Dolphin `libusb` ister (çoğu masaüstünde kuruludur; yoksa `sudo apt install libusb-1.0-0`).

## Kısayollar

Orijinal menüyle aynıdır, ⌘ yerine Ctrl kullanılır. Hepsi kenar çubuğunun altındaki dişli menüsünde de yazar.

| Kütüphane | |
|---|---|
| Ctrl+1 / Ctrl+2 | Kapak / liste görünümü |
| Ctrl+3 … Ctrl+6 | Kütüphane, Kayıt Durumları, Ekran Görüntüleri, Homebrew |
| Ctrl+Enter ya da çift tıklama | Seçili oyunu başlat (Enter yeniden adlandırır) |
| Ctrl+O / Ctrl+N / Ctrl+F | Oyun aç / yeni koleksiyon / ara |
| Ctrl+Shift+R, Boşluk | Dosyayı klasöründe göster, ekran görüntüsünü önizle |

| Oyun | |
|---|---|
| Ctrl+S / Ctrl+L | Hızlı kayıt / hızlı yükleme |
| Ctrl+T / Ctrl+Shift+T | Ekran görüntüsü (filtreli / çekirdeğin kendi karesi) |
| Ctrl+P, Ctrl++ / Ctrl+- | Duraklat, ses |
| Ctrl+Shift+H, F11 | Kontrol çubuğunu gizle, tam ekran |
| Boşluk / Backspace, F5 / F9 / F12 | Hızlı ileri / geri sarma, hızlı kayıt / yükleme / ekran görüntüsü (değiştirilebilir) |

Klavyeli sistemlerde (DOS, Amiga, Commodore 64, MSX, Atari 8-bit) tuşların tümü oyuna gider; oyun kısayolları Ctrl yerine **Ctrl+Shift** ile çalışır
(ör. hızlı kayıt Ctrl+Shift+S). F5, F9, F12, Boşluk ve Backspace kısayolları bu sistemlerde kapalıdır. DOS ve Amiga'da oyun görüntüsüne
tıklayınca fare oyuna kilitlenir, **Ctrl+F10** bırakır (dişli menüsünden kapatılabilir).

Menülerde Alt'a basılı tutunca "Yükle" yerine "Sil" çıkar. macOS'te gizli kodla açılan ayarlar
Tercihler'in Görünüm ve Gelişmiş sayfalarındadır.

## Dosyalar nerede?

Windows'ta `%APPDATA%\OpenEmu`, Linux'ta `~/.local/share/openemu`. Başka bir klasör için `OPENEMU_HOME` ortam değişkenini ver.
Sorun olursa aynı klasördeki `openemu.log` dosyasına bak.

## Geliştirme

```powershell
dotnet run --project src\OpenEmu          # geliştirme sürümü
powershell -File tools\publish.ps1        # dist\ altına iki platformun paketleri (kurulum dosyası için Inno Setup 6 gerekir)
```

- `src/OpenEmu/Core`: kütüphane (SQLite), içe aktarma, sistem tanımları, çeviriler, çekirdek/BIOS/oyun bilgisi
- `src/OpenEmu/Emulation`: libretro katmanı, OpenGL bağlamı, ses, oyun oturumu. Çekirdek ayrı bir yardımcı süreçte çalışır (`CoreHost.cs`; aynı exe,
  `--core-host` ile açılır); arayüzle boru ve paylaşılan bellek üzerinden konuşur (`Ipc.cs`). Çekirdek çökerse yalnızca oyun kapanır
- `src/OpenEmu/Input`: tuş atamaları
- `src/OpenEmu/UI`: arayüz (XAML yok; denetimler kendini çizer)
- `tools/build-assets.ps1`: orijinal uygulamadan görselleri, sistem tanımlarını ve çevirileri çıkarır. Yalnızca bu porta ait metinler `Assets/Strings/<dil>.Own.strings` dosyalarındadır (İngilizce ve Türkçe: `Core/Foundation.cs`)
- `tools/new-systems`: OpenEmu'da olmayan sistemlerin çizimleri (SVG) ve bunlardan sistem klasörlerini üreten `build.ps1`

### Test

`tools/testcore` altındaki iki küçük çekirdek, ROM olmadan görüntü/ses/girdi/kayıt (`testcore.c`) ve OpenGL (`testcore_gl.c`)
yollarını sınar. `OPENEMU_SCRIPT` ile verilen dosyadaki komutlar açılışta sırayla çalıştırılır (`src/OpenEmu/UI/Dev.cs`), örneğin:

```
system nes
play Contra
wait 1000
shot C:\temp\oyun.png Contra
quit
```

## Web sitesi

`docs/` klasörü derleme gerektirmeyen bir sitedir (İngilizce ve Türkçe); GitHub Pages onu `main` dalından yayınlar.

Yeni sürüm: `tools/publish.ps1` ile paketleri üret, Releases bölümünde bir sürüm aç, `dist/OpenEmu-Setup.exe`, `dist/OpenEmu-win-x64.zip` ve
`dist/OpenEmu-linux-x64.tar.gz` dosyalarını adlarını değiştirmeden ekle. Sitedeki indirme düğmeleri hep son sürümü gösterir.

İndirme ve GitHub bağlantıları `docs/site.js` içindeki `REPO` değerinden kurulur; depoyu çatallarsan ya da adını değiştirirsen onu güncelle.

## Orijinalden farklar

- OpenEmu'nun kendi çekirdekleri yerine libretro çekirdekleri kullanılır; macOS sürümünün kayıt durumları bu sürümde yüklenmez.
- macOS'teki 19 filtrenin hepsi, ayrıca CRT, LCD, Scale2x ve Scanlines vardır. Aynı adlarla bu uygulama için yeniden yazıldılar; görünümleri yakındır ama birebir aynı değildir,
  parametreleri de farklıdır. Ön ayarlar çalışır, `.oeshaderplugin` dosyaları çalışmaz.
- Uyarlanır yenileme (Tercihler → Oynanış) deneyseldir: değişken yenilemeli bir ekranda denenmedi. Linux'ta X11 ve bunu destekleyen bir sürücü ister.
- Çekirdek güncellemeleri kendiliğinden kurulmaz, Çekirdekler sayfasında "Update" (birden çoksa "Update All") düğmesi çıkar; yeni derleme eski kayıtları bozabilir.
- Yazı tipi Apple'ın San Francisco'su yerine ona çok yakın olan Inter'dir (SF, Apple dışında dağıtılamaz).
- Menü çubuğu yerine kenar çubuğunun altında dişli menüsü bulunur. Açılıştaki Quartz animasyonunun yerinde yıldızlı bir geçiş vardır.
- Açık ve koyu görünüm arasındaki değişiklik yeniden başlatınca geçerli olur.
- Paylaş menüsü Windows'ta sistemin paylaşma penceresini açar; Linux'ta onun yerine e-posta, kopyalama ve kaydetme vardır.
- Touch Bar düğmeleri pencerenin altında bir şerit olarak gösterilir (Görünüm → Touch Bar'ı Göster); varsayılan olarak kapalıdır.
- Geri sarma, durum kaydı pahalı olan çekirdeklerde (3DS, GameCube, Wii…) kapalıdır.

## Lisans

Kod, OpenEmu ile aynı BSD lisansıyla dağıtılır: [LICENSE](LICENSE). Görseller, sistem tanımları ve çeviriler
[OpenEmu](https://github.com/OpenEmu/OpenEmu) projesinden alınmıştır; "OpenEmu" adı ve logosu OpenEmu ekibine, kontrol çizimleri sahiplerine
aittir ve bu lisansın kapsamında değildir. Ayrıntılar ve kullanılan kütüphaneler: [NOTICE.md](NOTICE.md).
