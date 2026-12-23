using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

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
            if (File.Exists(path))
            {
                // Permissions that can't be merged are no reason to fail
                File.Replace(tmp, path, null, true);
            }
            else
            {
                File.Move(tmp, path);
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

        /// <summary>Make sure the file's contents are on the disk</summary>
        public static void FlushToDisk(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read))
            {
                stream.Flush(true);
            }
        }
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
