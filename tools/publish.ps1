# Dağıtım paketlerini üretir: dist\OpenEmu-Setup.exe, dist\OpenEmu-win-x64.zip ve dist\OpenEmu-linux-x64.tar.gz
# Kurulum dosyası için Inno Setup 6 gerekir (winget install JRSoftware.InnoSetup); yoksa yalnızca o atlanır.
param([string[]]$Rid = @('win-x64', 'linux-x64'))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot; $dist = Join-Path $root 'dist'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = 1
$stage = Join-Path $dist '.build'; if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
# Windows kurulum dosyası: tools\windows\setup.iss
function New-Setup($source) {
    $iscc = @((Get-Command iscc -ErrorAction SilentlyContinue).Source, "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
    if (-not $iscc) { Remove-Item (Join-Path $dist 'OpenEmu-Setup.exe') -ErrorAction SilentlyContinue; 'Inno Setup bulunamadı: OpenEmu-Setup.exe üretilmedi.'; return }
    # Sihirbaz görselleri uygulama simgesinden çizilir.
    Add-Type -AssemblyName System.Drawing; $art = Join-Path $stage 'art'; New-Item -ItemType Directory -Force $art | Out-Null; $icon = [Drawing.Image]::FromFile((Join-Path $root 'src\OpenEmu\Assets\Images\appicon.png'))
    foreach ($a in @(@{ N = 'small'; W = 256; H = 256; S = 256 }, @{ N = 'large'; W = 492; H = 942; S = 300 })) {
        $b = New-Object Drawing.Bitmap $a.W, $a.H; $g = [Drawing.Graphics]::FromImage($b); $g.InterpolationMode = 'HighQualityBicubic'
        if ($a.N -eq 'large') { $r = New-Object Drawing.Rectangle 0, 0, $a.W, $a.H; $fill = New-Object Drawing.Drawing2D.LinearGradientBrush $r, ([Drawing.Color]::FromArgb(58, 58, 58)), ([Drawing.Color]::FromArgb(24, 24, 24)), 90; $g.FillRectangle($fill, $r); $fill.Dispose() }
        $g.DrawImage($icon, [int](($a.W - $a.S) / 2), [int](($a.H - $a.S) / 2), $a.S, $a.S); $g.Dispose(); $b.Save((Join-Path $art "$($a.N).png")); $b.Dispose()
    }
    $icon.Dispose(); $version = ([xml](Get-Content (Join-Path $root 'src\OpenEmu\OpenEmu.csproj') -Encoding utf8)).SelectSingleNode('//Version').InnerText
    & $iscc /Q "/DAppVersion=$version" "/DSource=$source" "/DArt=$art" "/O$dist" (Join-Path $PSScriptRoot 'windows\setup.iss'); if ($LASTEXITCODE) { throw 'Inno Setup' }
    Remove-Item -Recurse -Force $art
}
foreach ($r in $Rid) {
    # Önce ayrı klasörde hazırlanır; açık klasör yalnızca oradan çalışan bir OpenEmu yoksa yenilenir.
    $name = "OpenEmu-$r"; $new = Join-Path $stage $name; $out = Join-Path $dist $name
    dotnet publish (Join-Path $root 'src\OpenEmu\OpenEmu.csproj') -c Release -r $r --self-contained -p:DebugType=none -o $new -v q --nologo
    if ($LASTEXITCODE) { throw "publish $r" }
    Copy-Item (Join-Path $root 'LICENSE'), (Join-Path $root 'NOTICE.md') $new # lisans bildirimi ikili pakette de bulunmalı
    if ($r -like 'win*') { Compress-Archive -Path "$new\*" -DestinationPath "$out.zip" -Force; New-Setup $new }
    else {
        Copy-Item (Join-Path $PSScriptRoot 'linux\*') $new
        # Windows'ta çalıştırma izni saklanamadığı için paket "sh install.sh" ile kurulur.
        tar -czf "$out.tar.gz" -C $stage $name; if ($LASTEXITCODE) { throw 'tar' }
    }
    if (Get-Process OpenEmu -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$out\*" }) { "$name klasörü yenilenmedi: OpenEmu oradan çalışıyor (paket dosyası güncel)."; continue }
    if (Test-Path $out) { Remove-Item -Recurse -Force $out }
    Move-Item $new $out
}
if (-not (Get-ChildItem $stage)) { Remove-Item $stage }
Get-ChildItem $dist -File | ForEach-Object { "$($_.Name)  $([math]::Round($_.Length / 1MB)) MB" }