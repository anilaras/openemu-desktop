# Orijinal OpenEmu kaynak ağacındaki görselleri, sistem tanımlarını ve çevirileri
# src/OpenEmu/Assets altına hazırlar. PDF ikonlar 4x PNG olarak dışa aktarılır.
# Yalnızca varlıklar değiştiğinde (Windows üzerinde) çalıştırmak gerekir.
param(
    [string]$Source = "$PSScriptRoot\..\..\OpenEmu-master\OpenEmu",
    [string]$Dest = "$PSScriptRoot\..\src\OpenEmu\Assets"
)
$ErrorActionPreference = 'Stop'
$Source = (Resolve-Path $Source).Path
foreach ($d in 'Images', 'Systems', 'Strings') { New-Item -ItemType Directory -Force "$Dest\$d" | Out-Null }
$Dest = (Resolve-Path $Dest).Path

# --- WinRT PDF ---
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
$null = [Windows.Data.Pdf.PdfDocument, Windows.Data.Pdf, ContentType = WindowsRuntime]
$null = [Windows.Storage.Streams.InMemoryRandomAccessStream, Windows.Storage.Streams, ContentType = WindowsRuntime]
$asTaskOp = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
$asTaskAct = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction' })[0]
function Wait-Op($op, $type) { $t = $asTaskOp.MakeGenericMethod($type).Invoke($null, @($op)); $t.Wait(); $t.Result }
function Wait-Act($a) { $t = $asTaskAct.Invoke($null, @($a)); $t.Wait() }

function Convert-Pdf($path, $out, $scale) {
    $file = Wait-Op ([Windows.Storage.StorageFile]::GetFileFromPathAsync($path)) ([Windows.Storage.StorageFile])
    $pdf = Wait-Op ([Windows.Data.Pdf.PdfDocument]::LoadFromFileAsync($file)) ([Windows.Data.Pdf.PdfDocument])
    $page = $pdf.GetPage(0)
    # MediaBox punto cinsinden; Size 96 dpi döndürür.
    $w = [math]::Round($page.Dimensions.MediaBox.Width * 72 / 96); $h = [math]::Round($page.Dimensions.MediaBox.Height * 72 / 96)
    $opt = New-Object Windows.Data.Pdf.PdfPageRenderOptions
    $opt.DestinationWidth = [uint32]($w * $scale); $opt.DestinationHeight = [uint32]($h * $scale)
    $c = New-Object Windows.UI.Color; $c.A = 0; $c.R = 0; $c.G = 0; $c.B = 0
    $opt.BackgroundColor = $c
    $ms = New-Object Windows.Storage.Streams.InMemoryRandomAccessStream
    Wait-Act ($page.RenderToStreamAsync($ms, $opt))
    $s = [System.IO.WindowsRuntimeStreamExtensions]::AsStreamForRead($ms.GetInputStreamAt(0))
    $fs = [IO.File]::Create($out); $s.CopyTo($fs); $fs.Close(); $page.Dispose()
}

function Copy-ImageSet($dir, $outDir) {
    foreach ($f in Get-ChildItem $dir -File | Where-Object Extension -in '.png', '.jpg') {
        Copy-Item $f.FullName (Join-Path $outDir ($f.Name -replace '@x2', '@2x')) -Force
    }
}

# --- Genel görseller ---
Get-ChildItem "$Source\Graphics.xcassets" -Recurse -Directory -Filter *.imageset | ForEach-Object {
    if ($_.FullName -match 'Touch Bar|Setup Assistant') { return }
    Copy-ImageSet $_.FullName "$Dest\Images"
    $pdfs = Get-ChildItem $_.FullName -Filter *.pdf
    foreach ($p in $pdfs) {
        $name = if ($pdfs.Count -gt 1) { $p.BaseName } else { [IO.Path]::GetFileNameWithoutExtension($p.Directory.Name) }
        Convert-Pdf $p.FullName "$Dest\Images\$name@4x.png" 4
    }
}
Copy-Item "$Source\Graphics.xcassets\OpenEmu.appiconset\icon-256-srgb.png" "$Dest\Images\appicon.png" -Force

# --- Sistemler ---
Get-ChildItem "$Source\SystemPlugins" -Directory | ForEach-Object {
    $out = "$Dest\Systems\$($_.Name)"; New-Item -ItemType Directory -Force $out | Out-Null
    Get-ChildItem $_.FullName -Filter *.plist | ForEach-Object {
        $n = if ($_.Name -like '*-Info.plist') { 'Info.plist' } else { $_.Name }
        Copy-Item $_.FullName "$out\$n" -Force
    }
    Get-ChildItem $_.FullName -Recurse -Directory -Filter *.imageset | ForEach-Object { Copy-ImageSet $_.FullName $out }
}

# --- Çeviriler ---
Get-ChildItem $Source -Directory -Filter *.lproj | ForEach-Object {
    $lang = [IO.Path]::GetFileNameWithoutExtension($_.Name)
    foreach ($t in 'Localizable', 'ControlLabels', 'MainMenu', 'OEControls', 'Debug') {
        $f = "$($_.FullName)\$t.strings"
        if (Test-Path $f) { Copy-Item $f "$Dest\Strings\$lang.$t.strings" -Force }
    }
}

# --- Hile veritabanı (derlenmiş uygulamanın içinden) ---
Get-ChildItem "$Source\..\..\OpenEmu_2.4.1" -Recurse -Filter cheats-database.xml -ErrorAction SilentlyContinue | Select-Object -First 1 | Copy-Item -Destination $Dest -Force

# --- Uygulama simgesi (.ico, PNG gömülü) ---
$sizes = 16, 32, 64, 256
$blobs = $sizes | ForEach-Object { , [IO.File]::ReadAllBytes("$Source\Graphics.xcassets\OpenEmu.appiconset\icon-$_-srgb.png") }
$bw = New-Object IO.BinaryWriter ([IO.File]::Create("$Dest\OpenEmu.ico"))
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$off = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $d = $sizes[$i] % 256
    $bw.Write([byte]$d); $bw.Write([byte]$d); $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$blobs[$i].Length); $bw.Write([uint32]$off); $off += $blobs[$i].Length
}
$blobs | ForEach-Object { $bw.Write([byte[]]$_) }
$bw.Close()
"Hazır: $((Get-ChildItem $Dest -Recurse -File).Count) dosya"
