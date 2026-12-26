#!/bin/sh
# OpenEmu'yu yalnızca bu kullanıcı için kurar (yönetici izni gerekmez).
set -e
src=$(cd "$(dirname "$0")" && pwd)
data=${XDG_DATA_HOME:-$HOME/.local/share}
dst=$data/openemu-app
mkdir -p "$dst" "$data/applications" "$data/icons/hicolor/256x256/apps"
cp -R "$src/." "$dst/"
chmod +x "$dst/OpenEmu"
cp "$dst/openemu.png" "$data/icons/hicolor/256x256/apps/openemu.png"
cat > "$data/applications/openemu.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=OpenEmu
Comment=Retro video game library and player
Exec="$dst/OpenEmu" %F
Icon=openemu
Categories=Game;Emulator;
StartupWMClass=openemu
Terminal=false
EOF
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$data/applications" || true
echo "Installed: $dst/OpenEmu"