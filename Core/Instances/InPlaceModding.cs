using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

using log4net;

using CKAN.Configuration;
using CKAN.Games;
using CKAN.Games.WobblyLife;
using CKAN.IO;
using CKAN.Versioning;

namespace CKAN.Instances
{
    /// <summary>CWAN fork: how removing all mods from a game modded in place went</summary>
    public sealed class UnmodResult
    {
        public UnmodResult(IReadOnlyList<string> extras, IReadOnlyList<string> packFolders)
        {
            Extras      = extras;
            PackFolders = packFolders;
        }

        /// <summary>Files in the game that weren't there before and that CWAN left alone</summary>
        public IReadOnlyList<string> Extras { get; }

        /// <summary>Folders with the player's script packs, which stayed in the game</summary>
        public IReadOnlyList<string> PackFolders { get; }

        /// <summary>What to tell the player, without the extras</summary>
        public string DoneText
            => PackFolders.Count == 0
                   ? Properties.Resources.XboxUnmodDone
                   : $"{Properties.Resources.XboxUnmodDone} {string.Format(Properties.Resources.XboxUnmodPacks, string.Join(", ", PackFolders))}";
    }

    /// <summary>
    /// CWAN fork: turning modding on in a game's own folder, and removing it again
    /// </summary>
    public sealed class InPlaceModding
    {
        /// <param name="manager">Knows the instances and the Xbox installs</param>
        /// <param name="repoData">The catalogs</param>
        /// <param name="mirror">Where to keep what an Xbox repair mustn't lose</param>
        /// <param name="repositories">The catalogs of a game that has no registry yet</param>
        /// <param name="user">Asked and told, instead of the manager's</param>
        public InPlaceModding(GameInstanceManager               manager,
                              RepositoryDataManager             repoData,
                              InPlaceMirror?                    mirror = null,
                              IReadOnlyCollection<Repository>?  repositories = null,
                              IUser?                            user         = null)
        {
            this.manager      = manager;
            this.user         = user ?? manager.User;
            this.repoData     = repoData;
            this.mirror       = mirror ?? InPlaceMirror.Default();
            this.repositories = repositories;
        }

        /// <summary>Only the Xbox game is modded in its own folder for now</summary>
        public static bool CanModInPlace(GameSource source)
            => source.Kind == GameSourceKind.Xbox;

        /// <summary>For tests: whether to move files or to copy and delete them</summary>
        internal static bool? SameVolume;

        /// <summary>The catalogs that have the toolkit for this game</summary>
        public IReadOnlyCollection<Repository> RepositoriesFor(GameSource source)
            => ReadRegistry(source)?.Repositories.Values.ToArray()
               ?? NewRepositories(source.Game);

        /// <summary>
        /// What comes before <see cref="Enable"/>: bring the catalog up to date and make
        /// sure the toolkit is in it. Writes nothing into the game's folder.
        /// </summary>
        /// <returns>Why the catalog couldn't be updated, null if it was</returns>
        public Kraken? Prepare(GameSource        source,
                               IUser             downloadUser,
                               string?           userAgent,
                               CancellationToken cancelToken = default)
        {
            Kraken? failed = null;
            try
            {
                repoData.Update(RepositoriesFor(source).ToArray(), source.Game, false,
                                new NetAsyncDownloader(downloadUser, () => null, userAgent, cancelToken),
                                downloadUser, userAgent);
            }
            catch (Kraken k)
            {
                // The list from last time may do
                log.Warn("Could not update the catalog", k);
                failed = k;
            }
            cancelToken.ThrowIfCancellationRequested();
            // A game that has the mods on only does what is left
            if (CopyMetadata.Read(source.GameDir).State != FolderState.InPlace)
            {
                RequireToolkit(source, ReadRegistry(source));
            }
            return failed;
        }

        private void RequireToolkit(GameSource source, Registry? registry)
        {
            var game = source.Game;
            if (CopyToolkit.Module(game, source.GameDir,
                                   registry ?? new Registry(repoData, NewRepositories(game).ToArray()),
                                   new StabilityToleranceConfig(Path.Combine(source.GameDir, GameInstance.CkanDirName,
                                                                             "stability_tolerance.json")),
                                   new GameVersionCriteria(source.Version)) == null)
            {
                throw new Kraken(Properties.Resources.XboxNoToolkitYet);
            }
        }

        /// <summary>
        /// Turn modding on for a game. Its mods, the toolkit first, are installed
        /// afterwards: instance.json says that the toolkit is pending.
        /// </summary>
        /// <param name="source">The game, from <see cref="GameInstanceManager.FindSources"/></param>
        /// <param name="name">Name for the instance, or null for the usual one</param>
        /// <returns>The registered instance</returns>
        public GameInstance Enable(GameSource source, string? name = null)
        {
            if (!CanModInPlace(source))
            {
                throw new InvalidOperationException($"{source.GameDir} can't be modded in place");
            }
            var game = source.Game;
            var dir  = source.GameDir;

            // Step 1
            var install = CheckCanEnable(game, dir);
            var family  = install.PackageFamily;
            var (state, meta) = CopyMetadata.Read(dir);
            var damaged = state == FolderState.Damaged;
            if (damaged)
            {
                RefuseUnreadable(dir);
            }
            if (state == FolderState.InPlace)
            {
                // Already on, only what is left
                var existing = Register(game, dir, name);
                AdoptSaves(existing);
                return existing;
            }

            // Step 2
            var registry = ReadRegistry(source);
            RequireToolkit(source, registry);

            // Step 3
            ProbePermissions(dir);

            using var folderLock = Lock(dir);
            if (CopyMetadata.Read(dir).State != state)
            {
                // Another CWAN was faster
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.T12, Problem.NothingChanged));
            }

            // Which id wins: instance.json, the shared one, this user's mirror, a new one
            var id = meta?.Id
                     ?? mirror.ReadSharedId(family)
                     ?? mirror.Find(dir, family)?.Id
                     ?? Guid.NewGuid();

            // Step 4
            var instanceJson = CopyMetadata.PathIn(dir);
            var oldText      = File.Exists(instanceJson) ? File.ReadAllText(instanceJson) : null;
            if (damaged)
            {
                Directory.CreateDirectory(mirror.DirFor(id));
                var kept = mirror.NewKeptDir(id);
                Directory.CreateDirectory(kept);
                File.Copy(instanceJson, Path.Combine(kept, CopyMetadata.FileName));
            }
            var hadProxy = LoaderSwitch.IsInPlace(dir);
            var present  = hadProxy
                           || File.Exists(Path.Combine(dir, LoaderSwitch.ParkedPath))
                           || LoaderFiles(dir).Any();
            var owned    = registry?.FileOwner(LoaderSwitch.Proxy) != null;
            if (present && !owned)
            {
                RefuseLinks(dir);
                if (!user.RaiseYesNoDialog(Properties.Resources.XboxHandModsQuestion))
                {
                    throw new CancelledActionKraken();
                }
            }
            // The switch first, whoever installed the loader
            if (hadProxy && LoaderSwitch.Off(dir, false) != OffResult.Parked)
            {
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.T12, Problem.NothingChanged));
            }

            var keptFiles   = new List<string>();
            var keptFolders = new List<string>();
            var keptDir     = "";
            var idGiven     = false;
            var savesMoved  = false;
            var removed     = new List<GameInstance>();
            try
            {
                if (present && !owned)
                {
                    keptDir     = mirror.NewKeptDir(id);
                    keptFolders = LoaderFolders(dir).ToList();
                    keptFiles   = LoaderFiles(dir).ToList();
                    // The parked proxy last
                    if (File.Exists(Path.Combine(dir, LoaderSwitch.ParkedPath)))
                    {
                        keptFiles.Add(LoaderSwitch.ParkedPath);
                    }
                    KeepAside(dir, keptFiles, keptDir);
                    DeleteEmptyFolders(dir, keptFolders);
                }

                // Step 5: paths and sizes only, Windows lets nobody read the game's exes
                GameCopier.Plan(dir, game.NotCopiedFromSource).Save(dir);
                LoaderSwitch.OnStep("game files listed");

                // Step 6
                if (state == FolderState.Unmodded)
                {
                    // What an interrupted Unmod left to do
                    ChangeJournal.Delete(dir);
                    mirror.Forget(id);
                }
                idGiven = true;
                mirror.WriteSharedId(family, id);
                var inPlace = meta ?? new CopyMetadata();
                inPlace.Id                    = id;
                inPlace.InPlace               = true;
                inPlace.Unmodded              = false;
                inPlace.SourcePath            = null;
                inPlace.SourceKind            = source.Kind;
                inPlace.PackageFamily         = family;
                inPlace.Version               = source.Version?.ToString();
                inPlace.BuildHash             = null;
                inPlace.SteamManifest         = null;
                inPlace.GameFingerprint       = Fingerprint(dir);
                inPlace.PendingToolkitInstall = true;
                inPlace.Save(dir);
                LoaderSwitch.OnStep("instance.json written");

                // Step 7
                savesMoved = Adopt(game, dir, id, family) == AdoptResult.Moved;
                return Register(game, dir, name, removed);
            }
            catch (Exception exc)
            {
                log.Warn($"Could not turn modding on in {dir}, putting things back", exc);
                try
                {
                    var goesBack = hadProxy || keptFiles.Count > 0;
                    if (idGiven)
                    {
                        PutBackMetadata(dir, state, oldText, goesBack && !savesMoved);
                    }
                    if (keptFiles.Count > 0)
                    {
                        MoveBack(keptDir, keptFolders, keptFiles, dir);
                    }
                    // winhttp.dll last, and only when everything else is back
                    if (hadProxy)
                    {
                        LoaderSwitch.PutBack(dir);
                    }
                    foreach (var old in removed.Where(o => !manager.HasInstance(o.Name)))
                    {
                        manager.AddInstance(old);
                    }
                }
                catch (Exception again)
                {
                    log.Error($"Could not put everything back in {dir}", again);
                }
                throw;
            }
        }

        /// <summary>
        /// Give the game the modded worlds this user already has
        /// </summary>
        /// <param name="inst">A game modded in place</param>
        /// <param name="tell">Whether to say that there are two sets of worlds</param>
        public AdoptResult AdoptSaves(GameInstance inst, bool tell = true)
        {
            if (inst.Game is not ICopyBasedGame game
                || CopyMetadata.LoadActive(inst.GameDir) is not CopyMetadata { InPlace: true } meta
                || manager.InPlaceFolderAt(inst.GameDir) != InPlaceFolder.TheGame)
            {
                throw new Kraken(string.Format(Properties.Resources.XboxNotModded, inst.Name));
            }
            return Adopt(game, inst.GameDir, meta.Id,
                         meta.PackageFamily ?? XboxConstants.PackageFamily, tell);
        }

        /// <summary>
        /// Remove all mods from a game modded in place. Needs no internet and works without
        /// a readable registry. Can run again from any point.
        /// </summary>
        /// <param name="inst">A game modded in place</param>
        /// <param name="confirm">False to finish an Unmod the player already confirmed</param>
        public UnmodResult Unmod(GameInstance inst, bool confirm = true)
        {
            var dir = inst.GameDir;
            var (state, meta) = CopyMetadata.Read(dir);
            if (inst.Game is not ICopyBasedGame
                || !(state == FolderState.InPlace || CopyMetadata.DamagedInXboxFolder(dir)))
            {
                throw new Kraken(string.Format(Properties.Resources.XboxNotModded, inst.Name));
            }
            // It may have started updating since the last look
            manager.ForgetXboxInstalls();
            RefuseOtherFolder(dir);
            if (state == FolderState.Damaged)
            {
                RefuseUnreadable(dir);
            }
            // Step 1
            if (confirm && !user.RaiseYesNoDialog(Properties.Resources.XboxUnmodConfirm))
            {
                throw new CancelledActionKraken();
            }
            if (LoaderGuard.InUse(inst.Game, dir) is Problem inUse)
            {
                throw new InPlaceRefusedKraken(inUse);
            }
            var family = meta?.PackageFamily ?? XboxConstants.PackageFamily;
            var id     = meta?.Id
                         ?? mirror.ReadSharedId(family)
                         ?? mirror.Find(dir, family)?.Id
                         ?? Guid.NewGuid();

            var regMgr = LockRegistry(inst);
            // A registry that can't be opened locks nothing
            using var folderLock = regMgr == null ? Lock(dir) : null;
            try
            {
                // Step 2
                using (LoaderGuard.Begin(inst, regMgr, GuardOperation.Unmod, mirror))
                {
                    CopyShortcuts.Remove(dir);
                    // Step 3, before the installer deletes settings that a mod came with
                    KeepPlayersFiles(dir, regMgr?.registry, id);
                    // Step 4
                    if (regMgr != null)
                    {
                        // Packs from the catalog go even if uninstalling fails. This has to
                        // be done before the list of mods is deleted
                        var packFiles = FilesBelow(dir, WobblyLife.ScriptsDir)
                                            .Where(f => regMgr.registry.FileOwner(f) != null)
                                            .ToArray();
                        Uninstall(inst, regMgr);
                        DeletePackFiles(dir, packFiles);
                    }
                    // Step 5
                    var gameFiles = Utilities.DefaultIfThrows(() => GameFileList.Load(dir));
                    DeleteModding(dir, gameFiles);
                    // Step 6
                    var extras = meta?.GameFingerprint == Fingerprint(dir) && gameFiles != null
                                     ? Extras(dir, gameFiles)
                                     : Array.Empty<string>();
                    // Step 7: the mirror first, or a crash here could bring old mods back
                    mirror.Forget(id);
                    WriteUnmodded(dir, meta, id, family);
                    foreach (var name in InstancesAt(dir).Select(i => i.Name).ToArray())
                    {
                        manager.RemoveInstance(name);
                    }
                    ChangeJournal.Delete(dir);
                    var packs = packFolders.Where(rel => HasPacks(dir, rel))
                                           .Select(rel => Platform.FormatPath(Path.Combine(dir, rel)))
                                           .ToArray();
                    return new UnmodResult(extras, packs);
                }
            }
            catch (UnauthorizedAccessException exc)
            {
                // Not T5: that says nothing was changed
                log.Warn($"Could not remove the mods from {dir}", exc);
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.R4));
            }
            catch (IOException exc)
            {
                log.Warn($"Could not remove the mods from {dir}", exc);
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.T12));
            }
            finally
            {
                // Only now, so no other CWAN opens the folder halfway
                regMgr?.Dispose();
            }
        }

        /// <summary>
        /// Delete what is still there of the catalog's packs, and the folders this empties.
        /// The player's files in them and CWAN/scripts itself stay.
        /// </summary>
        private static void DeletePackFiles(string gameDir, string[] files)
        {
            var nothing = new HashSet<string>(Platform.PathComparer);
            var above   = new HashSet<string>(Platform.PathComparer);
            foreach (var rel in files)
            {
                Delete(gameDir, rel, nothing);
                for (var folder = rel.Substring(0, rel.LastIndexOf('/'));
                     folder.Length > WobblyLife.ScriptsDir.Length;
                     folder = folder.Substring(0, folder.LastIndexOf('/')))
                {
                    above.Add(folder);
                }
            }
            DeleteEmptyFolders(gameDir, FoldersBelow(gameDir, WobblyLife.ScriptsDir)
                                            .Where(above.Contains)
                                            .ToArray());
        }

        /// <summary>
        /// Move files out of the game, one by one, to a folder that is usually on another
        /// drive. A crash leaves duplicates, never a gap.
        /// </summary>
        /// <param name="fromDir">Folder the paths are relative to</param>
        /// <param name="relPaths">Files to move, in this order</param>
        /// <param name="targetDir">Where they go, keeping their relative paths</param>
        internal static void KeepAside(string              fromDir,
                                       IEnumerable<string> relPaths,
                                       string              targetDir)
        {
            foreach (var rel in relPaths)
            {
                MoveFile(Path.Combine(fromDir, rel), Path.Combine(targetDir, rel));
            }
        }

        /// <summary>
        /// The installer is about to delete files that are or may be the player's own.
        /// In a game modded in place, put copies in the kept folder first. Copies, because
        /// the installer's transaction can still bring the originals back.
        /// Does nothing for other games, or for files that aren't there.
        /// </summary>
        /// <param name="inst">The game</param>
        /// <param name="absPaths">The files</param>
        /// <param name="user">Told where the files are, null to say nothing</param>
        internal static void KeepBeforeDelete(GameInstance        inst,
                                              IEnumerable<string> absPaths,
                                              IUser?              user)
        {
            var files = CopyMetadata.IsInPlaceGame(inst.GameDir) ? absPaths.Where(File.Exists).ToArray()
                                                                 : Array.Empty<string>();
            if (files.Length == 0)
            {
                return;
            }
            // Without an id there's no kept folder, so nothing may be deleted
            var id = CopyMetadata.LoadActive(inst.GameDir)?.Id
                     ?? throw new InPlaceRefusedKraken(new Problem(ProblemCode.T12));
            var keptDir = InPlaceMirror.Default().NewKeptDir(id);
            foreach (var from in files)
            {
                CopyFile(from, Path.Combine(keptDir, inst.ToRelativeGameDir(from)));
            }
            user?.RaiseMessage(Properties.Resources.XboxFilesMoved, Platform.FormatPath(keptDir));
        }

        /// <summary>
        /// A settings file that came with a mod. Not the loader's: the guard keeps that one.
        /// </summary>
        internal static bool IsModSettings(string relPath)
            => relPath.StartsWith("BepInEx/config/", Platform.PathComparison)
               && !relPath.Equals("BepInEx/config/BepInEx.cfg", Platform.PathComparison);

        /// <summary>"version|size of GameAssembly.dll|size of global-metadata.dat"</summary>
        internal static string Fingerprint(string gameDir)
        {
            long size(string rel)
                => new FileInfo(Path.Combine(gameDir, rel)) is { Exists: true } f ? f.Length : 0;
            return string.Join("|",
                               WobblyLife.VersionFromXboxConfig(gameDir)?.ToString() ?? "",
                               size("GameAssembly.dll").ToString(),
                               size("Wobbly Life_Data/il2cpp_data/Metadata/global-metadata.dat").ToString());
        }

        private static void MoveFile(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            if (SameVolume ?? string.Equals(Path.GetPathRoot(Path.GetFullPath(from)),
                                            Path.GetPathRoot(Path.GetFullPath(to)),
                                            Platform.PathComparison))
            {
                File.Move(from, to);
                LoaderSwitch.OnStep("file moved");
                return;
            }
            CopyFile(from, to);
            SafeFile.Delete(from);
            LoaderSwitch.OnStep("original deleted");
        }

        /// <summary>Copy, on disk and compared when this returns</summary>
        private static void CopyFile(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(from, to, false);
            LoaderSwitch.OnStep("file copied");
            SafeFile.FlushToDisk(to);
            // Not the size too: Windows says 0 for a link
            if (SafeFile.Sha256(from) != SafeFile.Sha256(to))
            {
                File.Delete(to);
                throw new IOException($"The copy of {from} isn't the same");
            }
        }

        private static void MoveBack(string              keptDir,
                                     IEnumerable<string> folders,
                                     IEnumerable<string> files,
                                     string              gameDir)
        {
            foreach (var folder in folders)
            {
                Directory.CreateDirectory(Path.Combine(gameDir, folder));
            }
            foreach (var rel in files)
            {
                var kept = Path.Combine(keptDir, rel);
                var dest = Path.Combine(gameDir, rel);
                // With both there, the original was never deleted
                if (File.Exists(kept) && !File.Exists(dest))
                {
                    MoveFile(kept, dest);
                }
            }
        }

        private static readonly string[] loaderTopFiles = new string[]
        {
            "doorstop_config.ini",
            ".doorstop_version",
        };

        /// <summary>What the loader comes with or makes again by itself</summary>
        private static readonly string[] loaderMade = new string[]
        {
            "BepInEx/core/", "BepInEx/interop/", "BepInEx/cache/", "BepInEx/unity-libs/",
            "BepInEx/LogOutput", "BepInEx/ErrorLog",
        };

        private static readonly string[] loaderTopFolders = new string[] { "BepInEx", "dotnet" };

        /// <summary>Where players put script packs they made themselves</summary>
        private static readonly string[] packFolders = new string[]
        {
            WobblyLife.ScriptsDir,
            $"{GameInstance.CkanDirName}/scripts-dev",
        };

        /// <summary>
        /// What CWAN itself puts in its folder in the game. Only this is deleted there: what
        /// isn't in the list may be the player's. A file missing here is left behind, never lost.
        /// </summary>
        /// <remarks>
        /// instance.json, change.json and registry.locked have to stay. rollback and
        /// upgrade-journal.json are left out too: the Game Pass game never has them, and a
        /// rollback folder would hold a player's mods.
        /// </remarks>
        private static readonly HashSet<string> ownNames = new HashSet<string>(
            new string[]
            {
                "registry.json", "playtime.json", "GUIConfig.json", "GUIConfig.xml",
                "compatible_game_versions.json", "suppressed_compat_warning_identifiers.json",
                "install_filters.json", "stability_tolerance.json",
                GameFileList.FileName, ProtectionRecord.FileName, DelistedSeen.FileName,
                "BepInEx.cfg.shipped", "BepInEx.cfg.player",
                "last-start.json", "starting", "winhttp.dll.off",
                "downloads", "history",
            },
            Platform.PathComparer);

        /// <summary>Whether an entry of the CWAN folder in the game is CWAN's to delete</summary>
        private static bool IsOwn(string name)
        {
            // SafeFile.Write leaves .tmp behind when the power goes
            var isTmp = name.EndsWith(".tmp", Platform.PathComparison);
            var stem  = isTmp ? name.Substring(0, name.Length - ".tmp".Length) : name;
            return ownNames.Contains(stem)
                   || (isTmp && (stem.Equals(CopyMetadata.FileName, Platform.PathComparison)
                                 || stem.Equals(ChangeJournal.FileName, Platform.PathComparison)))
                   || stem.StartsWith("registry.json_CORRUPTED_", Platform.PathComparison)
                   || stem.StartsWith("instance.json_CORRUPTED_", Platform.PathComparison)
                   || stem.StartsWith("TxFileMgr-", Platform.PathComparison)
                   || (stem.StartsWith($"{Properties.Resources.RegistryManagerExportFilenamePrefix}-",
                                       Platform.PathComparison)
                       && stem.EndsWith(".ckan", Platform.PathComparison));
        }

        /// <summary>Whether anything of a mod loader is in the folder</summary>
        internal static bool HasLoaderFiles(string gameDir)
            => LoaderSwitch.IsInPlace(gameDir)
               || File.Exists(Path.Combine(gameDir, LoaderSwitch.ParkedPath))
               || LoaderFiles(gameDir).Any();

        /// <summary>The loader's files and hand added mods, without the proxy DLL</summary>
        private static IEnumerable<string> LoaderFiles(string gameDir)
            => loaderTopFiles.Where(f => File.Exists(Path.Combine(gameDir, f)))
                             .Concat(loaderTopFolders.SelectMany(d => FilesBelow(gameDir, d)));

        private static IEnumerable<string> LoaderFolders(string gameDir)
            => loaderTopFolders.SelectMany(d => FoldersBelow(gameDir, d));

        private static bool IsLink(FileSystemInfo entry)
            => entry.Attributes.HasFlag(FileAttributes.ReparsePoint);

        /// <summary>The folder and those below it, not following links or junctions</summary>
        internal static IEnumerable<string> FoldersBelow(string gameDir, string rel)
        {
            var dir = new DirectoryInfo(Path.Combine(gameDir, rel));
            return dir.Exists && !IsLink(dir)
                       ? Enumerable.Repeat(rel, 1)
                                   .Concat(dir.EnumerateDirectories()
                                              .SelectMany(sub => FoldersBelow(gameDir, $"{rel}/{sub.Name}")))
                       : Enumerable.Empty<string>();
        }

        internal static IEnumerable<string> FilesBelow(string gameDir, string rel)
            => FoldersBelow(gameDir, rel)
                   .SelectMany(folder => new DirectoryInfo(Path.Combine(gameDir, folder))
                                             .EnumerateFiles()
                                             .Select(f => $"{folder}/{f.Name}"));

        /// <summary>The files in CWAN/scripts that no mod owns</summary>
        internal static List<string> LoosePackFiles(string gameDir, Registry registry)
            => FilesBelow(gameDir, WobblyLife.ScriptsDir)
                   .Where(f => registry.FileOwner(f) == null)
                   .ToList();

        /// <summary>
        /// Moving what's behind a link would change files outside the game
        /// </summary>
        private static void RefuseLinks(string gameDir)
        {
            var linked = loaderTopFolders.Select(d => new DirectoryInfo(Path.Combine(gameDir, d)))
                                         .Where(d => d.Exists)
                                         .SelectMany(d => IsLink(d)
                                                              ? new DirectoryInfo[] { d }
                                                              : FoldersBelow(gameDir, d.Name)
                                                                    .SelectMany(f => new DirectoryInfo(Path.Combine(gameDir, f))
                                                                                         .EnumerateDirectories())
                                                                    .Where(IsLink))
                                         .FirstOrDefault();
            if (linked != null)
            {
                throw new Kraken(string.Format(Properties.Resources.XboxHandModsLinked,
                                               Platform.FormatPath(linked.FullName)));
            }
        }

        internal static void DeleteEmptyFolders(string gameDir, IEnumerable<string> folders)
        {
            foreach (var folder in folders.OrderByDescending(f => f.Length))
            {
                var path = Path.Combine(gameDir, folder);
                if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
                {
                    Directory.Delete(path);
                    LoaderSwitch.OnStep("folder deleted");
                }
            }
        }

        private XboxInstall CheckCanEnable(ICopyBasedGame game, string dir)
        {
            manager.ForgetXboxInstalls();
            RefuseOtherFolder(dir);
            var install = manager.XboxInstalls.First(i => i.ContentDir.Equals(dir, Platform.PathComparison));
            if (!install.Complete)
            {
                throw new Kraken(Properties.Resources.XboxStillInstalling);
            }
            if (!install.RegisteredForThisUser)
            {
                throw new Kraken(Properties.Resources.XboxOtherUser);
            }
            var complete = manager.XboxInstalls.Where(i => i.Complete).ToArray();
            if (complete.Length > 1)
            {
                throw new Kraken(string.Format(Properties.Resources.XboxTwoInstalls,
                                               Platform.FormatPath(complete[0].ContentDir),
                                               Platform.FormatPath(complete[1].ContentDir)));
            }
            if (LoaderGuard.GameRunning(game, dir))
            {
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.T7));
            }
            try
            {
                CKANPathUtils.CheckFreeSpace(new DirectoryInfo(dir), 1L << 30, "");
            }
            catch (NotEnoughSpaceKraken)
            {
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.R2, CkanModule.FmtSize(1L << 30)));
            }
            return install;
        }

        /// <summary>Only the game the Xbox app installed may be changed</summary>
        private void RefuseOtherFolder(string dir)
        {
            switch (manager.InPlaceFolderAt(dir))
            {
                case InPlaceFolder.HandCopy:
                    throw new Kraken(Properties.Resources.XboxCopyOfGame);
                case InPlaceFolder.CantTell:
                    if (!Directory.Exists(dir))
                    {
                        throw new Kraken(Properties.Resources.XboxFolderGone);
                    }
                    throw new InPlaceRefusedKraken(new Problem(ProblemCode.T12));
            }
        }

        /// <summary>A passing read error must not get the file replaced</summary>
        private static void RefuseUnreadable(string dir)
        {
            try
            {
                File.ReadAllText(CopyMetadata.PathIn(dir));
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn("Could not read instance.json", exc);
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.T12));
            }
        }

        /// <summary>The folder's lock, which another CWAN may hold</summary>
        private static FolderLock Lock(string dir)
        {
            try
            {
                return new FolderLock(dir);
            }
            catch (RegistryInUseKraken)
            {
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.T25));
            }
        }

        /// <summary>Make, rename and delete, as installing mods will</summary>
        private static void ProbePermissions(string dir)
        {
            var folder = Path.Combine(dir, $"cwan-write-test-{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(folder);
                var file = Path.Combine(folder, "a");
                File.WriteAllText(file, "CWAN");
                File.Move(file, file + "b");
                File.Delete(file + "b");
                Directory.Delete(folder);
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Can't change files in {dir}", exc);
                Utilities.DefaultIfThrows(() =>
                {
                    Directory.Delete(folder, true);
                    return folder;
                });
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.T5));
            }
        }

        private IReadOnlyCollection<Repository> NewRepositories(IGame game)
            => repositories ?? new Repository[] { Repository.DefaultGameRepo(game) };

        /// <summary>The registry the folder has already, or null</summary>
        private Registry? ReadRegistry(GameSource source)
            => File.Exists(Path.Combine(source.GameDir, GameInstance.CkanDirName, "registry.json"))
                   ? RegistryManager.ReadOnlyRegistry(new GameInstance(source.Game, source.GameDir, ""),
                                                      repoData)
                   : null;

        private AdoptResult Adopt(ICopyBasedGame game, string dir, Guid id, string family,
                                  bool tell = true)
        {
            if (LoaderGuard.InUse(game, dir) != null
                || manager.UserDataDir(game) is not string userData)
            {
                return AdoptResult.Nothing;
            }
            var result = CopySaves.AdoptInPlace(userData, id, mirror, family, dir);
            if (tell && result == AdoptResult.TwoSets)
            {
                user.RaiseMessage("{0}", Properties.Resources.XboxTwoWorldSets);
            }
            return result;
        }

        private IEnumerable<GameInstance> InstancesAt(string dir)
            => manager.Instances.Values
                      .Where(i => CKANPathUtils.NormalizePath(Path.GetFullPath(i.GameDir))
                                               .Equals(dir, Platform.PathComparison));

        /// <summary>
        /// Register the game. An entry for the same folder that isn't a game modded in
        /// place goes first: older CWANs let players add the folder as a plain instance.
        /// </summary>
        private GameInstance Register(ICopyBasedGame      game,
                                      string              dir,
                                      string?             name,
                                      List<GameInstance>? removed = null)
        {
            var before = InstancesAt(dir).ToArray();
            if (removed == null && before.Length == 1)
            {
                return before[0];
            }
            foreach (var old in before)
            {
                removed?.Add(old);
                manager.RemoveInstance(old.Name);
            }
            var baseName = string.IsNullOrWhiteSpace(name) ? Properties.Resources.XboxInstanceName
                                                           : name!;
            var newName = baseName;
            for (var i = 2; manager.HasInstance(newName); ++i)
            {
                newName = $"{baseName} {i}";
            }
            return manager.AddInstance(new GameInstance(game, dir, newName));
        }

        /// <summary>instance.json after a failed <see cref="Enable"/></summary>
        /// <param name="dir">The game's folder</param>
        /// <param name="oldState">What it said before</param>
        /// <param name="oldText">Its contents before, null if there was none</param>
        /// <param name="asBefore">
        /// A loader goes back and the saves weren't moved: the toolkit mustn't find a new id,
        /// or it would use an empty folder
        /// </param>
        private static void PutBackMetadata(string      dir,
                                            FolderState oldState,
                                            string?     oldText,
                                            bool        asBefore)
        {
            var path = CopyMetadata.PathIn(dir);
            if (asBefore || oldState == FolderState.Copy)
            {
                if (oldText != null)
                {
                    SafeFile.Write(path, oldText);
                }
                else if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            else if (CopyMetadata.Load(dir) is CopyMetadata meta)
            {
                meta.Unmodded              = true;
                meta.PendingToolkitInstall = false;
                meta.Save(dir);
            }
            LoaderSwitch.OnStep("instance.json put back");
        }

        /// <summary>
        /// The registry, which holds the lock, or null if it can't be read
        /// </summary>
        private RegistryManager? LockRegistry(GameInstance inst)
        {
            try
            {
                return RegistryManager.Instance(inst, repoData, repositories,
                                                user.Headless);
            }
            catch (RegistryInUseKraken)
            {
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.T25));
            }
            catch (Exception exc)
            {
                log.Warn($"Could not read the registry of {inst.Name}, removing the mods without it", exc);
                return null;
            }
        }

        private void Uninstall(GameInstance inst, RegistryManager regMgr)
        {
            try
            {
                var mods = regMgr.registry.InstalledModules
                                          .Where(m => !m.Module.IsDLC)
                                          .Select(m => m.identifier)
                                          .ToArray();
                if (mods.Length > 0 && manager.Cache != null)
                {
                    var installer = new ModuleInstaller(inst, manager.Cache,
                                                        manager.Configuration, user);
                    installer.RemoveProgress += (mod, remaining, total)
                        => LoaderSwitch.OnStep("uninstalling");
                    HashSet<string>? possibleConfigOnlyDirs = null;
                    installer.UninstallList(mods, ref possibleConfigOnlyDirs, regMgr, false);
                    LoaderSwitch.OnStep("uninstalled");
                }
            }
            catch (Exception exc)
            {
                // The files get deleted below anyway
                log.Warn($"Could not uninstall the mods of {inst.Name}", exc);
            }
        }

        /// <summary>Settings and hand added mods go to the mirror's kept folder</summary>
        private void KeepPlayersFiles(string dir, Registry? registry, Guid id)
        {
            var files = FilesBelow(dir, "BepInEx")
                            .Where(f => f.StartsWith("BepInEx/config/", Platform.PathComparison)
                                        || (registry?.FileOwner(f) == null
                                            && !loaderMade.Any(m => f.StartsWith(m, Platform.PathComparison))))
                            .ToList();
            var keptDir = mirror.NewKeptDir(id);
            var player  = LoaderSettings.PlayerPath(dir);
            if (File.Exists(player))
            {
                // The player's copy takes the place of the file there, which is kept
                // under another name if it is neither that copy nor the shipped one
                var cfg = Path.Combine(dir, LoaderSettings.Cfg);
                if (files.RemoveAll(f => f.Equals(LoaderSettings.Cfg, Platform.PathComparison)) > 0
                    && !File.ReadAllBytes(cfg).SequenceEqual(File.ReadAllBytes(player))
                    && LoaderSettings.Changed(dir, cfg))
                {
                    MoveFile(cfg, Path.Combine(keptDir, $"{LoaderSettings.Cfg}.newer"));
                }
                MoveFile(player, Path.Combine(keptDir, LoaderSettings.Cfg));
            }
            KeepAside(dir, files, keptDir);
            CopyPacks(dir, registry, keptDir);
        }

        /// <summary>
        /// The player's script packs stay in the game. A copy outside it, because the Xbox app
        /// may delete the whole folder. Packs that a mod came with aren't the player's.
        /// </summary>
        private static void CopyPacks(string dir, Registry? registry, string keptDir)
        {
            var ckanDir = new DirectoryInfo(Path.Combine(dir, GameInstance.CkanDirName));
            if (IsLink(ckanDir))
            {
                return;
            }
            var files = new List<string>();
            foreach (var folder in packFolders)
            {
                try
                {
                    files.AddRange(FilesBelow(dir, folder).Where(f => registry?.FileOwner(f) == null)
                                                          .ToArray());
                }
                catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
                {
                    log.Warn($"Could not read {Path.Combine(dir, folder)}, not copying it", exc);
                }
            }
            if (files.Count == 0)
            {
                return;
            }
            try
            {
                // A full drive would stop the rest of the removal, and CWAN's own files are there
                Directory.CreateDirectory(keptDir);
                CKANPathUtils.CheckFreeSpace(new DirectoryInfo(keptDir),
                                             PacksReserve + files.Sum(f => new FileInfo(Path.Combine(dir, f)).Length + 8192),
                                             "");
            }
            catch (Exception exc) when (exc is NotEnoughSpaceKraken or IOException or UnauthorizedAccessException)
            {
                log.Warn($"Not copying the script packs of {dir}", exc);
                return;
            }
            foreach (var rel in files)
            {
                var from = Path.Combine(dir, rel);
                var to   = Path.Combine(keptDir, rel);
                try
                {
                    CopyFile(from, to);
                }
                catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
                {
                    log.Warn($"Could not copy {from}", exc);
                    // Half a copy is worse than none
                    Utilities.DefaultIfThrows(() =>
                    {
                        File.Delete(to);
                        return to;
                    });
                }
            }
        }

        /// <summary>What has to stay free on the drive of the kept folder. Tests change it.</summary>
        internal static long PacksReserve = 1L << 30;

        /// <summary>Whether a pack folder is there and worth telling the player about</summary>
        private static bool HasPacks(string gameDir, string rel)
        {
            var dir = new DirectoryInfo(Path.Combine(gameDir, rel));
            try
            {
                return dir.Exists && (IsLink(dir) || dir.EnumerateFileSystemInfos().Any());
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                // It's still there, though nobody can look into it
                log.Warn($"Could not read {dir.FullName}", exc);
                return true;
            }
        }

        private static void DeleteModding(string dir, GameFileList? gameFiles)
        {
            var keep = new HashSet<string>((gameFiles?.Files.Select(f => f.Path)
                                                     ?? Enumerable.Empty<string>())
                                               .Concat(gameFiles?.Directories
                                                       ?? Enumerable.Empty<string>()),
                                           Platform.PathComparer);
            foreach (var rel in loaderTopFolders.Concat(loaderTopFiles))
            {
                Delete(dir, rel, keep);
            }
            LoaderSwitch.DeleteParked(dir);
            var ckanDir = new DirectoryInfo(Path.Combine(dir, GameInstance.CkanDirName));
            foreach (var entry in ckanDir.EnumerateFileSystemInfos().ToArray())
            {
                if (IsOwn(entry.Name))
                {
                    Delete(dir, $"{GameInstance.CkanDirName}/{entry.Name}", keep);
                }
            }
        }

        /// <summary>Delete a file or folder, never what a link leads to or a game file</summary>
        private static void Delete(string gameDir, string rel, HashSet<string> keep)
        {
            var path = Path.Combine(gameDir, rel);
            var dir  = new DirectoryInfo(path);
            if (dir.Exists)
            {
                if (IsLink(dir))
                {
                    if (Platform.IsWindows)
                    {
                        Directory.Delete(path);
                    }
                    else
                    {
                        File.Delete(path);
                    }
                }
                else
                {
                    foreach (var entry in dir.EnumerateFileSystemInfos().ToArray())
                    {
                        Delete(gameDir, $"{rel}/{entry.Name}", keep);
                    }
                    if (!keep.Contains(rel) && !dir.EnumerateFileSystemInfos().Any())
                    {
                        Directory.Delete(path);
                    }
                }
                LoaderSwitch.OnStep("folder deleted");
            }
            else if (File.Exists(path) && !keep.Contains(rel))
            {
                SafeFile.Delete(path);
                LoaderSwitch.OnStep("file deleted");
            }
        }

        private static string[] Extras(string dir, GameFileList gameFiles)
        {
            var known = new HashSet<string>(gameFiles.Files.Select(f => f.Path), Platform.PathComparer);
            try
            {
                return GameCopier.Plan(dir, new string[] { GameInstance.CkanDirName })
                                 .Files
                                 .Select(f => f.Path)
                                 .Where(p => !known.Contains(p))
                                 .ToArray();
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                // Only for a message: a junction to a folder that's gone mustn't stop the removal
                log.Warn($"Could not list what else is in {dir}", exc);
                return Array.Empty<string>();
            }
        }

        private void WriteUnmodded(string dir, CopyMetadata? meta, Guid id, string family)
        {
            if (meta == null)
            {
                // Keep the damaged file, someone may want to look
                var kept = mirror.NewKeptDir(id);
                Directory.CreateDirectory(kept);
                File.Copy(CopyMetadata.PathIn(dir), Path.Combine(kept, CopyMetadata.FileName));
                meta = new CopyMetadata()
                {
                    Id            = id,
                    SourceKind    = GameSourceKind.Xbox,
                    PackageFamily = family,
                };
            }
            meta.InPlace               = true;
            meta.Unmodded              = true;
            meta.PendingToolkitInstall = false;
            meta.Shortcuts             = null;
            meta.Save(dir);
            LoaderSwitch.OnStep("instance.json written");
        }

        private readonly GameInstanceManager              manager;
        private readonly IUser                            user;
        private readonly RepositoryDataManager            repoData;
        private readonly InPlaceMirror                    mirror;
        private readonly IReadOnlyCollection<Repository>? repositories;

        private static readonly ILog log = LogManager.GetLogger(typeof(InPlaceModding));
    }
}
