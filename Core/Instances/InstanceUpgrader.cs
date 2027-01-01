using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

using log4net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Converters;

using CKAN.Extensions;
using CKAN.Games;
using CKAN.Games.WobblyLife;
using CKAN.IO;

namespace CKAN.Instances
{
    /// <summary>
    /// CWAN fork: what a rollback folder holds, in CWAN/rollback/&lt;version&gt;-&lt;hash&gt;/rollback.json
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public sealed class RollbackInfo
    {
        public const string FileName = "rollback.json";

        [JsonProperty("version")]
        public string? Version { get; set; }

        [JsonProperty("buildHash")]
        public string? BuildHash { get; set; }

        [JsonProperty("steamManifest")]
        public string? SteamManifest { get; set; }

        [JsonProperty("createdUtc")]
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

        /// <summary>Folder name, below the copy's save data folder, of the saves as they were</summary>
        [JsonProperty("saveSnapshot")]
        public string? SaveSnapshot { get; set; }

        /// <summary>The rollback folder this was read from</summary>
        public string Dir { get; set; } = "";

        /// <summary>Bytes of game files kept for this rollback</summary>
        public long GameBytes
            => Directory.Exists(Path.Combine(Dir, InstanceUpgrader.GameSubdir))
                   ? new DirectoryInfo(Path.Combine(Dir, InstanceUpgrader.GameSubdir))
                         .EnumerateFiles("*", SearchOption.AllDirectories)
                         .Sum(f => f.Length)
                   : 0;

        public string Description => GameSource.DescribeVersion(Version, BuildHash);
    }

    public enum UpgradeOperation
    {
        Upgrade,
        Rollback,
    }

    public enum UpgradePhase
    {
        /// <summary>Moving the copy's current files into a rollback folder</summary>
        Stashing,

        /// <summary>Putting the new version's files into the copy</summary>
        Filling,

        /// <summary>Files are in place, writing the copy's metadata</summary>
        Finishing,
    }

    /// <summary>
    /// CWAN fork: CWAN/upgrade-journal.json, written before an upgrade or rollback touches
    /// any file, so an interrupted one can be finished or undone on the next start
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public sealed class UpgradeJournal
    {
        public const string FileName = "upgrade-journal.json";

        [JsonProperty("operation")]
        [JsonConverter(typeof(StringEnumConverter))]
        public UpgradeOperation Operation { get; set; }

        [JsonProperty("phase")]
        [JsonConverter(typeof(StringEnumConverter))]
        public UpgradePhase Phase { get; set; }

        /// <summary>Rollback folder that receives the copy's current files</summary>
        [JsonProperty("stashDir")]
        public string StashDir { get; set; } = "";

        /// <summary>For an upgrade, the source's folder</summary>
        [JsonProperty("sourcePath")]
        public string? SourcePath { get; set; }

        /// <summary>For a rollback, the rollback folder being restored</summary>
        [JsonProperty("restoreDir")]
        public string? RestoreDir { get; set; }

        [JsonProperty("toVersion")]
        public string? ToVersion { get; set; }

        [JsonProperty("toBuildHash")]
        public string? ToBuildHash { get; set; }

        [JsonProperty("toSteamManifest")]
        public string? ToSteamManifest { get; set; }

        /// <summary>For a rollback: put the pre-upgrade saves back</summary>
        [JsonProperty("restoreSaves")]
        public bool RestoreSaves { get; set; }

        [JsonProperty("startedUtc")]
        public DateTime StartedUtc { get; set; } = DateTime.UtcNow;

        public static string PathIn(string gameDir)
            => Path.Combine(gameDir, GameInstance.CkanDirName, FileName);

        public static UpgradeJournal? Load(string gameDir)
            => File.Exists(PathIn(gameDir))
                   ? JsonConvert.DeserializeObject<UpgradeJournal>(File.ReadAllText(PathIn(gameDir)))
                   : null;

        public void Save(string gameDir)
        {
            // Replaced in one step: an empty or half written journal could be neither finished nor undone
            var path = PathIn(gameDir);
            var temp = path + ".tmp";
            JsonConvert.SerializeObject(this, Formatting.Indented)
                       .WriteThroughTo(temp);
            if (File.Exists(path))
            {
                File.Replace(temp, path, null);
            }
            else
            {
                File.Move(temp, path);
            }
        }

        public static void Delete(string gameDir)
        {
            if (File.Exists(PathIn(gameDir)))
            {
                File.Delete(PathIn(gameDir));
            }
        }
    }

    /// <summary>
    /// CWAN fork: upgrades a modded copy to its source's newer game version and rolls it back (D14, D33).
    /// Both first move the copy's current stock files (and for a rollback, its mod loader) into
    /// CWAN/rollback/&lt;version&gt;-&lt;hash&gt;/, snapshot its saves, then bring in the other version.
    /// Every step before the new files arrive is a move or a copy, so it can be undone exactly.
    /// </summary>
    public static partial class InstanceUpgrader
    {
        /// <summary>Folder in a copy's CWAN folder that holds previous versions for rollback</summary>
        public const string RollbackDirName = "rollback";

        public const string GameSubdir   = "game";
        public const string LoaderSubdir = "loader";
        public const string CwanSubdir   = "cwan";
        /// <summary>Copies of the script pack files, as they are below CWAN/scripts</summary>
        public const string ScriptsSubdir = "scripts";

        /// <summary>The copy's own files that a rollback folder keeps a copy of</summary>
        private static readonly string[] CwanFiles =
        {
            "registry.json",
            CopyMetadata.FileName,
            GameFileList.FileName,
            "compatible_game_versions.json",
        };

        /// <summary>Mod loader files, from <see cref="ICopyBasedGame.NotCopiedFromSource"/> minus the client's folder</summary>
        private static string[] LoaderPaths(ICopyBasedGame game)
            => game.NotCopiedFromSource
                   .Where(p => p != GameInstance.CkanDirName && p != ".DepotDownloader")
                   .ToArray();

        public static string RollbackRoot(string gameDir)
            => Path.Combine(gameDir, GameInstance.CkanDirName, RollbackDirName);

        /// <summary>Every rollback folder of a copy, newest first</summary>
        public static IReadOnlyList<RollbackInfo> Rollbacks(string gameDir)
            => Directory.Exists(RollbackRoot(gameDir))
                   ? Directory.EnumerateDirectories(RollbackRoot(gameDir))
                              .Select(d => (d, f: Path.Combine(d, RollbackInfo.FileName)))
                              .Where(t => File.Exists(t.f)
                                          && Directory.Exists(Path.Combine(t.d, GameSubdir)))
                              .Select(t => Utilities.DefaultIfThrows(
                                               () => JsonConvert.DeserializeObject<RollbackInfo>(File.ReadAllText(t.f)))
                                           is RollbackInfo info
                                               ? SetDir(info, t.d)
                                               : null)
                              .OfType<RollbackInfo>()
                              .OrderByDescending(r => r.CreatedUtc)
                              .ToList()
                   : Array.Empty<RollbackInfo>();

        /// <summary>The version a rollback would go back to, or null</summary>
        public static RollbackInfo? LatestRollback(string gameDir)
            => Rollbacks(gameDir).FirstOrDefault();

        private static RollbackInfo SetDir(RollbackInfo info, string dir)
        {
            info.Dir = dir;
            return info;
        }

        /// <summary>
        /// Upgrade a copy to the game files its source has now
        /// </summary>
        /// <param name="manager">To find the saves folder and re-register the copy</param>
        /// <param name="inst">The copy; must not be the current instance or running</param>
        /// <param name="source">The source to take the new files from</param>
        /// <param name="progress">Bytes copied so far</param>
        /// <param name="isRedownloadable">True for an older rollback whose game files can be
        /// downloaded again, so they can be deleted; null keeps every older rollback</param>
        /// <returns>The copy's new GameInstance</returns>
        public static GameInstance Upgrade(GameInstanceManager      manager,
                                           GameInstance             inst,
                                           GameSource               source,
                                           IProgress<CopyProgress>? progress,
                                           Func<RollbackInfo, bool>? isRedownloadable = null)
        {
            var game = (ICopyBasedGame)inst.Game;
            if (game.IsRunningFrom(inst.GameDir))
            {
                throw new Kraken(string.Format(Properties.Resources.InstanceUpgraderGameRunning,
                                               game.DisplayName, inst.Name));
            }
            var meta = CopyMetadata.LoadActive(inst.GameDir)
                       ?? throw new Kraken(string.Format(Properties.Resources.InstanceUpgraderNotACopy, inst.Name));
            RefuseInPlace(meta);
            if (UpgradeJournal.Load(inst.GameDir) != null)
            {
                throw new Kraken(string.Format(Properties.Resources.InstanceUpgraderUnfinished, inst.Name));
            }
            if (!source.Valid || source.Version == null)
            {
                throw new NotGameDirKraken(source.GameDir);
            }
            if (source.ReadSteamManifest() is { IsFullyInstalled: false })
            {
                throw new Kraken(Properties.Resources.GameCopierSteamUpdating);
            }
            var newPlan = GameCopier.Plan(source.GameDir, game.NotCopiedFromSource);
            // Moving the old files out frees nothing on another volume, so check for the whole copy
            CKANPathUtils.CheckFreeSpace(new DirectoryInfo(inst.GameDir), newPlan.TotalBytes,
                                         Properties.Resources.GameInstanceManagerCloneNotEnoughFreeSpace);
            RegistryManager.DisposeInstance(inst);
            var stash = StashDirFor(inst.GameDir, meta.Version, meta.BuildHash);
            var journal = new UpgradeJournal()
            {
                Operation       = UpgradeOperation.Upgrade,
                Phase           = UpgradePhase.Stashing,
                StashDir        = stash,
                SourcePath      = source.GameDir,
                ToVersion       = source.Version.ToString(),
                ToBuildHash     = source.BuildHash,
                ToSteamManifest = source.SteamManifest,
            };
            journal.Save(inst.GameDir);
            log.InfoFormat("Upgrading {0} from {1} to {2}", inst.Name,
                           GameSource.DescribeVersion(meta.Version, meta.BuildHash),
                           source.VersionDescription);

            Stash(manager, inst.GameDir, game, meta, stash, restoreDir: null, moveLoader: false);

            journal.Phase = UpgradePhase.Filling;
            journal.Save(inst.GameDir);
            FillFromSource(inst.GameDir, source.GameDir, newPlan, progress);
            var newBefore = source.ReadSteamManifest()?.BuildId;

            journal.Phase = UpgradePhase.Finishing;
            journal.Save(inst.GameDir);
            var result = Finish(manager, inst, journal, newPlan);
            DeleteOlderRollbackGameFiles(inst.GameDir, isRedownloadable);
            return result;
        }

        /// <summary>
        /// Put a copy back to the version in its latest rollback folder.
        /// The current version goes into a rollback folder first, so this can be rolled back too.
        /// </summary>
        /// <param name="manager">To find the saves folder and re-register the copy</param>
        /// <param name="inst">The copy; must not be the current instance or running</param>
        /// <param name="restoreSaves">True to put back the saves from before the upgrade (D33);
        /// the current saves are kept in a snapshot either way</param>
        public static GameInstance Rollback(GameInstanceManager manager,
                                            GameInstance        inst,
                                            bool                restoreSaves)
        {
            var game = (ICopyBasedGame)inst.Game;
            if (game.IsRunningFrom(inst.GameDir))
            {
                throw new Kraken(string.Format(Properties.Resources.InstanceUpgraderGameRunning,
                                               game.DisplayName, inst.Name));
            }
            var meta = CopyMetadata.LoadActive(inst.GameDir)
                       ?? throw new Kraken(string.Format(Properties.Resources.InstanceUpgraderNotACopy, inst.Name));
            RefuseInPlace(meta);
            if (UpgradeJournal.Load(inst.GameDir) != null)
            {
                throw new Kraken(string.Format(Properties.Resources.InstanceUpgraderUnfinished, inst.Name));
            }
            var target = LatestRollback(inst.GameDir)
                         ?? throw new Kraken(string.Format(Properties.Resources.InstanceUpgraderNoRollback, inst.Name));
            RegistryManager.DisposeInstance(inst);
            var missing = LoadPlan(target.Dir).Files
                                              .Count(f => !File.Exists(Path.Combine(target.Dir, GameSubdir, f.Path)));
            if (missing > 0 || LoadPlan(target.Dir).Files.Count == 0)
            {
                throw new Kraken(string.Format(Properties.Resources.InstanceUpgraderRollbackIncomplete,
                                               target.Description, missing));
            }
            var stash = StashDirFor(inst.GameDir, meta.Version, meta.BuildHash);
            var journal = new UpgradeJournal()
            {
                Operation       = UpgradeOperation.Rollback,
                Phase           = UpgradePhase.Stashing,
                StashDir        = stash,
                RestoreDir      = target.Dir,
                ToVersion       = target.Version,
                ToBuildHash     = target.BuildHash,
                ToSteamManifest = target.SteamManifest,
                RestoreSaves    = restoreSaves,
            };
            journal.Save(inst.GameDir);
            log.InfoFormat("Rolling {0} back from {1} to {2}", inst.Name,
                           GameSource.DescribeVersion(meta.Version, meta.BuildHash),
                           target.Description);

            Stash(manager, inst.GameDir, game, meta, stash, restoreDir: target.Dir, moveLoader: true);
            LoaderSwitch.OnStep("rollback stashed");

            journal.Phase = UpgradePhase.Filling;
            journal.Save(inst.GameDir);
            FillFromRollback(inst.GameDir, target.Dir, stash);

            journal.Phase = UpgradePhase.Finishing;
            journal.Save(inst.GameDir);
            var plan = LoadPlan(target.Dir);
            var result = Finish(manager, inst, journal, plan);
            return result;
        }

        /// <summary>
        /// Finish an upgrade or rollback that was interrupted
        /// </summary>
        public static GameInstance Resume(GameInstanceManager manager, GameInstance inst)
        {
            var journal = UpgradeJournal.Load(inst.GameDir)
                          ?? throw new Kraken(string.Format(Properties.Resources.InstanceUpgraderNothingUnfinished, inst.Name));
            var game = (ICopyBasedGame)inst.Game;
            if (game.IsRunningFrom(inst.GameDir))
            {
                throw new Kraken(string.Format(Properties.Resources.InstanceUpgraderGameRunning,
                                               game.DisplayName, inst.Name));
            }
            var meta = CopyMetadata.LoadActive(inst.GameDir)!;
            RefuseInPlace(meta);
            RegistryManager.DisposeInstance(inst);
            if (journal.Phase == UpgradePhase.Stashing)
            {
                // Idempotent: moves what's still in place
                Stash(manager, inst.GameDir, game, meta, journal.StashDir,
                      restoreDir: journal.RestoreDir,
                      moveLoader: journal.Operation == UpgradeOperation.Rollback);
                journal.Phase = UpgradePhase.Filling;
                journal.Save(inst.GameDir);
            }
            GameFileList plan;
            if (journal.Operation == UpgradeOperation.Upgrade)
            {
                plan = GameCopier.Plan(journal.SourcePath!, game.NotCopiedFromSource);
                if (journal.Phase == UpgradePhase.Filling)
                {
                    FillFromSource(inst.GameDir, journal.SourcePath!, plan, null);
                }
            }
            else
            {
                plan = LoadPlan(journal.RestoreDir!);
                if (journal.Phase == UpgradePhase.Filling)
                {
                    FillFromRollback(inst.GameDir, journal.RestoreDir!, journal.StashDir);
                }
            }
            journal.Phase = UpgradePhase.Finishing;
            journal.Save(inst.GameDir);
            return Finish(manager, inst, journal, plan);
        }

        /// <summary>
        /// Undo an upgrade or rollback that was interrupted: the copy is as it was before
        /// </summary>
        public static GameInstance Undo(GameInstanceManager manager, GameInstance inst)
        {
            var journal = UpgradeJournal.Load(inst.GameDir)
                          ?? throw new Kraken(string.Format(Properties.Resources.InstanceUpgraderNothingUnfinished, inst.Name));
            var game = (ICopyBasedGame)inst.Game;
            if (game.IsRunningFrom(inst.GameDir))
            {
                throw new Kraken(string.Format(Properties.Resources.InstanceUpgraderGameRunning,
                                               game.DisplayName, inst.Name));
            }
            if (journal.Phase == UpgradePhase.Finishing)
            {
                // The new files are all in place and the restored rollback folder may be gone
                throw new Kraken(string.Format(Properties.Resources.InstanceUpgraderTooLateToUndo, inst.Name));
            }
            RefuseInPlace(CopyMetadata.LoadActive(inst.GameDir));
            RegistryManager.DisposeInstance(inst);
            if (journal.Phase != UpgradePhase.Stashing)
            {
                // Take out what came in
                if (journal.Operation == UpgradeOperation.Upgrade)
                {
                    var plan = GameCopier.Plan(journal.SourcePath!, game.NotCopiedFromSource);
                    foreach (var f in plan.Files)
                    {
                        var p = Path.Combine(inst.GameDir, f.Path);
                        if (File.Exists(p))
                        {
                            File.Delete(p);
                        }
                    }
                }
                else
                {
                    // Back into its rollback folder
                    MoveTree(inst.GameDir, journal.RestoreDir!, GameSubdir, LoadPlan(journal.RestoreDir!));
                    MoveLoader(inst.GameDir, Path.Combine(journal.RestoreDir!, LoaderSubdir), game);
                }
            }
            // Bring back what was stashed
            if (Directory.Exists(journal.StashDir))
            {
                var stashedPlan = LoadPlan(journal.StashDir);
                MoveBack(journal.StashDir, inst.GameDir, stashedPlan);
                if (journal.Operation == UpgradeOperation.Rollback)
                {
                    MoveLoaderBack(Path.Combine(journal.StashDir, LoaderSubdir), inst.GameDir, game);
                }
                // Nothing in CWAN/scripts changed yet while the old files were put away,
                // and an upgrade never touches it
                if (journal.Operation == UpgradeOperation.Rollback
                    && journal.Phase != UpgradePhase.Stashing)
                {
                    UndoScripts(inst.GameDir, journal.StashDir, journal.RestoreDir!);
                }
                RestoreCwanFiles(journal.StashDir, inst.GameDir);
                var left = stashedPlan.Files.Count(f => File.Exists(Path.Combine(journal.StashDir, GameSubdir, f.Path)));
                if (left > 0)
                {
                    // Keep the stash; nothing in it may be lost
                    throw new Kraken(string.Format(Properties.Resources.InstanceUpgraderUndoIncomplete,
                                                   left, Platform.FormatPath(journal.StashDir)));
                }
                DeleteTree(journal.StashDir);
                // Don't leave an empty rollback folder from the first upgrade behind
                if (Path.GetDirectoryName(journal.StashDir) is string rollbacks
                    && Directory.Exists(rollbacks)
                    && !Directory.EnumerateFileSystemEntries(rollbacks).Any())
                {
                    Directory.Delete(rollbacks);
                }
            }
            UpgradeJournal.Delete(inst.GameDir);
            return Reload(manager, inst);
        }

        /// <summary>
        /// If an upgrade or rollback of the copy was interrupted, ask whether to finish or undo it,
        /// and do that. Once all new files are in place it can only be finished.
        /// </summary>
        /// <returns>true if there was one to sort out</returns>
        /// <param name="manager">The instance manager</param>
        /// <param name="inst">The copy</param>
        /// <param name="user">Who to ask</param>
        /// <param name="repoData">To tell if Modding Toolkit supports the version being moved to</param>
        /// <param name="finishAnyway">Asks instead of user if it doesn't: gets the question, returns
        /// true to finish. Undoing must be its default, and what closing it does.</param>
        public static bool ResolveUnfinished(GameInstanceManager    manager,
                                             GameInstance           inst,
                                             IUser                  user,
                                             RepositoryDataManager? repoData     = null,
                                             Func<string, bool>?    finishAnyway = null)
        {
            try
            {
                return ResolveUnfinishedOrThrow(manager, inst, user, repoData, finishAnyway);
            }
            catch (Kraken k)
            {
                // Asked again at the next start
                user.RaiseError("{0}", k.Message);
                return true;
            }
        }

        private static bool ResolveUnfinishedOrThrow(GameInstanceManager    manager,
                                                     GameInstance           inst,
                                                     IUser                  user,
                                                     RepositoryDataManager? repoData,
                                                     Func<string, bool>?    finishAnyway)
        {
            if (inst.Game is not ICopyBasedGame || !File.Exists(UpgradeJournal.PathIn(inst.GameDir)))
            {
                return false;
            }
            var meta = CopyMetadata.LoadActive(inst.GameDir);
            if (meta is { InPlace: true })
            {
                return false;
            }
            if (Utilities.DefaultIfThrows(() => UpgradeJournal.Load(inst.GameDir)) is not UpgradeJournal journal)
            {
                user.RaiseError(Properties.Resources.CopyUnreadableUpgrade, inst.Name);
                return true;
            }
            var what = string.Format(journal.Operation == UpgradeOperation.Upgrade
                                         ? Properties.Resources.InstanceUpgraderUnfinishedUpgrade
                                         : Properties.Resources.InstanceUpgraderUnfinishedRollback,
                                     inst.Name,
                                     GameSource.DescribeVersion(journal.ToVersion, journal.ToBuildHash));
            // CWAN fork (D130): finishing is allowed, with a warning, and undoing is the default
            bool AskToFinish()
                => finishAnyway != null && repoData != null
                   && PlayGuard.FinishProblem(inst, RegistryManager.ReadOnlyRegistry(inst, repoData),
                                              journal) is string problem
                       ? finishAnyway(problem)
                       : user.RaiseYesNoDialog(string.Format(Properties.Resources.InstanceUpgraderFinishOrUndo,
                                                             what,
                                                             GameSource.DescribeVersion(meta?.Version, meta?.BuildHash)));
            if (journal.Phase == UpgradePhase.Finishing || AskToFinish())
            {
                user.RaiseMessage(Properties.Resources.InstanceUpgraderFinishing, inst.Name);
                Resume(manager, inst);
            }
            else
            {
                user.RaiseMessage(Properties.Resources.InstanceUpgraderUndoing, inst.Name);
                Undo(manager, inst);
            }
            return true;
        }

        #region Steps

        /// <summary>
        /// The Xbox app owns the version of a game modded in place, so its files never move
        /// </summary>
        private static void RefuseInPlace(CopyMetadata? meta)
        {
            if (meta is { InPlace: true })
            {
                throw new Kraken(Properties.Resources.XboxVersionFixed);
            }
        }

        /// <summary>
        /// A new rollback folder for a version; never one that exists already, so stale files
        /// from an earlier rollback can't stop the current files from being moved
        /// </summary>
        private static string StashDirFor(string gameDir, string? version, string? buildHash)
        {
            var baseDir = Path.Combine(RollbackRoot(gameDir),
                                       string.Join("-", new[] { version ?? "unknown", buildHash }.OfType<string>()));
            var dir = baseDir;
            for (int i = 2; Directory.Exists(dir); ++i)
            {
                dir = $"{baseDir}-{i}";
            }
            return dir;
        }

        /// <summary>
        /// Move the copy's stock files (and the mod loader, if asked) into a rollback folder,
        /// copy the client's files there, and snapshot the saves
        /// </summary>
        private static void Stash(GameInstanceManager manager, string gameDir, ICopyBasedGame game,
                                  CopyMetadata meta, string stashDir, string? restoreDir,
                                  bool moveLoader)
        {
            var plan = GameFileList.Load(gameDir)
                       ?? GameCopier.Plan(gameDir, game.NotCopiedFromSource);
            Directory.CreateDirectory(stashDir);
            var cwanDir = Path.Combine(stashDir, CwanSubdir);
            Directory.CreateDirectory(cwanDir);
            foreach (var f in CwanFiles)
            {
                var from = Path.Combine(gameDir, GameInstance.CkanDirName, f);
                var to   = Path.Combine(cwanDir, f);
                if (File.Exists(from) && !File.Exists(to))
                {
                    File.Copy(from, to);
                }
            }
            StashScripts(gameDir, stashDir, restoreDir);
            // The list of what's being stashed, saved first so an undo knows what to move back
            if (!File.Exists(Path.Combine(stashDir, GameFileList.FileName)))
            {
                plan.SaveFile(Path.Combine(stashDir, GameFileList.FileName));
            }
            var info = File.Exists(Path.Combine(stashDir, RollbackInfo.FileName))
                           ? JsonConvert.DeserializeObject<RollbackInfo>(File.ReadAllText(Path.Combine(stashDir, RollbackInfo.FileName)))!
                           : new RollbackInfo()
                             {
                                 Version       = meta.Version,
                                 BuildHash     = meta.BuildHash,
                                 SteamManifest = meta.SteamManifest,
                             };
            if (info.SaveSnapshot == null
                && manager.UserDataDir(game) is string userData
                && Directory.Exists(CopySaves.SaveRoot(userData, meta.Id)))
            {
                var baseName = $"rollback-{meta.Version ?? "unknown"}-{DateTime.UtcNow:yyyyMMdd-HHmmss}";
                var name = baseName;
                for (int i = 2; Directory.Exists(Path.Combine(CopySaves.CopyDataDir(userData, meta.Id), name)); ++i)
                {
                    name = $"{baseName}-{i}";
                }
                GameCopier.CopyTree(CopySaves.SaveRoot(userData, meta.Id),
                                    Path.Combine(CopySaves.CopyDataDir(userData, meta.Id), name));
                info.SaveSnapshot = name;
            }
            JsonConvert.SerializeObject(info, Formatting.Indented)
                       .WriteThroughTo(Path.Combine(stashDir, RollbackInfo.FileName));
            MoveTree(gameDir, stashDir, GameSubdir, plan);
            var loaderDir = Path.Combine(stashDir, LoaderSubdir);
            if (moveLoader)
            {
                MoveLoader(gameDir, loaderDir, game);
            }
            else if (!Directory.Exists(loaderDir))
            {
                CopyLoader(gameDir, loaderDir, game);
            }
            RemoveEmptyDirs(gameDir, plan);
        }

        private static void FillFromSource(string gameDir, string sourceDir, GameFileList plan,
                                           IProgress<CopyProgress>? progress)
        {
            long total = plan.TotalBytes;
            long done  = 0;
            foreach (var dir in plan.Directories)
            {
                Directory.CreateDirectory(Path.Combine(gameDir, dir));
            }
            foreach (var f in plan.Files)
            {
                var dest = Path.Combine(gameDir, f.Path);
                // Resuming: a file that's there with the right size was copied before
                if (!File.Exists(dest) || new FileInfo(dest).Length != f.Size)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    File.Copy(Path.Combine(sourceDir, f.Path), dest, true);
                }
                done += f.Size;
                progress?.Report(new CopyProgress(done, total, f.Path));
            }
        }

        private static void FillFromRollback(string gameDir, string rollbackDir, string stashDir)
        {
            MoveBack(rollbackDir, gameDir, LoadPlan(rollbackDir));
            MoveLoaderBack(Path.Combine(rollbackDir, LoaderSubdir), gameDir,
                           null);
            SwapScripts(gameDir, stashDir, rollbackDir);
            LoaderSwitch.OnStep("packs swapped");
            var registry = Path.Combine(rollbackDir, CwanSubdir, "registry.json");
            if (File.Exists(registry))
            {
                File.Copy(registry, Path.Combine(gameDir, GameInstance.CkanDirName, "registry.json"), true);
            }
        }

        /// <summary>
        /// Write the copy's metadata for its new version, restore saves if asked,
        /// and clean up the rollback folder that was restored
        /// </summary>
        private static GameInstance Finish(GameInstanceManager manager, GameInstance inst,
                                           UpgradeJournal journal, GameFileList plan)
        {
            var game = (ICopyBasedGame)inst.Game;
            var meta = CopyMetadata.LoadActive(inst.GameDir)!;
            RefuseInPlace(meta);
            meta.Version       = journal.ToVersion;
            meta.BuildHash     = journal.ToBuildHash;
            meta.SteamManifest = journal.ToSteamManifest;
            meta.Save(inst.GameDir);
            plan.Save(inst.GameDir);
            if (journal.Operation == UpgradeOperation.Rollback
                && journal.RestoreSaves
                && journal.RestoreDir != null
                && File.Exists(Path.Combine(journal.RestoreDir, RollbackInfo.FileName))
                && JsonConvert.DeserializeObject<RollbackInfo>(
                       File.ReadAllText(Path.Combine(journal.RestoreDir, RollbackInfo.FileName)))
                   is { SaveSnapshot: string snapshot }
                && manager.UserDataDir(game) is string userData)
            {
                var from = Path.Combine(CopySaves.CopyDataDir(userData, meta.Id), snapshot);
                var live = CopySaves.SaveRoot(userData, meta.Id);
                if (Directory.Exists(from))
                {
                    // The current saves were snapshotted into the stash folder's snapshot already
                    if (Directory.Exists(live))
                    {
                        DeleteTree(live);
                    }
                    GameCopier.CopyTree(from, live);
                }
            }
            if (journal.Operation == UpgradeOperation.Rollback && journal.RestoreDir != null)
            {
                // Its files are back in the copy, and the stash folder now holds the version we left
                DeleteTree(journal.RestoreDir);
            }
            UpgradeJournal.Delete(inst.GameDir);
            return Reload(manager, inst);
        }

        /// <summary>
        /// The registered instance object reads its new version and writes its new compat file;
        /// the same object, so a GUI holding it as the current instance sees the change
        /// </summary>
        private static GameInstance Reload(GameInstanceManager manager, GameInstance inst)
        {
            var registered = manager.Instances.TryGetValue(inst.Name, out GameInstance? r)
                             && r.GameDir == inst.GameDir
                                 ? r : inst;
            registered.GameFilesReplaced();
            if (!ReferenceEquals(registered, inst))
            {
                inst.GameFilesReplaced();
            }
            return registered;
        }

        /// <summary>
        /// Keep game files for one rollback: delete the older ones' game files
        /// when they can be downloaded again (D14, D32)
        /// </summary>
        private static void DeleteOlderRollbackGameFiles(string gameDir, Func<RollbackInfo, bool>? isRedownloadable)
        {
            if (isRedownloadable == null)
            {
                return;
            }
            foreach (var old in Rollbacks(gameDir).Skip(1).Where(isRedownloadable))
            {
                log.InfoFormat("Deleting the game files of rollback {0}, which can be downloaded again",
                               old.Description);
                DeleteTree(Path.Combine(old.Dir, GameSubdir));
            }
        }

        #endregion

        #region Script packs

        // Files the list of mods owns belong to the mod. Every other file in CWAN/scripts is
        // the player's: it stays, or it is copied before anything takes its place.
        // Everything is copied, never moved, so each step can be repeated.

        /// <summary>The files below CWAN/scripts that a registry file says a mod owns</summary>
        private static string[] OwnedScripts(string registryPath)
        {
            try
            {
                if (File.Exists(registryPath)
                    && JObject.Parse(File.ReadAllText(registryPath))["installed_files"] is JObject files)
                {
                    return files.Properties()
                                .Select(p => p.Name)
                                .Where(p => p.StartsWith($"{WobblyLife.ScriptsDir}/", Platform.PathComparison)
                                            && !p.Split('/', '\\').Contains(".."))
                                .ToArray();
                }
                log.InfoFormat("No list of installed files in {0}", registryPath);
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException or JsonException)
            {
                log.Info($"Could not read the list of installed files in {registryPath}", exc);
            }
            return Array.Empty<string>();
        }

        /// <summary>The paths below CWAN/scripts that a registry file says a mod owns</summary>
        private static IEnumerable<string> OwnedBelowScripts(string stashDir)
            => OwnedScripts(Path.Combine(stashDir, CwanSubdir, "registry.json"))
                   .Select(p => p.Substring(WobblyLife.ScriptsDir.Length + 1));

        /// <summary>The paths below scripts/ of the pack files a rollback folder keeps</summary>
        private static IEnumerable<string> KeptScripts(string rollbackDir)
            => InPlaceModding.FilesBelow(rollbackDir, ScriptsSubdir)
                             .Where(p => !p.EndsWith(TempSuffix, Platform.PathComparison))
                             .Select(p => p.Substring(ScriptsSubdir.Length + 1));

        private static string InGameScripts(string gameDir, string rel)
            => Path.Combine(gameDir, WobblyLife.ScriptsDir, rel);

        /// <summary>A link leads to files outside the copy, so they are left alone</summary>
        private static bool ScriptsLinked(string gameDir)
        {
            var dir = new DirectoryInfo(Path.Combine(gameDir, WobblyLife.ScriptsDir));
            if (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                log.InfoFormat("{0} is a link, leaving it alone", dir.FullName);
                return true;
            }
            return false;
        }

        private const string TempSuffix = ".cwan-tmp";

        /// <summary>Copy in one step: a copy cut short is never taken for a whole one</summary>
        private static void CopyWhole(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            var temp = to + TempSuffix;
            File.Copy(from, temp, true);
            if (File.Exists(to))
            {
                File.Delete(to);
            }
            File.Move(temp, to);
        }

        private static bool SameContents(string a, string b)
            => new FileInfo(a).Length == new FileInfo(b).Length
               && SafeFile.Sha256(a) == SafeFile.Sha256(b);

        /// <summary>
        /// Copy the packs of the version being left into its rollback folder, and whatever
        /// is where a file of the version to restore has to go
        /// </summary>
        private static void StashScripts(string gameDir, string stashDir, string? restoreDir)
        {
            if (ScriptsLinked(gameDir))
            {
                return;
            }
            var wanted = OwnedBelowScripts(stashDir);
            if (restoreDir != null)
            {
                wanted = wanted.Concat(KeptScripts(restoreDir));
            }
            foreach (var rel in wanted.Distinct(Platform.PathComparer).ToArray())
            {
                var from = InGameScripts(gameDir, rel);
                var to   = Path.Combine(stashDir, ScriptsSubdir, rel);
                if (File.Exists(from) && !File.Exists(to))
                {
                    CopyWhole(from, to);
                }
            }
        }

        /// <summary>Take out the packs of the version being left and put the old ones back</summary>
        private static void SwapScripts(string gameDir, string stashDir, string restoreDir)
        {
            if (ScriptsLinked(gameDir))
            {
                return;
            }
            var owned = OwnedBelowScripts(stashDir).ToArray();
            foreach (var rel in owned)
            {
                var path = InGameScripts(gameDir, rel);
                if (File.Exists(path) && File.Exists(Path.Combine(stashDir, ScriptsSubdir, rel)))
                {
                    File.Delete(path);
                    LoaderSwitch.OnStep("pack file deleted");
                }
            }
            foreach (var rel in KeptScripts(restoreDir).ToArray())
            {
                var from = Path.Combine(restoreDir, ScriptsSubdir, rel);
                var to   = InGameScripts(gameDir, rel);
                if (File.Exists(to))
                {
                    if (SameContents(from, to))
                    {
                        continue;
                    }
                    var stashed = Path.Combine(stashDir, ScriptsSubdir, rel);
                    if (!File.Exists(stashed))
                    {
                        CopyWhole(to, stashed);
                    }
                }
                CopyWhole(from, to);
                LoaderSwitch.OnStep("pack file put back");
            }
            DeleteEmptiedPackFolders(gameDir, owned);
        }

        /// <summary>Put CWAN/scripts back as it was before a rollback that was cut short</summary>
        private static void UndoScripts(string gameDir, string stashDir, string restoreDir)
        {
            if (ScriptsLinked(gameDir))
            {
                return;
            }
            var added = new List<string>();
            foreach (var rel in KeptScripts(restoreDir).ToArray())
            {
                var path = InGameScripts(gameDir, rel);
                if (File.Exists(path)
                    && !File.Exists(Path.Combine(stashDir, ScriptsSubdir, rel))
                    && SameContents(path, Path.Combine(restoreDir, ScriptsSubdir, rel)))
                {
                    File.Delete(path);
                    added.Add(rel);
                }
            }
            foreach (var rel in KeptScripts(stashDir).ToArray())
            {
                CopyWhole(Path.Combine(stashDir, ScriptsSubdir, rel), InGameScripts(gameDir, rel));
            }
            DeleteEmptiedPackFolders(gameDir, added);
        }

        /// <summary>
        /// Remove the folders that held these files and are empty now, but never CWAN/scripts
        /// itself and never through a link
        /// </summary>
        private static void DeleteEmptiedPackFolders(string gameDir, IEnumerable<string> files)
        {
            var above = new HashSet<string>(Platform.PathComparer);
            foreach (var rel in files)
            {
                var parts = rel.Split('/');
                for (int i = 1; i < parts.Length; ++i)
                {
                    above.Add($"{WobblyLife.ScriptsDir}/{string.Join("/", parts.Take(i))}");
                }
            }
            InPlaceModding.DeleteEmptyFolders(gameDir,
                                              InPlaceModding.FoldersBelow(gameDir, WobblyLife.ScriptsDir)
                                                            .Where(above.Contains)
                                                            .ToArray());
        }

        #endregion

        #region File moves

        private static GameFileList LoadPlan(string rollbackDir)
            => File.Exists(Path.Combine(rollbackDir, GameFileList.FileName))
                   ? JsonConvert.DeserializeObject<GameFileList>(
                         File.ReadAllText(Path.Combine(rollbackDir, GameFileList.FileName)))!
                   : new GameFileList();

        /// <summary>Move the planned files from the copy into rollbackDir/sub; skips what's already moved</summary>
        private static void MoveTree(string gameDir, string rollbackDir, string sub, GameFileList plan)
        {
            var to = Path.Combine(rollbackDir, sub);
            foreach (var f in plan.Files)
            {
                var src  = Path.Combine(gameDir, f.Path);
                var dest = Path.Combine(to, f.Path);
                if (File.Exists(src) && !File.Exists(dest))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    File.Move(src, dest);
                }
            }
        }

        /// <summary>Move the files of a rollback folder's game subfolder back into the copy</summary>
        private static void MoveBack(string rollbackDir, string gameDir, GameFileList plan)
        {
            var from = Path.Combine(rollbackDir, GameSubdir);
            foreach (var dir in plan.Directories)
            {
                Directory.CreateDirectory(Path.Combine(gameDir, dir));
            }
            foreach (var f in plan.Files)
            {
                var src  = Path.Combine(from, f.Path);
                var dest = Path.Combine(gameDir, f.Path);
                if (File.Exists(src) && !File.Exists(dest))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    File.Move(src, dest);
                }
            }
        }

        private static void MoveLoader(string gameDir, string loaderDir, ICopyBasedGame game)
        {
            Directory.CreateDirectory(loaderDir);
            foreach (var rel in LoaderPaths(game))
            {
                var src  = Path.Combine(gameDir, rel);
                var dest = Path.Combine(loaderDir, rel);
                if (Directory.Exists(src) && !Directory.Exists(dest))
                {
                    Directory.Move(src, dest);
                }
                else if (File.Exists(src) && !File.Exists(dest))
                {
                    File.Move(src, dest);
                }
            }
        }

        private static void CopyLoader(string gameDir, string loaderDir, ICopyBasedGame game)
        {
            Directory.CreateDirectory(loaderDir);
            foreach (var rel in LoaderPaths(game))
            {
                var src  = Path.Combine(gameDir, rel);
                var dest = Path.Combine(loaderDir, rel);
                if (Directory.Exists(src))
                {
                    GameCopier.CopyTree(src, dest);
                }
                else if (File.Exists(src))
                {
                    File.Copy(src, dest, true);
                }
            }
        }

        /// <summary>Move a rollback folder's loader back into the copy, where nothing of it is now</summary>
        private static void MoveLoaderBack(string loaderDir, string gameDir, ICopyBasedGame? game)
        {
            if (!Directory.Exists(loaderDir))
            {
                return;
            }
            foreach (var entry in new DirectoryInfo(loaderDir).EnumerateFileSystemInfos())
            {
                var dest = Path.Combine(gameDir, entry.Name);
                if (entry is DirectoryInfo d && !Directory.Exists(dest))
                {
                    d.MoveTo(dest);
                }
                else if (entry is FileInfo fi && !File.Exists(dest))
                {
                    fi.MoveTo(dest);
                }
            }
        }

        private static void RestoreCwanFiles(string stashDir, string gameDir)
        {
            foreach (var f in CwanFiles)
            {
                var from = Path.Combine(stashDir, CwanSubdir, f);
                if (File.Exists(from))
                {
                    File.Copy(from, Path.Combine(gameDir, GameInstance.CkanDirName, f), true);
                }
            }
        }

        /// <summary>Remove the folders of a file list that are empty now, deepest first</summary>
        private static void RemoveEmptyDirs(string gameDir, GameFileList plan)
        {
            foreach (var dir in plan.Directories.OrderByDescending(d => d.Length))
            {
                var p = Path.Combine(gameDir, dir);
                if (Directory.Exists(p) && !Directory.EnumerateFileSystemEntries(p).Any())
                {
                    Directory.Delete(p);
                }
            }
        }

        private static void DeleteTree(string dir)
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }

        #endregion

        private static readonly ILog log = LogManager.GetLogger(typeof(InstanceUpgrader));
    }
}
