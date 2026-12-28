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

CWAN tells you when a new version is out. To update, download it, close CWAN and open the new file. Your mods, copies and saves stay.

## Getting started

1. Start CWAN. The first time, it opens *Manage instances* and lists the Wobbly Life installs it found in your Steam libraries, on Windows and Linux, with their exact version. Flatpak Steam isn't searched; use *Add → Find another base game* to add a game folder by hand.
2. Pick the game and click *Create modded instance*. CWAN tells you what it's about to do: it copies the game (about 2.4 GB) into a folder of its own, copies your saves, and installs BepInEx and ModdingToolkit into the copy. Your Steam install (the *base game*) stays as it is, so Steam can keep updating it and you can still play it without mods.
3. Pick mods and click *Apply*, then *Apply* again on the page that shows what will change. CWAN pulls in anything else a mod needs.
4. Start the modded game with CWAN's *Play* button. Steam's own Play button starts the unmodded game.

**Saves.** A copy's saves are kept apart from the Steam game's: they live in `LocalLow\RubberBandGames\Wobbly Life\CWAN\<copy id>\Save` and Steam Cloud doesn't sync them. Saves you make in the unmodded game don't show up in the copy, and the other way round.

**Game updates.** When Steam updates the game, your copy stays on the old version, so your mods keep working. *Manage instances* shows "Update available"; click *Upgrade...* when your mods are ready for the new version. The previous version is kept, so *Roll back...* can undo it. You can also make a copy of an older version: CWAN downloads it from Steam with your account, and you log in by scanning a QR code with the Steam app.

**Linux (Steam with Proton):** CWAN starts copies through Proton itself, with the setting BepInEx needs, and starts Steam first if it isn't running. There are no launch options to set.

On the command line: `cwan instance sources`, `cwan instance copy <name>`, `cwan instance upgrade <name>` and `cwan instance rollback <name>`.

## Xbox app and PC Game Pass

This is for Wobbly Life 1.2 from the Xbox app on a Windows PC. It doesn't work on an Xbox console.

1. Install Wobbly Life in the Xbox app and start it once.
2. Start CWAN. Pick *Wobbly Life (Xbox app)* and click *Add mods*. CWAN puts the mod loader and Modding Toolkit into the game. The Xbox game can't be copied, so the mods go into the game you already have, for everyone who plays it on that computer.
3. Tick the mods you want, click *Apply*, then *Apply* again on the page that shows what will change.
4. Click *Play*, or start the game from the Xbox app. The first start with mods takes a minute or two and needs the internet. The screen may stay black. Don't close the game.

**Your worlds.** With mods on, you start with an empty list and make new worlds. Your Xbox worlds are kept apart: they don't show up while the mods are on, and they come back when you remove the mods. Modded worlds stay on that computer.

**Which mods?** Mods need a separate version for the Xbox game. Cheats Menu is the first one, and its weather cheats don't work there yet. CWAN only offers the mods that fit your game.

**Game updates.** The Xbox app updates the game by itself, and CWAN can't keep an older version. An update can break mods until their makers update them. CWAN then helps you fix or remove them.

**Back to the game without mods.** Choose *File → Remove all mods...* in CWAN. The worlds you made with mods are kept, and show up again if you add mods later.

On the command line: `cwan instance mod-in-place`, `cwan instance repair` and `cwan instance unmod`.

## Help

**My mods aren't in the game.** Start the game with CWAN's Play button or the "Wobbly Life (modded)" shortcut. Steam's own Play button starts the game without mods. (The Xbox app version is different: there, both CWAN and the Xbox app start the game with mods.) In CWAN, ticking a mod isn't enough: press *Apply*, then *Apply* again on the page that opens.

**CWAN can't find my game.** Check in Steam that Wobbly Life is installed, then close CWAN and open it again. If the game is somewhere else, choose *Add → Find another base game* and pick `Wobbly Life.exe`. For the Xbox app version, install the game in the Xbox app, start it once, then press *Look again* in CWAN.

**Something didn't install.** Check that you're online and try again. If it fails again, report it and paste the details CWAN shows.

**My worlds are gone.** The modded game has its own worlds. It starts with a copy of the ones you had, and after that the two are separate. Your normal worlds are still there when you start the game from Steam. On the Xbox app version, the modded game starts with an empty list, and your Xbox worlds come back when you remove the mods.

**Ask us.** [Report a problem with CWAN](https://github.com/Wobbly-CWAN/CWAN/issues/new) or [with a mod's listing](https://github.com/Wobbly-CWAN/CWAN-NetKAN/issues/new). You need a free GitHub account, so younger players should ask a parent. Say what you did, what happened, and which version of CWAN you have (*Help → About*).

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
- modded instances: copies of the game with their own saves, upgrades and rollbacks; the Steam install is never modded
- mods in the Xbox app's game itself, with their own saves, and a way to take them all out again
- only Wobbly Life is auto-detected
- the self-updater is off
- the links point here
- its own release workflow

[CWAN.md](CWAN.md) has the details, including how to build it.

## Credits and license

CKAN is the work of the [KSP-CKAN contributors](https://github.com/KSP-CKAN/CKAN/graphs/contributors). This fork only adds Wobbly Life support on top. Problems with this fork belong [here](https://github.com/Wobbly-CWAN/CWAN/issues), not upstream.

MIT licensed, same as upstream ([LICENSE.md](LICENSE.md)). Not affiliated with RubberBandGames or the KSP-CKAN project.
