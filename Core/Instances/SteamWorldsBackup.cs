using System;
using System.IO;
using System.Linq;

using log4net;

namespace CKAN.Instances
{
    /// <summary>
    /// CWAN fork: a backup of the Steam worlds before the first Play of a copy on a game
    /// version, in case the toolkit that should keep the copy's worlds apart doesn't load.
    /// It's never removed and never replaced, and the Steam worlds are only read.
    /// </summary>
    public static class SteamWorldsBackup
    {
        /// <summary>
        /// Back up &lt;user data&gt;/Save into the copy's own folder, unless that's been done for
        /// the copy's game version. A backup that fails is only logged, so it never stops the
        /// game, and the next Play tries again.
        /// </summary>
        public static void BeforeFirstPlay(string gameDir, string? userDataDir)
        {
            if (userDataDir == null || CopyMetadata.Load(gameDir) is not CopyMetadata meta)
            {
                return;
            }
            var from = Path.Combine(userDataDir, "Save");
            try
            {
                if (!Directory.Exists(from)
                    || !Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).Any())
                {
                    return;
                }
                var target = Path.Combine(CopySaves.CopyDataDir(userDataDir, meta.Id),
                                          $"steam-worlds-{meta.Version ?? "unknown"}-{meta.BuildHash ?? "unknown"}");
                if (Directory.Exists(target))
                {
                    return;
                }
                // Only ever a half copy of ours, from a backup that was cut off
                var partial = target + ".partial";
                if (Directory.Exists(partial))
                {
                    Directory.Delete(partial, true);
                }
                var count = GameCopier.CopyTree(from, partial);
                // Only a finished copy gets the real name
                Directory.Move(partial, target);
                log.InfoFormat("Backed up {0} files of the Steam worlds to {1}", count, target);
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not back up the Steam worlds in {from}", exc);
            }
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(SteamWorldsBackup));
    }
}
