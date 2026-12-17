# Gimme Thrust

Space Engineers 2 prototype plugin: select a thruster in the terminal's Control Panel and see the maximum thrust it can give.

## Before you run it

This is a prototype plugin, not part of the game. A plugin is code that runs inside Space
Engineers 2 with the same access to your PC as any program you start, and it is not signed or
checked by anyone. Only run it if you trust where you got it from, and back up any
save you care about first.

**Playtests:** plugins should ideally not be used in Keen's playtests, because they can interfere
with the data Keen collects there. If you use them in a playtest anyway, that is at your own discretion.

## Download and install (no building needed)

**Needs greensutil:** this plugin requires `GreensUtil.dll` (greensutil, GreenDAS's shared helper plugin). GreensUtil is a **separate plugin and is not in this zip**: download it from **[GreensUtil releases](https://github.com/GreenDAS/GreensUtil/releases/latest)** and put `GreensUtil.dll` **first** in `-plugins:`, ahead of this plugin.

You only need the plugin zip below. The source code is separate: get it from the green **Code**
button if you want it (see [Build it yourself](#build-it-yourself)).

1. Download **[GimmeThrust.zip](https://github.com/GreenDAS/GimmeThrust/releases/latest/download/GimmeThrust.zip)**. It holds only the plugin, no source code.
   (It's also on this repo's [Releases](https://github.com/GreenDAS/GimmeThrust/releases) page, on the right.)
2. Unzip it anywhere. Keep `GimmeThrust.dll` and `0Harmony.dll` together in the same folder;
   the plugin needs Harmony next to it.
   Download greensutil separately from [GreensUtil releases](https://github.com/GreenDAS/GreensUtil/releases/latest) (once, for all GreenDAS
   plugins) and unzip it next to these files, or into a `GreensUtil` folder beside this plugin's folder.
3. Double-click `launch.cmd`. It finds Space Engineers 2 through Steam and starts it with greensutil and the plugin.
   If it can't find Steam, run `.\find-game.ps1 -SteamDir "<folder containing steam.exe>"` once in PowerShell.
4. Load a world, open the terminal (K) on a ship, go to the Control Panel and select a thruster. Its max thrust shows under the block description.

Prefer starting from Steam? In your Steam library, right-click Space Engineers 2, choose
**Properties**, and in **Launch Options** add the full paths to the DLLs, with **GreensUtil.dll first**:
`-plugins:"C:\full\path\to\GreensUtil.dll;C:\full\path\to\GimmeThrust.dll"`

To run several plugins at once, list every DLL inside one `-plugins:"..."`, separated by semicolons.
The game loads plugins left to right, so greensutil has to come before every plugin that uses it.
If you already run another GreenDAS plugin, list GreensUtil.dll only once, at the start.

## What it does

- **Max thrust**: the thruster's rated maximum thrust from its block definition (for example 40.0 kN for a large atmospheric thruster).
- **Available here** (single player): what it can give right now, at the ship's current spot. That counts whether the block is on, whether it has power or fuel, and its thrust-type efficiency at the current air density (ion thrusters weaken in air, atmospheric ones in space) or under water. It refreshes about once a second while the thruster stays selected.
- Select several blocks and it sums all selected thrusters and says how many are off or without power.
- Nothing is saved into your world, and the game's own values are never changed.

## Keys

None. It needs no keys.

## Known limits

- "Available here" needs single player (it reads the in-process server). As a multiplayer client you only see the rated max thrust.
- The rated value comes from the block definition; mods that change thrust at runtime aren't reflected in it.
- Built against Space Engineers 2 4.1.1.97 (Steam). A game update can break it.

## Logs

- Plugin: `%APPDATA%\SpaceEngineers2\GimmeThrust\`
- Game: `%APPDATA%\SpaceEngineers2\Temp\Logs\` (search for "Plugin NOT loaded" if nothing happens)

## Third-party

Uses [Harmony](https://github.com/pardeike/Harmony) (`0Harmony.dll`), MIT licence - see
`0Harmony-LICENSE.txt`.

## Build it yourself

You only need this if you want to change the code: the plugin zip above already has a built copy.

1. Install Space Engineers 2 from Steam. The build uses the game's DLLs from your own install;
   none are included in this repo.
2. Install the [.NET SDK](https://dotnet.microsoft.com/download), version 9 or newer
   (the game runs on .NET 9).
3. Get `GreensUtil.dll` from the [GreensUtil releases](https://github.com/GreenDAS/GreensUtil/releases/latest). The build looks for it at
   `..\Multiplayer\GreensUtil\bin\Deploy\GreensUtil.dll`; anywhere else, add
   `-p:GreensUtilDll=C:\full\path\to\GreensUtil.dll` to the build command. It is only referenced, never
   copied into the output.
4. Download this repo (green **Code** button, then **Download ZIP**, or `git clone`), open
   PowerShell in its folder and run:

   ```powershell
   dotnet build -c Release
   ```

   The first build finds the game through Steam by itself. `GimmeThrust.dll` and `0Harmony.dll`
   appear in `bin\Release\`. Use them like the files in the plugin zip.

Handy scripts in the repo:

- `run-game.ps1` builds, deploys a copy to `bin\Deploy` and launches the game.
- `publish-release.ps1 -Version <x.y.z>` builds the plugin zip and publishes it as a GitHub release.
- `package.ps1` makes a shareable zip in `dist\`.

## Unofficial plugin and credits

This is an unofficial, fan-made plugin for Space Engineers 2. It is not made, endorsed or
supported by Keen Software House. Space Engineers 2 and its game code, assets and trademarks
belong to [Keen Software House](https://www.keenswh.com/).

The project was started from Keen's SE2 prototype plugin scaffold (the PrototypeEngineers
skill in [Se2PrototypeHubandSkill](https://github.com/KeenSoftwareHouse/Se2PrototypeHubandSkill)),
including the vendored `SE2Core\` folder (MIT licence, (c) Keen Software House s.r.o.; see
THIRD-PARTY-NOTICES.txt), and has been modified. This repository contains no
game files, game assets or decompiled game code: the game's DLLs are referenced from your own
Steam install at build time.

## Licence

The plugin's own code is MIT-licensed: see `LICENSE`. Keen's `SE2Core\` and template scripts keep their own MIT licence (`THIRD-PARTY-NOTICES.txt`).
