# CWAN fork of CKAN

This is the [Wobbly-CWAN](https://github.com/Wobbly-CWAN) fork of
[KSP-CKAN/CKAN](https://github.com/KSP-CKAN/CKAN). It adds Wobbly Life as a game
and is the client and indexer (`netkan`) for the CWAN mod catalog. The client is called
CWAN (code internals keep CKAN's names, so upstream merges stay workable);
CWAN is also the name of the mod catalog. License: MIT, same as upstream
(see [LICENSE.md](LICENSE.md)).

## How this fork differs from upstream

The game definition is one self-contained commit that could go upstream as a PR:
`Core/Games/WobblyLife.cs`, `Core/builds-wobbly.json`, the four-part game version
patterns and the BepInEx install targets in `CKAN.schema`, and tests.
Other upstreamable commits sit next to it: dots in NetKAN kref owner/repo names,
the `0BSD` license, keeping the fourth version number in the instance list and
modpacks for games that use it, the Wobbly Life launch and version fallback fixes,
the `ksp_version*` to `game_version*` rename (old names still accepted),
and the `spec_version` v1.37 gates. See [Upstream PR notes](#upstream-pr-notes).

Fork-only commits, each prefixed `CWAN:`:

- **App data folder `CWAN`.** Config, repository data, download cache and build maps
  live in `~/.local/share/CWAN` (Linux) or `%LOCALAPPDATA%\CWAN` (Windows),
  so an upstream CKAN on the same machine keeps its own `CKAN` folder untouched.
  The override variable is `CWAN_CONFIG_FILE`. The fork also doesn't purge upstream's
  old `HKCU\Software\CKAN` registry keys and doesn't register itself as the `ckan://`
  URL handler.
- **Per-game folder `CWAN`.** Each instance keeps its registry, lock file, settings,
  history and downloads in `<game>/CWAN/`. An existing `<game>/CKAN/` folder isn't read
  or moved.
- **Dark mode (Windows, .NET 10 build).** What the system theme leaves light, the client
  draws itself (`GUI/DarkTheme.cs`). For testing, `CWAN_COLOR_MODE=dark` or `light`
  overrides the Windows setting; it isn't meant for players.
- **Modded copies (*modded instances* in the window) (Wobbly Life only).** `ICopyBasedGame`, implemented only by
  `WobblyLife`, switches a game to copies: installs found in Steam libraries are
  *game sources* (the window says *base game*) (`Core/Instances/GameSource.cs`), read but never written, and every
  instance is a full copy with `CWAN/instance.json` (its id, source and version).
  The client copies the saves, installs ModdingToolkit (which redirects the copy's
  saves), starts copies through Proton itself on Linux (`Core/IO/ProtonLauncher.cs`),
  upgrades and rolls them back with a journal (`Core/Instances/InstanceUpgrader.cs`),
  and downloads older builds with DepotDownloader (`Core/IO/DepotDownloaderTool.cs`,
  QR login only). KSP and KSP2 code paths are unchanged.
- **Mods in the Xbox app's game (Wobbly Life only).** The Xbox app / PC Game Pass game can't be
  copied, so it's modded in its own folder (`Core/Instances/InPlace*.cs`, `Xbox*.cs`).
  `CWAN/instance.json` marks it with `inPlace` and gives it a save folder of its own. The rule
  behind the code: the loader is only switched on while ModdingToolkit's files are there and
  right, since the toolkit keeps the modded game off the Xbox cloud saves. So the installer
  switches it off before every change and on again at the end (`LoaderSwitch.cs`), and a look at
  opening and at Play repairs what an update, an antivirus or a crash left behind.
  `UnityLibs.cs` downloads and checks the zip of Unity libraries that BepInEx 6 needs at its
  first start; it comes from BepInEx's server and may not be hosted by us. Older CWAN releases
  (cwan.9 and before) don't know any of this: don't open such a game with them.
- **Mod icons and screenshots (Wobbly Life only).** `IModMediaGame`, implemented only by
  `WobblyLife`, gives the URL of a media index (`https://wobbly-cwan.github.io/CWAN-media/index.json`,
  written by CWAN-NetKAN's "Publish mod images" workflow). `Core/Net/ModMedia.cs` caches the
  index and the images in `<app data>/media/<game>/`. The GUI shows an Icon column before
  Name, a strip of screenshots in the mod info and a viewer (`ManageModsMedia.cs`,
  `ModInfoScreenshots.cs`, `ScreenshotViewerDialog.cs`, `MainMedia.cs`); images download
  on the few threads of `GUI/MediaWorker.cs`, never the thread pool. Games without an
  index show neither.
- **A queue for waiting changes.** The changes picked in the mod list show on the right of the
  window, or as one line at the bottom of a narrow one (`QueueModel.cs`, `QueuePanel.cs`,
  `QueueStrip.cs`, `MainQueue.cs`). Every Apply installs at once; the Changeset tab no longer
  appears by itself for them.
- **Only Wobbly Life is auto-detected.** KSP and KSP2 are still known games, but
  auto-detection and "Import from Steam" look for Wobbly Life only
  (`GameInstanceManager.AutoDetectedGames`), and it is listed as a source, not
  registered. A KSP instance added by hand keeps its state in `<game>/CWAN/`, separate
  from upstream CKAN's `<game>/CKAN/`. Both clients still install into the same game
  folder, so each sees the other's mods as files it didn't install.
- **Self-updater off.** `AutoUpdate.Enabled` is false, so upstream's GitHub and S3
  update checks and its prompts are never used. Instead the client reads
  `client-version.json` from CWAN-meta and says when a release newer than the tag
  in `CWAN_RELEASE` (stored in the exe at build time) is out. Users update by
  downloading it.
- **Links.** Issue, About and support links point at Wobbly-CWAN repos.
  Help links open the README's Help section (`HelpURLs.Help`); two technical pages
  and the contributors links still point at upstream.
- **Workflows.** `cwan-ci.yml` and `cwan-release.yml`, plus a guard in `build.yml`
  that skips Coveralls outside KSP-CKAN.
- **This file and `cwan-build.Dockerfile`.**
- **`README.md`** is the fork's own, written for Wobbly Life players.

Sync with upstream by **merging** `upstream/master`, never by rebasing and force-pushing:

```sh
git fetch upstream
git merge upstream/master
```

`README.md` is fork-owned. If a merge conflicts on it, keep ours
(`git checkout --ours README.md`) and port anything useful from upstream's by hand.

## Building locally (Linux, in a container)

The full build needs Mono's msbuild and `/usr/lib/mono/4.8-api`
for the net481 WinForms GUI. Fedora has neither, so the build runs in a container
that mirrors upstream's Linux CI job: Ubuntu 22.04, Mono 6.12 with msbuild from the
mono-project repo, .NET 10 SDK and xvfb. See `cwan-build.Dockerfile`.

Build the image once. Use an empty build context so podman doesn't upload the repo:

```sh
mkdir -p /tmp/cwan-empty-ctx
podman build -t localhost/cwan-build:22.04 -f cwan-build.Dockerfile /tmp/cwan-empty-ctx
```

Run commands from the repo root. The flags matter:

- `--userns=keep-id`: rootless podman with your own uid, so build outputs belong to you.
- `--security-opt label=disable`: SELinux would otherwise block the bind mount.
  Don't use `:Z`, which relabels your files.
- `--init`: `xvfb-run` hangs when it runs as PID 1.
- The repo is mounted at the same path as on the host, so paths in `obj/` stay valid.
- `HOME` is inside `_build/`, so NuGet, dotnet and the tests' app data never
  touch your real home directory.

```sh
cwan() {
  podman run --rm --init --userns=keep-id --security-opt label=disable \
    -v "$PWD:$PWD" -w "$PWD" -e HOME="$PWD/_build/cwan-home" \
    localhost/cwan-build:22.04 bash -c 'mkdir -p "$HOME" && "$@"' cwan "$@"
}

# Release build: cwan-mono.exe, netkan.exe, and the linux-x64 single-file publishes
cwan ./build.sh --configuration=Release

# Full test run, as upstream CI does it
cwan xvfb-run -a ./build.sh test --configuration=Debug --where="Category!=FlakyNetwork"

# Quick loop: .NET 10 only, no GUI, no Mono
cwan dotnet build Tests/Tests.csproj -c NoGUI -f net10.0
cwan dotnet test Tests/Tests.csproj -c NoGUI -f net10.0 --no-build --filter "FullyQualifiedName~WobblyLife"
```

Outputs:

| File | What |
|---|---|
| `_build/repack/Release/cwan-mono.exe` | Client, net481, ILRepacked. Runs with Mono on Linux |
| `_build/repack/Release/netkan.exe` | Indexer, net481 |
| `_build/out/CKAN-NetKAN/Release/bin/net10.0/linux-x64/publish/CKAN-NetKAN` | Indexer, self-contained linux-x64 (the release's `netkan-linux-x64`) |
| `_build/out/CKAN-CmdLine/Release/bin/net10.0/linux-x64/publish/CKAN-CmdLine` | Command-line client, self-contained linux-x64 |
| `_build/cwan-mono.exe`, `_build/netkan.exe` | Copies of the **last** build. A Debug test run overwrites them, so use the `repack/Release` paths |

`cwan-windows.exe` (self-contained .NET 10 for Windows) is only built on Windows,
so it comes from the release workflow.

## Running the client safely

- **Until an instance is registered, run only `instance ...` (and `version`).**
  Anything that needs an instance (the GUI, ConsoleUI, `list`, `install`, ...)
  auto-registers every Wobbly Life install it finds in the Steam libraries when there
  are no instances, and creates a `CWAN/` folder inside each of them. Register a game
  *copy* first:

  ```sh
  mono _build/repack/Release/cwan-mono.exe instance add cwan-test /path/to/copy/of/Wobbly\ Life
  mono _build/repack/Release/cwan-mono.exe instance default cwan-test
  ```

  `instance` subcommands are dispatched before any instance lookup
  (`Cmdline/Main.cs`), so they don't trigger the auto-registration.
- On Linux this fork keeps its data in `~/.local/share/CWAN`. An upstream CKAN's
  `~/.local/share/CKAN` isn't read or written.
- Check a `.ckan` file against the Wobbly Life rules. The default game is KSP, which
  rejects `BepInEx/plugins`. Validation downloads the mod, so the URL must be real:

  ```sh
  ./netkan-linux-x64 --game WobblyLife --validate-ckan MyMod.ckan
  ```

## Wobbly Life specifics

- Detected by `Wobbly Life.exe` plus `Wobbly Life_Data/`.
- Version comes from `version.txt` (`STANDALONEWINDOWS64_1.2.0.0-e212af2372d` means
  `1.2.0.0`). All four parts count: patches often change only the last one.
  If `version.txt` is missing or unreadable, the instance is treated as the highest
  known version, with a warning in the log.
- The hash after the version is ignored. A hotfix that ships with the same version
  number and only a new hash looks like the same game version, so there's no
  compatibility prompt, and metadata can't target it.
- Build flavours: `WobblyLife-Mono` (found when `Wobbly Life_Data/Managed/Game.dll`
  exists, the Steam build) and `WobblyLife-IL2CPP` (`GameAssembly.dll`, the Xbox app /
  PC Game Pass build) are auto-detected pseudo-modules, implemented as DLC detectors
  in `Core/Games/WobblyLife/DLC/`. Their version is the game version. `BepInEx` in the
  catalog depends on `WobblyLife-Mono`, so BepInEx 5 and every mod needing it can only
  be installed on the Mono build. `BepInEx-IL2CPP` (BepInEx 6) depends on `WobblyLife-IL2CPP`,
  and a mod's Game Pass build has its own entry, `<Identifier>-IL2CPP`.
- `instance fake` can't fake a flavour (its DLC options are KSP's `--MakingHistory`
  and `--BreakingGround`), so a fake Wobbly Life instance has neither and can't
  install BepInEx. Test on a copy of a real install, or create an empty
  `Wobbly Life_Data/Managed/Game.dll` in the fake folder.
- Install targets: `GameRoot` (BepInEx itself), `BepInEx/plugins` (with an optional
  subfolder), `BepInEx/patchers` and `CWAN/scripts` (WobblyScript's script packs; only
  the folder itself, each pack brings its own). `BepInEx/config` isn't a target because BepInEx
  and the user write config files there. `CWAN/scripts-dev` is the author's, never a target.
- Known builds: `Core/builds-wobbly.json`, refreshed at run time from
  `builds.json` in [CWAN-meta](https://github.com/Wobbly-CWAN/CWAN-meta).
  Keep the two in sync when a game update ships.
- Default compatibility is the installed major.minor, e.g. `1.2` for `1.2.0.0`
  (owner-approved). With that default, four-part pins are advisory: a mod with
  `game_version: 1.2.0.0` or `game_version_max: 1.0.0.4` still counts as compatible
  on 1.2.0.1 or 1.0.0.5, because the `1.2` or `1.0` entry matches. A pin only takes
  effect for users who untick the major.minor entry under compatible game versions.
  Use four parts to record what a mod was tested with, not to keep it off other
  patches of the same minor version.
- Metadata that uses the `game_version*` names, four-part versions, `BepInEx/patchers`
  or a subfolder of `BepInEx/plugins` needs `spec_version` v1.37, and `CWAN/scripts` needs
  v1.38. netkan sets it when it inflates a `.netkan`. `--validate-ckan` checks a `.ckan`
  as written, so a hand-written one must declare it itself.

## Releases

Pushing a tag `v<CHANGELOG version>-cwan.<n>`, e.g. `v1.36.5-cwan.1`, runs
`.github/workflows/cwan-release.yml`. The trigger only matches `v*-cwan.*` and the
first step checks the full pattern, so upstream's `v1.x.y` tags (the clone has all
of them) never start a release. Still, don't push upstream tags to the fork
(`git push --tags`, `--follow-tags`).
A `windows-latest` job runs `build.ps1 --configuration=Release`,
then a normal release (not a prerelease, marked latest) gets:

- `cwan-mono.exe`, `cwan-windows.exe`
- `netkan-linux-x64`. Download it from
  `https://github.com/Wobbly-CWAN/CWAN/releases/latest/download/netkan-linux-x64`
  and `chmod +x` it, since release assets lose the executable bit.
- `SHA256SUMS`

`.github/workflows/cwan-ci.yml` runs upstream's `build.yml` (Windows and Linux,
build and tests) on pushes to master and on pull requests.

Upstream workflows that must stay **disabled** on the fork, because they deploy to
upstream's S3, Docker Hub, NuGet and Discord: `deploy.yml`, `release.yml`, `sign.yml`,
`smoke.yml`, `bounce.yml`, `notify.yml`. `build.yml` stays enabled, since `cwan-ci.yml`
calls it. Disable them (or Actions as a whole) **before the first push**: a new
repository has Actions on, and the first push to master would start `deploy.yml`.

### Telling players about a release

**Before tagging**
- [ ] Write the "what's new" sentence: one sentence, under 200 characters, about what the player notices.
- [ ] Does this release fix something that can lose saves, break the game or harm the computer? Then write the `problem` sentence too. Otherwise leave `serious` as it is in the file: don't remove an older one.

**After the release workflow is green**
- [ ] Download the new `cwan-windows.exe` and open it. *Settings > CWAN settings* shows the new tag as the local version. If it shows only numbers, that build will never announce updates: fix it before going on.
- [ ] Edit `client-version.json` in CWAN-meta (GitHub's website is fine): `version`, `whats_new`, and `serious` if needed. Commit to `main`.
- [ ] CWAN-meta's "Validate ckans" run is green.
- [ ] After five minutes, open the previous CWAN version. The strip shows the new sentence and its button opens the new release.

**If the release turns out bad:** put the previous version back in `client-version.json`. Players who haven't updated stop seeing the notice. Those who have need a fixed release with a higher number.

**First release with this feature only:** cwan.7 and older can't show anything, so tell those players another way. Create `client-version.json` with that release's own tag.

## Gotchas

- The version comes from the first `## v` line in `CHANGELOG.md` plus a `.yyddd` build
  stamp. Master's `1.36.5` is an odd, dev-build number, and dev builds accept metadata
  up to `spec_version` v1.38.999 (upstream's go up to v1.37.999; v1.38 is the fork's own,
  see `Core/Meta.cs`). The `0BSD` license, the `game_version*` names,
  four-part game versions and the Wobbly Life install targets in `BepInEx` need `spec_version`
  v1.37, and `CWAN/scripts` needs v1.38. netkan sets it automatically. If the fork's CHANGELOG
  version ever becomes an even release such as `1.36.6`, the client stops accepting v1.37
  and v1.38 metadata.
- v1.36.5-cwan.1 ignores `game_version*`, so it treats re-inflated mods as compatible
  with every game version. Ship a newer client before the catalog is re-inflated.
- The instance list, the modpack editor and exported modpacks keep all four parts.
  Some GUI text still drops the fourth: the version ranges in a mod's Versions tab
  and in a few warnings (upstream's `GameVersionRange.ToSummaryString`), and the
  "don't show again" text of the launch warning, so `1.2.0.0` shows as `1.2.0`.
  That is display only. The compatibility check uses all four parts.

- Mono's `DataGridView` ignores `DisplayIndex`: columns show in the order they were added.
  So the Icon column is inserted before Name, and `ModList.MakeRow` puts its cell at the
  same position (index 4). Mono also draws a red cross for a null image in an image cell,
  whatever `NullValue` says, so the icon column always gets a bitmap, blank if need be.

- `build.sh deb` and `build.sh rpm` (the `debian/` and `rpm/` packaging) are upstream's and
  still expect `ckan.exe`. The fork doesn't ship Linux packages, so they're left as is.

## Upstream PR notes

Points to raise if the upstreamable commits go to KSP-CKAN/CKAN:

- **`KnownGames.GameByShortName` ignores case** (game-definition commit).
  `ckan filter --game` upper-cased its argument, so `WobblyLife` couldn't be found.
  It also makes `--game wobblylife` and a hand-edited `config.json` game name
  match in any case. Upstream may want it as its own commit.
- **`instance fake` writes all four numbers to the anchor file for games other than
  KSP** (game-definition commit, `GameInstanceManager.FakeInstance`). KSP still writes
  three and puts the build ID in `buildID.txt`. Before, a fake Wobbly Life 1.0.0.5 was
  detected as 1.0.0.
- **`SpecVersionAnalyzer.HasLicense` array fix** (`0BSD` commit). `JArray.Contains`
  compared token references, so a license inside an array never raised the minimum
  spec version. With the fix, existing metadata with `license: [ ..., "MPL-2.0" ]`
  gets v1.30 instead of a lower version the next time netkan inflates it.
- **`game_version*` rename.** It's gated at v1.37, so netkan stops writing `sha1` for
  any module with a game version, and modpacks become v1.37. A module with both the
  old and the new name of the same field is rejected.
- **The v1.37 gates assume upstream's next spec version is v1.37.** If upstream
  releases v1.37 first, renumber `0BSD`, the four-part versions and the Wobbly Life
  install targets to the next one.
- **v1.38 for `CWAN/scripts` is the fork's own**, so older CWAN versions don't offer
  script packs. If upstream uses v1.38 for something else, look at the numbers again.
- **`GameVersionBound.AsInclusiveLower(keepBuild)`** is a new optional parameter. KSP
  callers don't pass it, so their output is unchanged.
- **Upgrade-all plus install fails the dependency check** (`MoveVersionChangesToUpgrades`).
  An upstream bug: `GUIMod.GetModChanges` emits Remove + Install for an upgrade whose
  target was retargeted by `ModList.ComputeUserChangeSet`, and `MainInstall` then runs
  `InstallList` before `Upgrade`, so the install resolves against the old dependency.
  The fix is a PR candidate on its own.
- **An update that needs another update isn't done** (`UpgradeableModulesWithNeeded`).
  An upstream bug: the newest version is looked up against the mods installed now, and
  every mod that wasn't ticked is held. Ticking only the depender then re-installs it
  ("missing folders or files") and `ckan upgrade <mod>` says it's already up to date.
  The fix is a PR candidate, without the question about held mods.
- **A new mod that needs an update is hidden** (`ModList.WithInstalls`,
  `ModuleInstaller.InstallWithNeededUpdates`). An upstream side effect: the catalog sorter
  counts such a mod as compatible, but the list and `ckan install` only look for a version
  that fits the mods installed now, so the window shows no box and the command says
  "Nothing to install". The filter stays as the first choice; only when it finds nothing are
  the needed updates looked up too. PR candidate, without the question about held mods.
- **Retrying a failed download skips mods** (`ModuleInstaller.Upgrade`, db076982 and
  a0c8c433). An upstream bug: `AddRemove` adds what it installs to `skipFiles`, which
  `Upgrade` gets from the caller. After a failed download is rolled back, the window's
  next attempt treats those mods as done: a new mod is left out and an update is written
  down without its files. `Upgrade` now passes a copy. PR candidate.
- **An auto-installed mod that stays blocks a download** (`ModsInDependencyOrder`). Upstream's
  code as far as the fork shows: with something to download, a mod that isn't installed in this
  go is waited for forever ("Mods should have been installed but were not", all rolled back)
  when there's a newer version of it. PR candidate.
