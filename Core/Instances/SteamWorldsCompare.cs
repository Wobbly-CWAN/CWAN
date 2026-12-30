using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CKAN.Instances
{
    /// <summary>What happened to the worlds; each is worse than the one before it</summary>
    public enum WorldsChange { Same, Newer, Older, Gone }

    /// <summary>
    /// CWAN fork: whether the Steam worlds are the same, newer, older or gone, going by the
    /// files in &lt;SteamID&gt;/GameSaves/SaveSlot_N of two folders like the game's Save.
    /// Steam gives a file it downloads the date it had in the cloud, so the dates tell an
    /// older world from a newer one. Only reads.
    /// </summary>
    public static class SteamWorldsCompare
    {
        public static WorldsChange Compare(string before, string after)
        {
            var was    = Slots(before);
            var now    = Slots(after);
            var result = WorldsChange.Same;
            foreach (var name in was.Keys.Union(now.Keys))
            {
                var slot = !now.TryGetValue(name, out var files) ? WorldsChange.Gone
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
            => before.Count == after.Count
               && before.Zip(after, (a, b) => a.name == b.name && SameFile(a.file, b.file))
                        .All(same => same)
                   ? WorldsChange.Same
                   : Newest(before) - Newest(after) > DateTolerance
                       ? WorldsChange.Older
                       : WorldsChange.Newer;

        private static DateTime Newest(List<(string name, FileInfo file)> files)
            => files.Max(f => f.file.LastWriteTimeUtc);

        /// <summary>Bytes are only read where length or date differs, and only of equal lengths</summary>
        private static bool SameFile(FileInfo a, FileInfo b)
            => a.Length == b.Length
               && ((a.LastWriteTimeUtc - b.LastWriteTimeUtc).Duration() <= DateTolerance
                   || SteamWorldsBackup.SameBytes(File.ReadAllBytes(a.FullName),
                                                  File.ReadAllBytes(b.FullName)));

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
