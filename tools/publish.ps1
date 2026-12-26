# Dağıtım paketlerini üretir: dist\OpenEmu-win-x64.zip ve dist\OpenEmu-linux-x64.tar.gz
param([string[]]$Rid = @('win-x64', 'linux-x64'))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot; $dist = Join-Path $root 'dist'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = 1
$stage = Join-Path $dist '.build'; if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
foreach ($r in $Rid) {
    # Önce ayrı klasörde hazırlanır; açık klasör yalnızca oradan çalışan bir OpenEmu yoksa yenilenir.
    $name = "OpenEmu-$r"; $new = Join-Path $stage $name; $out = Join-Path $dist $name
    dotnet publish (Join-Path $root 'src\OpenEmu\OpenEmu.csproj') -c Release -r $r --self-contained -p:DebugType=none -o $new -v q --nologo
    if ($LASTEXITCODE) { throw "publish $r" }
    Copy-Item (Join-Path $root 'LICENSE'), (Join-Path $root 'NOTICE.md') $new # lisans bildirimi ikili pakette de bulunmalı
    if ($r -like 'win*') { Compress-Archive -Path "$new\*" -DestinationPath "$out.zip" -Force }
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