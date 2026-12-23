using System;
using System.IO;
using System.Linq;

using log4net;

using CKAN.Games;
using CKAN.IO;

namespace CKAN.Instances
{
    /// <summary>What <see cref="CopySaves.AdoptInPlace"/> did</summary>
    public enum AdoptResult
    {
        Nothing,

        /// <summary>The old modded worlds are the game's now</summary>
        Moved,

        /// <summary>Both sets have worlds, nothing was moved; said once</summary>
        TwoSets,

        /// <summary>A folder couldn't be moved; try again at the next open</summary>
        Failed,
    }

    /// <summary>
    /// CWAN fork: where a copy-based game keeps per-user data, and each copy's own saves (D29).
    /// A copy's saves live in &lt;user data&gt;/CWAN/&lt;copy id&gt;/Save, outside the folder
    /// Steam Cloud syncs (&lt;user data&gt;/Save/&lt;SteamID&gt;).
    /// </summary>
    public static class CopySaves
    {
        /// <summary>
        /// The game's per-user data folder (below LocalLow) for copies launched on this machine:
        /// on Windows the user's own LocalLow, elsewhere the one inside the game's Proton prefix.
        /// Null if it can't be found, e.g. when the game never ran under Proton.
        /// </summary>
        public static string? UserDataDir(ICopyBasedGame game, SteamLibrary steam)
            => LocalLowDir(game, steam) is string localLow
                   ? Path.Combine(localLow, game.UserDataRelativePath)
                   : null;

        public static string? LocalLowDir(ICopyBasedGame game, SteamLibrary steam)
        {
            if (Platform.IsWindows)
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                                    "AppData", "LocalLow");
            }
            return ProtonLauncher.CompatDataPath(steam, game.SteamAppId) is string compat
                       ? Path.Combine(compat, "pfx", "drive_c", "users", "steamuser",
                                      "AppData", "LocalLow")
                       : null;
        }

        public static string CopyDataDir(string userDataDir, Guid id)
            => Path.Combine(userDataDir, GameInstance.CkanDirName, id.ToString("D"));

        public static string SaveRoot(string userDataDir, Guid id)
            => Path.Combine(CopyDataDir(userDataDir, id), "Save");

        /// <summary>
        /// Give a new copy a copy of the game's current saves (every Steam account's, and the
        /// game's own backups). Does nothing if the copy already has saves.
        /// </summary>
        /// <returns>Number of files copied</returns>
        public static int SeedFromGame(string userDataDir, Guid id)
            => SeedFrom(Path.Combine(userDataDir, "Save"), SaveRoot(userDataDir, id));

        /// <summary>
        /// Give a clone of a copy a copy of the original copy's saves
        /// </summary>
        public static int SeedFromCopy(string userDataDir, Guid fromId, Guid toId)
            => SeedFrom(SaveRoot(userDataDir, fromId), SaveRoot(userDataDir, toId));

        /// <summary>
        /// Give a game modded in place the modded worlds this user already has: from this
        /// user's mirror with another id, else from the toolkit's folder for a game without
        /// an instance.json. Only renames on one disk, so all data is kept.
        /// </summary>
        /// <param name="userDataDir">The game's per-user data folder</param>
        /// <param name="id">The game's id</param>
        /// <param name="mirror">This user's mirror</param>
        /// <param name="family">The game's package family</param>
        /// <param name="gameDir">The game's folder</param>
        public static AdoptResult AdoptInPlace(string        userDataDir,
                                               Guid          id,
                                               InPlaceMirror mirror,
                                               string        family,
                                               string        gameDir)
        {
            var to = SaveRoot(userDataDir, id);
            var from  = "";
            var aside = "";
            try
            {
                // The newest set that has worlds, or worlds in an older one stay hidden
                var old = mirror.FamilyStates(family)
                                .FirstOrDefault(s => s.Id != id && HasWorlds(SaveRoot(userDataDir, s.Id)));
                from = old != null
                           ? SaveRoot(userDataDir, old.Id)
                           : Path.Combine(userDataDir, GameInstance.CkanDirName, "GamePass", "Save");
                if (!HasWorlds(from))
                {
                    return AdoptResult.Nothing;
                }
                if (HasWorlds(to))
                {
                    return mirror.RememberTwoWorldSets(id, family, gameDir)
                               ? AdoptResult.TwoSets
                               : AdoptResult.Nothing;
                }
                if (Directory.Exists(to))
                {
                    var before = $"{to}-before-{DateTime.Now:yyyyMMdd-HHmmss}";
                    var free   = before;
                    for (var i = 2; Directory.Exists(free); ++i)
                    {
                        free = $"{before}-{i}";
                    }
                    Directory.Move(to, free);
                    aside = free;
                    LoaderSwitch.OnStep("target saves set aside");
                }
                Directory.CreateDirectory(CopyDataDir(userDataDir, id));
                // Never copy and delete instead: it's tried again at the next open
                Directory.Move(from, to);
                LoaderSwitch.OnStep("saves moved");
                log.InfoFormat("Moved the modded worlds from {0} to {1}", from, to);
                if (old != null)
                {
                    // The worlds have moved, whether or not this works
                    Utilities.DefaultIfThrows(() =>
                    {
                        mirror.DeleteState(old.Id);
                        return old;
                    });
                }
                return AdoptResult.Moved;
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not move the modded worlds from {from} to {to}", exc);
                if (aside.Length > 0 && !Directory.Exists(to))
                {
                    Utilities.DefaultIfThrows(() =>
                    {
                        Directory.Move(aside, to);
                        return aside;
                    });
                }
                return AdoptResult.Failed;
            }
        }

        /// <summary>The toolkit's own test: a visit to the main menu writes other files</summary>
        private static bool HasWorlds(string saveRoot)
            => Directory.Exists(saveRoot)
               && Directory.EnumerateDirectories(saveRoot)
                           .Select(account => Path.Combine(account, "GameSaves"))
                           .Where(Directory.Exists)
                           .SelectMany(saves => Directory.EnumerateDirectories(saves, "SaveSlot_*"))
                           .Any(slot => File.Exists(Path.Combine(slot, "SlotInfo.sav")));

        private static int SeedFrom(string from, string to)
        {
            if (!Directory.Exists(from))
            {
                log.InfoFormat("No saves at {0} to copy", from);
                return 0;
            }
            if (Directory.Exists(to) && Directory.EnumerateFileSystemEntries(to).Any())
            {
                log.InfoFormat("{0} already has saves, leaving them", to);
                return 0;
            }
            var count = GameCopier.CopyTree(from, to);
            log.InfoFormat("Copied {0} save files from {1} to {2}", count, from, to);
            return count;
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(CopySaves));
    }
}
