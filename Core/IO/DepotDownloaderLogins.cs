using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using log4net;
using Newtonsoft.Json;

using CKAN.Extensions;

namespace CKAN.IO
{
    /// <summary>
    /// CWAN fork (D32): DepotDownloader 3.4.0 saves the Steam refresh token from every QR login,
    /// with or without -remember-password (Steam3Session.cs, after PollingWaitForResultAsync),
    /// in .NET isolated storage:
    /// &lt;LocalApplicationData&gt;/IsolatedStorage/&lt;x&gt;/&lt;y&gt;/Url.&lt;hash of the exe's path&gt;/AssemFiles/account.config.
    /// That token logs in to the player's Steam account without a scan, so CWAN deletes it
    /// after each run. The files that were there before a run are recorded first, so a
    /// DepotDownloader login the player keeps for their own use is left alone.
    /// </summary>
    public static class DepotDownloaderLogins
    {
        public const string FileName = "account.config";

        /// <summary>Where DepotDownloader's isolated storage lives for this user</summary>
        public static string DefaultRoot
            => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "IsolatedStorage");

        /// <summary>The record of the files before a run, kept next to the tool</summary>
        public static string PendingFile(string toolDir)
            => Path.Combine(toolDir, "logins-before-run.json");

        /// <summary>
        /// Record the login files there are now, before DepotDownloader runs
        /// </summary>
        public static void Snapshot(string root, string pendingFile)
        {
            var before = Find(root).Select(f => new Entry(f))
                                   .ToList();
            new FileInfo(pendingFile).Directory?.Create();
            JsonConvert.SerializeObject(before, Formatting.Indented)
                       .WriteThroughTo(pendingFile);
        }

        /// <summary>
        /// Delete the login files that appeared or changed since Snapshot, then the record.
        /// Without a record (no run was interrupted) nothing is deleted.
        /// </summary>
        /// <returns>The files deleted</returns>
        public static IReadOnlyList<string> Clean(string root, string pendingFile)
        {
            if (!File.Exists(pendingFile))
            {
                return Array.Empty<string>();
            }
            List<Entry>? before = null;
            try
            {
                before = JsonConvert.DeserializeObject<List<Entry>>(File.ReadAllText(pendingFile));
            }
            catch (JsonException exc)
            {
                // Unreadable record: treat every login file as new rather than keep a token
                log.Warn($"Can't read {pendingFile}", exc);
            }
            var kept = (before ?? new List<Entry>()).ToDictionary(e => e.Path, Platform.PathComparer);
            var removed = new List<string>();
            foreach (var path in Find(root))
            {
                if (kept.TryGetValue(path, out Entry? old) && old.Same(new Entry(path)))
                {
                    continue;
                }
                try
                {
                    File.Delete(path);
                    removed.Add(path);
                    log.InfoFormat("Deleted the Steam login DepotDownloader saved in {0}", path);
                }
                catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
                {
                    log.Warn($"Can't delete the Steam login DepotDownloader saved in {path}", exc);
                }
            }
            // Keep the record if a file couldn't be deleted, so the next start tries again
            if (Find(root).All(p => kept.TryGetValue(p, out Entry? old) && old.Same(new Entry(p))))
            {
                File.Delete(pendingFile);
            }
            return removed;
        }

        /// <summary>
        /// At start-up: finish the cleanup of a run that was interrupted, e.g. by a crash
        /// during the download (the token is saved at login, long before the download ends)
        /// </summary>
        public static void FinishInterrupted(string toolDir)
        {
            try
            {
                var pending = PendingFile(toolDir);
                if (File.Exists(pending))
                {
                    Clean(DefaultRoot, pending);
                }
            }
            catch (Exception exc)
            {
                log.Warn("Can't finish removing DepotDownloader's saved Steam login", exc);
            }
        }

        /// <summary>
        /// Every account.config in an AssemFiles folder under root. Folders that can't be read are skipped.
        /// </summary>
        public static IEnumerable<string> Find(string root)
        {
            var dirs = new Stack<string>();
            if (Directory.Exists(root))
            {
                dirs.Push(root);
            }
            while (dirs.Count > 0)
            {
                var dir = dirs.Pop();
                string[] subdirs;
                string[] files;
                try
                {
                    subdirs = Directory.GetDirectories(dir);
                    files   = Path.GetFileName(dir) == "AssemFiles"
                                  ? Directory.GetFiles(dir, FileName)
                                  : Array.Empty<string>();
                }
                catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
                {
                    continue;
                }
                foreach (var f in files)
                {
                    yield return f;
                }
                foreach (var d in subdirs)
                {
                    dirs.Push(d);
                }
            }
        }

        private sealed class Entry
        {
            [JsonConstructor]
            public Entry() { }

            public Entry(string path)
            {
                var fi = new FileInfo(path);
                Path   = path;
                Length = fi.Exists ? fi.Length : -1;
                Ticks  = fi.Exists ? fi.LastWriteTimeUtc.Ticks : 0;
            }

            public bool Same(Entry other)
                => Length == other.Length && Ticks == other.Ticks;

            [JsonProperty("path")]
            public string Path { get; set; } = "";

            [JsonProperty("length")]
            public long Length { get; set; }

            [JsonProperty("ticks")]
            public long Ticks { get; set; }
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(DepotDownloaderLogins));
    }
}
