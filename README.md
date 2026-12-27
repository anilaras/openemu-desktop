# OpenEmu for Windows & Linux

**English** · [Türkçe](README.tr.md)

**[Website](https://anilaras.com.tr/openemu-desktop/) · [Download](https://github.com/anilaras/openemu-desktop/releases/latest)**

An unofficial, volunteer-made version of [OpenEmu](https://github.com/OpenEmu/OpenEmu) for Windows and Linux. It is not affiliated with or
endorsed by the OpenEmu Team.

![Library](docs/img/grid.png)

This app brings the interface of OpenEmu for macOS to Windows and Linux from a single code base: .NET 10 + Avalonia.
Games run on [libretro](https://www.libretro.com) cores; sound and gamepads go through SDL3.

## Running it

| | |
|---|---|
| Windows | Download [OpenEmu-Setup.exe](https://github.com/anilaras/openemu-desktop/releases/latest/download/OpenEmu-Setup.exe) and run it. It installs for your account only and needs no administrator rights; run a newer one over it to update, and uninstall it from Windows Settings (your games and saves are kept). Without installing: unzip [OpenEmu-win-x64.zip](https://github.com/anilaras/openemu-desktop/releases/latest/download/OpenEmu-win-x64.zip) and run `OpenEmu.exe`. The builds are not code-signed, so Windows may show a warning (More info → Run anyway) |
| Linux | Download [OpenEmu-linux-x64.tar.gz](https://github.com/anilaras/openemu-desktop/releases/latest/download/OpenEmu-linux-x64.tar.gz); `tar xf OpenEmu-linux-x64.tar.gz && sh OpenEmu-linux-x64/install.sh`, then start OpenEmu from the applications menu |

.NET does not have to be installed. Drag your games onto the window. The core a game needs is downloaded from the libretro build server, with
your permission, the first time you play (you can also install it from Preferences → Cores). For systems that need a BIOS, drop the files onto
Preferences → System Files. The app contains no games and no BIOS files.

All 46 systems are on by default. Hide the ones you do not use with Edit next to the "Consoles" heading. The app looks for a new version once a day
and tells you when there is one; you can turn this off in Preferences → Library.

Wii, Nintendo 3DS, DOS and Amiga were added in this version (the original OpenEmu does not have them):

- **DOS:** drag in the game's folder or zip file. A single `.exe`/`.com` is not copied; it runs from where it is.
- **Amiga:** starts with the built-in AROS when there is no Kickstart; most games need a Kickstart (Preferences → System Files).
- **Changing disks (Amiga, DOS, Commodore 64):** when a game asks for another disk, choose it under Discs in the gear menu of the game bar.
  Disks named like `Game (Disk 1 of 3).adf` are listed together, also when they are in one zip file. For any other disk, tape or cartridge use Insert Cart/Disk/Tape… in the gear menu.
- **Accessories:** as in the Mac cores, games that need a light gun, mouse, multitap, six-button pad or 3D pad get it automatically (NES, SNES,
  Mega Drive, Master System, 32X, PlayStation, Saturn). The mouse aims the gun, left click fires, right click is reload or the second button.
- **PlayStation and Saturn games on several discs:** add every disc (`Game (Disc 1).cue`, `Game (Disc 2).cue`…) and switch under Discs in the gear menu.
- **Covers:** right-click a game and choose Find Cover on Google…; the search opens in your browser and the picture you copy there becomes the cover.
  You can also paste a copied picture with Ctrl+V, or drag a picture from a folder or the browser onto the cover.
- **Wii Remote:** pair it with Add a Wiimote… in the Input menu of Preferences → Controls (needs Bluetooth; on Linux, `bluetoothctl`).
- **Archives:** games can be in zip, 7z, rar, tar, gz and tgz files. Discs with a broken cue/gdi sheet or ECM compression are reported with the reason.
- **Opening by double-click:** the Windows installer (tick the box) and the Linux `install.sh` connect game files such as `.nes` or `.sfc` to OpenEmu, unless
  another program already opens them. Files that are not only used for games (zip, iso, bin…) are left alone; on Windows OpenEmu is in their Open with list.
- **Several gamepads:** each pad keeps its player number, also when another one is unplugged. To give a pad to another player, choose the player in
  Preferences → Controls and pick the pad in the Input menu. When a pad disconnects or its battery is low, the game pauses and tells you.
- **More than one library:** hold Alt while OpenEmu starts to choose or create a library. The same question appears when the library's drive is not connected.
- **Animations:** pages, covers, menus and scrolling move smoothly. Turn this off in Preferences → Appearance; it is also off when Windows is set not to show animations.
- **Automatic covers** come from the [libretro-thumbnails](https://github.com/libretro-thumbnails) archive and are matched by file name. Games without a cover are looked up once after updating; to try again, right-click a game and choose Download Cover Art.
- **Big files:** while a large game is being added, the panel below the sidebar shows its name, how much has been copied and the time left. You can pause or cancel it there.
- **3DS:** only decrypted games open. The mouse is the touch screen.
- **Wii:** the default controller is Wii Remote + Nunchuk; change it from the in-game menu. Without a gamepad the mouse is the pointer, left
  click is A and right click is B. On Linux, Dolphin needs `libusb` (most desktops have it; otherwise `sudo apt install libusb-1.0-0`).

## Shortcuts

The same as the original menu, with Ctrl instead of ⌘. They are all listed in the gear menu below the sidebar as well.

| Library | |
|---|---|
| Ctrl+1 / Ctrl+2 | Cover / list view |
| Ctrl+3 … Ctrl+6 | Library, Save States, Screenshots, Homebrew |
| Ctrl+Enter or double click | Start the selected game (Enter renames it) |
| Ctrl+O / Ctrl+N / Ctrl+F | Open a game / new collection / search |
| Ctrl+V | Use the copied picture as the cover of the selected games |
| Ctrl+Shift+R, Space | Show the file in its folder, preview a screenshot |

| Game | |
|---|---|
| Ctrl+S / Ctrl+L | Quick save / quick load |
| Ctrl+T / Ctrl+Shift+T | Screenshot (with the filter / the core's own frame) |
| Ctrl+P, Ctrl++ / Ctrl+- | Pause, volume |
| Ctrl+Shift+H, F11 | Hide the control bar, full screen |
| Space / Backspace, F5 / F9 / F12 | Fast forward / rewind, quick save / load / screenshot (can be changed) |

On systems with a keyboard (DOS, Amiga, Commodore 64, MSX, Atari 8-bit) every key goes to the game, and the game shortcuts use **Ctrl+Shift**
instead of Ctrl (quick save is Ctrl+Shift+S, for example). The F5, F9, F12, Space and Backspace shortcuts are off on these systems. On DOS and
Amiga, clicking the picture locks the mouse to the game and **Ctrl+F10** releases it (you can turn this off in the gear menu).

Hold Alt in menus to get "Delete" instead of "Load". The settings macOS hides behind
a secret code are on the Appearance and Advanced pages of Preferences.

## Where are my files?

`%APPDATA%\OpenEmu` on Windows and `~/.local/share/openemu` on Linux. Set the `OPENEMU_HOME` environment variable to use another folder.
If something goes wrong, look at `openemu.log` in the same folder.

## Development

```powershell
dotnet run --project src\OpenEmu          # development build
powershell -File tools\publish.ps1        # packages for both platforms in dist\ (the installer needs Inno Setup 6)
```

- `src/OpenEmu/Core`: library (SQLite), importing, system definitions, translations, core/BIOS/game information
- `src/OpenEmu/Emulation`: libretro layer, OpenGL context, sound, game session. The core runs in a separate helper process (`CoreHost.cs`; the
  same executable started with `--core-host`) and talks to the interface over a pipe and shared memory (`Ipc.cs`). If a core crashes, only the game closes
- `src/OpenEmu/Input`: key and gamepad bindings
- `src/OpenEmu/UI`: the interface (no XAML; controls draw themselves)
- `tools/build-assets.ps1`: extracts the images, system definitions and translations from the original app. Texts that exist only in this port are in `Assets/Strings/<language>.Own.strings` (English and Turkish in `Core/Foundation.cs`)
- `tools/new-systems`: artwork (SVG) for the systems OpenEmu does not have, and `build.ps1`, which makes the system folders from it

Code comments and log messages are in Turkish.

### Tests

The two small cores in `tools/testcore` exercise video, sound, input and saving (`testcore.c`) and OpenGL (`testcore_gl.c`) without a ROM.
Commands in the file named by `OPENEMU_SCRIPT` run in order at startup (`src/OpenEmu/UI/Dev.cs`), for example:

```
system nes
play Contra
wait 1000
shot C:\temp\game.png Contra
quit
```

## Website

The `docs/` folder is a site that needs no build step (English and Turkish); GitHub Pages serves it from the `main` branch.

For a new version, make the packages with `tools/publish.ps1`, create a release and add `dist/OpenEmu-Setup.exe`, `dist/OpenEmu-win-x64.zip` and
`dist/OpenEmu-linux-x64.tar.gz` without renaming them. The download buttons on the site always point to the latest release.

The download and GitHub links are built from `REPO` in `docs/site.js`; update it if you fork or rename the repository.

## Differences from the original

- libretro cores are used instead of OpenEmu's own; save states made by the macOS version do not load here.
- All 19 macOS filters are there, plus CRT, LCD, Scale2x and Scanlines. They were rewritten for this app under the same names, so they look close but not identical, and
  their parameters differ. Presets work, `.oeshaderplugin` files do not.
- Adaptive sync (Preferences → Gameplay) is experimental: it has not been tried on a variable refresh rate display. On Linux it needs X11 and a driver that supports it.
- Core updates are not installed by themselves. An "Update" button (or "Update All" for several) appears on the Cores page; a new build can break old save states.
- The typeface is Inter, a close match, instead of Apple's San Francisco, which cannot be distributed outside Apple platforms.
- A gear menu below the sidebar replaces the menu bar. A starry transition replaces the Quartz animation at startup.
- A change between light and dark appearance takes effect after a restart.
- The Share menu opens the Windows share window; on Linux it offers e-mail, copy and save instead.
- The Touch Bar buttons are shown as a strip at the bottom of the window (View → Show Touch Bar); they are off by default.
- Rewind is off for cores whose save states are expensive (3DS, GameCube, Wii…).

## Licence

The code is distributed under the same BSD licence as OpenEmu: [LICENSE](LICENSE). The images, system definitions and translations come from the
[OpenEmu](https://github.com/OpenEmu/OpenEmu) project; the "OpenEmu" name and logo belong to the OpenEmu Team and the controller illustrations to
their artists, and this licence does not cover them. Details and the libraries used: [NOTICE.md](NOTICE.md).
