using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using log4net;

using CKAN.Extensions;

namespace CKAN.Instances
{
    public enum WorldsBackupState { Made, NothingThere, Failed }

    public sealed class WorldsBackup
    {
        public WorldsBackup(WorldsBackupState state, string? path = null)
        {
            State = state;
            Path  = path;
        }

        public WorldsBackupState State { get; }
        public string?           Path  { get; }
    }

    /// <summary>What tests change about <see cref="SteamWorldsBackup"/></summary>
    internal sealed class BackupOptions
    {
        /// <summary>The dated backups together stay below this, except the newest few</summary>
        public long DatedBytes = 1L << 30;

        public Func<string, long?> FreeSpace
            = dir => new DirectoryInfo(dir).GetDrive()?.AvailableFreeSpace;

        public Action<TimeSpan> Pause = Thread.Sleep;
    }

    /// <summary>
    /// CWAN fork: backups of the Steam worlds, in case the toolkit that should keep a copy's
    /// worlds apart doesn't load. One before the first Play of a copy on each game version,
    /// never removed, and one of the worlds as they are at every Play and before each risky
    /// start, of which the newest are kept, as are those with a file "&lt;name&gt;.keep" beside
    /// them. A backup is never replaced, and the Steam worlds are only read.
    /// </summary>
    public static class SteamWorldsBackup
    {
        /// <summary>How many of the dated backups are kept, besides the first of each version</summary>
        public const int KeepLater = 20;

        /// <summary>How many of the dated backups stay however big they are</summary>
        public const int KeepNewest = 5;

        /// <summary>This much must stay free beside a new backup</summary>
        private const long SpareBytes = 500L << 20;

        /// <summary>How long Play waits for a backup after all else is done</summary>
        internal static readonly TimeSpan PlayWait = TimeSpan.FromSeconds(5);

        /// <summary>
        /// Back up &lt;user data&gt;/Save into the copy's own folder, unless that's been done for
        /// the copy's game version. A backup that fails is only logged, so it never stops the
        /// game, and the next Play tries again.
        /// </summary>
        public static void BeforeFirstPlay(string gameDir, string? userDataDir)
            => BeforeFirstPlay(gameDir, userDataDir, new BackupOptions());

        private static void BeforeFirstPlay(string gameDir, string? userDataDir, BackupOptions options)
        {
            if (userDataDir == null || CopyMetadata.LoadActive(gameDir) is not { InPlace: false } meta)
            {
                return;
            }
            var from = Path.Combine(userDataDir, "Save");
            try
            {
                if (!HasWorlds(from))
                {
                    return;
                }
                var target = FirstBackupPath(userDataDir, meta);
                if (Directory.Exists(target))
                {
                    return;
                }
                Copy(from, target, options);
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not back up the Steam worlds in {from}", exc);
            }
        }

        /// <summary>
        /// Make sure there's a backup of the Steam worlds as they are now. If an older one
        /// equals them it's used and nothing is copied.
        /// </summary>
        public static WorldsBackup BeforeRiskyPlay(string    gameDir,
                                                   string?   userDataDir,
                                                   DateTime? now = null)
        {
            if (userDataDir == null || CopyMetadata.LoadActive(gameDir) is not { InPlace: false } meta)
            {
                return new WorldsBackup(WorldsBackupState.Failed);
            }
            var from = Path.Combine(userDataDir, "Save");
            try
            {
                if (!HasWorlds(from))
                {
                    return new WorldsBackup(WorldsBackupState.NothingThere);
                }
                var folder = CopySaves.CopyDataDir(userDataDir, meta.Id);
                if (Backups(folder).FirstOrDefault(dir => IsSame(from, dir)) is string current)
                {
                    return new WorldsBackup(WorldsBackupState.Made, current);
                }
                return new WorldsBackup(WorldsBackupState.Made,
                                        MakeDated(from, FirstBackupPath(userDataDir, meta), now,
                                                  new BackupOptions()));
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not back up the Steam worlds in {from}", exc);
                return new WorldsBackup(WorldsBackupState.Failed);
            }
        }

        /// <summary>
        /// The backup at every Play: a dated one if no backup has the worlds as they are
        /// now, going by names, lengths and dates. If the worlds are older than the newest
        /// backup, or some are gone, that backup is never removed.
        /// </summary>
        public static WorldsBackup BeforePlay(string    gameDir,
                                              string?   userDataDir,
                                              DateTime? now = null)
            => BeforePlay(gameDir, userDataDir, now, new BackupOptions());

        internal static WorldsBackup BeforePlay(string        gameDir,
                                                string?       userDataDir,
                                                DateTime?     now,
                                                BackupOptions options)
        {
            if (userDataDir == null || CopyMetadata.LoadActive(gameDir) is not { InPlace: false } meta)
            {
                return new WorldsBackup(WorldsBackupState.Failed);
            }
            var from = Path.Combine(userDataDir, "Save");
            // A copy that is still being made must not lose its half copy to this one
            lock (atPlay)
            {
                try
                {
                    if (!HasWorlds(from))
                    {
                        return new WorldsBackup(WorldsBackupState.NothingThere);
                    }
                    var folder   = CopySaves.CopyDataDir(userDataDir, meta.Id);
                    var previous = NewestFirst(folder).FirstOrDefault();
                    BeforeFirstPlay(gameDir, userDataDir, options);
                    if (previous != null && Worse(previous, from))
                    {
                        Keep(previous);
                    }
                    if (NewestFirst(folder).FirstOrDefault(dir => IsSameByDates(from, dir))
                        is string current)
                    {
                        return new WorldsBackup(WorldsBackupState.Made, current);
                    }
                    var first = FirstBackupPath(userDataDir, meta);
                    try
                    {
                        return new WorldsBackup(WorldsBackupState.Made,
                                                MakeDated(from, first, now, options));
                    }
                    catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
                    {
                        // Files that changed or were locked may be free by now
                        log.Warn("Could not back up the Steam worlds, trying once more", exc);
                        options.Pause(TimeSpan.FromSeconds(1));
                        return new WorldsBackup(WorldsBackupState.Made,
                                                MakeDated(from, first, now, options));
                    }
                }
                catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
                {
                    log.Warn($"Could not back up the Steam worlds in {from}", exc);
                    return new WorldsBackup(WorldsBackupState.Failed);
                }
            }
        }

        /// <summary>Whether this game version has no backup of its own yet</summary>
        internal static bool NeedsFirst(string gameDir, string? userDataDir)
            => userDataDir != null
               && CopyMetadata.LoadActive(gameDir) is { InPlace: false } meta
               && !Directory.Exists(FirstBackupPath(userDataDir, meta));

        /// <summary>
        /// Start the backup, then do what comes before the game's start, then give the backup
        /// a little longer. A backup that takes more goes on behind the game.
        /// </summary>
        /// <returns>What beforeLaunch said</returns>
        internal static bool Beside(Func<bool> beforeLaunch,
                                    Action     backup,
                                    bool       waitForAll,
                                    TimeSpan   wait)
        {
            // A thread of its own, so that it starts at once
            var task = Task.Factory.StartNew(() =>
                {
                    try
                    {
                        backup();
                    }
                    catch (Exception exc)
                    {
                        // A backup never stops the game
                        log.Warn("Could not back up the Steam worlds", exc);
                    }
                },
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            if (!beforeLaunch())
            {
                return false;
            }
            if (waitForAll)
            {
                task.Wait();
            }
            else
            {
                task.Wait(wait);
            }
            return true;
        }

        /// <summary>Put the worlds in a new backup, then remove old ones</summary>
        private static string MakeDated(string        from,
                                        string        first,
                                        DateTime?     now,
                                        BackupOptions options)
        {
            var target = first;
            if (Directory.Exists(target))
            {
                var dated = string.Format(CultureInfo.InvariantCulture, "{0}-{1:yyyyMMdd-HHmmss}",
                                          first, now ?? DateTime.UtcNow);
                target = dated;
                for (var i = 2; Directory.Exists(target); ++i)
                {
                    target = $"{dated}-{i}";
                }
            }
            Copy(from, target, options);
            RemoveOld(Path.GetDirectoryName(target)!, target, options);
            return target;
        }

        private static string FirstBackupPath(string userDataDir, CopyMetadata meta)
            => Path.Combine(CopySaves.CopyDataDir(userDataDir, meta.Id),
                            $"steam-worlds-{meta.Version ?? "unknown"}-{meta.BuildHash ?? "unknown"}");

        private static bool HasWorlds(string from)
            => Directory.Exists(from)
               && Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).Any();

        /// <summary>The complete backups in a copy's folder</summary>
        private static IEnumerable<string> Backups(string folder)
            => Directory.Exists(folder)
                   ? Directory.GetDirectories(folder, "steam-worlds-*")
                              .Where(dir => !dir.EndsWith(PartialSuffix, StringComparison.Ordinal))
                   : Enumerable.Empty<string>();

        /// <summary>The dated backups, newest first</summary>
        private static IEnumerable<string> NewestDated(string folder)
            => Backups(folder).Select(d => (dir: d, match: Dated.Match(Path.GetFileName(d))))
                              .Where(t => t.match.Success)
                              .OrderByDescending(t => t.match.Groups[1].Value, StringComparer.Ordinal)
                              .ThenByDescending(t => t.match.Groups[2].Success
                                                         ? int.Parse(t.match.Groups[2].Value.Substring(1),
                                                                     CultureInfo.InvariantCulture)
                                                         : 1)
                              .Select(t => t.dir);

        /// <summary>The dated backups by their names, then the others by their folders' times</summary>
        private static IEnumerable<string> NewestFirst(string folder)
            => NewestDated(folder).Concat(Backups(folder)
                                              .Where(d => !Dated.IsMatch(Path.GetFileName(d)))
                                              .OrderByDescending(Directory.GetLastWriteTimeUtc));

        /// <returns>The newest complete backup in a copy's folder, or null</returns>
        internal static string? Newest(string folder)
            => NewestFirst(folder).FirstOrDefault();

        /// <summary>Whether worlds are older than in a backup or gone, or it can't be told</summary>
        private static bool Worse(string backup, string from)
        {
            try
            {
                return SteamWorldsCompare.Compare(backup, from) >= WorldsChange.Older;
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not compare {backup} with the Steam worlds", exc);
                return true;
            }
        }

        /// <summary>Mark a backup as one that is never removed</summary>
        internal static void Keep(string backup)
        {
            try
            {
                // Beside the folder, so that the backup stays as the worlds were
                File.WriteAllBytes(backup + KeepSuffix, Array.Empty<byte>());
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not mark {backup} as one to keep", exc);
            }
        }

        /// <summary>Copy the worlds; only a finished and checked copy gets the real name</summary>
        private static void Copy(string from, string target, BackupOptions options)
        {
            var size  = Files(from).Sum(f => f.length);
            var drive = Path.GetDirectoryName(from)!;
            if (options.FreeSpace(drive) is long free && free < size + SpareBytes)
            {
                throw new IOException($"Only {free} bytes are free, too few for a backup of {size}");
            }
            // Only ever half copies of ours, from backups that were cut off. One that can't be
            // removed (a file in use) must not stop this backup.
            if (Path.GetDirectoryName(target) is string folder && Directory.Exists(folder))
            {
                foreach (var old in Directory.GetDirectories(folder, "steam-worlds-*" + PartialSuffix))
                {
                    TryDelete(old);
                }
            }
            var partial = target + PartialSuffix;
            for (var i = 2; Directory.Exists(partial); ++i)
            {
                partial = $"{target}-{i}{PartialSuffix}";
            }
            try
            {
                var count = GameCopier.CopyTree(from, partial);
                if (!Same(from, partial))
                {
                    throw new IOException("The Steam worlds changed while they were copied");
                }
                Directory.Move(partial, target);
                log.InfoFormat("Backed up {0} files of the Steam worlds to {1}", count, target);
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                TryDelete(partial);
                throw;
            }
        }

        private static void TryDelete(string dir)
        {
            try
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, true);
                }
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not remove {dir}", exc);
            }
        }

        private static bool IsSame(string from, string backup)
        {
            try
            {
                return Same(from, backup);
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not compare {backup} with the Steam worlds", exc);
                return false;
            }
        }

        /// <summary>The same names, lengths and dates, without reading any file</summary>
        private static bool IsSameByDates(string from, string backup)
        {
            try
            {
                var files = Files(from);
                return files.SequenceEqual(Files(backup))
                       && files.All(f => (File.GetLastWriteTimeUtc(Path.Combine(from, f.name))
                                          - File.GetLastWriteTimeUtc(Path.Combine(backup, f.name)))
                                             .Duration() <= SteamWorldsCompare.DateTolerance);
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not compare {backup} with the Steam worlds", exc);
                return false;
            }
        }

        /// <summary>The same files with the same bytes; empty folders don't count</summary>
        private static bool Same(string a, string b)
        {
            var files = Files(a);
            var other = Files(b);
            return files.Select(f => (f.name, f.length))
                        .SequenceEqual(other.Select(f => (f.name, f.length)))
                   && files.All(f => SameBytes(File.ReadAllBytes(Path.Combine(a, f.name)),
                                               File.ReadAllBytes(Path.Combine(b, f.name))));
        }

        /// <summary>SequenceEqual takes seconds for this under Mono</summary>
        internal static bool SameBytes(byte[] a, byte[] b)
        {
            if (a.Length != b.Length)
            {
                return false;
            }
            for (var i = 0; i < a.Length; ++i)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }
            return true;
        }

        private static List<(string name, long length)> Files(string dir)
        {
            var root = new DirectoryInfo(dir);
            return root.EnumerateFiles("*", SearchOption.AllDirectories)
                       .Select(f => (name: f.FullName.Substring(root.FullName.Length)
                                                     .TrimStart(Path.DirectorySeparatorChar),
                                     length: f.Length))
                       .OrderBy(f => f.name, StringComparer.Ordinal)
                       .ToList();
        }

        /// <summary>
        /// Remove the oldest dated backups: those beyond the newest 20, then more while they
        /// take up too much room. Plain-named ones, marked ones, the one just made and the
        /// one the look after the game compares with stay for good.
        /// </summary>
        private static void RemoveOld(string folder, string justMade, BackupOptions options)
        {
            try
            {
                if (!SteamWorldsWatch.TryBaseline(folder, out var baseline))
                {
                    // Which one the watch needs can't be told
                    return;
                }
                bool Stays(string dir) => dir == justMade
                                          || File.Exists(dir + KeepSuffix)
                                          || Path.GetFileName(dir) == baseline;
                var dated  = NewestDated(folder).ToList();
                var remove = dated.Skip(KeepLater).Where(d => !Stays(d)).ToList();
                var left   = dated.Except(remove).ToList();
                var sizes  = left.ToDictionary(d => d, d => Files(d).Sum(f => f.length));
                var total  = sizes.Values.Sum();
                for (var i = left.Count - 1; i >= KeepNewest && total > options.DatedBytes; --i)
                {
                    if (!Stays(left[i]))
                    {
                        remove.Add(left[i]);
                        total -= sizes[left[i]];
                    }
                }
                foreach (var dir in remove)
                {
                    // Renamed first, so one that's only partly deleted never looks complete
                    Directory.Move(dir, dir + PartialSuffix);
                    TryDelete(dir + PartialSuffix);
                }
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not remove old backups in {folder}", exc);
            }
        }

        private const string PartialSuffix = ".partial";
        private const string KeepSuffix    = ".keep";

        private static readonly Regex Dated = new Regex(@"^steam-worlds-.+-(\d{8}-\d{6})(-\d+)?$");

        private static readonly object atPlay = new object();

        private static readonly ILog log = LogManager.GetLogger(typeof(SteamWorldsBackup));
    }
}
