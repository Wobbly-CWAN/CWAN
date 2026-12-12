# CWAN for Wobbly Life

[<img src="https://img.shields.io/github/downloads/Wobbly-CWAN/CWAN/total.svg?label=%E2%A4%93Download&style=plastic" height="48px" style="height:48px;" />](https://github.com/Wobbly-CWAN/CWAN/releases/latest)

A mod manager for [Wobbly Life](https://store.steampowered.com/app/1211020/Wobbly_Life/). It finds, installs, updates and removes mods for you, and keeps track of dependencies, conflicts and which game version each mod works with. It installs the mod loader (BepInEx) too.

CWAN, the Comprehensive Wobbly Archive Network, is the [Wobbly-CWAN](https://github.com/Wobbly-CWAN) fork of [CKAN](https://github.com/KSP-CKAN/CKAN), the mod manager built for Kerbal Space Program. It is based on CKAN by the KSP-CKAN contributors. The mod catalog it reads is called CWAN too: a plain git repository ([CWAN-meta](https://github.com/Wobbly-CWAN/CWAN-meta)) that anyone can clone or mirror.

[Report a problem with the client](https://github.com/Wobbly-CWAN/CWAN/issues/new) ·
[Report a problem with a mod's listing](https://github.com/Wobbly-CWAN/CWAN-NetKAN/issues/new) ·
[Metadata spec](Spec.md)

## Download

Get the latest release from [Releases](https://github.com/Wobbly-CWAN/CWAN/releases/latest):

| File | For |
|---|---|
| `cwan-windows.exe` | Windows. Self-contained, nothing else to install. Windows SmartScreen will warn you the first time, because the file isn't code-signed. |
| `cwan-mono.exe` | Linux and macOS. Run it with Mono: `mono cwan-mono.exe`. You need `mono` and its WinForms package. |
| `netkan-linux-x64` | The catalog indexer, for mod authors and the catalog bot. Players don't need it. |
| `SHA256SUMS` | Checksums for the files above. |

Both clients are the whole app: run without arguments for the window, or with a command such as `help` for the command line.

The built-in updater is turned off in this fork. To update, download the new release.

## Getting started

1. **Back up your saves** before installing mods. On Windows they are in `%USERPROFILE%\AppData\LocalLow\RubberBandGames\Wobbly Life\Save`.
2. Start CWAN. The first time, it looks for Wobbly Life in your Steam libraries, on Windows and Linux, and adds it. Flatpak Steam isn't searched. If it doesn't find the game, it opens *Manage game instances*: choose *New game instance → Add instance to CWAN* and pick the folder with `Wobbly Life.exe`. Later you can get back there with *File → Manage game instances*, or use `cwan instance add <name> <path>` on the command line.
3. Pick mods and click *Apply*. CWAN pulls in BepInEx and anything else a mod needs.

**Linux (Steam with Proton):** BepInEx loads through a `winhttp.dll` proxy, which Proton ignores unless you tell it otherwise. Set the game's Steam launch option to:

```
WINEDLLOVERRIDES="winhttp=n,b" %command%
```

**Which version of the game?** Mods here are for the Steam version, which is a Mono build using BepInEx 5. The Xbox app / PC Game Pass version is an IL2CPP build that needs different mods. CWAN detects which build a folder holds and won't install Steam mods on the wrong one.

## For modders

- Start from [mod-template](https://github.com/Wobbly-CWAN/mod-template) and build on [ModdingToolkit](https://github.com/Wobbly-CWAN/ModdingToolkit).
- Publish a GitHub release, then open a pull request in [CWAN-NetKAN](https://github.com/Wobbly-CWAN/CWAN-NetKAN) with a short `.netkan` file. A bot adds every new release to the catalog after that.
- The [metadata spec](Spec.md) is CKAN's, with a few Wobbly Life additions:
  - install targets `BepInEx/plugins`, `BepInEx/patchers` and `GameRoot`
  - game versions have four parts, like `1.2.0.0`
  - game version fields are `game_version`, `game_version_min`, `game_version_max` and `game_version_strict`; CKAN's `ksp_version*` names still work
  - `WobblyLife-Mono` and `WobblyLife-IL2CPP` are detected automatically and can be used in `depends` or `conflicts`
- To check a `.ckan` file, run `chmod +x netkan-linux-x64` once, then `./netkan-linux-x64 --game WobblyLife --validate-ckan MyMod.ckan`. It downloads the mod, so the download URL must work.

## How this fork differs from upstream CKAN

It's kept as close to upstream as possible, and the Wobbly Life game definition is written so it could be offered back. The fork-only changes are:
- separate `CWAN` folders for app data and in each game folder, so it can sit next to an upstream CKAN that manages KSP
- only Wobbly Life is auto-detected
- the self-updater is off
- the links point here
- its own release workflow

[CWAN.md](CWAN.md) has the details, including how to build it.

## Credits and license

CKAN is the work of the [KSP-CKAN contributors](https://github.com/KSP-CKAN/CKAN/graphs/contributors). This fork only adds Wobbly Life support on top. Problems with this fork belong [here](https://github.com/Wobbly-CWAN/CWAN/issues), not upstream.

MIT licensed, same as upstream ([LICENSE.md](LICENSE.md)). Not affiliated with RubberBandGames or the KSP-CKAN project.
