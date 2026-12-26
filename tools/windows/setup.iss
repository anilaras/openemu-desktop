; Windows kurulum dosyası (Inno Setup 6). tools\publish.ps1 çağırır:
;   ISCC /DAppVersion=0.1.0 /DSource=<hazır klasör> /DArt=<sihirbaz görselleri> /O<çıktı klasörü> setup.iss
; Yalnızca kuran kullanıcı için kurulur, yönetici izni istemez. Oyunlar ve kayıtlar %APPDATA%\OpenEmu'dadır; kurulum da kaldırma da oraya dokunmaz.
#define Url "https://github.com/anilaras/openemu-desktop"

[Setup]
; Kimlik değişmemeli: yeni sürüm eskisini bununla bulup üzerine kurar.
AppId={{6E0B7C52-3E0D-4B1B-9B8E-5B0C5D9A41F7}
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

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\OpenEmu"; Filename: "{app}\OpenEmu.exe"
Name: "{autodesktop}\OpenEmu"; Filename: "{app}\OpenEmu.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\OpenEmu.exe"; Description: "{cm:LaunchProgram,OpenEmu}"; Flags: nowait postinstall skipifsilent
