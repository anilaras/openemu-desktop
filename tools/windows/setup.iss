; Windows kurulum dosyası (Inno Setup 6). tools\publish.ps1 çağırır:
;   ISCC /DAppVersion=0.1.0 /DSource=<hazır klasör> /DArt=<sihirbaz görselleri> /O<çıktı klasörü> setup.iss
; Yalnızca kuran kullanıcı için kurulur, yönetici izni istemez. Oyunlar ve kayıtlar %APPDATA%\OpenEmu'dadır; kurulum da kaldırma da oraya dokunmaz.
#define Url "https://github.com/anilaras/openemu-desktop"
; Deneme kurulumu gerçek kurulumla karışmasın diye bunlar dışarıdan değiştirilebilir (/DGuid= /DLabel= /DProgId= /DOwn= /DShared=).
#ifndef Guid
  #define Guid "6E0B7C52-3E0D-4B1B-9B8E-5B0C5D9A41F7"
#endif
; Kısayolların adı: denemede değiştirilmezse gerçek kurulumun kısayolunu ezer.
#ifndef Label
  #define Label "OpenEmu"
#endif
#ifndef ProgId
  #define ProgId "OpenEmu.Game"
#endif
; Yalnızca oyunlarda kullanılan uzantılar: başka programa bağlı değilse çift tıklayınca OpenEmu açılır.
#ifndef Own
  #define Own "32x 3ds 3dsx a26 a52 a78 adf adz atr cci cdi col cso cxi d64 d71 d81 dms dosz fds fig g64 gb gba gbc gcm gcz gdi gg hdf hdz intv ipf j64 jag lnx min mx1 mx2 n64 nds nes ngc ngp npc p64 pbp pce rp9 rvz sfc sgb smc smd sms snes t64 v64 vb vec vms wbfs wia ws wsc xex xfd z3dsx z64 zcci zcxi"
#endif
; Başka işlerde de kullanılan uzantılar: yalnızca "Birlikte aç" listesine eklenir.
#ifndef Shared
  #define Shared "7z bin cas ccd chd ciso crt cue dol dsk elf gen gz img iso m3u md prg rar rom st sv tap tar tgz wad zip"
#endif

[Setup]
; Kimlik değişmemeli: yeni sürüm eskisini bununla bulup üzerine kurar.
AppId={{{#Guid}}
AppName=OpenEmu
AppVersion={#AppVersion}
AppVerName=OpenEmu {#AppVersion}
AppPublisher=OpenEmu for Windows & Linux (unofficial)
AppPublisherURL={#Url}
AppSupportURL={#Url}/issues
AppUpdatesURL={#Url}/releases/latest
VersionInfoVersion={#AppVersion}
VersionInfoDescription=OpenEmu Setup
PrivilegesRequired=lowest
DefaultDirName={autopf}\OpenEmu
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
WizardStyle=modern dynamic
SetupIconFile=..\..\src\OpenEmu\Assets\OpenEmu.ico
WizardSmallImageFile={#Art}\small.png
WizardImageFile={#Art}\large.png
WizardSmallImageFileDynamicDark={#Art}\small.png
WizardImageFileDynamicDark={#Art}\large.png
UninstallDisplayIcon={app}\OpenEmu.exe
UninstallDisplayName=OpenEmu
OutputBaseFilename=OpenEmu-Setup
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes
ChangesAssociations=yes
RestartApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "ca"; MessagesFile: "compiler:Languages\Catalan.isl"
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "pt"; MessagesFile: "compiler:Languages\Portuguese.isl"
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "nl"; MessagesFile: "compiler:Languages\Dutch.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "ar"; MessagesFile: "compiler:Languages\Arabic.isl"

[CustomMessages]
en.OpenGames=Open game files with OpenEmu when double-clicked
tr.OpenGames=Oyun dosyalarına çift tıklayınca OpenEmu ile aç
de.OpenGames=Spieldateien per Doppelklick mit OpenEmu öffnen
fr.OpenGames=Ouvrir les fichiers de jeu avec OpenEmu par double-clic
es.OpenGames=Abrir los archivos de juego con OpenEmu al hacer doble clic
ca.OpenGames=Obre els fitxers de joc amb OpenEmu en fer doble clic
it.OpenGames=Apri i file di gioco con OpenEmu con un doppio clic
pt.OpenGames=Abrir ficheiros de jogos com o OpenEmu com um duplo clique
ptbr.OpenGames=Abrir arquivos de jogos com o OpenEmu ao clicar duas vezes
nl.OpenGames=Spelbestanden openen met OpenEmu bij dubbelklikken
ru.OpenGames=Открывать файлы игр в OpenEmu двойным щелчком
ja.OpenGames=ゲームファイルをダブルクリックしたときに OpenEmu で開く
ar.OpenGames=فتح ملفات الألعاب باستخدام OpenEmu عند النقر المزدوج

[Tasks]
Name: "associate"; Description: "{cm:OpenGames}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#Label}"; Filename: "{app}\OpenEmu.exe"
Name: "{autodesktop}\{#Label}"; Filename: "{app}\OpenEmu.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\OpenEmu.exe"; Description: "{cm:LaunchProgram,OpenEmu}"; Flags: nowait postinstall skipifsilent

[Registry]
Root: HKCU; Subkey: "Software\Classes\{#ProgId}"; ValueType: string; ValueData: "OpenEmu Game"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\{#ProgId}\DefaultIcon"; ValueType: string; ValueData: "{app}\OpenEmu.exe,0"
Root: HKCU; Subkey: "Software\Classes\{#ProgId}\shell\open\command"; ValueType: string; ValueData: """{app}\OpenEmu.exe"" ""%1"""

[Code]
{ Uzantılar: "Birlikte aç" listesine hepsi eklenir. Çift tıklama yalnızca oyunlara özgü olanlarda ve başka bir program üstlenmemişse bağlanır;
  kullanıcının Windows'ta yaptığı seçim (UserChoice) her durumda üstündür. Kaldırırken yalnızca bizim yazdıklarımız silinir. }
function NextExt(var List: String): String;
var P: Integer;
begin
  P := Pos(' ', List); if P = 0 then P := Length(List) + 1;
  Result := '.' + Copy(List, 1, P - 1); Delete(List, 1, P);
end;

procedure ReleaseExt(const Ext: String);
var Key, Value: String;
begin
  Key := 'Software\Classes\' + Ext;
  RegDeleteValue(HKCU, Key + '\OpenWithProgids', '{#ProgId}'); RegDeleteKeyIfEmpty(HKCU, Key + '\OpenWithProgids');
  if RegQueryStringValue(HKCU, Key, '', Value) and (Value = '{#ProgId}') then RegDeleteValue(HKCU, Key, '');
  RegDeleteKeyIfEmpty(HKCU, Key);
end;

procedure Associate(List: String; Own, Wanted: Boolean);
var Ext, Value: String;
begin
  while List <> '' do begin
    Ext := NextExt(List);
    if not Wanted then ReleaseExt(Ext)
    else begin
      RegWriteStringValue(HKCU, 'Software\Classes\' + Ext + '\OpenWithProgids', '{#ProgId}', '');
      if Own and not (RegQueryStringValue(HKCR, Ext, '', Value) and (Value <> '')) then RegWriteStringValue(HKCU, 'Software\Classes\' + Ext, '', '{#ProgId}');
    end;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then begin Associate('{#Own}', True, WizardIsTaskSelected('associate')); Associate('{#Shared}', False, WizardIsTaskSelected('associate')); end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then begin Associate('{#Own}', True, False); Associate('{#Shared}', False, False); end;
end;