using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Diagnostics.CodeAnalysis;

using log4net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using CKAN.IO;
using CKAN.DLC;
using CKAN.Games.WobblyLife.DLC;
using CKAN.Versioning;
using CKAN.Extensions;

namespace CKAN.Games.WobblyLife
{
    /// <summary>
    /// Wobbly Life by RubberBandGames (Steam app 1211020).
    /// A Windows-only Unity game using the Mono backend, modded with BepInEx 5.
    /// </summary>
    public class WobblyLife : IGame
    {
        public string ShortName => "WobblyLife";

        // Steam Early Access release; 1.0 followed on 2025-09-18
        public DateTime FirstReleaseDate => new DateTime(2020, 7, 8);

        public bool GameInFolder(DirectoryInfo where)
            => InstanceAnchorFiles.Any(f => File.Exists(Path.Combine(where.FullName, f)))
                && Directory.Exists(Path.Combine(where.FullName, DataDir));

        /// <summary>
        /// There is no macOS build
        /// </summary>
        public DirectoryInfo? MacPath() => null;

        public string PrimaryModDirectoryRelative => "BepInEx/plugins";
        public string[] AlternateModDirectoriesRelative => new string[] { "BepInEx/patchers" };

        public string PrimaryModDirectory(GameInstance inst)
            => CKANPathUtils.NormalizePath(
                Path.Combine(inst.GameDir, PrimaryModDirectoryRelative));

        public string[] StockFolders => new string[]
        {
            DataDir,
            EosDataDir,
            "MonoBleedingEdge",
            "SharedAssets",
            "Mod Tools",
        };

        public string[] LeaveEmptyInClones => new string[]
        {
            $"{GameInstance.CkanDirName}/history",
            $"{GameInstance.CkanDirName}/downloads",
        };

        public string[] ReservedPaths => Array.Empty<string>();

        public string[] CreateableInstallTos => Array.Empty<string>();

        // BepInEx itself installs to GameRoot and needs BepInEx/core created.
        // BepInEx/config is deliberately not an install target:
        // BepInEx writes config files there, and users edit them.
        public string[] CreateableDirs => new string[]
        {
            "BepInEx",
            "BepInEx/plugins",
            "BepInEx/patchers",
        };

        public string[] AutoRemovableDirs => Array.Empty<string>();

        /// <summary>
        /// Checks the path against a list of reserved game directories
        /// </summary>
        /// <param name="inst">Game instance we're checking</param>
        /// <param name="path">Path to check</param>
        /// <returns>True if reserved, false otherwise</returns>
        public bool IsReservedDirectory(GameInstance inst, string path)
            => path == inst.GameDir
               || path == inst.CkanDir
               || path == PrimaryModDirectory(inst);

        public bool AllowInstallationIn(string name, [NotNullWhen(true)] out string? path)
            => allowedFolders.TryGetValue(name, out path);

        public void RebuildSubdirectories(string absGameRoot)
        {
            // Only the data folder, which a real install always has,
            // so a vanilla game folder isn't changed.
            // Fake instances need it to pass GameInFolder.
            var dataPath = Path.Combine(absGameRoot, DataDir);
            if (!Directory.Exists(dataPath))
            {
                Directory.CreateDirectory(dataPath);
            }
        }

        /// <summary>
        /// One command line per edition present in the folder, in the order Steam offers them,
        /// plus the Steam URL, which shows Steam's own edition picker
        /// </summary>
        public string[] DefaultCommandLines(SteamLibrary steamLib, DirectoryInfo path)
        {
            var exes = Editions.Select(ed => ed.Exe)
                               .Where(exe => exe == InstanceAnchorFiles.First()
                                             || File.Exists(Path.Combine(path.FullName, exe)))
                               .Select(exe => string.Format(Platform.IsWindows ? "{0}" : "./{0}",
                                                            exe));
            var steamURLs = steamLib.GameAppURLs(path)
                                    .Select(url => url.ToString());
            // The game is Windows-only, so elsewhere it normally runs via Steam and Proton
            return (Platform.IsWindows ? exes.Concat(steamURLs)
                                       : steamURLs.Concat(exes))
                   .ToArray();
        }

        /// <summary>
        /// Steam's name for the edition a command line starts, for the Play menu
        /// </summary>
        /// <param name="cmdLine">A command line from the instance's list</param>
        /// <returns>"Crossplay", "Steam Workshop", or null if it names neither exe</returns>
        public static string? EditionName(string cmdLine)
            => Editions.Where(ed => cmdLine.Contains(ed.Exe))
                       .Select(ed => (string?)ed.Name)
                       .FirstOrDefault();

        /// <summary>
        /// GameInstance.PlayGame splits the command line on spaces,
        /// which cuts "Wobbly Life.exe" and "Wobbly Life_EOS.exe" in two.
        /// Put the pieces back together. PlayGame passes everything after the first
        /// piece as one argument string, so an exe name further along, as in
        /// "wine ./Wobbly Life.exe", is quoted to stay a single argument.
        /// </summary>
        public string[] AdjustCommandLine(string[] args, GameVersion? installedVersion)
        {
            static bool IsExeNameAt(string[] args, int i, string[] pieces)
                => i + pieces.Length <= args.Length
                   && (args[i] == pieces[0]
                       || args[i].EndsWith($"/{pieces[0]}")
                       || args[i].EndsWith($"\\{pieces[0]}"))
                   && pieces.Skip(1)
                            .SequenceEqual(args.Skip(i + 1)
                                               .Take(pieces.Length - 1));

            var result = new List<string>(args.Length);
            for (int i = 0; i < args.Length; ++i)
            {
                if (ExeNamePieces.FirstOrDefault(pieces => IsExeNameAt(args, i, pieces))
                    is string[] exePieces)
                {
                    var exe = string.Join(" ", args.Skip(i)
                                                   .Take(exePieces.Length));
                    result.Add(i == 0 ? exe : $"\"{exe}\"");
                    i += exePieces.Length - 1;
                }
                else
                {
                    result.Add(args[i]);
                }
            }
            return result.ToArray();
        }

        public IDlcDetector[] DlcDetectors => new IDlcDetector[]
        {
            new MonoFlavourDetector(),
            new Il2CppFlavourDetector(),
        };

        public IDictionary<string, string[]> InstallFilterPresets =>
            new Dictionary<string, string[]>();

        private static readonly Uri BuildMapUri =
            new Uri("https://raw.githubusercontent.com/Wobbly-CWAN/CWAN-meta/main/builds.json");
        private static readonly string cachedBuildMapPath =
            Path.Combine(CKANPathUtils.AppDataPath, "builds-wobbly.json");

        private List<GameVersion> versions =
            JsonConvert.DeserializeObject<List<GameVersion>>(
                File.Exists(cachedBuildMapPath)
                    ? File.ReadAllText(cachedBuildMapPath)
                    : Assembly.GetExecutingAssembly()
                              .GetManifestResourceStream("CKAN.builds-wobbly.json")
                          is Stream s
                        ? new StreamReader(s).ReadToEnd()
                        : "")
            ?? new List<GameVersion>();

        public void RefreshVersions(string? userAgent)
        {
            try
            {
                if (Net.DownloadText(BuildMapUri, userAgent) is string json)
                {
                    versions = JsonConvert.DeserializeObject<List<GameVersion>>(json) ?? versions;

                    // Save to disk if download and parse succeeds
                    new FileInfo(cachedBuildMapPath).Directory?.Create();
                    json.WriteThroughTo(cachedBuildMapPath);
                }
            }
            catch (Exception e)
            {
                log.WarnFormat("Could not retrieve latest build map from: {0}", BuildMapUri);
                log.Debug(e);
            }
        }

        public List<GameVersion> KnownVersions => versions;

        public GameVersion[] EmbeddedGameVersions
            => (Assembly.GetExecutingAssembly()
                        .GetManifestResourceStream("CKAN.builds-wobbly.json")
                is Stream s
                    ? JsonConvert.DeserializeObject<GameVersion[]>(new StreamReader(s).ReadToEnd())
                    : null)
                ?? Array.Empty<GameVersion>();

        public GameVersion[] ParseBuildsJson(JToken json)
            => json.ToObject<GameVersion[]>()
                ?? Array.Empty<GameVersion>();

        public GameVersion? DetectVersion(DirectoryInfo where)
            => VersionFromVersionTxt(Path.Combine(where.FullName, "version.txt"))
                ?? VersionFromFakeExecutable(Path.Combine(where.FullName,
                                                          InstanceAnchorFiles.First()))
                ?? LatestKnownVersion(where);

        /// <summary>
        /// Fall back to the highest known version if the folder's version can't be read.
        /// The build map is maintained by hand, so don't rely on its order.
        /// </summary>
        private GameVersion? LatestKnownVersion(DirectoryInfo where)
        {
            var latest = KnownVersions.Max();
            log.WarnFormat("Could not read the game version from {0}, assuming the latest known version {1}",
                           Path.Combine(where.FullName, "version.txt"), latest);
            return latest;
        }

        /// <summary>
        /// Parse the version.txt file in the game root,
        /// e.g. "STANDALONEWINDOWS64_1.2.0.0-e212af2372d" means 1.2.0.0.
        /// Patches often change only the fourth number, so all four are kept.
        /// </summary>
        /// <param name="path">Path to version.txt</param>
        /// <returns>The game version, or null if not found</returns>
        internal static GameVersion? VersionFromVersionTxt(string path)
            => File.Exists(path)
               && VersionTxtPattern.Match(File.ReadAllText(path).Trim())
                  is { Success: true } match
               && GameVersion.TryParse(match.Groups["version"].Value,
                                       out GameVersion? v)
                   ? v
                   : null;

        /// <summary>
        /// Fake instances have an EXE containing just the version string.
        /// The real EXE is a stock Unity player whose version info is Unity's, not the game's.
        /// </summary>
        private static GameVersion? VersionFromFakeExecutable(string exePath)
            => File.Exists(exePath)
               && new FileInfo(exePath).Length < 64
               && GameVersion.TryParse(File.ReadAllText(exePath).Trim(),
                                       out GameVersion? v)
                   ? v
                   : null;

        public GameVersion[] DefaultCompatibleVersions(GameVersion installedVersion)
            => new GameVersion[]
               {
                   new GameVersion(installedVersion.Major, installedVersion.Minor),
               };

        public string CompatibleVersionsFile => "compatible_game_versions.json";

        // The Epic Online Services variant "Wobbly Life_EOS.exe"
        // shares this folder and its BepInEx install
        public string[] InstanceAnchorFiles => new string[]
        {
            "Wobbly Life.exe",
        };

        public Uri DefaultRepositoryURL => new Uri("https://github.com/Wobbly-CWAN/CWAN-meta/archive/main.tar.gz");

        public Uri RepositoryListURL => new Uri("https://raw.githubusercontent.com/Wobbly-CWAN/CWAN-meta/main/repositories.json");

        public Uri MetadataBugtrackerURL => new Uri("https://github.com/Wobbly-CWAN/CWAN-NetKAN/issues/new");

        public Uri DiscordURL => new Uri("https://github.com/Wobbly-CWAN");

        public Uri ModSupportURL => new Uri("https://github.com/Wobbly-CWAN");

        private const string DataDir    = "Wobbly Life_Data";
        private const string EosDataDir = "Wobbly Life_EOS_Data";

        // The game's editions, named as in Steam's launch options, in Steam's order
        private static readonly (string Exe, string Name)[] Editions =
        {
            ("Wobbly Life_EOS.exe", "Crossplay"),
            ("Wobbly Life.exe",     "Steam Workshop"),
        };

        // The game's executables, split on spaces as PlayGame splits command lines
        private static readonly string[][] ExeNamePieces =
            Editions.Select(ed => ed.Exe.Split(' '))
                    .ToArray();

        // E.g. STANDALONEWINDOWS64_1.2.0.0-e212af2372d
        private static readonly Regex VersionTxtPattern = new Regex(
            @"^(?:(?<platform>\w+)_)?(?<version>\d+(?:\.\d+){1,3})(?:-(?<hash>\w+))?$",
            RegexOptions.Compiled);

        // Key: Allowed value of install_to
        // Value: Relative path
        // (PrimaryModDirectoryRelative is allowed implicitly)
        private readonly Dictionary<string, string> allowedFolders = new Dictionary<string, string>
        {
            { "BepInEx/patchers", "BepInEx/patchers" },
        };

        private static readonly ILog log = LogManager.GetLogger(typeof(WobblyLife));
    }
}
