using System;
using System.IO;
using System.Linq;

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
    internal static class InPlaceHealth
    {
        /// <summary>
        /// Call before a GameInstance is made for a folder: that would create CWAN/, and
        /// nobody could tell afterwards that it was missing
        /// </summary>
        /// <param name="manager">Knows the Xbox installs</param>
        /// <param name="gameDir">The folder in the list</param>
        /// <param name="mirror">What was kept outside the game</param>
        /// <returns>What to do, and the folder to load it from, which may be a new one</returns>
        public static (LoadAction Action, string GameDir) BeforeLoad(GameInstanceManager manager,
                                                                    string              gameDir,
                                                                    InPlaceMirror       mirror)
        {
            var dir = CKANPathUtils.NormalizePath(Path.GetFullPath(gameDir));
            if (!Directory.Exists(dir))
            {
                if (mirror.ForFolder(dir) is not { Unmodded: false } was)
                {
                    // Not a game this user modded in place
                    return (LoadAction.Load, gameDir);
                }
                var family = was.PackageFamily ?? XboxConstants.PackageFamily;
                var found  = XboxLibrary.Usable(manager.XboxInstalls)
                                        .Where(i => i.PackageFamily == family)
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
        /// Switch a damaged game's mods off and put back what is missing. For a folder that
        /// is there.
        /// </summary>
        /// <param name="manager">Knows the Xbox installs</param>
        /// <param name="dir">The folder</param>
        /// <param name="mirror">What was kept outside the game</param>
        /// <param name="restore">
        /// False for a game that isn't in this user's list: its loader is only switched off
        /// </param>
        public static LoadAction Look(GameInstanceManager manager,
                                      string              dir,
                                      InPlaceMirror       mirror,
                                      bool                restore)
        {
            var (state, meta) = CopyMetadata.Read(dir);
            if (state == FolderState.Unmodded)
            {
                return LoadAction.Drop;
            }
            var xbox     = WobblyLife.MayBeXbox(dir);
            var ofFolder = mirror.ForFolder(dir);
            if (state switch
                {
                    FolderState.Copy    => !xbox,
                    // Elsewhere, e.g. a damaged Steam copy
                    FolderState.Damaged => !xbox && ofFolder == null,
                    FolderState.Missing => !xbox && ofFolder is not { Unmodded: false },
                    _                   => false,
                })
            {
                return LoadAction.Load;
            }
            var at = state == FolderState.Copy ? InPlaceFolder.HandCopy
                                               : manager.InPlaceFolderAt(dir);
            var family = meta?.PackageFamily ?? XboxConstants.PackageFamily;
            // Only the game itself may match by family: a hand copy would look like it
            if (state == FolderState.Missing
                && !((at == InPlaceFolder.TheGame ? mirror.Find(dir, family) : ofFolder)
                         is { Unmodded: false } mirrored
                     && mirror.HasRegistry(mirrored.Id)))
            {
                return at == InPlaceFolder.TheGame ? LoadAction.Drop : LoadAction.Load;
            }
            // Off first: nothing is restored while an unchecked loader can start
            var off = OffResult.Parked;
            if (LoaderSwitch.IsInPlace(dir)
                && (!LoaderSwitch.LooksWhole(dir) || RegistryReadable(dir) != true))
            {
                off = LoaderSwitch.Off(dir, true);
            }
            if (restore && at == InPlaceFolder.TheGame)
            {
                if (off != OffResult.Stuck)
                {
                    mirror.RestoreMissing(dir, family);
                }
                StartOverIfRegistryLost(dir, mirror);
            }
            return LoadAction.Load;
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
