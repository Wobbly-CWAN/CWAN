using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using log4net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using CKAN.Extensions;
using CKAN.Games.WobblyLife;
using CKAN.IO;

namespace CKAN.Instances
{
    /// <summary>CWAN fork: what a mirror knows about a game modded in place</summary>
    [JsonObject(MemberSerialization.OptIn)]
    public sealed class MirrorState
    {
        [JsonProperty("id")]
        public Guid Id { get; set; }

        [JsonProperty("gameDir")]
        public string? GameDir { get; set; }

        [JsonProperty("kind")]
        public string? Kind { get; set; }

        [JsonProperty("packageFamily")]
        public string? PackageFamily { get; set; }

        [JsonProperty("version")]
        public string? Version { get; set; }

        [JsonProperty("gameFingerprint")]
        public string? GameFingerprint { get; set; }

        [JsonProperty("name")]
        public string? Name { get; set; }

        [JsonProperty("time")]
        public DateTime Time { get; set; }

        /// <summary>
        /// The mods were removed for good: this mirror must never bring the game back
        /// into modded mode, only its id counts
        /// </summary>
        [JsonProperty("unmodded", DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool Unmodded { get; set; }

        /// <summary>The player has been told about two sets of modded worlds</summary>
        [JsonProperty("twoWorldSetsShown", DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool TwoWorldSetsShown { get; set; }
    }

    /// <summary>
    /// CWAN fork: what CWAN keeps outside the game folder about a game modded in place,
    /// because an Xbox repair may delete everything CWAN added to it. One folder per
    /// Windows user, and one file with the id for all of them.
    /// </summary>
    public sealed class InPlaceMirror
    {
        /// <param name="userRoot">This Windows user's folder</param>
        /// <param name="sharedRoot">The folder all Windows users share</param>
        public InPlaceMirror(string userRoot, string sharedRoot)
        {
            this.userRoot   = userRoot;
            this.sharedRoot = sharedRoot;
        }

        /// <summary>
        /// The real folders, or folders beside the config file when CWAN_CONFIG_FILE
        /// is set, so tests and test runs never touch the real ones
        /// </summary>
        public static InPlaceMirror Default()
            => DefaultOverride
               ?? (Environment.GetEnvironmentVariable("CWAN_CONFIG_FILE") is { Length: > 0 } config
                && Path.GetDirectoryName(Path.GetFullPath(config)) is string dir
                    ? new InPlaceMirror(dir, Path.Combine(dir, "inplace-shared"))
                    : new InPlaceMirror(CKANPathUtils.AppDataPath,
                                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                                                     "CWAN", "inplace")));

        /// <summary>For tests: what <see cref="Default"/> gives</summary>
        internal static InPlaceMirror? DefaultOverride;

        public string DirFor(Guid id)
            => Path.Combine(userRoot, "inplace", id.ToString("D"));

        /// <summary>A new folder for settings and hand added mods moved out of the game</summary>
        public string NewKeptDir(Guid id)
        {
            var stamp = Path.Combine(DirFor(id), "kept", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            var dir   = stamp;
            for (var i = 2; Directory.Exists(dir); ++i)
            {
                dir = $"{stamp}-{i}";
            }
            return dir;
        }

        /// <summary>Remember the game as it is now, from the files on disk</summary>
        public void Write(GameInstance inst)
        {
            if (CopyMetadata.LoadActive(inst.GameDir) is not CopyMetadata { InPlace: true } meta)
            {
                return;
            }
            var dir = DirFor(meta.Id);
            var registry = Path.Combine(inst.CkanDir, "registry.json");
            if (File.Exists(registry))
            {
                SafeFile.Write(Path.Combine(dir, "registry.json"), File.ReadAllText(registry));
                LoaderSwitch.OnStep("mirror registry written");
                // Always the pair: a game without mods has no record
                var record = ProtectionRecord.PathIn(inst.GameDir);
                var copy   = Path.Combine(dir, ProtectionRecord.FileName);
                if (File.Exists(record))
                {
                    SafeFile.Write(copy, File.ReadAllText(record));
                    LoaderSwitch.OnStep("mirror record written");
                }
                else if (File.Exists(copy))
                {
                    File.Delete(copy);
                    LoaderSwitch.OnStep("mirror file deleted");
                }
            }
            SafeFile.WriteJson(StatePath(meta.Id), new MirrorState()
            {
                Id                = meta.Id,
                GameDir           = inst.GameDir,
                Kind              = meta.SourceKind.ToString(),
                PackageFamily     = meta.PackageFamily,
                Version           = meta.Version,
                GameFingerprint   = meta.GameFingerprint,
                Name              = inst.Name,
                Time              = DateTime.UtcNow,
                TwoWorldSetsShown = Read(StatePath(meta.Id))?.TwoWorldSetsShown ?? false,
            });
            LoaderSwitch.OnStep("mirror state written");
        }

        /// <summary>
        /// Put back what an Xbox repair deleted or damaged of a game modded in place:
        /// instance.json, the registry and the record. Never switches the mods on. Does
        /// nothing while another CWAN has the folder, after the mods were removed for good,
        /// or with a file that merely can't be read right now.
        /// </summary>
        /// <param name="gameDir">The game's folder</param>
        /// <param name="family">Its package family</param>
        /// <returns>True if a file was written</returns>
        public bool RestoreMissing(string gameDir, string family)
        {
            try
            {
                using (new FolderLock(gameDir))
                {
                    return Restore(gameDir, family);
                }
            }
            catch (RegistryInUseKraken exc)
            {
                log.Info($"Another CWAN has {gameDir}", exc);
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not restore the files of {gameDir}", exc);
            }
            return false;
        }

        private bool Restore(string gameDir, string family)
        {
            // Removing all mods is under way: bring nothing back
            if (ChangeJournal.Read(gameDir) is { Operation: ChangeOperation.Unmod })
            {
                return false;
            }
            var (folder, meta) = CopyMetadata.Read(gameDir);
            var instanceJson   = CopyMetadata.PathIn(gameDir);
            if (folder is FolderState.Unmodded or FolderState.Copy)
            {
                return false;
            }
            if (folder == FolderState.Damaged)
            {
                // Throws if the file can't be read, which may pass
                File.ReadAllText(instanceJson);
            }
            // Which id wins: instance.json, the shared one, this user's mirror
            var id = meta?.Id ?? ReadSharedId(family) ?? Find(gameDir, family)?.Id;
            if (id is not Guid guid)
            {
                return false;
            }
            var state = Read(StatePath(guid));
            if (state is { Unmodded: true })
            {
                return false;
            }
            var wrote = false;
            var kept  = Path.Combine(DirFor(guid), "registry.json");
            var mirrorsMods = state != null && HasRegistry(guid);
            if (meta == null)
            {
                // A missing one says nothing: only the mirror tells that the game was modded
                if (folder == FolderState.Missing && !mirrorsMods)
                {
                    return false;
                }
                if (folder == FolderState.Damaged)
                {
                    SetAside(instanceJson);
                }
                meta = new CopyMetadata()
                {
                    Id              = guid,
                    InPlace         = true,
                    SourceKind      = GameSourceKind.Xbox,
                    PackageFamily   = family,
                    Version         = state?.Version
                                      ?? WobblyLife.VersionFromXboxConfig(gameDir)?.ToString(),
                    GameFingerprint = state?.GameFingerprint ?? InPlaceModding.Fingerprint(gameDir),
                };
                meta.Save(gameDir);
                LoaderSwitch.OnStep("instance.json restored");
                wrote = true;
            }
            // While the first install is pending, another user's mirror may be old
            if (!mirrorsMods || meta.PendingToolkitInstall)
            {
                return wrote;
            }
            var ckanDir  = Path.Combine(gameDir, GameInstance.CkanDirName);
            var registry = Path.Combine(ckanDir, "registry.json");
            var restored = false;
            if (!File.Exists(registry) || !IsJson(File.ReadAllText(registry)))
            {
                if (File.Exists(registry))
                {
                    SetAside(registry);
                }
                SafeFile.Write(registry, File.ReadAllText(kept));
                LoaderSwitch.OnStep("registry restored");
                restored = true;
            }
            var record     = ProtectionRecord.PathIn(gameDir);
            var keptRecord = Path.Combine(DirFor(guid), ProtectionRecord.FileName);
            if (!File.Exists(record) && File.Exists(keptRecord)
                && (restored || File.ReadAllText(registry) == File.ReadAllText(kept)))
            {
                SafeFile.Write(record, File.ReadAllText(keptRecord));
                LoaderSwitch.OnStep("record restored");
                return true;
            }
            return wrote || restored;
        }

        /// <summary>Keep a damaged file under another name, someone may want to look</summary>
        internal static void SetAside(string path)
        {
            var name = $"{path}_CORRUPTED_{DateTime.Now:yyyyMMddHHmmss}";
            var to   = name;
            for (var i = 2; File.Exists(to); ++i)
            {
                to = $"{name}-{i}";
            }
            File.Move(path, to);
            LoaderSwitch.OnStep("damaged file set aside");
        }

        /// <summary>A truncated registry isn't one</summary>
        private static bool IsJson(string text)
        {
            try
            {
                return JToken.Parse(text) is JObject;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        /// <summary>Whether the registry and the record here are those of the game</summary>
        public bool UpToDate(GameInstance inst)
        {
            if (CopyMetadata.LoadActive(inst.GameDir) is not CopyMetadata meta)
            {
                return true;
            }
            var dir = DirFor(meta.Id);
            string? read(string path) => File.Exists(path) ? File.ReadAllText(path) : null;
            return read(Path.Combine(dir, "registry.json")) is string mine
                   && mine == read(Path.Combine(inst.CkanDir, "registry.json"))
                   && read(Path.Combine(dir, ProtectionRecord.FileName))
                      == read(ProtectionRecord.PathIn(inst.GameDir));
        }

        /// <summary>
        /// Remember where a game modded in place is, for a user who hasn't changed its mods
        /// yet, or after the game moved. Without this a missing folder looks like any other.
        /// </summary>
        public void Remember(string gameDir, CopyMetadata meta, string family)
        {
            var old = Read(StatePath(meta.Id));
            if (old is { Unmodded: false, GameDir: string known }
                && known.Equals(gameDir, Platform.PathComparison))
            {
                return;
            }
            var state = old ?? new MirrorState()
            {
                Id              = meta.Id,
                Kind            = meta.SourceKind.ToString(),
                Version         = meta.Version,
                GameFingerprint = meta.GameFingerprint,
            };
            state.GameDir       = gameDir;
            state.PackageFamily = family;
            state.Unmodded      = false;
            state.Time          = DateTime.UtcNow;
            SafeFile.WriteJson(StatePath(meta.Id), state);
            LoaderSwitch.OnStep("mirror state written");
        }

        /// <summary>Whether this user's mirror says that the game has mods</summary>
        public bool SaysModded(Guid id)
            => Read(StatePath(id)) is { Unmodded: false };

        /// <summary>
        /// Whether anybody on this computer ever modded an Xbox game, as far as this user can see
        /// </summary>
        public bool KnowsAnyGame()
            => States().Any()
               || Utilities.DefaultIfThrows(() => Directory.Exists(sharedRoot)
                                                      ? Directory.GetFiles(sharedRoot, "*.id")
                                                      : null)
                  is { Length: > 0 };

        /// <summary>The games of this package family, newest first</summary>
        public IReadOnlyList<MirrorState> FamilyStates(string family)
            => States().Where(s => s.PackageFamily == family)
                       .OrderByDescending(s => s.Time)
                       .ToArray();

        /// <summary>The newest one of the package family, else of the folder</summary>
        public MirrorState? Find(string gameDir, string family)
            => FamilyStates(family).FirstOrDefault()
               ?? ForFolder(gameDir);

        /// <summary>The newest one of this folder, or null</summary>
        public MirrorState? ForFolder(string gameDir)
            => States().Where(s => s.GameDir != null
                                   && s.GameDir.Equals(gameDir, Platform.PathComparison))
                       .OrderByDescending(s => s.Time)
                       .FirstOrDefault();

        /// <summary>Whether there is a registry here that can be restored</summary>
        public bool HasRegistry(Guid id)
        {
            var path = Path.Combine(DirFor(id), "registry.json");
            // A damaged copy would be restored over and over
            return File.Exists(path)
                   && Utilities.DefaultIfThrows(() => File.ReadAllText(path)) is string text
                   && IsJson(text);
        }

        /// <summary>Drop the registry and record, so removed mods can't come back</summary>
        public void Forget(Guid id)
        {
            if (Read(StatePath(id)) is { Unmodded: false } state)
            {
                state.Unmodded = true;
                SafeFile.WriteJson(StatePath(id), state);
                LoaderSwitch.OnStep("mirror state written");
            }
            foreach (var name in new string[] { "registry.json", ProtectionRecord.FileName })
            {
                var path = Path.Combine(DirFor(id), name);
                if (File.Exists(path))
                {
                    File.Delete(path);
                    LoaderSwitch.OnStep("mirror file deleted");
                }
            }
        }

        public void DeleteState(Guid id)
        {
            File.Delete(StatePath(id));
        }

        /// <returns>True the first time it's called for this id</returns>
        public bool RememberTwoWorldSets(Guid id, string family, string gameDir)
        {
            var state = Read(StatePath(id)) ?? new MirrorState()
            {
                Id            = id,
                PackageFamily = family,
                GameDir       = gameDir,
                Time          = DateTime.UtcNow,
            };
            if (state.TwoWorldSetsShown)
            {
                return false;
            }
            state.TwoWorldSetsShown = true;
            SafeFile.WriteJson(StatePath(id), state);
            LoaderSwitch.OnStep("mirror state written");
            return true;
        }

        /// <summary>The id all Windows users use for this game, or null</summary>
        public Guid? ReadSharedId(string family)
        {
            var path = SharedIdPath(family);
            try
            {
                return File.Exists(path) && Guid.TryParse(File.ReadAllText(path).Trim(), out Guid id)
                           ? id
                           : null;
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not read {path}", exc);
                return null;
            }
        }

        /// <summary>Written once, never changed. If it can't be written, go on.</summary>
        public void WriteSharedId(string family, Guid id)
        {
            var path = SharedIdPath(family);
            try
            {
                if (File.Exists(path))
                {
                    return;
                }
                Directory.CreateDirectory(sharedRoot);
                var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
                id.ToString("D").WriteThroughTo(tmp);
                try
                {
                    // Fails if another user was faster
                    File.Move(tmp, path);
                    LoaderSwitch.OnStep("shared id written");
                }
                finally
                {
                    File.Delete(tmp);
                }
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not write {path}", exc);
            }
        }

        private IEnumerable<MirrorState> States()
        {
            var root = Path.Combine(userRoot, "inplace");
            try
            {
                return Directory.Exists(root)
                           ? Directory.GetDirectories(root)
                                      .Select(d => Read(Path.Combine(d, "state.json")))
                                      .OfType<MirrorState>()
                                      .ToArray()
                           : Enumerable.Empty<MirrorState>();
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not look in {root}", exc);
                return Enumerable.Empty<MirrorState>();
            }
        }

        private static MirrorState? Read(string path)
        {
            try
            {
                return File.Exists(path)
                           ? JsonConvert.DeserializeObject<MirrorState>(File.ReadAllText(path))
                           : null;
            }
            catch (Exception exc)
            {
                log.Warn($"Could not read {path}", exc);
                return null;
            }
        }

        private string StatePath(Guid id)
            => Path.Combine(DirFor(id), "state.json");

        private string SharedIdPath(string family)
            => Path.Combine(sharedRoot, $"{family}.id");

        private readonly string userRoot;
        private readonly string sharedRoot;

        private static readonly ILog log = LogManager.GetLogger(typeof(InPlaceMirror));
    }
}
