using System;
using System.IO;
using System.Threading;

using log4net;

namespace CKAN.Instances
{
    /// <summary>CWAN fork: what is said about normal worlds that got older or went missing</summary>
    public static class SteamWorldsText
    {
        /// <summary>What happened</summary>
        public static string What(WorldsNews news)
            => news.Change == WorldsChange.Mixed  ? Properties.Resources.WorldsChangedMixed
               : news.AtOpen                      ? Properties.Resources.WorldsChangedSince
               : news.Change == WorldsChange.Gone ? Properties.Resources.WorldsChangedGone
                                                  : Properties.Resources.WorldsChangedOlder;

        /// <summary>Where the backup is said to be from, then its folder on a new line</summary>
        public static string Backup(string folder, bool missed)
            => string.Format(missed ? Properties.Resources.WorldsChangedOldBackup
                                    : Properties.Resources.WorldsChangedBackup,
                             Platform.FormatPath(folder));

        /// <summary>Whether there is a backup to compare the worlds with after a game</summary>
        public static bool Watching(GameInstance inst, WatchTiming? timing = null)
        {
            try
            {
                timing ??= new WatchTiming();
                // As the look itself: copies only, before Steam's folder is asked for
                return CopyMetadata.LoadActive(inst.GameDir) is { InPlace: false } meta
                       && timing.UserDataDir(inst) is string userData
                       && File.Exists(Path.Combine(CopySaves.CopyDataDir(userData, meta.Id),
                                                   SteamWorldsWatch.FileName));
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn("Could not look for a watch on the Steam worlds", exc);
                return false;
            }
        }

        /// <summary>All of it, for where there are no buttons</summary>
        public static string Message(WorldsNews news)
            => string.Join(Environment.NewLine + Environment.NewLine,
                           Properties.Resources.WorldsChangedHeading,
                           What(news),
                           Backup(news.Backup, news.Missed),
                           Properties.Resources.WorldsChangedAdvice
                           + Environment.NewLine
                           + string.Format(Properties.Resources.WorldsChangedPage,
                                           HelpURLs.SteamCloud));

        /// <summary>
        /// Look after the game and say what there is to tell, for where there is no window.
        /// Waits as long as <see cref="SteamWorldsWatch.AfterExit"/> does.
        /// </summary>
        public static void Tell(GameInstance      inst,
                                IUser             user,
                                CancellationToken token,
                                WatchTiming?      timing = null)
        {
            if (SteamWorldsWatch.AfterExit(inst, token, timing) is WorldsNews news
                && news.Change > WorldsChange.Newer
                && SteamWorldsWatch.Claim(news))
            {
                user.RaiseError("{0}", Message(news));
            }
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(SteamWorldsText));
    }
}
