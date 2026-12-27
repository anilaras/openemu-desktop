# Notices

This is an **unofficial**, volunteer-made port. It is not affiliated with or endorsed by the OpenEmu Team.
The OpenEmu name and logo belong to the OpenEmu Team.

## From the OpenEmu project

The per-game accessory list in `src/OpenEmu/Assets/game-accessories.txt` was collected from the OpenEmu cores (SNES9x-Core, GenesisPlus-Core,
Mednafen-Core), Copyright (c) 2020, OpenEmu Team; their licence is reproduced at the top of that file.

Interface artwork, console definitions, translations and the cheat database in `src/OpenEmu/Assets` (and the images in `docs/img`)
come from [OpenEmu](https://github.com/OpenEmu/OpenEmu). The program code of that project carries the BSD-style licence reproduced in
[LICENSE](LICENSE). The controller illustrations are the work of the artists credited in
[ILLUSTRATIONS.md](https://github.com/OpenEmu/OpenEmu/blob/master/ILLUSTRATIONS.md); that file states no separate licence for them,
so the licence in this repository should not be read as granting rights to those illustrations, the OpenEmu name or the logo.

If you own any of this material and want it changed or removed, please open an issue.

The artwork in `tools/new-systems` was drawn for this port: Wii, Nintendo 3DS, DOS and Amiga, the controller pictures for Arcade, Atari 8-bit,
Commodore 64, Jaguar, MSX, PlayStation 2, Pokémon mini, Supervision and VMU, and the icons for Dreamcast, PlayStation 2 and Supervision.

## Libraries in the packages

| Library | Licence |
|---|---|
| .NET runtime, Microsoft.Data.Sqlite | MIT |
| Avalonia | MIT |
| SkiaSharp / Skia | MIT / BSD-3-Clause |
| SDL 3 (through ppy.SDL3-CS) | zlib / MIT |
| SharpCompress (7z, rar, tar) | MIT |
| SQLite | public domain |
| ICU (Linux package) | Unicode License |
| Inter typeface | SIL Open Font License 1.1 |

## Emulator cores

No emulator core, game or BIOS file is included. Cores are downloaded from the libretro build server when you ask for them,
and each has its own licence, linked from the Cores page of the app.

## Cover art

Covers are not included. The app downloads them, for games in your library, from the [libretro-thumbnails](https://github.com/libretro-thumbnails) archive;
the artwork belongs to its respective owners.
