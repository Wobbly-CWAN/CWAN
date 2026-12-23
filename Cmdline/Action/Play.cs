using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;

using Autofac;
using log4net;
using Newtonsoft.Json.Linq;

using CKAN.Configuration;
using CKAN.Games;
using CKAN.Instances;
using CKAN.IO;

namespace CKAN.CmdLine
{
    /// <summary>
    /// CWAN fork (D35): "cwan play [name, id or folder] [--from-shortcut]" starts a modded
    /// copy without CWAN's window, for desktop and menu shortcuts. It starts Steam if needed,
    /// checks the copy's mod loader and toolkit from its files (so it never takes the registry
    /// lock from an open CWAN), starts what the copy's Play button would, and waits for the
    /// game to quit to record playtime.
    /// It runs before the usual option parsing: from a shortcut there's no console, so
    /// problems go to message boxes and nothing waits for a key.
    /// </summary>
    public static class Play
    {
        public const string Verb = "play";

        [ExcludeFromCodeCoverage]
        public static int Run(string[] args)
        {
            var fromShortcut = args.Contains(CopyShortcuts.FromShortcutOption);
            var target       = args.Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
            var user         = MakeUser(fromShortcut);
            try
            {
                var manager = new GameInstanceManager(user, ServiceLocator.Container.Resolve<IConfiguration>());
                if (Find(manager, target) is not CKAN.GameInstance inst)
                {
                    user.RaiseError(Properties.Resources.PlayNoInstance, target ?? "");
                    return Exit.ERROR;
                }
                #if NETFRAMEWORK || WINDOWS
                // CWAN fork: from a shortcut there is nowhere else to read them
                #if NET5_0_OR_GREATER
                if (OperatingSystem.IsWindowsVersionAtLeast(6, 1)
                    && user is GUI.MessageBoxUser boxes && CopyMetadata.IsInPlaceGame(inst.GameDir))
                #else
                if (user is GUI.MessageBoxUser boxes && CopyMetadata.IsInPlaceGame(inst.GameDir))
                #endif
                {
                    boxes.ShowMessages = true;
                }
                #endif
                // CWAN fork: a game modded in place is looked at first
                var check = InPlaceHealth.BeforePlay(manager, inst,
                                                     ServiceLocator.Container.Resolve<RepositoryDataManager>(),
                                                     user);
                check.Show(user, true);
                if (!check.CanPlay)
                {
                    if (check.Question != CheckQuestion.None || check.Problem?.Code == ProblemCode.T23)
                    {
                        user.RaiseError("{0}", Properties.Resources.InstanceRepairHint);
                    }
                    return Exit.ERROR;
                }
                // CWAN fork: before any question about the start
                if (InPlaceHealth.WhyNotStart(manager, inst,
                                              ServiceLocator.Container.Resolve<RepositoryDataManager>())
                    is string why)
                {
                    user.RaiseError("{0}", why);
                    return Exit.ERROR;
                }
                if (inst.Game is not ICopyBasedGame game
                    || CopyMetadata.LoadActive(inst.GameDir) == null)
                {
                    user.RaiseError(Properties.Resources.PlayNotACopy, inst.Name);
                    return Exit.ERROR;
                }
                if (ProblemWith(inst, game) is string problem)
                {
                    user.RaiseError("{0}", problem);
                    return Exit.ERROR;
                }
                if (!HarmfulCheck.ReadyToPlay(inst, user, fromShortcut, args.Contains("--headless")))
                {
                    // The player chose not to start it
                    return Exit.ERROR;
                }
                // CWAN fork: here and not in PrepareLaunch, as the window asks about it. Before
                // that last look, as from a shortcut this is a box that may stay open for long.
                if (InPlaceHealth.SlowStartNotice(inst) is string slow)
                {
                    user.RaiseMessage("{0}", slow);
                }
                if (!inst.PrepareLaunch(user))
                {
                    // The reason has been shown
                    return Exit.ERROR;
                }
                if (CommandLines(inst, manager.SteamLibrary).FirstOrDefault() is not string command)
                {
                    user.RaiseError(Properties.Resources.PlayNoCommandLine, inst.Name);
                    return Exit.ERROR;
                }
                log.InfoFormat("Starting {0} from {1}", command, inst.GameDir);
                using (var exited = new ManualResetEventSlim())
                {
                    if (!inst.PlayGame(command, user, exited.Set))
                    {
                        return Exit.ERROR;
                    }
                    // CWAN fork: a repair above may hold the registry, which CWAN's window
                    // would then be refused while the game runs
                    if (CopyMetadata.IsInPlaceGame(inst.GameDir))
                    {
                        RegistryManager.DisposeInstance(inst);
                    }
                    // Stay until the game quits, so its playtime is recorded
                    exited.Wait();
                    // CWAN fork: and until it is said why it never appeared, or had no mods
                    inst.Launching?.Wait();
                }
                return Exit.OK;
            }
            catch (Exception exc)
            {
                log.Error("Play failed", exc);
                user.RaiseError(Properties.Resources.PlayFailed, exc.Message);
                return Exit.ERROR;
            }
        }

        /// <returns>Why this copy can't be started, or null if it can</returns>
        internal static string? ProblemWith(CKAN.GameInstance inst, ICopyBasedGame game)
            // Halfway through, the folder has files of two game versions. Only CWAN's window
            // asks what to do about it.
            => File.Exists(UpgradeJournal.PathIn(inst.GameDir))
                   ? string.Format(Properties.Resources.PlayUnfinishedUpgrade, inst.Name)
                   // CWAN fork: without mods it is the normal game, with no loader to miss
                   : InPlaceHealth.IsNormalGame(inst)
                       ? null
                       : game.PlayProblem(inst.GameDir);

        /// <summary>
        /// The instance to start: a folder, an instance name, a copy's id, or the default instance
        /// </summary>
        [ExcludeFromCodeCoverage]
        private static CKAN.GameInstance? Find(GameInstanceManager manager, string? target)
        {
            if (target == null)
            {
                return manager.CurrentInstance ?? manager.GetPreferredInstance();
            }
            var instances = manager.Instances.Values;
            if (Directory.Exists(target))
            {
                var full = CKANPathUtils.NormalizePath(Path.GetFullPath(target));
                return instances.FirstOrDefault(i => CKANPathUtils.NormalizePath(Path.GetFullPath(i.GameDir))
                                                                  .Equals(full, Platform.PathComparison))
                       // A copy CWAN doesn't list (e.g. its config was reset) still has its files
                       ?? (CopyMetadata.LoadActive(target) != null ? manager.InstanceAt(target) : null);
            }
            return manager.Instances.TryGetValue(target, out CKAN.GameInstance? byName)
                       ? byName
                       : Guid.TryParse(target, out Guid id)
                           ? instances.FirstOrDefault(i => CopyMetadata.LoadActive(i.GameDir)?.Id == id)
                           : null;
        }

        /// <summary>
        /// The copy's command lines as its Play button has them: the player's own list
        /// if they've edited it in CWAN, else the game's defaults
        /// </summary>
        public static IEnumerable<string> CommandLines(CKAN.GameInstance inst, SteamLibrary steamLib)
        {
            var saved = Utilities.DefaultIfThrows(
                            () => JObject.Parse(File.ReadAllText(Path.Combine(inst.CkanDir, "GUIConfig.json")))
                                         ["CommandLines"]
                                         ?.Values<string>()
                                         .OfType<string>()
                                         .Where(c => !string.IsNullOrWhiteSpace(c))
                                         .ToArray());
            return saved is { Length: > 0 }
                       ? saved
                       : inst.Game.DefaultCommandLines(steamLib, new DirectoryInfo(inst.GameDir));
        }

        [ExcludeFromCodeCoverage]
        private static IUser MakeUser(bool fromShortcut)
        {
            #if NETFRAMEWORK || WINDOWS
            #if NET5_0_OR_GREATER
            if (fromShortcut && OperatingSystem.IsWindowsVersionAtLeast(6, 1))
            #else
            // Mono's WinForms shows these on Linux too
            if (fromShortcut)
            #endif
            {
                // The shortcut starts the console minimised; let it go
                GUI.Util.HideConsoleWindow();
                return new GUI.MessageBoxUser();
            }
            #endif
            return new ConsoleUser(fromShortcut);
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(Play));
    }
}
