using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Linq;

using log4net;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;

using CKAN.Extensions;
using CKAN.Games.WobblyLife;

namespace CKAN.Instances
{
    /// <summary>CWAN fork: what a folder's instance.json says it is</summary>
    public enum FolderState
    {
        /// <summary>No instance.json</summary>
        Missing,

        /// <summary>The file is empty, isn't JSON, can't be read or has no GUID id</summary>
        Damaged,

        /// <summary>A game that was modded in place and has its mods removed again</summary>
        Unmodded,

        /// <summary>A game modded in its own folder</summary>
        InPlace,

        /// <summary>A modded copy</summary>
        Copy,
    }

    /// <summary>
    /// CWAN fork: what the client knows about a modded game (a copy, or a game modded
    /// in its own folder), in &lt;game&gt;/CWAN/instance.json.
    /// ModdingToolkit reads the id from this file to give it its own save folder,
    /// so the "id" property name and its GUID format must not change.
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public sealed class CopyMetadata
    {
        public const string FileName = "instance.json";

        /// <summary>
        /// Stable key of the copy, used for its save folder. Survives renames.
        /// Must stay the first "id" in the file: ModdingToolkit takes the first one it finds,
        /// so no object in this file may have another key of that name.
        /// </summary>
        [JsonProperty("id", Order = -2)]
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

        /// <summary>True for a game modded in its own folder instead of a copy</summary>
        [JsonProperty("inPlace", DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool InPlace { get; set; }

        /// <summary>True once the mods were removed from a game modded in place</summary>
        [JsonProperty("unmodded", DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool Unmodded { get; set; }

        /// <summary>Windows package family of an Xbox game</summary>
        [JsonProperty("packageFamily", NullValueHandling = NullValueHandling.Ignore)]
        public string? PackageFamily { get; set; }

        /// <summary>"version|size of GameAssembly.dll|size of global-metadata.dat"</summary>
        [JsonProperty("gameFingerprint", NullValueHandling = NullValueHandling.Ignore)]
        public string? GameFingerprint { get; set; }

        public static string PathIn(string gameDir)
            => Path.Combine(gameDir, GameInstance.CkanDirName, FileName);

        /// <summary>What the folder's instance.json says, with its contents if readable</summary>
        public static (FolderState State, CopyMetadata? Meta) Read(string gameDir)
        {
            var path = PathIn(gameDir);
            if (!File.Exists(path))
            {
                return (FolderState.Missing, null);
            }
            try
            {
                var text = File.ReadAllText(path);
                // Check the file itself: the C# default would invent a missing id.
                // It has to be an id that ModdingToolkit finds too, or the game won't start.
                if (JObject.Parse(text)["id"] is JValue { Value: string }
                    && JsonConvert.DeserializeObject<CopyMetadata>(text) is CopyMetadata meta
                    && toolkitId.Match(text) is { Success: true } match
                    && Guid.Parse(match.Groups["id"].Value) == meta.Id)
                {
                    return (meta.Unmodded ? FolderState.Unmodded
                            : meta.InPlace ? FolderState.InPlace
                            : FolderState.Copy,
                            meta);
                }
                log.WarnFormat("{0} has no valid id", path);
            }
            catch (Exception exc)
            {
                log.Warn($"Could not read {path}", exc);
            }
            return (FolderState.Damaged, null);
        }

        /// <summary>
        /// The metadata whatever the state, or null if there is none or it's damaged.
        /// Most callers want <see cref="LoadActive"/>.
        /// </summary>
        public static CopyMetadata? Load(string gameDir)
            => Read(gameDir).Meta;

        /// <summary>The metadata of a folder that has mods now: a copy, or a game modded in place</summary>
        public static CopyMetadata? LoadActive(string gameDir)
            => Read(gameDir) is (FolderState.InPlace or FolderState.Copy, CopyMetadata meta)
                   ? meta
                   : null;

        /// <summary>instance.json is damaged in the folder of an Xbox game</summary>
        public static bool DamagedInXboxFolder(string gameDir)
            => Read(gameDir).State == FolderState.Damaged
               && WobblyLife.MayBeXbox(gameDir);

        /// <summary>
        /// The folder is a game modded in place, going by its files: whether it is the game
        /// itself or a hand copy of one, its files are left to the client's in-place code
        /// </summary>
        public static bool IsInPlaceGame(string gameDir)
            => LoadActive(gameDir) is { InPlace: true }
               || DamagedInXboxFolder(gameDir);

        public void Save(string gameDir)
        {
            var path = PathIn(gameDir);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Never truncate the old file first, a power cut could leave it empty
            var tmp = path + ".tmp";
            JsonConvert.SerializeObject(this, Formatting.Indented)
                       .WriteThroughTo(tmp);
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

        /// <summary>ModdingToolkit's own pattern (SaveIsolation.cs): the first match counts</summary>
        private static readonly Regex toolkitId =
            new Regex("\"id\"\\s*:\\s*\"(?<id>[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12})\"");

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
