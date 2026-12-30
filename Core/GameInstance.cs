using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
#if !NET5_0_OR_GREATER
using System.Reflection;
#endif
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;

using ChinhDo.Transactions;
using log4net;
using Newtonsoft.Json;

using CKAN.IO;
using CKAN.Configuration;
using CKAN.Games;
using CKAN.Instances;
using CKAN.Versioning;
using CKAN.Extensions;

namespace CKAN
{
    /// <summary>
    /// Everything for dealing with a game folder.
    /// </summary>
    public class GameInstance : IEquatable<GameInstance>
    {
        #region Construction and Initialisation

        /// <summary>
        /// Returns a game instance object.
        /// Will initialise a CKAN instance in the game dir if it does not already exist.
        /// </summary>
        public GameInstance(IGame game, string gameDir, string name)
        {
            Game = game;
            Name = name;
            // Make sure our path is absolute and has normalised slashes.
            GameDir = CKANPathUtils.NormalizePath(Path.GetFullPath(gameDir));
            if (Platform.IsWindows)
            {
                // Normalized slashes are bad for pure drive letters,
                // Path.Combine turns them into drive-relative paths like
                // K:GameData/whatever
                if (Regex.IsMatch(GameDir, @"^[a-zA-Z]:$"))
                {
                    GameDir = $"{GameDir}/";
                }
            }
            SetupCkanDirectories();
            LoadCompatibleVersions();
            // CWAN fork (D27): don't ask about compatible versions for a new copy-based instance,
            // store the default (the exact version) right away
            if (Game is ICopyBasedGame
                && !File.Exists(CompatibleGameVersionsFile)
                && Version() != null)
            {
                SetCompatibleVersions(_compatibleVersions.Versions);
            }
        }

        /// <returns>
        /// true if the game seems to be here and a version is found,
        /// false otherwise
        /// </returns>
        public bool Valid => Game.GameInFolder(new DirectoryInfo(GameDir)) && Version() != null;

        /// <returns>
        /// true if the instance may be locked, false otherwise.
        /// Note that this is a tentative value; if it's true,
        /// we still need to try to acquire the lock to confirm it isn't stale.
        /// </returns>
        public bool IsMaybeLocked => RegistryManager.IsInstanceMaybeLocked(CkanDir);

        /// <summary>
        /// Create the CKAN directory and any supporting files.
        /// </summary>
        [MemberNotNull(nameof(playTime))]
        private void SetupCkanDirectories()
        {
            log.DebugFormat("Initialising {0}", Platform.FormatPath(CkanDir));

            // TxFileManager knows if we are in a transaction
            var txFileMgr = new TxFileManager(CkanDir);

            if (!Directory.Exists(CkanDir))
            {
                log.Debug(Properties.Resources.GameInstanceSettingUp);
                log.DebugFormat(Properties.Resources.GameInstanceCreatingDir, CkanDir);
                txFileMgr.CreateDirectory(CkanDir);
            }

            playTime = TimeLog.Load(TimeLog.GetPath(CkanDir)) ?? new TimeLog();

            if (!Directory.Exists(InstallHistoryDir))
            {
                log.DebugFormat(Properties.Resources.GameInstanceCreatingDir, InstallHistoryDir);
                txFileMgr.CreateDirectory(InstallHistoryDir);
            }
            log.DebugFormat("Initialised {0}", Platform.FormatPath(CkanDir));
        }

        #endregion

        #region Fields and Properties

        public string Name { get; set; }

        /// <summary>
        /// Returns a file system safe version of the instance name that can be used within file names.
        /// </summary>
        public string SanitizedName => string.Join("", Name.Split(Path.GetInvalidFileNameChars()));

        public readonly string GameDir;
        public readonly IGame Game;
        private GameVersion? version;

        public TimeLog? playTime;

        public GameVersion? GameVersionWhenCompatibleVersionsWereStored
            => _compatibleVersions.GameVersionWhenWritten;

        public bool CompatibleVersionsAreFromDifferentGameVersion
            => GameVersionWhenCompatibleVersionsWereStored != Version();

        private CompatibleGameVersions _compatibleVersions;

        private static readonly ILog log = LogManager.GetLogger(typeof(GameInstance));

        /// <summary>
        /// CWAN fork: name of the per-instance data folder inside the game folder,
        /// "CWAN" instead of upstream's "CKAN". An upstream CKAN that manages the same
        /// game folder keeps its registry and settings in its own CKAN folder.
        /// </summary>
        public const string CkanDirName = "CWAN";

        public string CkanDir
            => ckanDir ??= CKANPathUtils.NormalizePath(Path.Combine(GameDir, CkanDirName));

        public string DownloadCacheDir
            => downloadDir ??= CKANPathUtils.NormalizePath(Path.Combine(CkanDir, "downloads"));

        public string InstallHistoryDir
            => historyDir ??= CKANPathUtils.NormalizePath(Path.Combine(CkanDir, "history"));

        private string? ckanDir;
        private string? downloadDir;
        private string? historyDir;

        public IOrderedEnumerable<FileInfo> InstallHistoryFiles()
            => Directory.EnumerateFiles(InstallHistoryDir, "*.ckan")
                        .Select(f => new FileInfo(f))
                        .OrderByDescending(fi => fi.CreationTime);

        public GameVersion? Version()
            => version ??= DetectVersion(GameDir);

        /// <summary>
        /// CWAN fork: the game files were replaced (upgrade or rollback of a modded copy),
        /// so read the version again and store the new exact version as the only compatible one (D27)
        /// </summary>
        public void GameFilesReplaced()
        {
            version = null;
            var compat = CompatibleGameVersionsFile;
            if (File.Exists(compat))
            {
                File.Delete(compat);
            }
            LoadCompatibleVersions();
            if (Game is ICopyBasedGame && Version() != null)
            {
                SetCompatibleVersions(_compatibleVersions.Versions);
            }
        }

        public GameVersionCriteria VersionCriteria()
            => new GameVersionCriteria(Version(), _compatibleVersions.Versions);

        #endregion

        #region Settings

        [MemberNotNull(nameof(_compatibleVersions))]
        private void LoadCompatibleVersions()
        {
            string path = CompatibleGameVersionsFile;
            if (File.Exists(path)
                && JsonConvert.DeserializeObject<CompatibleGameVersions>(File.ReadAllText(path))
                   is CompatibleGameVersions compatibleGameVersions)
            {
                _compatibleVersions = compatibleGameVersions;
            }
            else
            {
                _compatibleVersions = new CompatibleGameVersions()
                {
                    GameVersionWhenWritten = null,
                    Versions               = Version() is GameVersion gv
                                                 ? Game.DefaultCompatibleVersions(gv).ToList()
                                                 : new List<GameVersion>(),
                };
            }
        }

        [MemberNotNull(nameof(_compatibleVersions))]
        public void SetCompatibleVersions(IReadOnlyCollection<GameVersion> compatibleVersions)
        {
            _compatibleVersions = new CompatibleGameVersions()
            {
                GameVersionWhenWritten = Version(),
                Versions               = compatibleVersions.Distinct()
                                                           .OrderDescending()
                                                           .ToList(),
            };
            JsonConvert.SerializeObject(_compatibleVersions)
                       .WriteThroughTo(CompatibleGameVersionsFile);
        }

        private string CompatibleGameVersionsFile
            => Path.Combine(CkanDir, Game.CompatibleVersionsFile);

        public IReadOnlyCollection<GameVersion> CompatibleVersions => _compatibleVersions.Versions;

        public HashSet<string> GetSuppressedCompatWarningIdentifiers
            => SuppressedCompatWarningIdentifiers.LoadFrom(Version(), SuppressedCompatWarningIdentifiersFile)
                                                 .Identifiers;

        public void AddSuppressedCompatWarningIdentifiers(HashSet<string> idents)
        {
            var scwi = SuppressedCompatWarningIdentifiers.LoadFrom(Version(), SuppressedCompatWarningIdentifiersFile);
            scwi.Identifiers.UnionWith(idents);
            scwi.SaveTo(SuppressedCompatWarningIdentifiersFile);
        }

        private string SuppressedCompatWarningIdentifiersFile
            => Path.Combine(CkanDir, "suppressed_compat_warning_identifiers.json");

        public string[] InstallFilters
        {
            get => (File.Exists(InstallFiltersFile)
                        ? JsonConvert.DeserializeObject<string[]>(File.ReadAllText(InstallFiltersFile))
                        : null)
                   ?? Array.Empty<string>();

            #pragma warning disable IDE0027
            set
            {
                JsonConvert.SerializeObject(value)
                           .WriteThroughTo(InstallFiltersFile);
            }
            #pragma warning restore IDE0027
        }

        private string InstallFiltersFile => Path.Combine(CkanDir, "install_filters.json");

        public StabilityToleranceConfig StabilityToleranceConfig
            => stabilityToleranceConfig ??= new StabilityToleranceConfig(StabilityToleranceFile);

        private StabilityToleranceConfig? stabilityToleranceConfig;

        private string StabilityToleranceFile
            => Path.Combine(CkanDir, "stability_tolerance.json");

        #endregion

        #region Game Directory Detection and Versioning

        /// <summary>
        /// Returns the path to our portable version of game if cwan.exe is in the same
        /// directory as the game, or if the game is in the current directory.
        /// Otherwise, returns null.
        /// </summary>
        public static string? PortableDir(IGame game)
            => new string?[]
               {
                   PathToRunningExe(),
                   Process.GetCurrentProcess()?.MainModule?.FileName,
               }
                   .OfType<string>()
                   .Select(Path.GetDirectoryName)
                   .OfType<string>()
                   .Prepend(Directory.GetCurrentDirectory())
                   .Select(path => new DirectoryInfo(path))
                   .FirstOrDefault(game.GameInFolder)
                   ?.FullName;

        private static string? PathToRunningExe()
            #if NET5_0_OR_GREATER
            => Environment.ProcessPath;
            #else
            => Assembly.GetEntryAssembly()?.Location;
            #endif

        /// <summary>
        /// Detects the version of a game in a given directory.
        /// </summary>
        private GameVersion? DetectVersion(string directory)
            => Game.DetectVersion(new DirectoryInfo(directory));

        #endregion

        /// <summary>
        /// Returns path relative to this instance's GameDir.
        /// </summary>
        public string ToRelativeGameDir(string path)
            => CKANPathUtils.ToRelative(path, GameDir);

        /// <summary>
        /// Given a path relative to this instance's GameDir, returns the
        /// absolute path on the system.
        /// </summary>
        public string ToAbsoluteGameDir(string path)
            => CKANPathUtils.ToAbsolute(path, GameDir);

        /// <summary>
        /// https://xkcd.com/208/
        /// This regex matches things like GameData/Foo/Foo.1.2.dll
        /// </summary>
        private static readonly Regex dllPattern = new Regex(
            @"
                ^(?:.*/)?             # Directories (ending with /)
                (?<identifier>[^.]+)  # Our DLL name, up until the first dot.
                .*\.dll$              # Everything else, ending in dll
            ",
            RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace | RegexOptions.Compiled
        );

        /// <summary>
        /// Find the identifier associated with a manually installed DLL
        /// </summary>
        /// <param name="relPath">Path of the DLL relative to game root</param>
        /// <returns>
        /// Identifier if found otherwise null
        /// </returns>
        public string? DllPathToIdentifier(string relPath)
            => DllPathToIdentifier(Game, relPath);

        public static string? DllPathToIdentifier(IGame game, string relPath)
            // DLLs only live in the primary or alternate mod directories
            => game.AlternateModDirectoriesRelative
                   .Prepend(game.PrimaryModDirectoryRelative)
                   .Any(p => relPath.StartsWith($"{p}/", Platform.PathComparison))
               && dllPattern.Match(relPath) is { Success: true } match
                   ? Identifier.Sanitize(match.Groups["identifier"].Value)
                   : null;

        /// <summary>
        /// Generate a sequence of files in the game folder that weren't installed by CKAN
        /// </summary>
        /// <param name="registry">A Registry object that knows which files CKAN installed in this folder</param>
        /// <returns>Relative file paths as strings</returns>
        public IEnumerable<string> UnmanagedFiles(Registry registry)
            => Directory.EnumerateFiles(GameDir, "*", SearchOption.AllDirectories)
                        .Select(CKANPathUtils.NormalizePath)
                        .Where(absPath => !absPath.StartsWith(CkanDir))
                        .Select(ToRelativeGameDir)
                        .Where(relPath =>
                            !Game.StockFolders.Any(f => relPath.StartsWith($"{f}/"))
                            && registry.FileOwner(relPath) == null);

        /// <summary>
        /// Check whether a given path contains any files or folders installed by CKAN
        /// </summary>
        /// <param name="registry">A Registry object that knows which files CKAN installed in this folder</param>
        /// <param name="absPath">Absolute path to a folder to check</param>
        /// <returns>true if any descendants of given path were installed by CKAN, false otherwise</returns>
        public bool HasManagedFiles(Registry registry, string absPath)
            => registry.FileOwner(ToRelativeGameDir(absPath)) != null
               || (Directory.Exists(absPath)
                   && Directory.EnumerateFileSystemEntries(absPath, "*", SearchOption.AllDirectories)
                               .Any(f => registry.FileOwner(ToRelativeGameDir(f)) != null));

        /// <summary>
        /// Returns the number of bytes on disk consumed by this game instance
        /// </summary>
        public long TotalSize => Directory.EnumerateFiles(GameDir, "*", SearchOption.AllDirectories)
                                          .Sum(path => new FileInfo(path).Length);

        /// <summary>
        /// Returns the number of bytes needed to clone this game instance if hard links are allowed
        /// </summary>
        public long NonHardLinkableSize(string[] leaveEmpty)
            => Utilities.DirectoryNonHardLinkableSize(
                   new DirectoryInfo(GameDir),
                   new string[] { $"{CkanDirName}/registry.locked", $"{CkanDirName}/playtime.json" },
                   Platform.IsWindows ? Game.StockFolders
                                      : Array.Empty<string>(),
                   leaveEmpty,
                   new string[] { CkanDirName });

        /// <summary>
        /// CWAN fork: checks before starting the game that may wait (e.g. for Steam to start),
        /// so call this off the UI thread
        /// </summary>
        /// <returns>false to cancel the launch</returns>
        [ExcludeFromCodeCoverage]
        public bool PrepareLaunch(IUser user)
        {
            if (Game is not ICopyBasedGame copyGame)
            {
                return true;
            }
            string? userData = null;
            var     first    = false;
            try
            {
                // Copies only: the Xbox app's game has no business with Steam's folder
                if (CopyMetadata.LoadActive(GameDir) is { InPlace: false })
                {
                    userData = CopySaves.UserDataDir(copyGame, new SteamLibrary());
                    first    = SteamWorldsBackup.NeedsFirst(GameDir, userData);
                }
            }
            catch (Exception exc)
            {
                // A backup never stops the game
                log.Warn("Could not back up the Steam worlds", exc);
            }
            if (userData == null)
            {
                return copyGame.BeforeLaunch(this, user);
            }
            // Before BeforeLaunch: Steam may download worlds as soon as it starts
            return SteamWorldsBackup.Beside(() => copyGame.BeforeLaunch(this, user),
                                            () => SteamWorldsWatch.BackupAndBegin(GameDir, userData),
                                            first, SteamWorldsBackup.PlayWait);
        }

        /// <summary>
        /// CWAN fork: the start of the Xbox app's game. Ends once it has quit and all that
        /// there is to say about it has been said.
        /// </summary>
        public Task? Launching { get; private set; }

        /// <returns>
        /// CWAN fork: true if the game (or its launcher) was started; onExit runs when it quits
        /// </returns>
        [ExcludeFromCodeCoverage]
        public bool PlayGame(string command, IUser user, Action? onExit = null)
        {
            // CWAN fork: never Steam for the Xbox app's game
            if (Game is Games.WobblyLife.WobblyLife)
            {
                command = Games.WobblyLife.WobblyLife.LaunchCommand(GameDir, command);
            }
            if (Game.AdjustCommandLine(command.Split(' '), Version())
                //is [string binary, ..] and string[] split
                is string[] split
                && split.Length > 0
                && split[0] is string binary)
            {
                try
                {
                    // CWAN fork: the Xbox app's game is started by Explorer and found afterwards
                    if (XboxLauncher.IsXboxCommandLine(command))
                    {
                        Launching = XboxLauncher.Start(GameDir, binary,
                                                       string.Join(" ", split.Skip(1)), user,
                                                       () => playTime?.Start(),
                                                       () => playTime?.Stop(CkanDir),
                                                       onExit);
                        return true;
                    }
                    Directory.SetCurrentDirectory(GameDir);
                    if (Game is ICopyBasedGame copyGame
                        && copyGame.LaunchStartInfo(this, binary, string.Join(" ", split.Skip(1)))
                           is ProcessStartInfo startInfo)
                    {
                        // CWAN fork: e.g. a copy started under Proton
                        var proc = new Process()
                        {
                            StartInfo           = startInfo,
                            EnableRaisingEvents = true,
                        };
                        proc.Exited += (sender, e) =>
                        {
                            playTime?.Stop(CkanDir);
                            onExit?.Invoke();
                        };
                        proc.Start();
                        playTime?.Start();
                        return true;
                    }
                    if (ExplorerLauncher.PrefersSystem32Dlls()
                        && PlayGameThroughExplorer(binary, string.Join(" ", split.Skip(1)),
                                                   SteamLibrary.IsSteamCmdLine(command), onExit))
                    {
                        return true;
                    }
                    Process p = new Process()
                    {
                        StartInfo = new ProcessStartInfo()
                        {
                            FileName        = binary,
                            Arguments       = string.Join(" ", split.Skip(1)),
                            UseShellExecute = true,
                        },
                        EnableRaisingEvents = true
                    };

                    var isSteam = SteamLibrary.IsSteamCmdLine(command);
                    p.Exited += (sender, e) =>
                    {
                        if (!isSteam)
                        {
                            playTime?.Stop(CkanDir);
                        }
                        onExit?.Invoke();
                    };

                    p.Start();
                    if (!isSteam)
                    {
                        playTime?.Start();
                    }
                    return true;
                }
                catch (Instances.InPlaceRefusedKraken kraken)
                {
                    // CWAN fork: a change to the Xbox app's game began in the last moment
                    user.RaiseError("{0}", kraken.Message);
                }
                catch (Exception exception)
                {
                    user.RaiseError(Properties.Resources.GameInstancePlayGameFailed, exception.Message);
                }
            }
            return false;
        }

        /// <summary>
        /// Start the game through Explorer, so it doesn't inherit the PreferSystem32
        /// mitigation that stops proxy-DLL mod loaders such as BepInEx's doorstop.
        /// See ExplorerLauncher for why.
        /// </summary>
        /// <returns>true if Explorer started it, false to start it ourselves as usual</returns>
        [ExcludeFromCodeCoverage]
        private bool PlayGameThroughExplorer(string binary, string arguments,
                                             bool isSteam, Action? onExit)
        {
            var path   = Path.GetFullPath(Path.IsPathRooted(binary) ? binary
                                                                    : Path.Combine(GameDir, binary));
            var isFile = File.Exists(path);
            if (!isFile && !binary.Contains("://"))
            {
                // A command on the PATH; Explorer can't help with those
                return false;
            }
            log.Info("This process loads DLLs from System32 first and passes that on to the game, which stops proxy-DLL mod loaders; starting the game through Explorer");
            var since = DateTime.Now;
            if (!ExplorerLauncher.TryStart(isFile ? path : binary, arguments,
                                           Path.GetFullPath(GameDir)))
            {
                return false;
            }
            if (!isFile || isSteam)
            {
                // URLs go to their handler, and Steam tracks its own playtime
                onExit?.Invoke();
                return true;
            }
            Task.Run(() =>
            {
                if (ExplorerLauncher.FindStarted(path, since, TimeSpan.FromSeconds(30))
                    is Process proc)
                {
                    playTime?.Start();
                    proc.Exited += (sender, e) =>
                    {
                        playTime?.Stop(CkanDir);
                        onExit?.Invoke();
                    };
                    // Raises Exited even if the game has already quit
                    proc.EnableRaisingEvents = true;
                }
                else
                {
                    log.WarnFormat("Could not find the game process started from {0}", path);
                    onExit?.Invoke();
                }
            });
            return true;
        }

        public override string ToString()
            => string.Format(Properties.Resources.GameInstanceToString, Game.ShortName, GameDir);

        public bool Equals(GameInstance? other)
            => other != null && GameDir.Equals(other.GameDir);

        public override bool Equals(object? obj)
            => Equals(obj as GameInstance);

        public override int GetHashCode()
            => GameDir.GetHashCode();
    }
}
