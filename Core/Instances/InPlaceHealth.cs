using System;
using System.IO;
using System.Linq;
using System.Threading;

using log4net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using CKAN.Games.WobblyLife;
using CKAN.IO;

namespace CKAN.Instances
{
    /// <summary>CWAN fork: what to do with an entry of the list of games</summary>
    internal enum LoadAction
    {
        /// <summary>Load it, from the folder given</summary>
        Load,

        /// <summary>It's a plain game without mods: leave it out of the list</summary>
        Drop,

        /// <summary>The game's folder is gone: keep the entry, but don't load it</summary>
        Unavailable,
    }

    /// <summary>
    /// CWAN fork: the look at a game modded in place before it is loaded. It never switches
    /// the mods on.
    /// </summary>
    public static partial class InPlaceHealth
    {
        /// <summary>
        /// Call before a GameInstance is made for a folder: that would create CWAN/, and
        /// nobody could tell afterwards that it was missing
        /// </summary>
        /// <param name="manager">Knows the Xbox installs</param>
        /// <param name="gameDir">The folder in the list</param>
        /// <param name="mirror">What was kept outside the game</param>
        /// <returns>What to do, and the folder to load it from, which may be a new one</returns>
        internal static (LoadAction Action, string GameDir) BeforeLoad(GameInstanceManager manager,
                                                                    string              gameDir,
                                                                    InPlaceMirror       mirror)
        {
            var dir = CKANPathUtils.NormalizePath(Path.GetFullPath(gameDir));
            if (!HasGame(dir))
            {
                // Moving or removing the game may leave everything CWAN added
                var there         = Directory.Exists(dir);
                var (state, meta) = there ? CopyMetadata.Read(dir) : (FolderState.Missing, null);
                if (state == FolderState.Unmodded)
                {
                    return (LoadAction.Drop, gameDir);
                }
                var was = mirror.ForFolder(dir) is { Unmodded: false } known ? known : null;
                if (was == null && state != FolderState.InPlace)
                {
                    // Not a game that was modded in place, as far as this user can see
                    return (LoadAction.Load, gameDir);
                }
                if (there)
                {
                    // The Xbox app may be putting the game back right now
                    OffIfBroken(dir);
                }
                var family = meta?.PackageFamily ?? was?.PackageFamily ?? XboxConstants.PackageFamily;
                var found  = XboxLibrary.Usable(manager.XboxInstalls)
                                        .Where(i => i.PackageFamily == family
                                                    // An update can empty the folder for a while
                                                    && (i.Complete || !there))
                                        .ToArray();
                if (found.Length != 1)
                {
                    return (LoadAction.Unavailable, gameDir);
                }
                // The Xbox app moved the game
                gameDir = dir = found[0].ContentDir;
            }
            return (Look(manager, dir, mirror, true), gameDir);
        }

        /// <summary>
        /// Why the mods are off, for T23: the first of these that applies
        /// </summary>
        /// <param name="inst">A game modded in place</param>
        /// <param name="reg">Its registry</param>
        public static Problem Reason(GameInstance inst, Registry reg)
        {
            var gameDir = inst.GameDir;
            var journal = ChangeJournal.Read(gameDir);
            if ((journal?.LastProblem ?? LoaderSwitch.Remembered(gameDir)) is Problem last)
            {
                return last;
            }
            if (CopyMetadata.LoadActive(gameDir) is { PendingToolkitInstall: true })
            {
                return new Problem(ProblemCode.T24);
            }
            if (LoaderSwitch.IsInPlace(gameDir) && !LoaderSwitch.LooksWhole(gameDir))
            {
                return new Problem(ProblemCode.R3);
            }
            var missing = LoaderSwitch.ProtectionModules(inst, reg)
                                      .SelectMany(m => m.Files)
                                      .FirstOrDefault(p => !p.StartsWith("BepInEx/config/", Platform.PathComparison)
                                                           && !LoaderSwitch.FileThere(gameDir, p)
                                                           && LoaderSwitch.WrittenLately(reg, p));
            return missing != null                     ? new Problem(ProblemCode.R8, missing)
                 : LoaderSwitch.ToolkitTooOld(gameDir) ? new Problem(ProblemCode.R10)
                 : new Problem(ProblemCode.R9, journal != null ? Problem.Interrupted : null);
        }

        /// <summary>Any of the game's own files, not only what CWAN or a mod loader put there</summary>
        private static bool HasGame(string dir)
            => Directory.Exists(dir)
               && (WobblyLife.MayBeXbox(dir)
                   || new WobblyLife().GameInFolder(new DirectoryInfo(dir)));

        /// <summary>
        /// Switch a damaged game's mods off and put back what is missing. For a folder that
        /// is there.
        /// </summary>
        /// <param name="manager">Knows the Xbox installs</param>
        /// <param name="dir">The folder</param>
        /// <param name="mirror">What was kept outside the game</param>
        /// <param name="listed">
        /// False for a game that isn't in this user's list: it takes something of CWAN's in
        /// the folder itself to restore anything
        /// </param>
        internal static LoadAction Look(GameInstanceManager manager,
                                      string              dir,
                                      InPlaceMirror       mirror,
                                      bool                listed)
        {
            var (state, meta) = CopyMetadata.Read(dir);
            if (state == FolderState.Unmodded)
            {
                // Another user may have removed the mods: don't bring them back later
                if (mirror.SaysModded(meta!.Id) && manager.InPlaceFolderAt(dir) == InPlaceFolder.TheGame)
                {
                    mirror.Forget(meta.Id);
                }
                return LoadAction.Drop;
            }
            var off = OffResult.Parked;
            // The switch first: the mirror and the drives can be slow, or fail
            var sure = state switch
            {
                FolderState.InPlace => true,
                // Nothing switches a copy on again, so not for another store's IL2CPP build
                FolderState.Copy    => WobblyLife.HasXboxConfig(dir),
                FolderState.Damaged => WobblyLife.MayBeXbox(dir),
                _                   => false,
            };
            if (sure)
            {
                off = OffIfBroken(dir);
            }
            if (state == FolderState.Copy)
            {
                return LoadAction.Load;
            }
            var ofFolder = mirror.ForFolder(dir) is { Unmodded: false } known ? known : null;
            if (!sure && ofFolder == null
                && (state == FolderState.Damaged || !WobblyLife.MayBeXbox(dir)))
            {
                // Elsewhere, e.g. the Steam game or a damaged copy of it
                return LoadAction.Load;
            }
            var at     = manager.InPlaceFolderAt(dir);
            var family = meta?.PackageFamily ?? XboxConstants.PackageFamily;
            if (state == FolderState.Missing)
            {
                // Only the game itself may match by family: a hand copy would look like it
                var mirrored = at == InPlaceFolder.TheGame
                               && mirror.Find(dir, family) is { Unmodded: false } same ? same
                                                                                       : ofFolder;
                if (mirrored != null)
                {
                    off = OffIfBroken(dir);
                }
                if (mirrored == null || !mirror.HasRegistry(mirrored.Id))
                {
                    return at == InPlaceFolder.TheGame ? LoadAction.Drop : LoadAction.Load;
                }
            }
            else if (!sure)
            {
                off = OffIfBroken(dir);
            }
            if (at != InPlaceFolder.TheGame)
            {
                return LoadAction.Load;
            }
            var ckanDir     = Path.Combine(dir, GameInstance.CkanDirName);
            var hasRegistry = File.Exists(Path.Combine(ckanDir, "registry.json"));
            var hasRecord   = File.Exists(ProtectionRecord.PathIn(dir));
            if ((listed || state == FolderState.InPlace
                        // After Unmod only instance.json is left, and that isn't modding
                        || state == FolderState.Damaged && (hasRegistry || hasRecord))
                // Without a reason, don't take the lock from a CWAN that is just opening the game
                && (state != FolderState.InPlace || !hasRecord || RegistryReadable(dir) != true))
            {
                if (off != OffResult.Stuck)
                {
                    mirror.RestoreMissing(dir, family);
                }
                StartOverIfRegistryLost(dir, mirror);
            }
            Remember(dir, mirror, family);
            return LoadAction.Load;
        }

        /// <summary>
        /// Switch the mods off if the protection isn't whole. Looks twice, because another
        /// CWAN may be replacing one of the files.
        /// </summary>
        private static OffResult OffIfBroken(string dir)
        {
            // A registry that merely can't be read right now is no damage
            bool broken() => LoaderSwitch.IsInPlace(dir)
                             && (!LoaderSwitch.LooksWhole(dir) || RegistryReadable(dir) == false);
            if (!broken())
            {
                return OffResult.Parked;
            }
            BeforeSecondLook?.Invoke();
            Thread.Sleep(TimeSpan.FromMilliseconds(LoaderSwitch.RetryDelay.TotalMilliseconds / 4));
            return broken() ? LoaderSwitch.Off(dir, true) : OffResult.Parked;
        }

        /// <summary>For tests: called between the two looks</summary>
        internal static Action? BeforeSecondLook;

        private static void Remember(string dir, InPlaceMirror mirror, string family)
        {
            try
            {
                if (CopyMetadata.Read(dir) is (FolderState.InPlace, CopyMetadata meta)
                    && ChangeJournal.Read(dir) is not { Operation: ChangeOperation.Unmod })
                {
                    mirror.Remember(dir, meta, family);
                }
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not remember where {dir} is", exc);
            }
        }

        /// <summary>False if missing or not JSON, null if it can't be read right now</summary>
        private static bool? RegistryReadable(string dir)
        {
            var path = Path.Combine(dir, GameInstance.CkanDirName, "registry.json");
            try
            {
                return File.Exists(path) && JToken.Parse(File.ReadAllText(path)) is JObject;
            }
            catch (JsonException)
            {
                return false;
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not read {path}", exc);
                return null;
            }
        }

        /// <summary>
        /// Without a registry, here or in the mirror, nobody knows which files belong to
        /// what. Say so in the journal, for recovery to start over.
        /// </summary>
        private static void StartOverIfRegistryLost(string dir, InPlaceMirror mirror)
        {
            try
            {
                using (new FolderLock(dir))
                {
                    var journal = ChangeJournal.Read(dir);
                    if (CopyMetadata.Read(dir) is not (FolderState.InPlace,
                                                       CopyMetadata { PendingToolkitInstall: false } meta)
                        // Removing all mods takes the registry away on purpose
                        || journal is { Operation: ChangeOperation.Unmod }
                        || RegistryReadable(dir) != false
                        || mirror.HasRegistry(meta.Id)
                        || !InPlaceModding.HasLoaderFiles(dir))
                    {
                        return;
                    }
                    LoaderSwitch.Off(dir, true);
                    journal ??= new ChangeJournal() { Operation = ChangeOperation.Change };
                    journal.RegistryLost = true;
                    journal.HandAdded    = null;
                    journal.HandAddedPacks = null;
                    journal.Save(dir);
                    ProtectionRecord.Delete(dir);
                    var registry = Path.Combine(dir, GameInstance.CkanDirName, "registry.json");
                    if (File.Exists(registry))
                    {
                        InPlaceMirror.SetAside(registry);
                    }
                    meta.PendingToolkitInstall = true;
                    meta.Save(dir);
                    LoaderSwitch.OnStep("instance.json written");
                }
            }
            catch (RegistryInUseKraken exc)
            {
                log.Info($"Another CWAN has {dir}", exc);
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not note that the registry of {dir} is lost", exc);
            }
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(InPlaceHealth));
    }
}
