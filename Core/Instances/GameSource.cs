using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using log4net;

using CKAN.Configuration;
using CKAN.Games;
using CKAN.Games.WobblyLife;
using CKAN.IO;
using CKAN.Versioning;

namespace CKAN.Instances
{
    public enum GameSourceKind
    {
        /// <summary>A game Steam installed and keeps updating</summary>
        Steam,

        /// <summary>An install the user added by hand</summary>
        Added,

        /// <summary>A build downloaded from Steam by depot manifest</summary>
        SteamDepot,

        /// <summary>A game the Xbox app installed and keeps updating</summary>
        Xbox,
    }

    /// <summary>
    /// CWAN fork: a vanilla game install that modded copies are made from.
    /// Unlike a GameInstance, constructing one never writes into the folder.
    /// </summary>
    public sealed class GameSource
    {
        public GameSource(ICopyBasedGame game, string path, GameSourceKind kind,
                          string? steamAppsPath = null, XboxInstall? xbox = null)
        {
            Game          = game;
            GameDir       = CKANPathUtils.NormalizePath(Path.GetFullPath(path));
            Kind          = kind;
            SteamAppsPath = steamAppsPath;
            var dir       = new DirectoryInfo(GameDir);
            Valid         = dir.Exists && game.GameInFolder(dir);
            Version       = Valid ? WobblyVersion(game, dir) : null;
            BuildHash     = Valid ? game.DetectBuildHash(dir) : null;
            PackageFamily         = xbox?.PackageFamily;
            RegisteredForThisUser = xbox?.RegisteredForThisUser ?? true;
            Complete              = xbox?.Complete ?? Valid;
            if (steamAppsPath != null
                && SteamAppManifest.Read(steamAppsPath, game.SteamAppId) is SteamAppManifest mf)
            {
                SteamBuildId  = mf.BuildId;
                SteamManifest = mf.DepotManifests.TryGetValue(game.SteamDepotId.ToString(),
                                                              out string? m)
                                    ? m : null;
            }
        }

        public readonly ICopyBasedGame  Game;
        public readonly string          GameDir;
        public readonly GameSourceKind  Kind;

        /// <summary>The steamapps folder of the library holding a Steam source</summary>
        public readonly string?         SteamAppsPath;

        public readonly bool            Valid;

        /// <summary>The package family of an Xbox source</summary>
        public readonly string?         PackageFamily;

        /// <summary>False for an Xbox game only another Windows user has installed</summary>
        public readonly bool            RegisteredForThisUser;

        /// <summary>False while the store is still installing or updating the game</summary>
        public readonly bool            Complete;
        public readonly GameVersion?    Version;
        public readonly string?         BuildHash;
        public readonly ulong?          SteamBuildId;
        public readonly string?         SteamManifest;

        /// <summary>Current state of Steam's appmanifest, read fresh each time</summary>
        public SteamAppManifest? ReadSteamManifest()
            => SteamAppsPath == null ? null
                                     : SteamAppManifest.Read(SteamAppsPath, Game.SteamAppId);

        /// <summary>"1.2.0.0 (build e212af2372d)"</summary>
        public string VersionDescription
            => DescribeVersion(Version?.ToString(), BuildHash);

        public static string DescribeVersion(string? version, string? buildHash)
            => version == null
                   ? Properties.Resources.GameSourceVersionUnknown
                   : buildHash == null
                       ? version
                       : string.Format(Properties.Resources.GameSourceVersionWithBuild,
                                       version, buildHash);

        public bool IsAt(string path)
            => GameDir.Equals(CKANPathUtils.NormalizePath(Path.GetFullPath(path)),
                              Platform.PathComparison);

        /// <summary>
        /// The game's own version.txt, never the "latest known" fallback that
        /// IGame.DetectVersion uses, because a source must show its real version
        /// </summary>
        private static GameVersion? WobblyVersion(ICopyBasedGame game, DirectoryInfo dir)
            => game is WobblyLife
                   ? WobblyLife.VersionFromVersionTxt(Path.Combine(dir.FullName, "version.txt"))
                     ?? WobblyLife.VersionFromXboxConfig(dir.FullName)
                   : game.DetectVersion(dir);

        /// <summary>
        /// Every source the client knows: Steam installs of the copy-based games
        /// (real Steam apps only, not non-Steam shortcuts), the Xbox app's installs,
        /// then the ones the user added.
        /// </summary>
        public static IReadOnlyList<GameSource> FindAll(SteamLibrary   steam,
                                                        IConfiguration config,
                                                        IXboxSystem?   xbox = null)
            => Combine(steam, config, XboxLibrary.Find(xbox ?? new WindowsXboxSystem()));

        /// <summary>FindAll, for a caller that has looked for the Xbox installs already</summary>
        internal static IReadOnlyList<GameSource> Combine(SteamLibrary               steam,
                                                          IConfiguration             config,
                                                          IReadOnlyList<XboxInstall> xboxInstalls)
        {
            var games = KnownGames.knownGames.OfType<ICopyBasedGame>().ToArray();
            var steamSources = games.SelectMany(g => steam.Games
                                                          .OfType<SteamGame>()
                                                          .Where(sg => sg.AppId == g.SteamAppId
                                                                       && sg.GameDir is { Exists: true })
                                                          .Select(sg => new GameSource(
                                                              g, sg.GameDir!.FullName,
                                                              GameSourceKind.Steam,
                                                              sg.GameDir!.Parent?.Parent?.FullName)))
                                    .Where(src => src.Valid);
            var usable = XboxLibrary.Usable(xboxInstalls);
            foreach (var other in xboxInstalls.Except(usable))
            {
                log.InfoFormat("Ignoring the half installed game in {0}", other.ContentDir);
            }
            // Listed even while half installed, so the player can be told
            var xboxSources = games.OfType<WobblyLife>()
                                   .SelectMany(g => usable.Select(i => new GameSource(
                                       g, i.ContentDir, GameSourceKind.Xbox, xbox: i)));
            var added = config.GameSources
                              .Select(p => games.Where(g => Directory.Exists(p)
                                                            && g.GameInFolder(new DirectoryInfo(p)))
                                                .Select(g => new GameSource(g, p, GameSourceKind.Added))
                                                .FirstOrDefault())
                              .OfType<GameSource>();
            var result = new List<GameSource>();
            foreach (var src in steamSources.Concat(xboxSources).Concat(added))
            {
                if (!result.Any(r => r.IsAt(src.GameDir)))
                {
                    result.Add(src);
                }
            }
            return result;
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(GameSource));
    }
}
