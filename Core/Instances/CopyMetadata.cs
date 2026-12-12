using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using log4net;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

using CKAN.Extensions;

namespace CKAN.Instances
{
    /// <summary>
    /// CWAN fork: what the client knows about a modded copy, in &lt;copy&gt;/CWAN/instance.json.
    /// ModdingToolkit reads the id from this file to give the copy its own save folder,
    /// so the "id" property name and its GUID format must not change.
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public sealed class CopyMetadata
    {
        public const string FileName = "instance.json";

        /// <summary>Stable key of the copy, used for its save folder. Survives renames.</summary>
        [JsonProperty("id")]
        public Guid Id { get; set; } = Guid.NewGuid();

        /// <summary>Folder of the source the copy was made from</summary>
        [JsonProperty("sourcePath")]
        public string? SourcePath { get; set; }

        [JsonProperty("sourceKind")]
        [JsonConverter(typeof(StringEnumConverter))]
        public GameSourceKind SourceKind { get; set; }

        /// <summary>Game version of the files in the copy, e.g. "1.2.0.0"</summary>
        [JsonProperty("version")]
        public string? Version { get; set; }

        /// <summary>Build hash of the files in the copy, e.g. "e212af2372d"</summary>
        [JsonProperty("buildHash")]
        public string? BuildHash { get; set; }

        /// <summary>Steam depot manifest of the files in the copy, when known</summary>
        [JsonProperty("steamManifest")]
        public string? SteamManifest { get; set; }

        [JsonProperty("createdUtc")]
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// True until the client has installed the required mod (ModdingToolkit) into the copy
        /// </summary>
        [JsonProperty("pendingToolkitInstall")]
        public bool PendingToolkitInstall { get; set; }

        /// <summary>
        /// CWAN fork (D35): the desktop and menu shortcuts CWAN made for this copy,
        /// removed again when the copy is forgotten
        /// </summary>
        [JsonProperty("shortcuts", NullValueHandling = NullValueHandling.Ignore)]
        public List<string>? Shortcuts { get; set; }

        public static string PathIn(string gameDir)
            => Path.Combine(gameDir, GameInstance.CkanDirName, FileName);

        /// <summary>The copy's metadata, or null if the folder isn't a CWAN copy</summary>
        public static CopyMetadata? Load(string gameDir)
        {
            var path = PathIn(gameDir);
            if (!File.Exists(path))
            {
                return null;
            }
            try
            {
                return JsonConvert.DeserializeObject<CopyMetadata>(File.ReadAllText(path));
            }
            catch (Exception exc)
            {
                log.Warn($"Could not read {path}", exc);
                return null;
            }
        }

        public void Save(string gameDir)
        {
            var path = PathIn(gameDir);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            JsonConvert.SerializeObject(this, Formatting.Indented)
                       .WriteThroughTo(path);
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(CopyMetadata));
    }

    /// <summary>
    /// CWAN fork: the stock game files a copy holds, in &lt;copy&gt;/CWAN/game-files.json.
    /// Upgrade and rollback move exactly these files, so mods and client data stay put.
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public sealed class GameFileList
    {
        public const string FileName = "game-files.json";

        [JsonProperty("directories")]
        public List<string> Directories { get; set; } = new List<string>();

        [JsonProperty("files")]
        public List<GameFileEntry> Files { get; set; } = new List<GameFileEntry>();

        public long TotalBytes => Files.Sum(f => f.Size);

        public static string PathIn(string gameDir)
            => Path.Combine(gameDir, GameInstance.CkanDirName, FileName);

        public static GameFileList? Load(string gameDir)
        {
            var path = PathIn(gameDir);
            return File.Exists(path)
                       ? JsonConvert.DeserializeObject<GameFileList>(File.ReadAllText(path))
                       : null;
        }

        public void Save(string gameDir)
            => SaveFile(PathIn(gameDir));

        public void SaveFile(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            JsonConvert.SerializeObject(this, Formatting.Indented)
                       .WriteThroughTo(path);
        }
    }

    [JsonObject(MemberSerialization.OptIn)]
    public sealed class GameFileEntry
    {
        [JsonConstructor]
        public GameFileEntry(string path, long size)
        {
            Path = path;
            Size = size;
        }

        /// <summary>Relative path with forward slashes</summary>
        [JsonProperty("path")]
        public string Path { get; }

        [JsonProperty("size")]
        public long Size { get; }
    }
}
