using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

using log4net;
using Newtonsoft.Json;

using CKAN.Extensions;
using CKAN.Games;
using CKAN.IO;

namespace CKAN.Instances
{
    /// <summary>What the look after the game found</summary>
    public sealed class WorldsNews
    {
        internal WorldsNews(WorldsChange change, string backup, bool atOpen, bool missed, DateTime started)
        {
            Change  = change;
            Backup  = backup;
            AtOpen  = atOpen;
            Missed  = missed;
            Started = started;
        }

        public WorldsChange Change { get; }

        /// <summary>The backup of how the worlds were, a full path</summary>
        public string Backup { get; }

        /// <summary>Found when CWAN opened the instance, not right after the game</summary>
        public bool AtOpen { get; }

        /// <summary>
        /// The backup at the last Play failed, so this is an older one: never say it was
        /// made before that Play
        /// </summary>
        public bool Missed { get; }

        /// <summary>Which watch this came from</summary>
        internal DateTime Started { get; }
    }

    /// <summary>How long the look after the game waits, and what it asks; tests replace it</summary>
    public sealed class WatchTiming
    {
        public TimeSpan WhileRunning = TimeSpan.FromSeconds(5);
        public TimeSpan Poll         = TimeSpan.FromSeconds(3);
        public TimeSpan AtLeast      = TimeSpan.FromSeconds(30);
        public TimeSpan Quiet        = TimeSpan.FromSeconds(10);
        public TimeSpan AtMost       = TimeSpan.FromSeconds(120);
        public int      ReadRetries  = 5;

        /// <summary>Throws OperationCanceledException when cancelled</summary>
        public Action<TimeSpan, CancellationToken> Wait = (time, token) =>
        {
            token.WaitHandle.WaitOne(time);
            token.ThrowIfCancellationRequested();
        };

        public Func<GameInstance, bool> IsRunning = inst
            => inst.Game is ICopyBasedGame game && game.IsRunningFrom(inst.GameDir);

        public Func<GameInstance, string?> UserDataDir = inst
            => inst.Game is ICopyBasedGame game
                   ? CopySaves.UserDataDir(game, new SteamLibrary())
                   : null;
    }

    /// <summary>
    /// CWAN fork: whether the Steam worlds got older or went missing while a copy was played,
    /// which Steam Cloud can do. A copy's folder remembers in worlds-watch.json which backup
    /// to compare them with. The worlds are only read.
    /// </summary>
    public static class SteamWorldsWatch
    {
        internal const string FileName = "worlds-watch.json";
        internal const string ToldName = "worlds-watch.told";

        /// <summary>The backup at Play, then what the look after the game needs</summary>
        internal static void BackupAndBegin(string gameDir, string userDataDir)
        {
            var made = SteamWorldsBackup.BeforePlay(gameDir, userDataDir);
            if (made.Path is string backup)
            {
                Begin(gameDir, userDataDir, backup);
            }
            else if (made.State == WorldsBackupState.Failed)
            {
                BeginMissed(gameDir, userDataDir);
            }
        }

        /// <summary>No backup could be made: compare with the one before, and remember that</summary>
        internal static void BeginMissed(string gameDir, string userDataDir, DateTime? now = null)
        {
            if (CopyMetadata.LoadActive(gameDir) is not { InPlace: false } meta)
            {
                return;
            }
            var folder = CopySaves.CopyDataDir(userDataDir, meta.Id);
            try
            {
                var name = Read(folder) is Watch old && Directory.Exists(Path.Combine(folder, old.Backup))
                               ? old.Backup
                               : Path.GetFileName(SteamWorldsBackup.Newest(folder));
                if (!string.IsNullOrEmpty(name))
                {
                    Write(folder, new Watch()
                    {
                        Backup  = name!,
                        Started = now ?? DateTime.UtcNow,
                        Missed  = true,
                    });
                }
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not note that the worlds have no new backup in {folder}", exc);
            }
        }

        /// <summary>
        /// Watch the worlds as they are in this backup. A watch that still has something
        /// to tell keeps its own backup, so that it's told after this game.
        /// </summary>
        internal static void Begin(string    gameDir,
                                   string    userDataDir,
                                   string    backupPath,
                                   DateTime? now = null)
        {
            if (CopyMetadata.LoadActive(gameDir) is not { InPlace: false } meta)
            {
                return;
            }
            var folder = CopySaves.CopyDataDir(userDataDir, meta.Id);
            try
            {
                var name   = Path.GetFileName(backupPath);
                var missed = false;
                if (Read(folder) is Watch old
                    && Directory.Exists(Path.Combine(folder, old.Backup))
                    && StillToTell(Path.Combine(folder, old.Backup), userDataDir, old.Looked))
                {
                    name   = old.Backup;
                    missed = old.Missed;
                }
                Write(folder, new Watch()
                {
                    Backup  = name,
                    Started = now ?? DateTime.UtcNow,
                    Looked  = false,
                    Missed  = missed,
                });
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not note which backup to compare the worlds with in {folder}", exc);
            }
        }

        private static bool StillToTell(string backup, string userDataDir, bool looked)
        {
            try
            {
                return SteamWorldsCompare.Compare(backup, Path.Combine(userDataDir, "Save"), looked)
                       > WorldsChange.Newer;
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not compare {backup} with the Steam worlds", exc);
                return true;
            }
        }

        /// <summary>
        /// Wait for the game to be gone and the worlds to stop changing, then compare
        /// </summary>
        /// <returns>
        /// null if there is nothing to compare with, the game runs again, the worlds can't
        /// be read or the wait was cancelled: the watch stays for later
        /// </returns>
        public static WorldsNews? AfterExit(GameInstance      inst,
                                            CancellationToken token,
                                            WatchTiming?      timing = null)
        {
            timing ??= new WatchTiming();
            try
            {
                if (Find(inst, timing) is not (string folder, string save))
                {
                    return null;
                }
                while (timing.IsRunning(inst))
                {
                    timing.Wait(timing.WhileRunning, token);
                }
                var last    = Snapshot(save);
                var elapsed = TimeSpan.Zero;
                var quiet   = TimeSpan.Zero;
                while (elapsed < timing.AtMost
                       && (elapsed < timing.AtLeast || quiet < timing.Quiet))
                {
                    timing.Wait(timing.Poll, token);
                    elapsed += timing.Poll;
                    if (timing.IsRunning(inst))
                    {
                        return null;
                    }
                    var files = Snapshot(save);
                    quiet = files != null && files.Equals(last, StringComparison.Ordinal)
                                ? quiet + timing.Poll
                                : TimeSpan.Zero;
                    last = files;
                }
                for (var attempt = 0; ; ++attempt)
                {
                    try
                    {
                        // Read again, as another Play may have changed it meanwhile
                        if (Read(folder) is not Watch watch)
                        {
                            return null;
                        }
                        var backup = Path.Combine(folder, watch.Backup);
                        if (!Directory.Exists(backup))
                        {
                            // Deleted by hand: all worlds would look new
                            return null;
                        }
                        var change = SteamWorldsCompare.Compare(backup, save);
                        if (change <= WorldsChange.Newer)
                        {
                            SetLooked(folder, watch);
                        }
                        return new WorldsNews(change, backup, false, watch.Missed, watch.Started);
                    }
                    catch (Exception exc) when ((exc is IOException or UnauthorizedAccessException)
                                                && attempt < timing.ReadRetries)
                    {
                        log.Warn("Could not compare the Steam worlds, trying again", exc);
                        timing.Wait(timing.Poll, token);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn("Could not look at the Steam worlds after the game", exc);
                return null;
            }
        }

        /// <summary>
        /// One look without waiting, for what happened after CWAN stopped looking
        /// </summary>
        /// <returns>News only if there is something to tell</returns>
        public static WorldsNews? AtOpen(GameInstance inst, WatchTiming? timing = null)
        {
            timing ??= new WatchTiming();
            try
            {
                if (Find(inst, timing) is not (string folder, string save)
                    || timing.IsRunning(inst)
                    || Read(folder) is not Watch watch)
                {
                    return null;
                }
                var backup = Path.Combine(folder, watch.Backup);
                if (!Directory.Exists(backup))
                {
                    return null;
                }
                // After a look that found all well, the player may have deleted a world
                var change = SteamWorldsCompare.Compare(backup, save, watch.Looked);
                if (change > WorldsChange.Newer)
                {
                    return new WorldsNews(change, backup, true, watch.Missed, watch.Started);
                }
                SetLooked(folder, watch);
                return null;
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn("Could not look at the Steam worlds", exc);
                return null;
            }
        }

        /// <summary>
        /// Call right before showing the news: the backup is kept for good, and only one
        /// CWAN gets to tell it
        /// </summary>
        /// <returns>false if it isn't ours to tell</returns>
        public static bool Claim(WorldsNews news)
        {
            var folder = Path.GetDirectoryName(news.Backup)!;
            try
            {
                if (Read(folder) is not Watch watch || watch.Started != news.Started)
                {
                    return false;
                }
                // Before the rename, so the backup is never without one of the two
                SteamWorldsBackup.Keep(news.Backup);
                var told = Path.Combine(folder, ToldName);
                File.Delete(told);
                File.Move(Path.Combine(folder, FileName), told);
                return true;
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not claim the news about the worlds in {folder}", exc);
                return false;
            }
        }

        /// <summary>The name of the backup that the worlds will be compared with</summary>
        /// <returns>false if there is a watch and it can't be read</returns>
        internal static bool TryBaseline(string folder, out string? name)
        {
            name = Read(folder)?.Backup;
            return name != null || !File.Exists(Path.Combine(folder, FileName));
        }

        /// <summary>A copy's folder and the Steam worlds, if it has a watch</summary>
        private static (string folder, string save)? Find(GameInstance inst, WatchTiming timing)
            // The Xbox app's game is never looked at, and Steam's folder isn't asked for
            => CopyMetadata.LoadActive(inst.GameDir) is { InPlace: false } meta
               && timing.UserDataDir(inst) is string userData
               && CopySaves.CopyDataDir(userData, meta.Id) is string folder
               && File.Exists(Path.Combine(folder, FileName))
                   ? (folder, Path.Combine(userData, "Save"))
                   : null;

        /// <summary>Names, lengths and dates of all files, null if they can't be had</summary>
        private static string? Snapshot(string save)
        {
            try
            {
                var root = new DirectoryInfo(save);
                return !root.Exists
                           ? ""
                           : string.Join("\n", root.EnumerateFiles("*", SearchOption.AllDirectories)
                                                   .Select(f => $"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}")
                                                   .OrderBy(s => s, StringComparer.Ordinal));
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Debug($"Could not list {save}", exc);
                return null;
            }
        }

        /// <returns>null if there is no watch or it can't be read</returns>
        private static Watch? Read(string folder)
        {
            var path = Path.Combine(folder, FileName);
            try
            {
                return File.Exists(path)
                       && JsonConvert.DeserializeObject<Watch>(File.ReadAllText(path))
                          is Watch { Backup: { Length: > 0 } } watch
                           ? watch
                           : null;
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException or JsonException)
            {
                log.Warn($"Could not read {path}", exc);
                return null;
            }
        }

        private static void SetLooked(string folder, Watch watch)
        {
            // Another Play may have begun a new watch meanwhile
            if (!watch.Looked && Read(folder)?.Started == watch.Started)
            {
                watch.Looked = true;
                Write(folder, watch);
            }
        }

        /// <summary>Never half a file under the real name</summary>
        private static void Write(string folder, Watch watch)
        {
            var path = Path.Combine(folder, FileName);
            var tmp  = path + ".tmp";
            Directory.CreateDirectory(folder);
            JsonConvert.SerializeObject(watch).WriteThroughTo(tmp);
            if (File.Exists(path))
            {
                File.Replace(tmp, path, null, true);
            }
            else
            {
                File.Move(tmp, path);
            }
        }

        private sealed class Watch
        {
            public string   Backup  = "";
            public DateTime Started = default;
            public bool     Looked  = false;
            public bool     Missed  = false;
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(SteamWorldsWatch));
    }
}
