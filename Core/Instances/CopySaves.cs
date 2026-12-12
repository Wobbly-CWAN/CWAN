using System;
using System.IO;
using System.Linq;

using log4net;

using CKAN.Games;
using CKAN.IO;

namespace CKAN.Instances
{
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
