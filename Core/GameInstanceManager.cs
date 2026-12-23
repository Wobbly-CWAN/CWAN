using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Transactions;
using System.Diagnostics.CodeAnalysis;
using System.Threading;

using Autofac;
using ChinhDo.Transactions;
using log4net;

using CKAN.IO;
using CKAN.Versioning;
using CKAN.Configuration;
using CKAN.Games;
using CKAN.Games.KerbalSpaceProgram;
using CKAN.Games.KerbalSpaceProgram.GameVersionProviders;
using CKAN.Games.WobblyLife;
using CKAN.DLC;
using CKAN.Instances;

namespace CKAN
{
    /// <summary>
    /// Manage multiple game installs.
    /// </summary>
    public class GameInstanceManager : IDisposable
    {
        /// <summary>
        /// An IUser object for user interaction.
        /// It is initialized during the startup with a ConsoleUser,
        /// do not use in functions that could be called by the GUI.
        /// </summary>
        public IUser          User            { get; set; }
        public IConfiguration Configuration   { get; set; }
        public GameInstance?  CurrentInstance { get; private set; }
        public event Action<GameInstance?, GameInstance?>? InstanceChanged;

        public NetModuleCache? Cache { get; internal set; }
        public event Action<NetModuleCache>? CacheChanged;

        public  SteamLibrary  SteamLibrary => steamLib ??= NewSteamLibrary();
        /// <summary>CWAN fork: for tests</summary>
        internal Func<SteamLibrary> NewSteamLibrary = () => new SteamLibrary();
        private SteamLibrary? steamLib;

        private static readonly ILog log = LogManager.GetLogger(typeof (GameInstanceManager));

        private readonly SortedList<string, GameInstance> instances = new SortedList<string, GameInstance>();

        public SortedList<string, GameInstance> Instances => new SortedList<string, GameInstance>(instances);

        public GameInstanceManager(IUser          user,
                                   IConfiguration configuration,
                                   SteamLibrary?  steamLib = null)
            : this(user, configuration, steamLib, null)
        {
        }

        /// <summary>
        /// CWAN fork: the instances are loaded right away, which looks for Xbox installs,
        /// so tests have to give their computer here
        /// </summary>
        internal GameInstanceManager(IUser          user,
                                     IConfiguration configuration,
                                     SteamLibrary?  steamLib,
                                     IXboxSystem?   xboxSystem)
        {
            User = user;
            Configuration = configuration;
            this.steamLib = steamLib;
            this.xboxSystem = xboxSystem;
            // CWAN fork: the installer asks it
            InPlaceRules.FolderAt = InPlaceFolderAt;
            // CWAN fork: so does starting a game modded in place
            InPlaceHealth.AtLaunch = (inst, asker)
                => InPlaceHealth.MayLaunch(this, inst,
                                           ServiceLocator.Container.Resolve<RepositoryDataManager>(),
                                           asker);
            LoadInstances();
            LoadCacheSettings();
        }

        /// <summary>
        /// Returns the preferred game instance, or null if none can be found.
        ///
        /// This works by checking to see if we're in a game dir first, then the
        /// config for an autostart instance, then will try to auto-populate
        /// by scanning for the game.
        ///
        /// This *will not* touch the config if we find a portable install.
        ///
        /// This *will* run game instance autodetection if the config is empty.
        ///
        /// This *will* set the current instance, or throw an exception if it's already set.
        ///
        /// Returns null if we have multiple instances, but none of them are preferred.
        /// </summary>
        public GameInstance? GetPreferredInstance()
            => CurrentInstance ??= _GetPreferredInstance();

        private GameInstance? _GetPreferredInstance()
        {
            // First check if we're part of a portable install
            // Note that this *does not* register in the config.
            switch (KnownGames.knownGames.Select(g => GameInstance.PortableDir(g)
                                                      is string p
                                                      // CWAN fork: never treat a game source as a portable instance
                                                      && (g is not ICopyBasedGame
                                                          || CopyMetadata.LoadActive(p) != null)
                                                          ? new GameInstance(g, p,
                                                                             Properties.Resources.GameInstanceManagerPortable)
                                                          : null)
                                         .OfType<GameInstance>()
                                         .Where(i => i.Valid)
                                         .ToArray())
            {
                case { Length: 1 } insts:
                    return insts.Single();

                case { Length: > 1 } insts:
                    if (User.RaiseSelectionDialog(
                            string.Format(Properties.Resources.GameInstanceManagerSelectGamePrompt,
                                          string.Join(", ", insts.Select(i => i.GameDir)
                                                                 .Distinct()
                                                                 .Select(Platform.FormatPath))),
                            insts.Select(i => i.Game.ShortName)
                                 .ToArray())
                        is int selection and >= 0)
                    {
                        return insts[selection];
                    }
                    break;
            }

            // If we only know of a single instance, return that.
            if (instances.Count == 1
                // CWAN fork: one whose folder is gone still counts, or commands would
                // change another game than usual without asking
                && unavailable.Count == 0
                && instances.Values.Single() is { Valid: true } and var inst)
            {
                return inst;
            }

            // Return the autostart, if we can find it.
            // We check both null and "" as we can't write NULL to the config, so we write an empty string instead
            // This is necessary so we can indicate that the user wants to reset the current AutoStartInstance without clearing the config!
            if (Configuration.AutoStartInstance is { Length: > 0 } instName
                && instances.TryGetValue(instName, out GameInstance? autoInst)
                && autoInst.Valid)
            {
                return autoInst;
            }

            // If we know of no instances, try to find one.
            // Otherwise, we know of too many instances!
            // We don't know which one to pick, so we return null.
            return instances.Count == 0 ? FindAndRegisterDefaultInstances() : null;
        }

        /// <summary>
        /// Find and register default instances by running
        /// game autodetection code. Registers one per known game,
        /// uses first found as default.
        ///
        /// Returns the resulting game instance if found.
        /// </summary>
        public GameInstance? FindAndRegisterDefaultInstances()
        {
            if (instances.Count != 0)
            {
                throw new GameManagerKraken("Attempted to scan for defaults with instances");
            }
            var found = FindDefaultInstances();
            foreach (var inst in found)
            {
                log.DebugFormat("Registering {0} at {1}...",
                                inst.Name, inst.GameDir);
                AddInstance(inst);
            }
            return found.FirstOrDefault();
        }

        /// <summary>
        /// CWAN fork: the games whose installs are found and registered automatically.
        /// Only Wobbly Life, so this client doesn't register KSP or KSP2 installs
        /// (and create a CWAN folder in them) unless the user adds them by hand.
        /// A hand-added instance keeps its registry, settings and lock file in
        /// its own CWAN folder (<see cref="GameInstance.CkanDirName"/>), not in the
        /// CKAN folder an upstream CKAN uses for the same install.
        /// Copy-based games (Wobbly Life) are left out too: their installs are game sources,
        /// listed by <see cref="FindSources"/> and never registered as instances (D26).
        /// </summary>
        public static readonly IGame[] AutoDetectedGames =
            KnownGames.knownGames.Where(g => g is WobblyLife && g is not ICopyBasedGame).ToArray();

        /// <summary>
        /// Find installs of the games in <see cref="AutoDetectedGames"/>
        /// in the Steam libraries and the default macOS location
        /// </summary>
        public GameInstance[] FindDefaultInstances()
        {
            var found = AutoDetectedGames.SelectMany(g =>
                            SteamLibrary.Games
                                        .Select(sg => sg.Name is string name && sg.GameDir is DirectoryInfo dir
                                                          ? new Tuple<string, DirectoryInfo>(name, dir)
                                                          : null)
                                        .Append(g.MacPath() is DirectoryInfo dir
                                                    ? new Tuple<string, DirectoryInfo>(
                                                        string.Format(Properties.Resources.GameInstanceManagerAuto,
                                                                      g.ShortName),
                                                        dir)
                                                    : null)
                                        .OfType<Tuple<string, DirectoryInfo>>()
                                        .Select(tuple => tuple.Item1 != null && g.GameInFolder(tuple.Item2)
                                                       ? new GameInstance(g, tuple.Item2.FullName,
                                                                          tuple.Item1 ?? g.ShortName)
                                                       : null)
                                        .OfType<GameInstance>())
                                  .Where(inst => inst.Valid)
                                  .ToArray();
            foreach (var group in found.GroupBy(inst => inst.Name))
            {
                if (group.Count() > 1)
                {
                    // Make sure the names are unique
                    int index = 0;
                    foreach (var inst in group)
                    {
                        // Find an unused name
                        string name;
                        do
                        {
                            ++index;
                            name = $"{group.Key} ({++index})";
                        }
                        while (found.Any(other => other.Name == name));
                        inst.Name = name;
                    }
                }
            }
            return found;
        }

        /// <summary>
        /// Adds a game instance to config.
        /// </summary>
        /// <returns>The resulting GameInstance object</returns>
        /// <exception cref="NotGameDirKraken">Thrown if the instance is not a valid game instance.</exception>
        public GameInstance AddInstance(GameInstance instance)
        {
            if (instance.Valid)
            {
                string name = instance.Name;
                EnsureUniqueCopyId(instance, instances.Values);
                instances.Add(name, instance);
                // CWAN fork: never two entries for one folder, e.g. a deleted copy made again
                foreach (var gone in unavailable.Values.Where(u => SameDir(u.Item2, instance.GameDir))
                                                       .ToArray())
                {
                    unavailable.Remove(gone.Item1);
                }
                SaveInstances();
            }
            else
            {
                throw new NotGameDirKraken(instance.GameDir);
            }
            return instance;
        }

        /// <summary>
        /// Adds a game instance to config.
        /// </summary>
        /// <param name="path">The path of the instance</param>
        /// <param name="name">The name of the instance</param>
        /// <param name="user">IUser object for interaction</param>
        /// <returns>The resulting GameInstance object</returns>
        /// <exception cref="NotGameDirKraken">Thrown if the instance is not a valid game instance.</exception>
        public GameInstance? AddInstance(string path, string name, IUser user)
        {
            // CWAN fork
            path = XboxGameDirFor(path);
            var game = DetermineGame(new DirectoryInfo(path), user);
            RefuseSource(game, path);
            return game == null ? null : AddInstance(new GameInstance(game, path, name));
        }

        #region Game sources and copies (CWAN fork, D14, D26-D30)

        /// <summary>
        /// The game's per-user data folder, where saves live (see <see cref="CopySaves"/>)
        /// </summary>
        public string? UserDataDir(ICopyBasedGame game)
            => userDataDirOverride?.Invoke(game) ?? CopySaves.UserDataDir(game, SteamLibrary);

        /// <summary>For tests: where the per-user data folder is</summary>
        internal Func<ICopyBasedGame, string?>? userDataDirOverride;

        /// <summary>
        /// Every game source the client knows: Steam installs and the ones the user added
        /// </summary>
        public IReadOnlyList<GameSource> FindSources()
            => GameSource.Combine(SteamLibrary, Configuration, XboxInstalls);

        /// <summary>
        /// The Xbox app's installs of the game. Looking scans every drive, so it's done
        /// once, until <see cref="ForgetXboxInstalls"/>.
        /// </summary>
        public IReadOnlyList<XboxInstall> XboxInstalls
        {
            get
            {
                if (xboxInstalls == null)
                {
                    var unread   = new List<string>();
                    xboxInstalls = XboxLibrary.Find(XboxSystem ?? new WindowsXboxSystem(), unread);
                    xboxUnread   = unread;
                }
                return xboxInstalls;
            }
        }
        private IReadOnlyList<XboxInstall>? xboxInstalls;
        private IReadOnlyList<string>       xboxUnread = Array.Empty<string>();

        /// <summary>CWAN fork: whether <see cref="XboxInstalls"/> answers without a scan</summary>
        public bool XboxScanned => xboxInstalls != null;

        /// <summary>
        /// CWAN fork: the player pressed "Look again": forget what was found, in Steam's
        /// libraries and the Xbox app's. <see cref="FindSources"/> then scans again.
        /// </summary>
        public void LookAgain()
        {
            ForgetXboxInstalls();
            steamLib = null;
        }

        /// <summary>CWAN fork: after a scan failed, go on without Xbox installs</summary>
        public void SkipXboxScan()
        {
            xboxInstalls = Array.Empty<XboxInstall>();
        }

        /// <summary>For tests: the computer to look for Xbox installs on</summary>
        internal IXboxSystem? XboxSystem
        {
            get => xboxSystem;
            set
            {
                xboxSystem = value;
                ForgetXboxInstalls();
            }
        }
        private IXboxSystem? xboxSystem;

        /// <summary>Look for Xbox installs again the next time they're needed</summary>
        public void ForgetXboxInstalls()
        {
            xboxInstalls = null;
            lookedAgainFor.Clear();
        }

        /// <summary>
        /// What a folder whose instance.json says "in place", or that has the Xbox game's
        /// files, really is. Only <see cref="InPlaceFolder.TheGame"/> may be changed or played.
        /// </summary>
        public InPlaceFolder InPlaceFolderAt(string gameDir)
        {
            if (!Directory.Exists(gameDir))
            {
                return InPlaceFolder.CantTell;
            }
            var dir = CKANPathUtils.NormalizePath(Path.GetFullPath(gameDir));
            bool found() => XboxInstalls.Any(i => i.ContentDir.Equals(dir, Platform.PathComparison));
            if (found())
            {
                return InPlaceFolder.TheGame;
            }
            // It may have been installed, moved or plugged in since the last look
            if (lookedAgainFor.Add(dir))
            {
                xboxInstalls = null;
                if (found())
                {
                    return InPlaceFolder.TheGame;
                }
            }
            return !WobblyLife.IsXboxFolder(dir)
                   || xboxUnread.Any(root => root.Length == 0 || IsInside(dir, root))
                       ? InPlaceFolder.CantTell
                       : InPlaceFolder.HandCopy;
        }
        private readonly HashSet<string> lookedAgainFor = new HashSet<string>(Platform.PathComparer);

        /// <summary>
        /// The game folder of the Xbox install a picked folder stands for, else the folder
        /// </summary>
        private string XboxGameDirFor(string path)
            => XboxLibrary.Behind(path, XboxInstalls)?.ContentDir ?? path;

        /// <summary>
        /// True if the folder is a game source, which the client must never modify
        /// </summary>
        public bool IsSource(string path)
            => FindSources().Any(src => src.IsAt(path))
               // Also the half installed ones that FindSources leaves out
               || XboxLibrary.Behind(path, XboxInstalls) != null;

        public GameSource AddSource(string path)
        {
            // An Xbox install is listed already
            if (XboxLibrary.Behind(path, XboxInstalls) is XboxInstall install)
            {
                return new GameSource(KnownGames.knownGames.OfType<WobblyLife>().First(),
                                      install.ContentDir, GameSourceKind.Xbox, xbox: install);
            }
            var game = KnownGames.knownGames.OfType<ICopyBasedGame>()
                                 .FirstOrDefault(g => Directory.Exists(path)
                                                      && g.GameInFolder(new DirectoryInfo(path)));
            if (game == null)
            {
                throw new NotGameDirKraken(path);
            }
            if (CopyMetadata.LoadActive(path) != null)
            {
                throw new PathErrorKraken(path, string.Format(Properties.Resources.GameSourceIsCopy,
                                                              Platform.FormatPath(path)));
            }
            var source = new GameSource(game, path, GameSourceKind.Added);
            if (!FindSources().Any(src => src.IsAt(source.GameDir)))
            {
                Configuration.GameSources = Configuration.GameSources
                                                         .Append(source.GameDir)
                                                         .ToArray();
            }
            return source;
        }

        public void RemoveSource(string path)
        {
            Configuration.GameSources = Configuration.GameSources
                                                     .Where(p => !CKANPathUtils.NormalizePath(Path.GetFullPath(p))
                                                                               .Equals(CKANPathUtils.NormalizePath(Path.GetFullPath(path)),
                                                                                       Platform.PathComparison))
                                                     .ToArray();
        }

        /// <summary>
        /// Where a new copy goes unless the user picks a folder (D36)
        /// </summary>
        /// <param name="folder">The folder holding copies, see <see cref="CopyLocation.DefaultFolder(GameSource?, long)"/></param>
        /// <param name="name">The copy's name</param>
        public static string DefaultCopyPath(string folder, string name)
            => Path.Combine(folder,
                            string.Join("", name.Split(Path.GetInvalidFileNameChars())).Trim());

        /// <summary>
        /// The folder copies of this source go in by default (D36)
        /// </summary>
        public static string DefaultCopyFolder(GameSource source)
            => CopyLocation.DefaultFolder(source, CopySize(source));

        /// <summary>
        /// A name for a new copy of a source that isn't taken yet
        /// </summary>
        /// <param name="source">The source to copy</param>
        /// <param name="folder">The folder the copy goes in</param>
        public string SuggestCopyName(GameSource source, string folder)
            => SuggestCopyName(source.Version?.ToString() ?? "", folder);

        /// <summary>
        /// A free name for a modded copy of this game version
        /// </summary>
        /// <param name="version">The game version</param>
        /// <param name="folder">The folder the copy goes in</param>
        public string SuggestCopyName(string version, string folder)
        {
            var baseName = string.Format(Properties.Resources.GameSourceCopyName, version);
            var name = baseName;
            for (int i = 2; HasInstance(name) || Directory.Exists(DefaultCopyPath(folder, name)); ++i)
            {
                name = $"{baseName} ({i})";
            }
            return name;
        }

        /// <summary>
        /// Bytes a copy of the source needs
        /// </summary>
        public static long CopySize(GameSource source)
            => GameCopier.Plan(source.GameDir, source.Game.NotCopiedFromSource).TotalBytes;

        /// <summary>
        /// Make a modded copy of a game source: a full copy of the stock game files,
        /// its own id, a copy of the current saves, and the exact game version as its
        /// only compatible version. Registers and returns it.
        /// The required mod (ModdingToolkit) is still to be installed: see
        /// <see cref="CopyMetadata.PendingToolkitInstall"/>.
        /// </summary>
        public GameInstance CopyFromSource(GameSource               source,
                                           string                   newName,
                                           string                   newPath,
                                           IProgress<CopyProgress>? progress,
                                           CancellationToken        cancel)
        {
            RefuseXboxCopy(source);
            if (HasInstance(newName))
            {
                throw new InstanceNameTakenKraken(newName);
            }
            if (!source.Valid || source.Version == null)
            {
                throw new NotGameDirKraken(source.GameDir);
            }
            if (IsInside(newPath, source.GameDir))
            {
                throw new PathErrorKraken(newPath, Properties.Resources.GameCopierInsideSource);
            }
            var before = CheckSteamIdle(source, null);
            var plan   = GameCopier.Plan(source.GameDir, source.Game.NotCopiedFromSource);
            CKANPathUtils.CheckFreeSpace(new DirectoryInfo(newPath) switch
                                         {
                                             { Exists: true } di => di,
                                             var di              => di.Parent ?? di.Root,
                                         },
                                         plan.TotalBytes,
                                         Properties.Resources.GameInstanceManagerCloneNotEnoughFreeSpace);
            RefuseRegisteredFolder(newPath);
            log.InfoFormat("Copying {0} ({1} files) to {2}", source.GameDir, plan.Files.Count, newPath);
            var created = GameCopier.StartTarget(newPath);
            Guid? seededId = null;
            try
            {
                GameCopier.Copy(source.GameDir, newPath, plan, progress, cancel);
                CheckSteamIdle(source, before);
                var meta = new CopyMetadata()
                {
                    SourcePath            = source.GameDir,
                    SourceKind            = source.Kind,
                    Version               = source.Version.ToString(),
                    BuildHash             = source.BuildHash,
                    SteamManifest         = source.SteamManifest,
                    PendingToolkitInstall = true,
                };
                meta.Save(newPath);
                plan.Save(newPath);
                if (UserDataDir(source.Game) is string userData)
                {
                    seededId = meta.Id;
                    CopySaves.SeedFromGame(userData, meta.Id);
                }
                else
                {
                    log.Warn("Could not find the game's saves to copy; the copy starts with none");
                }
                GameCopier.FinishTarget(newPath);
                // Writes the compatible versions file with the exact version (D27)
                return AddInstance(new GameInstance(source.Game, newPath, newName));
            }
            catch
            {
                RemoveUnfinishedCopy(source.Game, newPath, created, seededId);
                throw;
            }
        }

        /// <summary>
        /// Neither the Xbox game nor a hand copy of it can be copied: the mods would
        /// go into the copy while Play starts the installed game
        /// </summary>
        private static void RefuseXboxCopy(GameSource source)
        {
            if (source.Kind == GameSourceKind.Xbox)
            {
                throw new Kraken(Properties.Resources.XboxCannotCopy);
            }
            if (WobblyLife.MayBeXbox(source.GameDir))
            {
                throw new Kraken(Properties.Resources.XboxCopyOfGame);
            }
        }

        /// <summary>
        /// A registered instance's folder is never a copy target, even if it
        /// still has the unfinished-copy marker
        /// </summary>
        private void RefuseRegisteredFolder(string newPath)
        {
            static string Norm(string p) => Path.GetFullPath(p).TrimEnd('/', '\\');
            if (instances.Values.Any(i => Norm(i.GameDir).Equals(Norm(newPath), Platform.PathComparison)))
            {
                throw new PathErrorKraken(newPath, string.Format(Properties.Resources.GameCopierTargetNotEmpty,
                                                                 Platform.FormatPath(newPath)));
            }
        }

        /// <summary>
        /// Don't leave a half-made copy behind, but only delete what we made
        /// </summary>
        private void RemoveUnfinishedCopy(ICopyBasedGame game, string newPath, bool created, Guid? seededId)
        {
            try
            {
                if (created)
                {
                    Directory.Delete(newPath, true);
                }
                else
                {
                    foreach (var entry in new DirectoryInfo(newPath).EnumerateFileSystemInfos())
                    {
                        if (entry is DirectoryInfo d)
                        {
                            d.Delete(true);
                        }
                        else
                        {
                            entry.Delete();
                        }
                    }
                }
                if (seededId is Guid id && UserDataDir(game) is string userData
                    && Directory.Exists(CopySaves.CopyDataDir(userData, id)))
                {
                    Directory.Delete(CopySaves.CopyDataDir(userData, id), true);
                }
            }
            catch (Exception exc)
            {
                log.Error($"Could not remove the unfinished copy at {newPath}", exc);
            }
        }

        /// <summary>
        /// CWAN fork (D32): make a modded copy of an older game build, downloaded from Steam.
        /// The copy belongs to the Steam source, so it can be upgraded from it later.
        /// </summary>
        /// <param name="steamSource">The Steam install of the game</param>
        /// <param name="build">The build to download, from the catalog's steam-depots.json</param>
        /// <param name="newName">Name of the new instance</param>
        /// <param name="newPath">Folder for the copy, new or empty</param>
        /// <param name="download">Downloads the build's depot manifest into the folder it's given</param>
        public GameInstance CopyFromSteamDepot(GameSource      steamSource,
                                               SteamDepotBuild build,
                                               string          newName,
                                               string          newPath,
                                               Action<string>  download)
        {
            if (HasInstance(newName))
            {
                throw new InstanceNameTakenKraken(newName);
            }
            var game = steamSource.Game;
            RefuseXboxCopy(steamSource);
            if (steamSource.Kind != GameSourceKind.Steam)
            {
                throw new NotGameDirKraken(steamSource.GameDir);
            }
            if (!build.SaveIsolation || build.ManifestFor(game.SteamDepotId.ToString()) is not string manifest)
            {
                throw new Kraken(string.Format(Properties.Resources.GameCopierBuildNotOffered, build.Description));
            }
            if (IsInside(newPath, steamSource.GameDir))
            {
                throw new PathErrorKraken(newPath, Properties.Resources.GameCopierInsideSource);
            }
            RefuseRegisteredFolder(newPath);
            // The installed build's size is the best estimate there is
            CKANPathUtils.CheckFreeSpace(new DirectoryInfo(newPath) switch
                                         {
                                             { Exists: true } di => di,
                                             var di              => di.Parent ?? di.Root,
                                         },
                                         steamSource.Valid ? CopySize(steamSource) : 0,
                                         Properties.Resources.GameInstanceManagerCloneNotEnoughFreeSpace);
            var created = GameCopier.StartTarget(newPath);
            Guid? seededId = null;
            try
            {
                log.InfoFormat("Downloading build {0} (manifest {1}) to {2}", build.Description, manifest, newPath);
                download(newPath);
                var state = Path.Combine(newPath, DepotDownloaderTool.StateFolder);
                if (Directory.Exists(state))
                {
                    Directory.Delete(state, true);
                }
                var dir     = new DirectoryInfo(newPath);
                var version = steamSource.Game.DetectVersion(dir)?.ToString();
                var hash    = game.DetectBuildHash(dir);
                if (version != build.Version
                    || (build.BuildHash != null && hash != build.BuildHash))
                {
                    throw new Kraken(string.Format(Properties.Resources.GameCopierWrongBuild,
                                                   build.Description,
                                                   GameSource.DescribeVersion(version, hash)));
                }
                var meta = new CopyMetadata()
                {
                    SourcePath            = steamSource.GameDir,
                    SourceKind            = GameSourceKind.SteamDepot,
                    Version               = version,
                    BuildHash             = hash,
                    SteamManifest         = manifest,
                    PendingToolkitInstall = true,
                };
                meta.Save(newPath);
                GameCopier.Plan(newPath, game.NotCopiedFromSource
                                             .Append(GameCopier.UnfinishedMarker)
                                             .ToList())
                          .Save(newPath);
                if (UserDataDir(steamSource.Game) is string userData)
                {
                    seededId = meta.Id;
                    CopySaves.SeedFromGame(userData, meta.Id);
                }
                GameCopier.FinishTarget(newPath);
                return AddInstance(new GameInstance(steamSource.Game, newPath, newName));
            }
            catch
            {
                RemoveUnfinishedCopy(steamSource.Game, newPath, created, seededId);
                throw;
            }
        }

        /// <summary>
        /// Steam must not be changing a Steam source's files while we copy them.
        /// Returns the build id seen, and throws if Steam is updating or the build changed
        /// since <paramref name="before"/>.
        /// </summary>
        private static ulong? CheckSteamIdle(GameSource source, ulong? before)
        {
            if (source.ReadSteamManifest() is not SteamAppManifest mf)
            {
                return null;
            }
            if (!mf.IsFullyInstalled || (before != null && before != mf.BuildId))
            {
                throw new Kraken(Properties.Resources.GameCopierSteamUpdating);
            }
            return mf.BuildId;
        }

        /// <summary>
        /// Clone a modded copy: a full copy (no links), a new id, and a copy of the
        /// original copy's saves
        /// </summary>
        private GameInstance CloneCopy(GameInstance existing, CopyMetadata meta,
                                       string newName, string newPath)
        {
            var game = (ICopyBasedGame)existing.Game;
            var skip = new string[]
            {
                $"{GameInstance.CkanDirName}/registry.locked",
                $"{GameInstance.CkanDirName}/playtime.json",
                $"{GameInstance.CkanDirName}/GUIConfig.json",
                $"{GameInstance.CkanDirName}/{InstanceUpgrader.RollbackDirName}",
                GameCopier.UnfinishedMarker,
            }.Concat(game.LeaveEmptyInClones)
             .ToArray();
            var plan = GameCopier.Plan(existing.GameDir, skip);
            CKANPathUtils.CheckFreeSpace(new DirectoryInfo(newPath) switch
                                         {
                                             { Exists: true } di => di,
                                             var di              => di.Parent ?? di.Root,
                                         },
                                         plan.TotalBytes,
                                         Properties.Resources.GameInstanceManagerCloneNotEnoughFreeSpace);
            RefuseRegisteredFolder(newPath);
            var created = GameCopier.StartTarget(newPath);
            var oldId = meta.Id;
            Guid? seededId = null;
            try
            {
                GameCopier.Copy(existing.GameDir, newPath, plan, null, CancellationToken.None);
                foreach (var dir in game.LeaveEmptyInClones)
                {
                    Directory.CreateDirectory(Path.Combine(newPath, dir));
                }
                meta.Id         = Guid.NewGuid();
                meta.CreatedUtc = DateTime.UtcNow;
                // The original's shortcuts start the original
                meta.Shortcuts  = null;
                meta.Save(newPath);
                if (UserDataDir(game) is string userData)
                {
                    seededId = meta.Id;
                    CopySaves.SeedFromCopy(userData, oldId, meta.Id);
                }
                GameCopier.FinishTarget(newPath);
                return AddInstance(new GameInstance(existing.Game, newPath, newName));
            }
            catch
            {
                RemoveUnfinishedCopy(game, newPath, created, seededId);
                throw;
            }
        }

        /// <summary>
        /// Two registered copies with the same id would share saves, e.g. after a copy
        /// folder was duplicated by hand. Give each later one its own id and a copy of the saves.
        /// </summary>
        private void FixDuplicateCopyIds()
        {
            var seen = new List<GameInstance>();
            foreach (var inst in instances.Values)
            {
                EnsureUniqueCopyId(inst, seen);
                seen.Add(inst);
            }
        }

        private void EnsureUniqueCopyId(GameInstance inst, IEnumerable<GameInstance> others)
        {
            if (inst.Game is not ICopyBasedGame
                || CopyMetadata.LoadActive(inst.GameDir) is not CopyMetadata meta)
            {
                return;
            }
            var dir = CKANPathUtils.NormalizePath(Path.GetFullPath(inst.GameDir));
            var twins = others.Where(o => o.Game is ICopyBasedGame
                                          && !CKANPathUtils.NormalizePath(Path.GetFullPath(o.GameDir))
                                                           .Equals(dir, Platform.PathComparison)
                                          && CopyMetadata.LoadActive(o.GameDir)?.Id == meta.Id)
                              .ToList();
            if (twins.Count == 0)
            {
                return;
            }
            // A game modded in place keeps its id, so it keeps its worlds:
            // the copies sharing it get new ones instead
            foreach (var changed in meta.InPlace ? twins : new List<GameInstance> { inst })
            {
                GiveNewCopyId(changed);
            }
        }

        private void GiveNewCopyId(GameInstance inst)
        {
            if (inst.Game is not ICopyBasedGame game
                || CopyMetadata.LoadActive(inst.GameDir) is not CopyMetadata meta)
            {
                return;
            }
            if (meta.InPlace)
            {
                log.WarnFormat("{0} has the same id as another modded game, but is modded in place; leaving it",
                               inst.Name);
                return;
            }
            var oldId = meta.Id;
            meta.Id = Guid.NewGuid();
            meta.Shortcuts = null;
            meta.Save(inst.GameDir);
            if (UserDataDir(game) is string userData)
            {
                CopySaves.SeedFromCopy(userData, oldId, meta.Id);
            }
            log.WarnFormat("Copy {0} had the same id as another copy; gave it its own id {1}",
                           inst.Name, meta.Id);
            User.RaiseMessage(Properties.Resources.GameCopyDuplicateId, inst.Name);
        }

        private void RefuseSource(IGame? game, string path)
        {
            if (game is not ICopyBasedGame || CopyMetadata.LoadActive(path) != null)
            {
                return;
            }
            // Going by its files, so an Xbox game the search missed is refused as well
            if (game is WobblyLife && WobblyLife.MayBeXbox(path))
            {
                throw new PathErrorKraken(path, InPlaceFolderAt(path) == InPlaceFolder.HandCopy
                                                    ? Properties.Resources.XboxCopyOfGame
                                                    : Properties.Resources.XboxCannotCopy);
            }
            if (IsSource(path))
            {
                throw new PathErrorKraken(path, string.Format(Properties.Resources.GameSourceNotInstance,
                                                              Platform.FormatPath(path)));
            }
        }

        private static bool IsInside(string path, string dir)
        {
            var p = CKANPathUtils.NormalizePath(Path.GetFullPath(path));
            var d = CKANPathUtils.NormalizePath(Path.GetFullPath(dir));
            return p.Equals(d, Platform.PathComparison)
                   || p.StartsWith(d + "/", Platform.PathComparison);
        }

        #endregion

        /// <summary>
        /// Clones an existing game installation.
        /// </summary>
        /// <param name="existingInstance">The game instance to clone.</param>
        /// <param name="newName">The name for the new instance.</param>
        /// <param name="newPath">The path where the new instance should be located.</param>
        /// <param name="shareStockFolders">True to make junctions or symlinks to stock folders instead of copying</param>
        /// <exception cref="InstanceNameTakenKraken">Thrown if the instance name is already in use.</exception>
        /// <exception cref="NotGameDirKraken">Thrown by AddInstance() if created instance is not valid, e.g. if something went wrong with copying.</exception>
        /// <exception cref="DirectoryNotFoundKraken">Thrown by CopyDirectory() if directory doesn't exist. Should never be thrown here.</exception>
        /// <exception cref="PathErrorKraken">Thrown by CopyDirectory() if the target folder already exists and is not empty.</exception>
        /// <exception cref="IOException">Thrown by CopyDirectory() if something goes wrong during the process.</exception>
        public GameInstance CloneInstance(GameInstance existingInstance,
                                          string       newName,
                                          string       newPath,
                                          bool         shareStockFolders = false)
            => CloneInstance(existingInstance, newName, newPath,
                             existingInstance.Game.LeaveEmptyInClones,
                             shareStockFolders);

        /// <summary>
        /// Clones an existing game installation.
        /// </summary>
        /// <param name="existingInstance">The game instance to clone.</param>
        /// <param name="newName">The name for the new instance.</param>
        /// <param name="newPath">The path where the new instance should be located.</param>
        /// <param name="leaveEmpty">Dirs whose contents should not be copied</param>
        /// <param name="shareStockFolders">True to make junctions or symlinks to stock folders instead of copying</param>
        /// <exception cref="InstanceNameTakenKraken">Thrown if the instance name is already in use.</exception>
        /// <exception cref="NotGameDirKraken">Thrown by AddInstance() if created instance is not valid, e.g. if something went wrong with copying.</exception>
        /// <exception cref="DirectoryNotFoundKraken">Thrown by CopyDirectory() if directory doesn't exist. Should never be thrown here.</exception>
        /// <exception cref="PathErrorKraken">Thrown by CopyDirectory() if the target folder already exists and is not empty.</exception>
        /// <exception cref="IOException">Thrown by CopyDirectory() if something goes wrong during the process.</exception>
        public GameInstance CloneInstance(GameInstance existingInstance,
                                          string       newName,
                                          string       newPath,
                                          string[]     leaveEmpty,
                                          bool         shareStockFolders = false)
        {
            if (HasInstance(newName))
            {
                throw new InstanceNameTakenKraken(newName);
            }
            if (!existingInstance.Valid)
            {
                throw new NotGameDirKraken(existingInstance.GameDir, string.Format(
                    Properties.Resources.GameInstanceCloneInvalid, existingInstance.Game.ShortName));
            }
            if (existingInstance.Game is ICopyBasedGame)
            {
                // CWAN fork: never hard-link or symlink into a copy (D28), never clone a source
                if (CopyMetadata.LoadActive(existingInstance.GameDir) is CopyMetadata meta)
                {
                    if (meta.InPlace)
                    {
                        throw new Kraken(Properties.Resources.XboxVersionFixed);
                    }
                    return CloneCopy(existingInstance, meta, newName, newPath);
                }
                RefuseSource(existingInstance.Game, existingInstance.GameDir);
            }

            CKANPathUtils.CheckFreeSpace(new DirectoryInfo(newPath) switch
                                         {
                                             { Exists: true } di => di,
                                             var di              => di.Parent ?? di.Root,
                                         },
                                         HardLink.GetDeviceIdentifiers(existingInstance.GameDir,
                                                                       newPath)
                                                 .Distinct()
                                                 .Count() > 1
                                             ? existingInstance.TotalSize
                                             : existingInstance.NonHardLinkableSize(leaveEmpty),
                                         Properties.Resources.GameInstanceManagerCloneNotEnoughFreeSpace);

            log.Debug("Copying directory.");
            Utilities.CopyDirectory(existingInstance.GameDir, newPath,
                                    new string[]
                                    {
                                        $"{GameInstance.CkanDirName}/registry.locked",
                                        $"{GameInstance.CkanDirName}/playtime.json",
                                        $"{GameInstance.CkanDirName}/GUIConfig.json",
                                    },
                                    shareStockFolders ? existingInstance.Game.StockFolders
                                                      : Array.Empty<string>(),
                                    leaveEmpty,
                                    new string[] { GameInstance.CkanDirName });

            // Add the new instance to the config
            return AddInstance(new GameInstance(existingInstance.Game, newPath, newName));
        }

        /// <summary>
        /// Create a new fake game instance
        /// </summary>
        /// <param name="game">The game of the new instance.</param>
        /// <param name="newName">The name for the new instance.</param>
        /// <param name="newPath">The location of the new instance.</param>
        /// <param name="version">The version of the new instance. Should have a build number.</param>
        /// <param name="dlcs">The IDlcDetector implementations for the DLCs that should be faked and the requested dlc version as a dictionary.</param>
        /// <exception cref="InstanceNameTakenKraken">Thrown if the instance name is already in use.</exception>
        /// <exception cref="NotGameDirKraken">Thrown by AddInstance() if created instance is not valid, e.g. if a write operation didn't complete for whatever reason.</exception>
        public GameInstance FakeInstance(IGame game, string newName, string newPath, GameVersion version,
                                         Dictionary<IDlcDetector, GameVersion>? dlcs = null)
        {
            var txFileMgr = new TxFileManager();
            using (TransactionScope transaction = CkanTransaction.CreateTransactionScope())
            {
                if (HasInstance(newName))
                {
                    throw new InstanceNameTakenKraken(newName);
                }

                if (!version.WithoutBuild.InBuildMap(game))
                {
                    throw new BadGameVersionKraken(string.Format(
                        Properties.Resources.GameInstanceFakeBadVersion, game.ShortName, version));
                }
                if (Directory.Exists(newPath) && (Directory.GetFiles(newPath).Length != 0 || Directory.GetDirectories(newPath).Length != 0))
                {
                    throw new BadInstallLocationKraken(Properties.Resources.GameInstanceFakeNotEmpty);
                }

                log.DebugFormat("Creating folder structure and text files at {0} for {1} version {2}", Path.GetFullPath(newPath), game.ShortName, version.ToString());

                // Create a game root directory, containing a GameData folder, a buildID.txt/buildID64.txt and a readme.txt
                txFileMgr.CreateDirectory(newPath);
                txFileMgr.CreateDirectory(Path.Combine(newPath, game.PrimaryModDirectoryRelative));
                game.RebuildSubdirectories(newPath);

                // KSP's fourth number is a build ID, stored in buildID.txt below.
                // Other games use all four numbers as their version.
                var anchorVersion = game is KerbalSpaceProgram ? version.WithoutBuild
                                                               : version;
                foreach (var anchor in game.InstanceAnchorFiles)
                {
                    txFileMgr.WriteAllBytes(Path.Combine(newPath, anchor),
                                            Encoding.UTF8.GetBytes(anchorVersion.ToString() ?? ""));
                }

                // Don't write the buildID.txts if we have no build, otherwise it would be -1.
                if (version.IsBuildDefined && game is KerbalSpaceProgram)
                {
                    foreach (var b in KspBuildIdVersionProvider.buildIDfilenames)
                    {
                        txFileMgr.WriteAllBytes(Path.Combine(newPath, b),
                                                Encoding.UTF8.GetBytes(string.Format("build id = {0}", version.Build)));
                    }
                }

                // Create the readme.txt WITHOUT build number
                txFileMgr.WriteAllBytes(Path.Combine(newPath, "readme.txt"),
                                        Encoding.UTF8.GetBytes(string.Format("Version {0}",
                                                     version.WithoutBuild.ToString())));

                // Create the needed folder structure and the readme.txt for DLCs that should be simulated.
                if (dlcs != null)
                {
                    foreach ((IDlcDetector dlcDetector, GameVersion dlcVersion) in dlcs)
                    {
                        if (!dlcDetector.AllowedOnBaseVersion(version))
                        {
                            throw new WrongGameVersionKraken(
                                version,
                                string.Format(Properties.Resources.GameInstanceFakeDLCNotAllowed,
                                    game.ShortName,
                                    dlcDetector.ReleaseGameVersion,
                                    dlcDetector.IdentifierBaseName));
                        }

                        string dlcDir = Path.Combine(newPath, dlcDetector.InstallPath());
                        txFileMgr.CreateDirectory(dlcDir);
                        txFileMgr.WriteAllBytes(
                            Path.Combine(dlcDir, "readme.txt"),
                            Encoding.UTF8.GetBytes(string.Format("Version {0}", dlcVersion)));
                    }
                }

                // Add the new instance to the config
                GameInstance new_instance = new GameInstance(game, newPath, newName);
                AddInstance(new_instance);
                transaction.Complete();
                return new_instance;
            }
        }

        /// <summary>
        /// Given a string returns a unused valid instance name by postfixing the string
        /// </summary>
        /// <returns> A unused valid instance name.</returns>
        /// <param name="name">The name to use as a base.</param>
        /// <exception cref="Kraken">Could not find a valid name.</exception>
        public string GetNextValidInstanceName(string name)
        {
            // Check if the current name is valid
            if (InstanceNameIsValid(name))
            {
                return name;
            }

            // Try appending a number to the name
            var validName = Enumerable.Repeat(name, 1000)
                .Select((s, i) => s + " (" + i + ")")
                .FirstOrDefault(InstanceNameIsValid);
            if (validName != null)
            {
                return validName;
            }

            // Check if a name with the current timestamp is valid
            validName = name + " (" + DateTime.Now + ")";

            if (InstanceNameIsValid(validName))
            {
                return validName;
            }

            // Give up
            throw new Kraken(Properties.Resources.GameInstanceNoValidName);
        }

        /// <summary>
        /// Check if the instance name is valid.
        /// </summary>
        /// <returns><c>true</c>, if name is valid, <c>false</c> otherwise.</returns>
        /// <param name="name">Name to check.</param>
        private bool InstanceNameIsValid(string name)
        {
            // Discard null, empty strings and white space only strings.
            // Look for the current name in the list of loaded instances.
            return !string.IsNullOrWhiteSpace(name) && !HasInstance(name);
        }

        /// <summary>
        /// Removes the instance from the config and saves.
        /// </summary>
        public void RemoveInstance(string name)
        {
            instances.Remove(name);
            unavailable.Remove(name);
            SaveInstances();
        }

        /// <summary>
        /// Renames an instance in the config and saves.
        /// </summary>
        public void RenameInstance(string from, string to)
        {
            if (from != to)
            {
                if (HasInstance(to))
                {
                    throw new InstanceNameTakenKraken(to);
                }
                if (unavailable.TryGetValue(from, out var entry))
                {
                    unavailable.Remove(from);
                    unavailable.Add(to, Tuple.Create(to, entry.Item2, entry.Item3));
                }
                else
                {
                    var inst = instances[from];
                    instances.Remove(from);
                    inst.Name = to;
                    instances.Add(to, inst);
                }
                SaveInstances();
            }
        }

        /// <summary>
        /// Sets the current instance.
        /// Throws an InvalidGameInstanceKraken if not found.
        /// </summary>
        public void SetCurrentInstance(string name)
        {
            if (!instances.TryGetValue(name, out GameInstance? inst))
            {
                throw new InvalidGameInstanceKraken(name);
            }
            else if (!inst.Valid)
            {
                throw new NotGameDirKraken(inst.GameDir);
            }
            else
            {
                SetCurrentInstance(inst);
            }
        }

        public void SetCurrentInstance(GameInstance? instance)
        {
            var prev = CurrentInstance;
            // Don't try to Dispose a null CurrentInstance.
            if (prev != null && !prev.Equals(instance))
            {
                // Dispose of the old registry manager to release the registry
                // (without accidentally locking/loading/etc it).
                RegistryManager.DisposeInstance(prev);
            }
            CurrentInstance = instance;
            InstanceChanged?.Invoke(prev, instance);
        }

        public void SetCurrentInstanceByPath(string path)
        {
            if (InstanceAt(path) is GameInstance inst)
            {
                SetCurrentInstance(inst);
            }
        }

        public GameInstance? InstanceAt(string path)
        {
            // CWAN fork
            path = XboxGameDirFor(path);
            var di = new DirectoryInfo(path);
            if (DetermineGame(di, User) is IGame game)
            {
                RefuseSource(game, path);
                var inst = new GameInstance(game, path,
                                            Properties.Resources.GameInstanceByPathName);
                if (inst.Valid)
                {
                    return inst;
                }
                else
                {
                    throw new NotGameDirKraken(inst.GameDir);
                }
            }
            return null;
        }

        /// <summary>
        /// Sets the autostart instance in the config and saves it.
        /// </summary>
        public void SetAutoStart(string name)
        {
            if (!HasInstance(name))
            {
                throw new InvalidGameInstanceKraken(name);
            }
            else if (unavailable.TryGetValue(name, out var gone))
            {
                // CWAN fork
                throw new NotGameDirKraken(gone.Item2);
            }
            else if (!instances[name].Valid)
            {
                throw new NotGameDirKraken(instances[name].GameDir);
            }
            Configuration.AutoStartInstance = name;
        }

        public bool HasInstance(string name)
            => instances.ContainsKey(name) || unavailable.ContainsKey(name);


        public void ClearAutoStart()
        {
            Configuration.AutoStartInstance = null;
        }

        private void LoadInstances()
        {
            log.Info("Loading game instances");

            instances.Clear();
            unavailable.Clear();

            // CWAN fork: the folders looked at, and whether an entry has a new folder
            var looked = new HashSet<string>(Platform.PathComparer);
            var moved  = false;
            var listed = Configuration.GetInstances().ToArray();
            foreach (Tuple<string, string, string> instance in listed)
            {
                var name = instance.Item1;
                var path = instance.Item2;
                var gameName = instance.Item3;
                try
                {
                    var game = KnownGames.GameByShortName(gameName)
                               ?? KnownGames.knownGames.First();
                    log.DebugFormat("Loading {0} from {1}", name, Platform.FormatPath(path));
                    if (game is ICopyBasedGame)
                    {
                        // CWAN fork: before the instance is made, which writes into the folder
                        var (action, dir) = BeforeLoad(path);
                        if (action != LoadAction.Unavailable)
                        {
                            looked.Add(NormalizedDir(dir));
                        }
                        // CWAN fork: a game whose mods were removed is a plain source again,
                        // and leaves the config at the next save
                        if (action == LoadAction.Drop)
                        {
                            log.InfoFormat("{0} has no mods anymore, not listing it", name);
                            continue;
                        }
                        var newFolder = dir != path;
                        // Never two entries for one folder
                        if (newFolder
                            && listed.Select(other => other.Item2)
                                     .Concat(instances.Values.Select(i => i.GameDir))
                                     .Any(other => NormalizedDir(other).Equals(NormalizedDir(dir),
                                                                               Platform.PathComparison)))
                        {
                            log.InfoFormat("The game of {0} moved, and has another entry already", name);
                            moved = true;
                            continue;
                        }
                        // Making the instance would create a deleted copy's folder again
                        if (action == LoadAction.Unavailable || !Directory.Exists(dir))
                        {
                            log.InfoFormat("The folder of {0} is gone, keeping the entry", name);
                            unavailable[name] = instance;
                            continue;
                        }
                        moved |= newFolder;
                        path = dir;
                    }
                    // Add unconditionally, sort out invalid instances downstream
                    instances.Add(name, new GameInstance(game, path, name));
                }
                catch (Exception exc)
                {
                    // Skip malformed instances (e.g. empty path)
                    log.Error($"Failed to load game instance with name=\"{name}\" path=\"{path}\" game=\"{gameName}\"",
                        exc);
                    // CWAN fork: e.g. a copy on an unplugged drive. The list may be saved
                    // without the player doing anything, so don't lose it.
                    if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(path)
                        && !instances.ContainsKey(name))
                    {
                        unavailable[name] = instance;
                    }
                }
            }
            try
            {
                FixDuplicateCopyIds();
            }
            catch (Exception exc)
            {
                log.Error("Could not check copies for duplicate ids", exc);
            }
            try
            {
                RegisterModdedXboxGames(looked);
                if (moved)
                {
                    SaveInstances();
                }
            }
            catch (Exception exc)
            {
                log.Error("Could not check the Xbox games", exc);
            }
        }

        /// <summary>
        /// CWAN fork: look again at the entries whose folder was gone, and at no others: the
        /// drive may be back, or the Xbox app done. Call it after <see cref="LookAgain"/> and
        /// <see cref="FindSources"/>, off the UI thread.
        /// It writes what loading the list at start writes, only where the game is there:
        /// a damaged game's mods are switched off (never on), a missing instance.json or
        /// registry comes back from the mirror, and CWAN's own folder is completed.
        /// It never makes a game folder. An entry that can't be loaded stays as it is.
        /// </summary>
        /// <returns>Puts what was found in the list. Call it on the UI thread.</returns>
        public Action RecheckUnavailable()
        {
            var found = new List<(string name, GameInstance? inst)>();
            var known = instances.Values.ToList();
            var moved = false;
            foreach (var (name, path, gameName) in Unavailable)
            {
                try
                {
                    var game = KnownGames.GameByShortName(gameName)
                               ?? KnownGames.knownGames.First();
                    var action = LoadAction.Load;
                    var dir    = path;
                    if (game is ICopyBasedGame)
                    {
                        // Not this class's BeforeLoad, which loads the entry after an error
                        (action, dir) = InPlaceHealth.BeforeLoad(this, path, InPlaceMirror.Default());
                    }
                    if (action == LoadAction.Drop)
                    {
                        found.Add((name, null));
                        continue;
                    }
                    if (action == LoadAction.Unavailable
                        || !Directory.Exists(dir)
                        || !game.GameInFolder(new DirectoryInfo(dir)))
                    {
                        continue;
                    }
                    if (known.Any(i => SameDir(i.GameDir, dir)))
                    {
                        // Never two entries for one folder
                        moved = true;
                        found.Add((name, null));
                        continue;
                    }
                    var inst = new GameInstance(game, dir, name);
                    EnsureUniqueCopyId(inst, known);
                    moved |= dir != path;
                    known.Add(inst);
                    found.Add((name, inst));
                }
                catch (Exception exc)
                {
                    log.Warn($"{name} in {path} still can't be loaded", exc);
                }
            }
            return () =>
            {
                foreach (var (name, inst) in found)
                {
                    if (unavailable.Remove(name) && inst != null)
                    {
                        instances[name] = inst;
                    }
                }
                if (moved)
                {
                    SaveInstances();
                }
            };
        }

        private static bool SameDir(string a, string b)
            => NormalizedDir(a).Equals(NormalizedDir(b), Platform.PathComparison);

        private static string NormalizedDir(string path)
            => Utilities.DefaultIfThrows(() => CKANPathUtils.NormalizePath(Path.GetFullPath(path)))
               ?? path;

        /// <summary>CWAN fork: see <see cref="InPlaceHealth.BeforeLoad"/></summary>
        private (LoadAction action, string dir) BeforeLoad(string path)
        {
            try
            {
                var (action, dir) = InPlaceHealth.BeforeLoad(this, path, InPlaceMirror.Default());
                return (action, dir);
            }
            catch (Exception exc)
            {
                // Load it as it is: the games window must still show it
                log.Error($"Could not check {path}", exc);
                return (LoadAction.Load, path);
            }
        }

        /// <summary>
        /// CWAN fork: modding is on for everybody who uses the computer, so a game another
        /// Windows user turned it on for is listed without a question
        /// </summary>
        private void RegisterModdedXboxGames(HashSet<string> looked)
        {
            if (!MayHaveModdedXboxGame())
            {
                // Don't wake every drive at each start of a computer without the Xbox game
                return;
            }
            var game = KnownGames.knownGames.OfType<WobblyLife>().First();
            foreach (var install in XboxInstalls)
            {
                var dir = NormalizedDir(install.ContentDir);
                try
                {
                    if (!looked.Contains(dir))
                    {
                        InPlaceHealth.Look(this, dir, InPlaceMirror.Default(), false);
                    }
                    if (CopyMetadata.Read(dir).State != FolderState.InPlace
                        || instances.Values.Any(i => NormalizedDir(i.GameDir).Equals(dir, Platform.PathComparison)))
                    {
                        continue;
                    }
                    var name = Properties.Resources.XboxInstanceName;
                    for (var i = 2; HasInstance(name); ++i)
                    {
                        name = $"{Properties.Resources.XboxInstanceName} {i}";
                    }
                    AddInstance(new GameInstance(game, dir, name));
                }
                catch (Exception exc)
                {
                    log.Error($"Could not list the game in {dir}", exc);
                }
            }
        }

        private bool MayHaveModdedXboxGame()
        {
            try
            {
                return InPlaceMirror.Default().KnowsAnyGame()
                       || (XboxSystem ?? new WindowsXboxSystem())
                              .PackageRegisteredForUser(XboxConstants.PackageName, out _);
            }
            catch (Exception exc)
            {
                log.Warn("Could not check whether the Xbox game is installed", exc);
                return true;
            }
        }

        /// <summary>
        /// CWAN fork: entries of the list whose folder is gone, e.g. on an unplugged drive,
        /// as name, folder and game. They are kept, but aren't instances.
        /// </summary>
        public IReadOnlyCollection<Tuple<string, string, string>> Unavailable => unavailable.Values.ToArray();
        private readonly SortedList<string, Tuple<string, string, string>> unavailable =
            new SortedList<string, Tuple<string, string, string>>();

        private void SaveInstances()
        {
            Configuration.SetRegistryToInstances(instances, unavailable.Values);
            LoaderSwitch.OnStep("config saved");
        }

        private void LoadCacheSettings()
        {
            if (Configuration.DownloadCacheDir != null
                && !Directory.Exists(Configuration.DownloadCacheDir))
            {
                try
                {
                    Directory.CreateDirectory(Configuration.DownloadCacheDir);
                }
                catch
                {
                    // Can't create the configured directory, try reverting it to the default
                    Configuration.DownloadCacheDir = null;
                    Directory.CreateDirectory(DefaultDownloadCacheDir);
                }
            }

            var progress = new ProgressImmediate<int>(p => {});
            if (!TrySetupCache(Configuration.DownloadCacheDir,
                               progress,
                               out string? failReason)
                && Configuration.DownloadCacheDir is { Length: > 0 })
            {
                log.ErrorFormat("Cache not found at configured path {0}: {1}",
                                Configuration.DownloadCacheDir, failReason ?? "");
                // Fall back to default path to minimize chance of ending up in an invalid state at startup
                TrySetupCache(null, progress, out _);
            }
        }

        /// <summary>
        /// Switch to using a download cache in a new location
        /// </summary>
        /// <param name="path">Location of folder for new cache</param>
        /// <param name="progress">Progress object to report progress to</param>
        /// <param name="failureReason">Contains a human readable failure message if the setup failed</param>
        /// <returns>
        /// true if successful, false otherwise
        /// </returns>
        public bool TrySetupCache(string?        path,
                                  IProgress<int> progress,
                                  [NotNullWhen(false)]
                                  out string?    failureReason)
        {
            var origPath  = Configuration.DownloadCacheDir;
            var origCache = Cache;
            try
            {
                if (path is { Length: > 0 })
                {
                    Cache = new NetModuleCache(this, path);
                    if (path != origPath)
                    {
                        Configuration.DownloadCacheDir = path;
                    }
                }
                else
                {
                    Directory.CreateDirectory(DefaultDownloadCacheDir);
                    Cache = new NetModuleCache(this, DefaultDownloadCacheDir);
                    Configuration.DownloadCacheDir = null;
                }
                if (origPath != null && origCache != null && path != origPath)
                {
                    origCache.GetSizeInfo(out _, out long oldNumBytes, out _);
                    Cache.GetSizeInfo(out _, out _, out long? bytesFree);

                    if (oldNumBytes > 0)
                    {
                        switch (User.RaiseSelectionDialog(
                                    bytesFree.HasValue
                                        ? string.Format(Properties.Resources.GameInstanceManagerCacheMigrationPrompt,
                                                        CkanModule.FmtSize(oldNumBytes),
                                                        CkanModule.FmtSize(bytesFree.Value))
                                        : string.Format(Properties.Resources.GameInstanceManagerCacheMigrationPromptFreeSpaceUnknown,
                                                        CkanModule.FmtSize(oldNumBytes)),
                                    oldNumBytes < (bytesFree ?? 0) ? 0 : 2,
                                    Properties.Resources.GameInstanceManagerCacheMigrationMove,
                                    Properties.Resources.GameInstanceManagerCacheMigrationDelete,
                                    Properties.Resources.GameInstanceManagerCacheMigrationOpen,
                                    Properties.Resources.GameInstanceManagerCacheMigrationNothing,
                                    Properties.Resources.GameInstanceManagerCacheMigrationRevert))
                        {
                            case 0:
                                if (oldNumBytes < bytesFree)
                                {
                                    Cache.MoveFrom(new DirectoryInfo(origPath), progress);
                                    CacheChanged?.Invoke(origCache);
                                    origCache.Dispose();
                                }
                                else
                                {
                                    User.RaiseError(Properties.Resources.GameInstanceManagerCacheMigrationNotEnoughFreeSpace);
                                    // Abort since the user picked an option that doesn't work
                                    Cache = origCache;
                                    Configuration.DownloadCacheDir = origPath;
                                    failureReason = "";
                                }
                                break;

                            case 1:
                                origCache.RemoveAll();
                                CacheChanged?.Invoke(origCache);
                                origCache.Dispose();
                                break;

                            case 2:
                                Utilities.OpenFileBrowser(origPath);
                                Utilities.OpenFileBrowser(Configuration.DownloadCacheDir ?? DefaultDownloadCacheDir);
                                CacheChanged?.Invoke(origCache);
                                origCache.Dispose();
                                break;

                            case 3:
                                CacheChanged?.Invoke(origCache);
                                origCache.Dispose();
                                break;

                            case -1:
                            case 4:
                                Cache = origCache;
                                Configuration.DownloadCacheDir = origPath;
                                failureReason = "";
                                return false;
                        }
                    }
                    else
                    {
                        CacheChanged?.Invoke(origCache);
                        origCache.Dispose();
                    }
                }
                failureReason = null;
                return true;
            }
            catch (DirectoryNotFoundKraken)
            {
                Cache = origCache;
                Configuration.DownloadCacheDir = origPath;
                failureReason = string.Format(Properties.Resources.GameInstancePathNotFound, path);
                return false;
            }
            catch (Exception ex)
            {
                Cache = origCache;
                Configuration.DownloadCacheDir = origPath;
                failureReason = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Releases all resource used by the <see cref="GameInstance"/> object.
        /// </summary>
        /// <remarks>Call <see cref="Dispose"/> when you are finished using the <see cref="GameInstance"/>. The <see cref="Dispose"/>
        /// method leaves the <see cref="GameInstance"/> in an unusable state. After calling <see cref="Dispose"/>, you must
        /// release all references to the <see cref="GameInstance"/> so the garbage collector can reclaim the memory that
        /// the <see cref="GameInstance"/> was occupying.</remarks>
        public void Dispose()
        {
            Cache?.Dispose();
            Cache = null;

            // Attempting to dispose of the related RegistryManager object here is a bad idea, it cause loads of failures
            GC.SuppressFinalize(this);
        }

        public static bool IsGameInstanceDir(DirectoryInfo path)
            => KnownGames.knownGames.Any(g => g.GameInFolder(path));

        /// <summary>
        /// Tries to determine the game that is installed at the given path
        /// </summary>
        /// <param name="path">A DirectoryInfo of the path to check</param>
        /// <param name="user">IUser object for interaction</param>
        /// <returns>An instance of the matching game or null if the user cancelled</returns>
        /// <exception cref="NotGameDirKraken">Thrown when no games found</exception>
        public IGame? DetermineGame(DirectoryInfo path, IUser user)
            => KnownGames.knownGames.Where(g => g.GameInFolder(path))
                                    .ToArray()
               switch
               {
                   { Length: 0 }       => throw new NotGameDirKraken(path.FullName),
                   { Length: 1 } games => games.Single(),
                   var games => user.RaiseSelectionDialog(
                                    string.Format(Properties.Resources.GameInstanceManagerSelectGamePrompt,
                                                  Platform.FormatPath(path.FullName)),
                                    games.Select(g => g.ShortName)
                                         .ToArray())
                                is int selection and >= 0
                                    ? games[selection]
                                    : null
               };

        public static readonly string DefaultDownloadCacheDir =
            Path.Combine(CKANPathUtils.AppDataPath, "downloads");
    }
}
