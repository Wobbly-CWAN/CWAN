using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CKAN.Instances
{
    /// <summary>What happened to the worlds; each is worse than the one before it</summary>
    /// <remarks>Mixed: in one slot some files are older and others newer</remarks>
    public enum WorldsChange { Same, Newer, Mixed, Older, Gone }

    /// <summary>
    /// CWAN fork: whether the Steam worlds are the same, newer, older or gone, going by the
    /// files in &lt;SteamID&gt;/GameSaves/SaveSlot_N of two folders like the game's Save.
    /// Steam gives a file it downloads the date it had in the cloud, so the dates tell an
    /// older world from a newer one. Only reads.
    /// </summary>
    public static class SteamWorldsCompare
    {
        // With ignoreGone, worlds that are gone don't count, so they can't hide an older one
        public static WorldsChange Compare(string before, string after, bool ignoreGone = false)
        {
            var was    = Slots(before);
            var now    = Slots(after);
            var result = WorldsChange.Same;
            foreach (var name in was.Keys.Union(now.Keys))
            {
                var slot = !now.TryGetValue(name, out var files) ? (ignoreGone ? WorldsChange.Same : WorldsChange.Gone)
                         : !was.TryGetValue(name, out var old)   ? WorldsChange.Newer
                         : Compare(old, files);
                if (slot > result)
                {
                    result = slot;
                }
            }
            return result;
        }

        private static WorldsChange Compare(List<(string name, FileInfo file)> before,
                                            List<(string name, FileInfo file)> after)
        {
            var was     = before.ToDictionary(f => f.name, f => f.file);
            var changed = after.Where(f => !was.TryGetValue(f.name, out var old) || !SameFile(old, f.file))
                               .ToList();
            var missing = was.Keys.Except(after.Select(f => f.name)).Any();
            if (changed.Count == 0 && !missing)
            {
                return WorldsChange.Same;
            }
            // Playing on, here or on another PC, only ever gives a changed file a newer date. The
            // slot's newest date alone doesn't tell: Steam may leave a file it has no older one of.
            var back    = missing && Newest(before) - Newest(after) > DateTolerance
                          || changed.Any(f => was.TryGetValue(f.name, out var old)
                                              && old.LastWriteTimeUtc - f.file.LastWriteTimeUtc > DateTolerance);
            var forward = changed.Any(f => !was.TryGetValue(f.name, out var old)
                                           || f.file.LastWriteTimeUtc - old.LastWriteTimeUtc > DateTolerance);
            // Missing beside newer ones: a new world in the slot of a deleted one
            return !back && !missing ? WorldsChange.Newer
                 : !forward          ? WorldsChange.Older
                 : back              ? WorldsChange.Mixed
                                     : WorldsChange.Newer;
        }

        private static DateTime Newest(List<(string name, FileInfo file)> files)
            => files.Max(f => f.file.LastWriteTimeUtc);

        /// <summary>Bytes are only read where length or date differs, and only of equal lengths</summary>
        private static bool SameFile(FileInfo a, FileInfo b)
            => a.Length == b.Length
               && ((a.LastWriteTimeUtc - b.LastWriteTimeUtc).Duration() <= DateTolerance
                   || SteamWorldsBackup.SameBytes(ReadShared(a.FullName), ReadShared(b.FullName)));

        /// <summary>The whole file, without ever keeping Steam from writing or renaming it</summary>
        internal static byte[] ReadShared(string path)
        {
            using (var file  = new FileStream(path, FileMode.Open, FileAccess.Read,
                                              FileShare.ReadWrite | FileShare.Delete))
            using (var bytes = new MemoryStream())
            {
                file.CopyTo(bytes);
                return bytes.ToArray();
            }
        }

        /// <summary>The slots that have files, each with its files in a fixed order</summary>
        private static Dictionary<string, List<(string name, FileInfo file)>> Slots(string save)
        {
            var slots = new Dictionary<string, List<(string name, FileInfo file)>>(StringComparer.Ordinal);
            var root  = new DirectoryInfo(save);
            if (!root.Exists)
            {
                return slots;
            }
            foreach (var account in root.EnumerateDirectories()
                                        .Where(d => !d.Name.EndsWith("_Backups", StringComparison.Ordinal)))
            {
                var saves = new DirectoryInfo(Path.Combine(account.FullName, "GameSaves"));
                if (!saves.Exists)
                {
                    continue;
                }
                foreach (var slot in saves.EnumerateDirectories("SaveSlot_*"))
                {
                    var files = slot.EnumerateFiles("*", SearchOption.AllDirectories)
                                    .Where(f => f.Name.EndsWith(".sav", StringComparison.OrdinalIgnoreCase)
                                                && !f.Name.Equals("SaveInfo.sav",
                                                                  StringComparison.OrdinalIgnoreCase))
                                    .Select(f => (name: f.FullName.Substring(slot.FullName.Length),
                                                  file: f))
                                    .OrderBy(f => f.name, StringComparer.Ordinal)
                                    .ToList();
                    if (files.Count > 0)
                    {
                        slots.Add($"{account.Name}/{slot.Name}", files);
                    }
                }
            }
            return slots;
        }

        internal static readonly TimeSpan DateTolerance = TimeSpan.FromSeconds(2);
    }
}
