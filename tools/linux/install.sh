#!/bin/sh
# OpenEmu'yu yalnızca bu kullanıcı için kurar (yönetici izni gerekmez).
set -e
src=$(cd "$(dirname "$0")" && pwd)
data=${XDG_DATA_HOME:-$HOME/.local/share}
dst=$data/openemu-app
mkdir -p "$dst" "$data/applications" "$data/icons/hicolor/256x256/apps" "$data/mime/packages"
cp -R "$src/." "$dst/"
chmod +x "$dst/OpenEmu"
cp "$dst/openemu.png" "$data/icons/hicolor/256x256/apps/openemu.png"

# Çift tıklayıp açma. Yalnızca oyunlarda kullanılan uzantılar: sistemin tanıdığı türler (application/x-nes-rom gibi)
# olduğu gibi kullanılır, tanımadıkları için kendi türümüz eklenir. Varsayılan uygulama seçimleri değiştirilmez.
own="32x 3ds 3dsx a26 a52 a78 adf adz atr cci cdi col cso cxi d64 d71 d81 dms dosz fds fig g64 gb gba gbc gcm gcz gdi gg hdf hdz intv ipf j64 jag lnx min mx1 mx2 n64 nds nes ngc ngp npc p64 pbp pce rp9 rvz sfc sgb smc smd sms snes t64 v64 vb vec vms wbfs wia ws wsc xex xfd z3dsx z64 zcci zcxi"
types=application/x-openemu-game
globs=
for e in $own; do
  known=
  for d in $(printf %s "${XDG_DATA_DIRS:-/usr/local/share:/usr/share}" | tr ':' ' '); do
    [ -f "$d/mime/globs2" ] && known="$known $(awk -F: -v g="*.$e" 'tolower($3) == g { print $2 }' "$d/mime/globs2")"
  done
  hit=
  for t in $known; do
    hit=1
    # Oyunla ilgisi olmayan bir türle çakışan uzantıya dokunulmaz.
    case $t in application/x-*rom | application/vnd.*rom | application/x-*-cue | application/x-*disk* | application/x-*image) case ";$types;" in *";$t;"*) ;; *) types="$types;$t" ;; esac ;; esac
  done
  [ -n "$hit" ] || globs="$globs
    <glob pattern=\"*.$e\"/>"
done
cat > "$data/mime/packages/openemu.xml" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<mime-info xmlns="http://www.freedesktop.org/standards/shared-mime-info">
  <mime-type type="application/x-openemu-game">
    <comment>Game</comment>
    <comment xml:lang="tr">Oyun</comment>
    <icon name="openemu"/>$globs
  </mime-type>
</mime-info>
EOF
cat > "$data/applications/openemu.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=OpenEmu
Comment=Retro video game library and player
Exec="$dst/OpenEmu" %F
Icon=openemu
Categories=Game;Emulator;
MimeType=$types;application/x-cue;
StartupWMClass=openemu
Terminal=false
EOF
command -v update-mime-database >/dev/null 2>&1 && update-mime-database "$data/mime" || true
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$data/applications" || true
echo "Installed: $dst/OpenEmu"
