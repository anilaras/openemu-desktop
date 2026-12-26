# OpenEmu'da bulunmayan sistemlerin (Wii, 3DS, DOS, Amiga) tanimlarini ve gorsellerini uretir: src\OpenEmu\Assets\Systems\<ad>.
# Bicim orijinal sistem eklentileriyle aynidir. SVG'ler bu klasordedir; PNG'ye Edge ile cevrilir.
param([string]$Edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", [string]$Work = "$env:TEMP\openemu-art", [switch]$NoArt)
$ErrorActionPreference = 'Stop'; $dest = Join-Path $PSScriptRoot '..\..\src\OpenEmu\Assets\Systems' | Resolve-Path; $enc = New-Object Text.UTF8Encoding $false
Add-Type -AssemblyName System.Drawing; New-Item -ItemType Directory -Force $Work | Out-Null

function U([string]$s) { [Security.SecurityElement]::Escape($s) }
function Write-Plist($path, $body) { [IO.File]::WriteAllText($path, "<?xml version=`"1.0`" encoding=`"UTF-8`"?>`n<!DOCTYPE plist PUBLIC `"-//Apple//DTD PLIST 1.0//EN`" `"http://www.apple.com/DTDs/PropertyList-1.0.dtd`">`n<plist version=`"1.0`">`n<dict>`n$body</dict>`n</plist>`n", $enc) }
function Render-Svg($svg, $png, $size) {
    if (Test-Path $png) { Remove-Item $png }
    $html = "$Work\r.html"; [IO.File]::WriteAllText($html, "<!doctype html><style>html,body{margin:0;background:transparent;overflow:hidden}svg{display:block}</style>" + $svg, $enc)
    $p = Start-Process -PassThru -Wait -WindowStyle Hidden $Edge -ArgumentList '--headless=new', '--disable-gpu', "--user-data-dir=`"$Work\profile`"", '--hide-scrollbars', '--force-device-scale-factor=1', '--default-background-color=00000000', "--window-size=$size,$size", "--screenshot=`"$png`"", ([Uri]$html).AbsoluteUri
    if (-not (Test-Path $png)) { throw "cizilemedi: $png" }
}
function Resize-Png($src, $dst, $size) {
    $i = [Drawing.Image]::FromFile($src); $o = New-Object Drawing.Bitmap $size, $size; $g = [Drawing.Graphics]::FromImage($o); $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
    $g.DrawImage($i, 0, 0, $size, $size); $g.Dispose(); $i.Dispose(); $o.Save($dst); $o.Dispose()
}

# Kontroller: "ad|etiket|x,y (SVG, sol ust)|yaricap|klavye (HID)|Xbox 360 girdisi". "#" ile baslayan satir grup basligidir.
$systems = @(
    @{ Folder = 'Wii'; Id = 'wii'; Name = 'Wii'; P = 'OEWii'; Art = 'wii'; Players = 4; Cover = '1.41'; Type = 'Console'; Media = 'OpticalDisc'; Ext = 'wbfs iso rvz wia gcz ciso wad dol elf'
        Rows = '#D-Pad', 'ButtonUp|Up|332,106|11|82|DPadUp', 'ButtonDown|Down|332,144|11|81|DPadDown', 'ButtonLeft|Left|313,125|11|80|DPadLeft', 'ButtonRight|Right|351,125|11|79|DPadRight',
        '#Nunchuk', 'AnalogUp|Up|150,194|13|26|LeftAnalogUp', 'AnalogDown|Down|150,230|13|22|', 'AnalogLeft|Left|132,212|13|4|LeftAnalogLeft', 'AnalogRight|Right|168,212|13|7|', 'ButtonC|C|150,124|10|20|ButtonX', 'ButtonZ|Z|150,149|14|8|ButtonLeftTrigger',
        '#Wii Remote', 'ButtonA|A|332,190|20|13|ButtonA', 'ButtonB|B|284,166|12|14|ButtonB', 'Button1|1|332,338|13|30|ButtonLeftAnalog', 'Button2|2|332,372|13|31|ButtonY', 'ButtonMinus|-|306,240|9|45|ButtonBack', 'ButtonPlus|+|358,240|9|46|ButtonStart', 'ButtonHome|Home|332,240|9|11|ButtonHome',
        'ButtonShake|Shake Wiimote|332,283|18|9|ButtonRightTrigger', 'ButtonShakeNunchuk|Shake Nunchuk|150,290|25|21|ButtonRightAnalog',
        '#Pointer', 'RightAnalogUp|Up||||RightAnalogUp', 'RightAnalogDown|Down||||', 'RightAnalogLeft|Left||||RightAnalogLeft', 'RightAnalogRight|Right||||',
        '#Classic Controller', 'ButtonX|X||||ButtonX', 'ButtonY|Y||||ButtonY', 'ButtonL|L||||ButtonLeftTrigger', 'ButtonR|R||||ButtonRightTrigger', 'ButtonZL|ZL||||ButtonLeftShoulder', 'ButtonZR|ZR||||ButtonRightShoulder' },
    @{ Folder = '3DS'; Id = '3ds'; Name = 'Nintendo 3DS'; P = 'OE3DS'; Art = '3ds'; Players = 1; Cover = '1.13'; Type = 'Handheld'; Media = 'Cartridge'; Ext = '3ds 3dsx cci cxi app z3dsx zcci zcxi'
        Rows = '#D-Pad', 'ButtonUp|Up|108,366|10|82|DPadUp', 'ButtonDown|Down|108,398|10|81|DPadDown', 'ButtonLeft|Left|92,382|10|80|DPadLeft', 'ButtonRight|Right|124,382|10|79|DPadRight',
        '#Circle Pad', 'AnalogUp|Up|108,300|11|26|LeftAnalogUp', 'AnalogDown|Down|108,330|11|22|', 'AnalogLeft|Left|93,315|11|4|LeftAnalogLeft', 'AnalogRight|Right|123,315|11|7|',
        '#C-Stick', 'RightAnalogUp|Up|363,292|6||RightAnalogUp', 'RightAnalogDown|Down|363,304|6||', 'RightAnalogLeft|Left|357,298|6||RightAnalogLeft', 'RightAnalogRight|Right|369,298|6||',
        '#', 'ButtonA|A|414,342|12|15|ButtonB', 'ButtonB|B|392,364|12|14|ButtonA', 'ButtonX|X|392,320|12|12|ButtonY', 'ButtonY|Y|370,342|12|13|ButtonX',
        '#', 'ButtonL|L|90,268|12|20|ButtonLeftShoulder', 'ButtonR|R|410,268|12|8|ButtonRightShoulder', 'ButtonZL|ZL|132,268|10|30|ButtonLeftTrigger', 'ButtonZR|ZR|367,268|10|32|ButtonRightTrigger',
        '#', 'ButtonStart|Start|301,427|12|40|ButtonStart', 'ButtonSelect|Select|199,427|12|229|ButtonBack', 'ButtonHome|Home/Swap screens|250,427|12|11|ButtonLeftAnalog' },
    @{ Folder = 'DOS'; Id = 'dos'; Name = 'DOS'; P = 'OEDOS'; Art = 'dos'; Players = 4; Cover = '1.25'; Type = 'Computer'; Media = 'FloppyDisk'; Ext = 'dosz exe com bat img ima vhd jrc conf m3u'
        Rows = '#D-Pad', 'ButtonUp|Up|126,222|15||DPadUp', 'ButtonDown|Down|126,278|15||DPadDown', 'ButtonLeft|Left|98,250|15||DPadLeft', 'ButtonRight|Right|154,250|15||DPadRight',
        '#Left Analog Stick', 'LeftAnalogUp|Up||||LeftAnalogUp', 'LeftAnalogDown|Down||||', 'LeftAnalogLeft|Left||||LeftAnalogLeft', 'LeftAnalogRight|Right||||',
        '#Right Analog Stick', 'RightAnalogUp|Up||||RightAnalogUp', 'RightAnalogDown|Down||||', 'RightAnalogLeft|Left||||RightAnalogLeft', 'RightAnalogRight|Right||||',
        '#', 'ButtonA|A|411,250|18||ButtonB', 'ButtonB|B|374,287|18||ButtonA', 'ButtonX|X|374,213|18||ButtonY', 'ButtonY|Y|337,250|18||ButtonX',
        '#', 'ButtonL1|L|130,150|16||ButtonLeftShoulder', 'ButtonR1|R|370,150|16||ButtonRightShoulder', 'ButtonL2|L2||||ButtonLeftTrigger', 'ButtonR2|R2||||ButtonRightTrigger',
        '#', 'ButtonStart|Start|280,290|14||ButtonStart', 'ButtonSelect|Select|220,290|14||ButtonBack', 'ButtonL3|On-Screen Keyboard|250,228|20||ButtonLeftAnalog' },
    @{ Folder = 'Amiga'; Id = 'amiga'; Name = 'Amiga'; P = 'OEAmiga'; Art = 'amiga'; Players = 2; Cover = '1.27'; Type = 'Computer'; Media = 'FloppyDisk'; Ext = 'adf adz dms fdi ipf hdf hdz lha uae rp9 m3u'
        Rows = '#Joystick', 'ButtonUp|Up|250,122|20||DPadUp', 'ButtonDown|Down|250,180|20||DPadDown', 'ButtonLeft|Left|221,150|20||DPadLeft', 'ButtonRight|Right|279,150|20||DPadRight',
        '#', 'ButtonFire1|Fire 1|152,347|30||ButtonA', 'ButtonFire2|Fire 2|348,347|30||ButtonB',
        '#CD32', 'ButtonGreen|Green||||ButtonX', 'ButtonYellow|Yellow||||ButtonY', 'ButtonRewind|Rewind||||ButtonLeftShoulder', 'ButtonForward|Fast Forward||||ButtonRightShoulder', 'ButtonPlay|Play/Pause||||ButtonStart' }
)

foreach ($s in $systems) {
    $dir = "$dest\$($s.Folder)"; New-Item -ItemType Directory -Force $dir | Out-Null; $img = "controller_$($s.Art)"; $groups = ''; $open = $false; $names = @(); $pos = ''; $kb = ''; $pad = ''; $mask = ''; $rows = @()
    foreach ($r in $s.Rows) {
        if ($r[0] -eq '#') { if ($open) { $groups += "`t`t</array>`n" }; $groups += "`t`t<array>`n"; if ($r.Length -gt 1) { $groups += "`t`t`t<string>$(U $r.Substring(1))</string>`n" }; $open = $true; continue }
        $c = $r -split '\|'; $n = $s.P + $c[0]; $names += $n; $rows += , $c
        $groups += "`t`t`t<dict>`n`t`t`t`t<key>OEControlListKeyLabelKey</key>`n`t`t`t`t<string>$(U $c[1])</string>`n`t`t`t`t<key>OEControlListKeyNameKey</key>`n`t`t`t`t<string>$n</string>`n`t`t`t</dict>`n"
        if ($c[2]) { $x, $y = $c[2] -split ','; $pos += "`t`t<key>$n</key>`n`t`t<string>{$x, $(500 - [int]$y)}</string>`n"; $mask += "<circle cx='$x' cy='$y' r='$($c[3])'/>" }
        if ($c[4]) { $kb += "`t<key>$n</key>`n`t<integer>$($c[4])</integer>`n" }
        if ($c[5]) { $pad += "`t`t<key>$n</key>`n`t`t<string>OEControllerMicrosoftXbox360$($c[5])</string>`n" }
    }
    $groups += "`t`t</array>`n"
    $axes = ''; foreach ($a in $names | Where-Object { $_ -match 'Analog(Up|Left)$' }) { $axes += "`t`t`t<array>`n`t`t`t`t<string>$a</string>`n`t`t`t`t<string>$($a -replace 'Up$','Down' -replace 'Left$','Right')</string>`n`t`t`t</array>`n" }
    $body = "`t<key>OEControlListKey</key>`n`t<array>`n$groups`t</array>`n`t<key>OEControlTypesKey</key>`n`t<dict>`n`t`t<key>OEAxisControlsKey</key>`n`t`t<array>`n$axes`t`t</array>`n`t</dict>`n"
    $body += "`t<key>OEFileSuffixes</key>`n`t<array>`n$(($s.Ext -split ' ' | ForEach-Object { "`t`t<string>$_</string>`n" }) -join '')`t</array>`n"
    $body += "`t<key>OEGenericControlNamesKey</key>`n`t<array>`n$(($names | ForEach-Object { "`t`t<string>$_</string>`n" }) -join '')`t</array>`n"
    $body += "`t<key>OENumberOfPlayersKey</key>`n`t<integer>$($s.Players)</integer>`n`t<key>OESystemCoverAspectRatio</key>`n`t<string>$($s.Cover)</string>`n`t<key>OESystemIcon</key>`n`t<string>$($s.Art)_library</string>`n"
    $body += "`t<key>OESystemIdentifier</key>`n`t<string>openemu.system.$($s.Id)</string>`n`t<key>OESystemName</key>`n`t<string>$($s.Name)</string>`n`t<key>OESystemType</key>`n`t<string>OESystemType$($s.Type)</string>`n`t<key>OESystemMedia</key>`n`t<array>`n`t`t<string>OESystemMedia$($s.Media)</string>`n`t</array>`n"
    Write-Plist "$dir\Info.plist" $body
    Write-Plist "$dir\Controller-Preferences.plist" "`t<key>OEControllerImageKey</key>`n`t<string>$img</string>`n`t<key>OEControllerImageMaskKey</key>`n`t<string>${img}_mask</string>`n`t<key>OEControllerKeyPositionKey</key>`n`t<dict>`n$pos`t</dict>`n"
    Write-Plist "$dir\Keyboard-Mappings.plist" $kb
    Write-Plist "$dir\Controller-Mappings.plist" "`t<key>OEControllerMicrosoftXbox360</key>`n`t<dict>`n$pad`t</dict>`n"
    if ($NoArt) { "$($s.Name): $($names.Count) kontrol"; continue }
    Render-Svg ([IO.File]::ReadAllText("$PSScriptRoot\$img.svg")) "$dir\$img@2x.png" 1000; Resize-Png "$dir\$img@2x.png" "$dir\$img.png" 500
    Render-Svg "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 500 500' width='1000' height='1000'>$mask</svg>" "$dir\${img}_mask@2x.png" 1000; Resize-Png "$dir\${img}_mask@2x.png" "$dir\${img}_mask.png" 500
    # Kucuk pencere boyutlarinda Edge kirpiyor: simge buyuk cizilip en yakin pikselle 32'ye indirilir.
    $svg = [IO.File]::ReadAllText("$PSScriptRoot\icon_$($s.Art).svg").Replace('width="32" height="32" shape', 'width="512" height="512" shape'); Render-Svg $svg "$Work\icon.png" 512
    $i = [Drawing.Bitmap]::FromFile("$Work\icon.png"); $o = New-Object Drawing.Bitmap 32, 32; for ($y = 0; $y -lt 32; $y++) { for ($x = 0; $x -lt 32; $x++) { $o.SetPixel($x, $y, $i.GetPixel($x * 16 + 8, $y * 16 + 8)) } }
    $i.Dispose(); $o.Save("$dir\$($s.Art)_library@2x.png"); $o.Dispose(); Resize-Png "$dir\$($s.Art)_library@2x.png" "$dir\$($s.Art)_library.png" 16
    "$($s.Name): $($names.Count) kontrol"
}

# OpenEmu'nun kendi simgesini cizmedigi sistemler (orijinalde baska bir konsolun simgesi durur)
$extraIcons = @{ dreamcast = 'Dreamcast'; ps2 = 'PlayStation 2'; supervision = 'Supervision' }
if (-not $NoArt) {
    foreach ($n in $extraIcons.Keys) {
        $dir = "$dest\$($extraIcons[$n])"; if (-not (Test-Path $dir)) { throw "klasor yok: $dir" }
        Render-Svg ([IO.File]::ReadAllText("$PSScriptRoot\icon_$n.svg").Replace('width="32" height="32" shape', 'width="512" height="512" shape')) "$Work\icon.png" 512
        $i = [Drawing.Bitmap]::FromFile("$Work\icon.png"); $o = New-Object Drawing.Bitmap 32, 32; for ($y = 0; $y -lt 32; $y++) { for ($x = 0; $x -lt 32; $x++) { $o.SetPixel($x, $y, $i.GetPixel($x * 16 + 8, $y * 16 + 8)) } }
        $i.Dispose(); $o.Save("$dir\${n}_library@2x.png"); $o.Dispose(); Resize-Png "$dir\${n}_library@2x.png" "$dir\${n}_library.png" 16; "$n simgesi"
    }
}

# OpenEmu'nun bos biraktigi kontrol resimleri (controllers.txt). build-assets.ps1 yeniden calistirilirsa bu betik de calistirilmalidir.
Get-Content "$PSScriptRoot\controllers.txt" | Where-Object { $_ -and $_[0] -ne '#' } | ForEach-Object { $p = $_ -split ';'; [pscustomobject]@{ Folder = $p[0]; Img = $p[1]; Key = $p[2]; X = [int]($p[3] -split ',')[0]; Y = [int]($p[3] -split ',')[1]; R = $p[4] } } | Group-Object Folder | ForEach-Object {
    $dir = "$dest\$($_.Name)"; if (-not (Test-Path $dir)) { throw "klasor yok: $dir" }; $img = $_.Group[0].Img; $pos = ''; $mask = ''
    foreach ($k in $_.Group) { $pos += "`t`t<key>$($k.Key)</key>`n`t`t<string>{$($k.X), $(500 - $k.Y)}</string>`n"; $mask += "<circle cx='$($k.X)' cy='$($k.Y)' r='$($k.R)'/>" }
    Write-Plist "$dir\Controller-Preferences.plist" "`t<key>OEControllerImageKey</key>`n`t<string>$img</string>`n`t<key>OEControllerImageMaskKey</key>`n`t<string>${img}_mask</string>`n`t<key>OEControllerKeyPositionKey</key>`n`t<dict>`n$pos`t</dict>`n"
    if (-not $NoArt) {
        Render-Svg ([IO.File]::ReadAllText("$PSScriptRoot\$img.svg")) "$dir\$img@2x.png" 1000; Resize-Png "$dir\$img@2x.png" "$dir\$img.png" 500
        Render-Svg "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 500 500' width='1000' height='1000'>$mask</svg>" "$dir\${img}_mask@2x.png" 1000; Resize-Png "$dir\${img}_mask@2x.png" "$dir\${img}_mask.png" 500
    }
    "$($_.Name): $($_.Count) tus"
}