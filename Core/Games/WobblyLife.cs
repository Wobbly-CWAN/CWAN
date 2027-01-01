using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

using log4net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using CKAN.IO;
using CKAN.DLC;
using CKAN.Games.WobblyLife.DLC;
using CKAN.Instances;
using CKAN.Versioning;
using CKAN.Extensions;

namespace CKAN.Games.WobblyLife
{
    /// <summary>
    /// Wobbly Life by RubberBandGames (Steam app 1211020).
    /// A Windows-only Unity game. Steam ships a Mono build, modded with BepInEx 5,
    /// and the Xbox app an IL2CPP build, modded with BepInEx 6.
    /// </summary>
    public class WobblyLife : ICopyBasedGame, IModMediaGame, IDelistingGame
    {
        public string ShortName => "WobblyLife";

        /// <summary>Where WobblyScript loads script packs from</summary>
        public const string ScriptsDir = GameInstance.CkanDirName + "/scripts";

        /// <summary>Where players and authors write packs; never an install target</summary>
        private const string ScriptsDevDir = GameInstance.CkanDirName + "/scripts-dev";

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
            ScriptsDir,
            // The .NET runtime in the IL2CPP loader's zip
            "dotnet",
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
               || path == PrimaryModDirectory(inst)
               // Packs the player made live there, never offer the folder for deletion
               || new string[] { ScriptsDir, ScriptsDevDir }.Any(
                      dir => string.Equals(path,
                                           CKANPathUtils.NormalizePath(Path.Combine(inst.GameDir, dir)),
                                           Platform.PathComparison));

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
            // CWAN fork: the Xbox app's game is started as its Start menu entry does
            if (CopyMetadata.IsInPlaceGame(path.FullName))
            {
                return new string[] { XboxCommandLine(path.FullName) };
            }
            var exes = Editions.Select(ed => ed.Exe)
                               .Where(exe => exe == InstanceAnchorFiles.First()
                                             || File.Exists(Path.Combine(path.FullName, exe)))
                               .Select(exe => string.Format(Platform.IsWindows ? "{0}" : "./{0}",
                                                            exe));
            if (CopyMetadata.LoadActive(path.FullName) != null)
            {
                // A modded copy starts its own exes (under Proton elsewhere than Windows, see
                // LaunchStartInfo); Steam's URL would start the vanilla game instead
                return exes.ToArray();
            }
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
        /// <returns>"Crossplay", "Steam Workshop", "Xbox", or null if it names none</returns>
        public static string? EditionName(string cmdLine)
            => XboxLauncher.IsGameCommandLine(cmdLine)
                   ? "Xbox"
                   : Editions.Where(ed => cmdLine.Contains(ed.Exe))
                             .Select(ed => (string?)ed.Name)
                             .FirstOrDefault();

        /// <summary>
        /// CWAN fork: Steam's name for the edition of a command line that is only its exe, or
        /// null for any other line
        /// </summary>
        public static string? PlainEdition(string cmdLine)
        {
            var line = cmdLine.Trim();
            return Editions.Where(ed => line == ed.Exe || line == "./" + ed.Exe)
                           .Select(ed => (string?)ed.Name)
                           .FirstOrDefault();
        }

        /// <summary>CWAN fork: the command line CWAN itself makes for the Xbox app's game</summary>
        public static bool IsOwnXboxCommandLine(string gameDir, string command)
            => command == XboxCommandLine(gameDir);

        private static string XboxCommandLine(string gameDir)
            => XboxLauncher.CommandLine(CopyMetadata.Load(gameDir)?.PackageFamily
                                        ?? XboxConstants.PackageFamily);

        /// <summary>
        /// CWAN fork: a game modded in place may have saved Steam's address or the exe as
        /// its command line, from before. Either would start Steam or go past the Xbox app.
        /// </summary>
        public static string LaunchCommand(string gameDir, string command)
            => CopyMetadata.IsInPlaceGame(gameDir)
               && (command.IndexOf("steam", StringComparison.OrdinalIgnoreCase) >= 0
                   // With a path, quotes or options too
                   || Editions.Any(ed => command.IndexOf(ed.Exe, StringComparison.OrdinalIgnoreCase) >= 0))
                   ? XboxCommandLine(gameDir)
                   : command;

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
            // Every refresh of the catalog comes through here (D112)
            DelistedMods.ForGame(this)?.Refresh(userAgent);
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
                ?? VersionFromXboxConfig(where.FullName)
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
        /// The Xbox app's version of the game has no version.txt, only
        /// Identity/@Version in MicrosoftGame.config
        /// </summary>
        internal static GameVersion? VersionFromXboxConfig(string gameDir)
            => XboxIdentity(gameDir)?.Attribute("Version")?.Value is string text
               && GameVersion.TryParse(text, out GameVersion? v)
                   ? v
                   : null;

        /// <summary>Whether the folder holds the Xbox app's Wobbly Life, going by its files</summary>
        public static bool IsXboxFolder(string gameDir)
            => XboxIdentity(gameDir) != null;

        /// <summary>
        /// Whether the folder is, or may be, the Xbox app's Wobbly Life. Unlike
        /// <see cref="IsXboxFolder"/> this stays true while the Xbox app updates the game and
        /// some of its files are missing or can't be read. Steam's version has none of them.
        /// </summary>
        public static bool MayBeXbox(string gameDir)
            => IsIl2Cpp(gameDir) || HasXboxConfig(gameDir);

        /// <summary>
        /// The folder has the Xbox app's own file for the game, or one that can't be read.
        /// Not true of another store's IL2CPP build.
        /// </summary>
        public static bool HasXboxConfig(string gameDir)
            => !TryXboxIdentity(gameDir, out XElement? identity)
               || identity != null;

        /// <summary>Whether this is an IL2CPP build, which has no Game.dll</summary>
        public static bool IsIl2Cpp(string gameDir)
            => File.Exists(Path.Combine(gameDir, "GameAssembly.dll"))
               && !File.Exists(Path.Combine(gameDir, DataDir, "Managed", "Game.dll"));

        /// <summary>
        /// The Identity element of the folder's MicrosoftGame.config, or null if there
        /// is none, it can't be read, or it's another game's
        /// </summary>
        private static XElement? XboxIdentity(string gameDir)
            => TryXboxIdentity(gameDir, out XElement? identity) ? identity : null;

        /// <returns>False if there is a MicrosoftGame.config but it can't be read</returns>
        internal static bool TryXboxIdentity(string gameDir, out XElement? identity)
        {
            identity = null;
            var path = Path.Combine(gameDir, XboxConstants.GameConfigFile);
            try
            {
                if (!File.Exists(path))
                {
                    return true;
                }
                using (var reader = XmlReader.Create(path, new XmlReaderSettings()
                                                           {
                                                               DtdProcessing = DtdProcessing.Prohibit,
                                                               XmlResolver   = null,
                                                           }))
                {
                    if (XDocument.Load(reader).Root?.Element("Identity") is XElement elt
                        && elt.Attribute("Name")?.Value == XboxConstants.PackageName)
                    {
                        identity = elt;
                    }
                    return true;
                }
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException or XmlException)
            {
                log.Warn($"Could not read {path}", exc);
                return false;
            }
        }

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

        /// <summary>
        /// None besides the installed version itself (GameVersionCriteria always includes it):
        /// a mod built for one game version can break on another (D27)
        /// </summary>
        public GameVersion[] DefaultCompatibleVersions(GameVersion installedVersion)
            => Array.Empty<GameVersion>();

        public string CompatibleVersionsFile => "compatible_game_versions.json";

        #region Copies (CWAN fork, D14, D26-D30)

        public ulong SteamAppId => 1211020;

        public ulong SteamDepotId => 1211023;

        public string[] NotCopiedFromSource => new string[]
        {
            GameInstance.CkanDirName,
            "BepInEx",
            // The .NET runtime BepInEx 6 brings for the IL2CPP build
            "dotnet",
            ".DepotDownloader",
            "winhttp.dll",
            "doorstop_config.ini",
            ".doorstop_version",
        };

        public string? DetectBuildHash(DirectoryInfo where)
            => BuildHashFromVersionTxt(Path.Combine(where.FullName, "version.txt"));

        internal static string? BuildHashFromVersionTxt(string path)
            => File.Exists(path)
               && VersionTxtPattern.Match(File.ReadAllText(path).Trim())
                  is { Success: true } match
               && match.Groups["hash"].Success
                   ? match.Groups["hash"].Value
                   : null;

        public string UserDataRelativePath => "RubberBandGames/Wobbly Life";

        public string DisplayName => "Wobbly Life";

        public Uri? SteamDepotsUrl
            => new Uri("https://raw.githubusercontent.com/Wobbly-CWAN/CWAN-meta/main/steam-depots.json");

        public Uri ModMediaIndexUrl
            => new Uri("https://wobbly-cwan.github.io/CWAN-media/index.json");

        public Uri DelistedModsUrl
            => new Uri("https://raw.githubusercontent.com/Wobbly-CWAN/CWAN-meta/main/delisted.json");

        public bool IsRunningFrom(string gameDir)
            // CWAN fork: the Xbox app's game doesn't run from its own folder
            => IsXboxGameFolder(gameDir) && XboxLauncher.IsRunning(gameDir)
               || (Platform.IsWindows ? RunningFrom(gameDir)
                                      : ProtonLauncher.ProcessesRunningFrom(gameDir).Any());

        /// <summary>The Xbox app's game, also while it can't be told for certain</summary>
        private static bool IsXboxGameFolder(string gameDir)
            => CopyMetadata.IsInPlaceGame(gameDir) || HasXboxConfig(gameDir);

        public (string Identifier, ModuleVersion MinVersion) RequiredMod(string gameDir)
            => MayBeXbox(gameDir)
                   ? ($"{ToolkitName}-IL2CPP", XboxConstants.ToolkitMinVersion)
                   : (ToolkitName, new ModuleVersion("0.2.0"));

        public string? ShortcutIcon(string gameDir)
        {
            if (Platform.IsWindows)
            {
                return Path.Combine(Platform.FormatPath(gameDir), InstanceAnchorFiles.First());
            }
            // Steam installs a themed icon when it makes a shortcut for the game
            var steamIcon = $"steam_icon_{SteamAppId}";
            var home = Environment.GetEnvironmentVariable("HOME");
            if (!string.IsNullOrEmpty(home) && HasIcon(Path.Combine(home, ".local", "share", "icons"),
                                                       steamIcon + ".png"))
            {
                return steamIcon;
            }
            // Otherwise the game's own picture, shipped with every build
            return Editions.Select(ed => Path.Combine(gameDir,
                                                      Path.GetFileNameWithoutExtension(ed.Exe) + "_Data",
                                                      "StreamingAssets", "SaveIcon.png"))
                           .FirstOrDefault(File.Exists);
        }

        private static bool HasIcon(string iconsDir, string fileName)
        {
            try
            {
                return Directory.Exists(iconsDir)
                       && Directory.EnumerateFiles(iconsDir, fileName, SearchOption.AllDirectories).Any();
            }
            catch
            {
                return false;
            }
        }

        public string? PlayProblem(string gameDir)
        {
            // Doorstop's proxy DLL and config start BepInEx, which loads ModdingToolkit
            var loaderFiles = MayBeXbox(gameDir)
                ? new string[]
                {
                    "winhttp.dll",
                    "doorstop_config.ini",
                    Path.Combine("BepInEx", "core", "BepInEx.Unity.IL2CPP.dll"),
                    Path.Combine("dotnet", "coreclr.dll"),
                }
                : new string[]
                {
                    "winhttp.dll",
                    "doorstop_config.ini",
                    Path.Combine("BepInEx", "core", "BepInEx.Preloader.dll"),
                };
            if (loaderFiles.FirstOrDefault(f => !File.Exists(Path.Combine(gameDir, f)))
                is string missing)
            {
                return string.Format(Properties.Resources.WobblyLifePlayNoModLoader,
                                     missing.Replace('\\', '/'));
            }
            var (identifier, minVersion) = RequiredMod(gameDir);
            // The same folder and file name in both editions, whatever the identifier
            return ToolkitDllVersion(gameDir) is not ModuleVersion version
                   || version.CompareTo(minVersion) < 0
                       ? string.Format(Properties.Resources.WobblyLifePlayNoToolkit,
                                       identifier, minVersion)
                       : null;
        }

        /// <summary>The version of the toolkit's DLL in the folder, or null if there's none</summary>
        internal static ModuleVersion? ToolkitDllVersion(string gameDir)
        {
            // The same folder and file name in both editions, whatever the identifier
            var dll = Path.Combine(gameDir, "BepInEx", "plugins",
                                   ToolkitName, ToolkitName + ".dll");
            var version = File.Exists(dll)
                              ? Utilities.DefaultIfThrows(() => AssemblyName.GetAssemblyName(dll).Version)
                              : null;
            return version == null ? null : new ModuleVersion(version.ToString(3));
        }

        /// <summary>
        /// Copies need the Steam client: the game logs into Steam at start, and the
        /// Crossplay edition logs into Epic Online Services with a Steam token.
        /// Under Proton, a launch into a prefix that's already busy would wait silently
        /// for the other game to quit, so refuse it instead.
        /// </summary>
        [ExcludeFromCodeCoverage]
        public bool BeforeLaunch(GameInstance inst, IUser user)
        {
            // A game modded in place is looked at first, also when CWAN/ was deleted meanwhile
            if (InPlaceHealth.AtLaunch?.Invoke(inst, user) == false)
            {
                return false;
            }
            // CWAN fork: the Xbox app's game never needs Steam, which its players may not have
            if (CopyMetadata.IsInPlaceGame(inst.GameDir)
                || CopyMetadata.LoadActive(inst.GameDir) == null)
            {
                return true;
            }
            if (!Platform.IsWindows)
            {
                if (ProtonLauncher.Find(new SteamLibrary(), SteamAppId, out string? problem)
                    is not ProtonSetup setup)
                {
                    user.RaiseError("{0}", problem ?? "");
                    return false;
                }
                if (ProtonLauncher.PrefixBusy(setup))
                {
                    user.RaiseError("{0}", Properties.Resources.WobblyLifeAlreadyRunning);
                    return false;
                }
            }
            else if (RunningFrom(inst.GameDir))
            {
                user.RaiseError("{0}", Properties.Resources.WobblyLifeAlreadyRunning);
                return false;
            }
            if (!SteamRunning())
            {
                user.RaiseMessage("{0}", Properties.Resources.WobblyLifeStartingSteam);
                StartSteam();
                var waited = Stopwatch.StartNew();
                while (!SteamRunning() && waited.Elapsed < TimeSpan.FromSeconds(60))
                {
                    Thread.Sleep(1000);
                }
                if (!SteamRunning())
                {
                    user.RaiseError("{0}", Properties.Resources.WobblyLifeSteamNotRunning);
                    return false;
                }
                // The process appears before Steam has logged in
                Thread.Sleep(TimeSpan.FromSeconds(15));
            }
            return true;
        }

        /// <summary>
        /// Elsewhere than Windows, start a copy's exe under Proton as Steam would,
        /// with the winhttp override BepInEx needs set for this launch only (D6)
        /// </summary>
        [ExcludeFromCodeCoverage]
        public ProcessStartInfo? LaunchStartInfo(GameInstance inst, string binary, string arguments)
        {
            if (Platform.IsWindows
                || !binary.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                || CopyMetadata.LoadActive(inst.GameDir) == null)
            {
                return null;
            }
            var exe = Path.GetFullPath(Path.IsPathRooted(binary) ? binary
                                                                 : Path.Combine(inst.GameDir, binary));
            if (ProtonLauncher.Find(new SteamLibrary(), SteamAppId, out string? problem)
                is not ProtonSetup setup)
            {
                throw new Kraken(problem);
            }
            return ProtonLauncher.StartInfo(setup, inst.GameDir, exe, arguments);
        }

        [ExcludeFromCodeCoverage]
        private static bool SteamRunning()
            => Process.GetProcessesByName("steam").Length > 0
               || Process.GetProcessesByName("steamwebhelper").Length > 0;

        [ExcludeFromCodeCoverage]
        private static void StartSteam()
        {
            try
            {
                if (Platform.IsWindows)
                {
                    // Opened from Firefox, a process started by us would inherit PreferSystem32
                    if (!(ExplorerLauncher.PrefersSystem32Dlls()
                          && ExplorerLauncher.TryStart("steam://open/main", "",
                                                       Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))))
                    {
                        Process.Start(new ProcessStartInfo("steam://open/main") { UseShellExecute = true });
                    }
                }
                else
                {
                    Process.Start(new ProcessStartInfo("steam", "-silent") { UseShellExecute = false });
                }
            }
            catch (Exception exc)
            {
                log.Warn("Could not start Steam", exc);
            }
        }

        [ExcludeFromCodeCoverage]
        private static bool RunningFrom(string gameDir)
        {
            var dir = CKANPathUtils.NormalizePath(Path.GetFullPath(gameDir));
            foreach (var name in Editions.Select(ed => Path.GetFileNameWithoutExtension(ed.Exe)))
            {
                foreach (var proc in Process.GetProcessesByName(name))
                {
                    try
                    {
                        if (proc.MainModule?.FileName is string file
                            && CKANPathUtils.NormalizePath(file)
                                            .StartsWith(dir + "/", Platform.PathComparison))
                        {
                            return true;
                        }
                    }
                    catch
                    {
                        // Can't read another user's process; it isn't ours to worry about
                    }
                }
            }
            return false;
        }

        #endregion

        // The Epic Online Services variant "Wobbly Life_EOS.exe"
        // shares this folder and its BepInEx install
        public string[] InstanceAnchorFiles => new string[]
        {
            "Wobbly Life.exe",
        };

        public Uri DefaultRepositoryURL => new Uri("https://github.com/Wobbly-CWAN/CWAN-meta/archive/main.tar.gz");

        public Uri RepositoryListURL => new Uri("https://raw.githubusercontent.com/Wobbly-CWAN/CWAN-meta/main/repositories.json");

        public Uri MetadataBugtrackerURL => new Uri("https://github.com/Wobbly-CWAN/CWAN-NetKAN/issues/new");

        public Uri DiscordURL => new Uri(HelpURLs.Help);

        public Uri ModSupportURL => new Uri(HelpURLs.Help);

        private const string ToolkitName = "ModdingToolkit";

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
            { ScriptsDir, ScriptsDir },
        };

        private static readonly ILog log = LogManager.GetLogger(typeof(WobblyLife));
    }
}
