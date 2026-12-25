using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using log4net;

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

    /// <summary>
    /// CWAN fork: backups of the Steam worlds, in case the toolkit that should keep a copy's
    /// worlds apart doesn't load. One before the first Play of a copy on each game version,
    /// never removed, and one of the worlds as they are before each risky start, of which the
    /// newest are kept. A backup is never replaced, and the Steam worlds are only read.
    /// </summary>
    public static class SteamWorldsBackup
    {
        /// <summary>How many of the dated backups are kept, besides the first of each version</summary>
        public const int KeepLater = 20;

        /// <summary>
        /// Back up &lt;user data&gt;/Save into the copy's own folder, unless that's been done for
        /// the copy's game version. A backup that fails is only logged, so it never stops the
        /// game, and the next Play tries again.
        /// </summary>
        public static void BeforeFirstPlay(string gameDir, string? userDataDir)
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
                Copy(from, target);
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
                var first  = FirstBackupPath(userDataDir, meta);
                var folder = CopySaves.CopyDataDir(userDataDir, meta.Id);
                if (Backups(folder).FirstOrDefault(dir => IsSame(from, dir)) is string current)
                {
                    return new WorldsBackup(WorldsBackupState.Made, current);
                }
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
                Copy(from, target);
                RemoveOld(folder, target);
                return new WorldsBackup(WorldsBackupState.Made, target);
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not back up the Steam worlds in {from}", exc);
                return new WorldsBackup(WorldsBackupState.Failed);
            }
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

        /// <summary>Copy the worlds; only a finished and checked copy gets the real name</summary>
        private static void Copy(string from, string target)
        {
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
        private static bool SameBytes(byte[] a, byte[] b)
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

        /// <summary>Remove the oldest dated backups; plain-named ones stay for good</summary>
        private static void RemoveOld(string folder, string justMade)
        {
            try
            {
                foreach (var dir in Backups(folder)
                                        .Select(d => (dir: d, match: Dated.Match(Path.GetFileName(d))))
                                        .Where(t => t.match.Success)
                                        .OrderByDescending(t => t.match.Groups[1].Value, StringComparer.Ordinal)
                                        .ThenBy(t => Path.GetFileName(t.dir), StringComparer.Ordinal)
                                        .Skip(KeepLater)
                                        .Select(t => t.dir)
                                        .Where(d => d != justMade))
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

        private static readonly Regex Dated = new Regex(@"^steam-worlds-.+-(\d{8}-\d{6})(-\d+)?$");

        private static readonly ILog log = LogManager.GetLogger(typeof(SteamWorldsBackup));
    }
}
