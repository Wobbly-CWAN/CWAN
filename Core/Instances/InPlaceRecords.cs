using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

using log4net;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

using CKAN.Extensions;

namespace CKAN.Instances
{
    /// <summary>
    /// CWAN fork: writing and reading the small files that have to survive a power cut
    /// </summary>
    internal static class SafeFile
    {
        /// <summary>Never truncate the old file first, a power cut could leave it empty</summary>
        public static void Write(string path, string contents)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            contents.WriteThroughTo(tmp);
            Swap(tmp, path);
        }

        /// <summary>The same for bytes, without a byte order mark</summary>
        public static void Write(string path, byte[] contents)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None,
                                               4096, FileOptions.WriteThrough))
            {
                stream.Write(contents, 0, contents.Length);
                stream.Flush(true);
            }
            Swap(tmp, path);
        }

        /// <summary>Antivirus programs open new files for a moment, so try three times</summary>
        private static void Swap(string tmp, string path)
        {
            for (var attempt = 1; ; ++attempt)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        // Permissions that can't be merged are no reason to fail
                        File.Replace(tmp, path, null, true);
                    }
                    else
                    {
                        File.Move(tmp, path);
                    }
                    return;
                }
                catch (Exception exc) when (attempt < 3
                                            && exc is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(TimeSpan.FromMilliseconds(200));
                }
            }
        }

        public static void WriteJson(string path, object contents)
            => Write(path, JsonConvert.SerializeObject(contents, Formatting.Indented));

        public static string Sha256(string path)
        {
            using (var sha    = SHA256.Create())
            using (var stream = File.OpenRead(path))
            {
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            }
        }

        /// <summary>Windows refuses to delete a read-only file</summary>
        public static void Delete(string path)
        {
            ClearReadOnly(path);
            File.Delete(path);
        }

        private static void ClearReadOnly(string path)
        {
            // Not for a link: that would change the file it leads to
            if (new FileInfo(path) is { Exists: true, IsReadOnly: true } file
                && !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                file.IsReadOnly = false;
            }
        }

        /// <summary>Make sure the file's contents are on the disk</summary>
        public static void FlushToDisk(string path)
        {
            ClearReadOnly(path);
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read))
            {
                stream.Flush(true);
            }
        }
    }

    /// <summary>
    /// CWAN fork: the registry's lock for a folder whose registry can't be opened (yet),
    /// so two CWANs never change one game at the same time
    /// </summary>
    internal sealed class FolderLock : IDisposable
    {
        /// <exception cref="RegistryInUseKraken">Another CWAN has the folder</exception>
        public FolderLock(string gameDir)
        {
            var ckanDir = Path.Combine(gameDir, GameInstance.CkanDirName);
            // This process has it already
            if (RegistryManager.HasLock(ckanDir))
            {
                return;
            }
            var path = Path.Combine(ckanDir, "registry.locked");
            if (!Directory.Exists(ckanDir))
            {
                Directory.CreateDirectory(ckanDir);
                created = ckanDir;
            }
            try
            {
                DeleteStale(path);
                stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                                        512, FileOptions.DeleteOnClose);
                var pid = System.Text.Encoding.ASCII.GetBytes(Process.GetCurrentProcess().Id.ToString());
                stream.Write(pid, 0, pid.Length);
                stream.Flush();
            }
            catch (IOException)
            {
                Dispose();
                throw new RegistryInUseKraken(path);
            }
        }

        public void Dispose()
        {
            stream?.Dispose();
            stream = null;
            if (created != null && Directory.Exists(created)
                && !Directory.EnumerateFileSystemEntries(created).Any())
            {
                Directory.Delete(created);
            }
        }

        private static void DeleteStale(string path)
        {
            if (File.Exists(path) && int.TryParse(File.ReadAllText(path), out int pid))
            {
                try
                {
                    Process.GetProcessById(pid).Dispose();
                }
                catch (ArgumentException)
                {
                    File.Delete(path);
                }
            }
        }

        private readonly string?     created;
        private          FileStream? stream;
    }

    public enum ChangeOperation
    {
        Change,
        Unmod,
    }

    /// <summary>
    /// CWAN fork: the journal of a change to a game modded in place, in CWAN/change.json.
    /// It exists only while a change or a recovery is unfinished.
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ChangeJournal
    {
        public const string FileName = "change.json";

        [JsonProperty("operation")]
        [JsonConverter(typeof(StringEnumConverter))]
        public ChangeOperation Operation { get; set; }

        [JsonProperty("startedUtc")]
        public DateTime StartedUtc { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// Files below BepInEx/plugins and BepInEx/patchers that the registry didn't own
        /// before the change, or null if that isn't known
        /// </summary>
        [JsonProperty("handAdded", NullValueHandling = NullValueHandling.Ignore)]
        public List<string>? HandAdded { get; set; }

        /// <summary>
        /// The loader's settings file wasn't changed by the player before the change, so a
        /// different one after a crash is a loader's own
        /// </summary>
        [JsonProperty("settingsUnchanged", DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool SettingsUnchanged { get; set; }

        [JsonProperty("attempts")]
        public int Attempts { get; set; }

        [JsonProperty("lastProblem", NullValueHandling = NullValueHandling.Ignore)]
        public Problem? LastProblem { get; set; }

        [JsonProperty("registryLost", DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool RegistryLost { get; set; }

        public static string PathIn(string gameDir)
            => Path.Combine(gameDir, GameInstance.CkanDirName, FileName);

        /// <summary>
        /// The journal, or null if there is none. One that can't be read counts as an
        /// unfinished change without a list of the hand added files.
        /// </summary>
        public static ChangeJournal? Read(string gameDir)
        {
            var path = PathIn(gameDir);
            if (!File.Exists(path))
            {
                return null;
            }
            try
            {
                if (JsonConvert.DeserializeObject<ChangeJournal>(File.ReadAllText(path))
                    is ChangeJournal journal)
                {
                    return journal;
                }
            }
            catch (Exception exc)
            {
                log.Warn($"Could not read {path}", exc);
            }
            return new ChangeJournal() { Operation = ChangeOperation.Change };
        }

        public void Save(string gameDir)
        {
            SafeFile.WriteJson(PathIn(gameDir), this);
            LoaderSwitch.OnStep("journal written");
        }

        public static void Delete(string gameDir)
        {
            var path = PathIn(gameDir);
            if (File.Exists(path))
            {
                File.Delete(path);
                LoaderSwitch.OnStep("journal deleted");
            }
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(ChangeJournal));
    }

    /// <summary>
    /// CWAN fork: what the installed modules' files looked like after the last completed
    /// change, in CWAN/protection.json
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ProtectionRecord
    {
        public const string FileName = "protection.json";

        [JsonProperty("gameDir")]
        public string GameDir { get; set; } = "";

        /// <summary>The toolkit and the loader: what keeps the Xbox worlds safe</summary>
        [JsonProperty("protection")]
        public List<RecordedModule> Protection { get; set; } = new List<RecordedModule>();

        /// <summary>Every other module; only recovery reads these</summary>
        [JsonProperty("mods")]
        public List<RecordedModule> Mods { get; set; } = new List<RecordedModule>();

        public RecordedModule? Find(string identifier)
            => Protection.Concat(Mods).FirstOrDefault(m => m.Identifier == identifier);

        public static string PathIn(string gameDir)
            => Path.Combine(gameDir, GameInstance.CkanDirName, FileName);

        /// <summary>The record, or null if there is none or it can't be read</summary>
        public static ProtectionRecord? Read(string gameDir)
        {
            var path = PathIn(gameDir);
            try
            {
                return File.Exists(path)
                           ? JsonConvert.DeserializeObject<ProtectionRecord>(File.ReadAllText(path))
                           : null;
            }
            catch (Exception exc)
            {
                log.Warn($"Could not read {path}", exc);
                return null;
            }
        }

        public void Save(string gameDir)
        {
            SafeFile.WriteJson(PathIn(gameDir), this);
            LoaderSwitch.OnStep("record written");
        }

        public static void Delete(string gameDir)
        {
            var path = PathIn(gameDir);
            if (File.Exists(path))
            {
                File.Delete(path);
                LoaderSwitch.OnStep("record deleted");
            }
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(ProtectionRecord));
    }

    [JsonObject(MemberSerialization.OptIn)]
    public sealed class RecordedModule
    {
        [JsonProperty("identifier")]
        public string Identifier { get; set; } = "";

        [JsonProperty("version")]
        public string Version { get; set; } = "";

        [JsonProperty("installTime")]
        public DateTime InstallTime { get; set; }

        [JsonProperty("files")]
        public List<RecordedFile> Files { get; set; } = new List<RecordedFile>();

        /// <summary>Whether this entry is of the installation that's there now</summary>
        public bool Matches(InstalledModule module)
            => Version == module.Module.version.ToString()
               && InstallTime.ToUniversalTime() == module.InstallTime.ToUniversalTime();
    }

    [JsonObject(MemberSerialization.OptIn)]
    public sealed class RecordedFile
    {
        /// <summary>Relative path with forward slashes</summary>
        [JsonProperty("path")]
        public string Path { get; set; } = "";

        [JsonProperty("size")]
        public long Size { get; set; }

        [JsonProperty("sha256")]
        public string Sha256 { get; set; } = "";
    }
}
