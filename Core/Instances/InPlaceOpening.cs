using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

using CKAN.Games.WobblyLife;

namespace CKAN.Instances
{
    /// <summary>CWAN fork: how a window's look at a game modded in place ended</summary>
    public sealed class InPlaceOpened
    {
        internal InPlaceOpened(RegistryManager? regMgr, CheckResult check)
        {
            RegMgr = regMgr;
            Check  = check;
        }

        /// <summary>
        /// The game's registry, null if it must not be opened: the mods were just removed,
        /// or opening it would write an empty one where the real one belongs
        /// </summary>
        public RegistryManager? RegMgr { get; }

        public CheckResult Check { get; }
    }

    public static partial class InPlaceHealth
    {
        /// <summary>
        /// What a window does to open a game modded in place: look at it, say what was
        /// found, ask the one question and repair on a yes. While the mods stay off after
        /// a failed repair, offer to try again or to remove them all. The registry is
        /// opened only after the look, which may have to restore it first.
        /// </summary>
        /// <param name="manager">Knows the Xbox installs, and has the download cache</param>
        /// <param name="inst">The game</param>
        /// <param name="repoData">The catalogs</param>
        /// <param name="user">Shows problems and a repair's progress</param>
        /// <param name="asker">Shows news and asks the questions</param>
        /// <param name="mirror">What was kept outside the game</param>
        /// <param name="repositories">The catalogs of a game whose list was lost</param>
        /// <param name="userAgent">For downloads</param>
        /// <param name="cancelToken">Cancels a repair</param>
        /// <param name="installsToolkit">
        /// Whether the window goes on to a first install that isn't done yet. Then that is
        /// the next step and no error.
        /// </param>
        /// <exception cref="RegistryInUseKraken">Another CWAN has the game</exception>
        public static InPlaceOpened OpenInWindow(GameInstanceManager              manager,
                                                 GameInstance                     inst,
                                                 RepositoryDataManager            repoData,
                                                 IUser                            user,
                                                 IInPlaceAsker                    asker,
                                                 InPlaceMirror?                   mirror       = null,
                                                 IReadOnlyCollection<Repository>? repositories = null,
                                                 string?                          userAgent    = null,
                                                 CancellationToken                cancelToken  = default,
                                                 bool                             installsToolkit = false)
        {
            mirror ??= InPlaceMirror.Default();
            var check = Check(manager, inst, repoData, user, true, mirror, repositories,
                              userAgent, cancelToken);
            var session = new Session(manager, inst, repoData, user, asker, check, mirror,
                                      repositories, userAgent, cancelToken);
            var off = check.Question == CheckQuestion.None
                      && check.Problem?.Code == ProblemCode.T23;
            Say(asker, check.Messages, check.KeptDir);
            if (off)
            {
                session.ModsOff(check.Problem!, false);
            }
            else if (installsToolkit && check.Problem is { FirstInstall: true })
            {
                user.RaiseMessage("{0}", check.Problem.Text);
            }
            else if (check.Problem != null)
            {
                user.RaiseError("{0}", check.Problem.Text);
            }
            if (!SafeToOpen(inst, check, mirror))
            {
                return new InPlaceOpened(null, check);
            }
            var regMgr = RegistryManager.Instance(inst, repoData, repositories);
            if (check.Question != CheckQuestion.None
                && check.QuestionText != null
                && manager.Cache != null
                && asker.PutRight(check.Question, check.QuestionText))
            {
                session.Repair(false);
            }
            // The repair may have removed all mods
            return new InPlaceOpened(check.Unmodded ? null : regMgr, check);
        }

        /// <summary>
        /// The first look when a window's Play button is used on a game modded in place,
        /// which may repair it, and so belongs on a screen that shows the progress. While
        /// the mods are off the player is told and offered the repair, else asked once
        /// about the same missing files.
        /// </summary>
        /// <returns>CanPlay says whether to go on to the start</returns>
        public static CheckResult PlayInWindow(GameInstanceManager              manager,
                                               GameInstance                     inst,
                                               RepositoryDataManager            repoData,
                                               IUser                            user,
                                               IInPlaceAsker                    asker,
                                               InPlaceMirror?                   mirror       = null,
                                               IReadOnlyCollection<Repository>? repositories = null,
                                               string?                          userAgent    = null,
                                               CancellationToken                cancelToken  = default)
        {
            mirror ??= InPlaceMirror.Default();
            var check = BeforePlay(manager, inst, repoData, user, mirror, repositories,
                                   userAgent, cancelToken);
            var off = !check.CanPlay && !check.Unmodded && !cancelToken.IsCancellationRequested
                      && check.Problem?.Code == ProblemCode.T23;
            var ask = !off && check.Question != CheckQuestion.None
                      && !cancelToken.IsCancellationRequested;
            Say(asker, check.Messages, check.KeptDir);
            // The question and the dialog say what is wrong
            if (!off && !ask && check.Problem != null)
            {
                user.RaiseError("{0}", check.Problem.Text);
            }
            if (!off && !ask)
            {
                asked.TryRemove(inst.GameDir, out _);
                if (!check.CanPlay)
                {
                    return check;
                }
            }
            // Neither a repair nor a start is possible, so no question before this
            if (LoaderGuard.InUse(inst.Game, inst.GameDir) is { Code: ProblemCode.T7 } running)
            {
                return Refuse(user, check, running.Text);
            }
            var session = new Session(manager, inst, repoData, user, asker, check, mirror,
                                      repositories, userAgent, cancelToken);
            if (off)
            {
                if (!session.ModsOff(check.Problem!, true))
                {
                    check.CanPlay = false;
                    return check;
                }
            }
            else if (ask && (!check.CanPlay || FirstTimeAsked(inst, check))
                     && check.QuestionText != null
                     && manager.Cache != null
                     && asker.PutRight(check.Question, check.QuestionText)
                     && !session.Repair(true))
            {
                check.CanPlay = false;
                return check;
            }
            if (cancelToken.IsCancellationRequested)
            {
                // The player doesn't want to start it any more
                check.CanPlay = false;
                return check;
            }
            return WhyNotStart(manager, inst, repoData, mirror) is string why
                       ? Refuse(user, check, why)
                       : Allow(check);
        }

        /// <summary>
        /// A window's repair of the open game, after <i>Try again</i> or <i>Turn on</i>.
        /// While the mods stay off it offers to try again or to remove them all.
        /// </summary>
        /// <returns>Unmodded says whether all mods were removed instead</returns>
        public static CheckResult RepairInWindow(GameInstanceManager              manager,
                                                 GameInstance                     inst,
                                                 RepositoryDataManager            repoData,
                                                 IUser                            user,
                                                 IInPlaceAsker                    asker,
                                                 InPlaceMirror?                   mirror       = null,
                                                 IReadOnlyCollection<Repository>? repositories = null,
                                                 string?                          userAgent    = null,
                                                 CancellationToken                cancelToken  = default)
        {
            var check = new CheckResult();
            new Session(manager, inst, repoData, user, asker, check, mirror ?? InPlaceMirror.Default(),
                        repositories, userAgent, cancelToken)
                .Repair(false);
            return check;
        }

        /// <summary>
        /// A window's "Remove all mods" on the open game, once the player has said yes.
        /// Says how it ended, or why it couldn't be done.
        /// </summary>
        /// <returns>Unmodded says whether the mods are gone</returns>
        public static CheckResult RemoveAllInWindow(GameInstanceManager              manager,
                                                    GameInstance                     inst,
                                                    RepositoryDataManager            repoData,
                                                    IUser                            user,
                                                    IInPlaceAsker                    asker,
                                                    InPlaceMirror?                   mirror       = null,
                                                    IReadOnlyCollection<Repository>? repositories = null)
        {
            var check = new CheckResult();
            new Session(manager, inst, repoData, user, asker, check, mirror ?? InPlaceMirror.Default(),
                        repositories, null, default)
                .Unmod();
            return check;
        }

        /// <summary>
        /// The repair and the removal that a window offers, for one look at one game
        /// </summary>
        private sealed class Session
        {
            public Session(GameInstanceManager              manager,
                           GameInstance                     inst,
                           RepositoryDataManager            repoData,
                           IUser                            user,
                           IInPlaceAsker                    asker,
                           CheckResult                      check,
                           InPlaceMirror                    mirror,
                           IReadOnlyCollection<Repository>? repositories,
                           string?                          userAgent,
                           CancellationToken                cancelToken)
            {
                this.manager      = manager;
                this.inst         = inst;
                this.repoData     = repoData;
                this.user         = user;
                this.asker        = asker;
                this.check        = check;
                this.mirror       = mirror;
                this.repositories = repositories;
                this.userAgent    = userAgent;
                this.cancelToken  = cancelToken;
            }

            /// <summary>
            /// Say that the mods are off, as often as the player wants to try again
            /// </summary>
            /// <returns>Whether they are on again</returns>
            public bool ModsOff(Problem problem, bool atPlay)
            {
                while (true)
                {
                    switch (asker.ModsOff(problem, check.Question, atPlay))
                    {
                        case ModsOffChoice.TryAgain:
                            var (mended, still) = TryRepair();
                            if (still == null)
                            {
                                if (mended)
                                {
                                    check.Problem = null;
                                }
                                return mended;
                            }
                            problem = still;
                            break;

                        case ModsOffChoice.RemoveAll:
                            if (asker.RemoveAll())
                            {
                                Unmod();
                                return false;
                            }
                            break;

                        default:
                            return false;
                    }
                }
            }

            /// <summary>The repair after a yes to the look's question</summary>
            /// <returns>Whether the game can go on as far as the repair goes</returns>
            public bool Repair(bool atPlay)
            {
                var (mended, still) = TryRepair();
                return still == null ? mended : ModsOff(still, atPlay);
            }

            /// <returns>
            /// Whether the mods are on, and if they were left off, why: that isn't said yet
            /// </returns>
            private (bool mended, Problem? still) TryRepair()
            {
                if (manager.Cache is not NetModuleCache cache)
                {
                    return (false, new Problem(ProblemCode.T23, reason: NoCache().Reason));
                }
                if (!SafeToOpen(inst, check, mirror))
                {
                    // Opening it would write an empty list where the real one belongs
                    user.RaiseError("{0}", new Problem(ProblemCode.T12).Text);
                    return (false, null);
                }
                check.Repaired = true;
                RepairResult repair;
                try
                {
                    var regMgr = RegistryManager.Instance(inst, repoData, repositories);
                    repair = new InPlaceRecovery(inst, regMgr, cache, manager.Configuration, user,
                                                 repoData, mirror, userAgent, cancelToken)
                                 .Run();
                }
                catch (InPlaceRefusedKraken kraken)
                {
                    user.RaiseError("{0}", kraken.Message);
                    return (false, null);
                }
                if (repair.Outcome == RepairOutcome.Off)
                {
                    Say(asker, Array.Empty<string>(), repair.KeptDir);
                    if (repair.Reason?.Code == ProblemCode.T30)
                    {
                        user.RaiseError("{0}", repair.Text);
                        return (false, null);
                    }
                    return (false, new Problem(ProblemCode.T23, reason: repair.Reason));
                }
                // Success is only said when the repair says it
                if (!repair.Ok)
                {
                    user.RaiseError("{0}", repair.Text);
                }
                Say(asker, repair.Ok ? new string[] { repair.Text } : Array.Empty<string>(),
                    repair.KeptDir);
                return (repair.Ok || repair.Outcome == RepairOutcome.ModsFailed, null);
            }

            public void Unmod()
            {
                try
                {
                    var result = new InPlaceModding(manager, repoData, mirror, repositories)
                                     .Unmod(inst, false);
                    check.Unmodded = true;
                    check.Problem  = null;
                    check.CanPlay  = false;
                    var lines = new List<string>() { Properties.Resources.XboxUnmodDone };
                    if (result.Extras.Count > 0)
                    {
                        lines.Add(string.Format(Properties.Resources.XboxUnmodExtras,
                                                result.Extras.Count));
                    }
                    // The extras stay where they are, in the game's folder
                    Say(asker, lines, result.Extras.Count > 0 ? inst.GameDir : null);
                }
                catch (Exception exc) when (exc is Kraken or IOException or UnauthorizedAccessException)
                {
                    log.Warn($"Could not remove the mods from {inst.GameDir}", exc);
                    user.RaiseError("{0}", exc.Message);
                }
            }

            private readonly GameInstanceManager              manager;
            private readonly GameInstance                     inst;
            private readonly RepositoryDataManager            repoData;
            private readonly IUser                            user;
            private readonly IInPlaceAsker                    asker;
            private readonly CheckResult                      check;
            private readonly InPlaceMirror                    mirror;
            private readonly IReadOnlyCollection<Repository>? repositories;
            private readonly string?                          userAgent;
            private readonly CancellationToken                cancelToken;
        }

        /// <summary>What the player reads while the mods are off</summary>
        public static string ModsOffText(Problem problem, bool atPlay)
            => atPlay ? $"{problem.Text} {Properties.Resources.XboxPlayFromXboxApp}"
                      : problem.Text;

        private static CheckResult Refuse(IUser user, CheckResult check, string why)
        {
            user.RaiseError("{0}", why);
            check.CanPlay = false;
            return check;
        }

        private static CheckResult Allow(CheckResult check)
        {
            check.CanPlay = true;
            return check;
        }

        /// <summary>
        /// A window looks again after a repair, and a mod that couldn't be put back would
        /// bring the same question every time
        /// </summary>
        private static bool FirstTimeAsked(GameInstance inst, CheckResult check)
        {
            var before = asked.TryGetValue(inst.GameDir, out string? files) ? files : null;
            asked[inst.GameDir] = check.MissingFiles;
            return before != check.MissingFiles;
        }

        private static readonly ConcurrentDictionary<string, string> asked
            = new ConcurrentDictionary<string, string>(Platform.PathComparer);

        /// <summary>
        /// Whether <see cref="PlayInWindow"/> may write the game's registry or instance.json
        /// anew, so that a window has to read its list again afterwards
        /// </summary>
        public static bool MayRewrite(GameInstance inst)
        {
            var dir = inst.GameDir;
            return ChangeJournal.Read(dir) != null
                   || CopyMetadata.Read(dir).State != FolderState.InPlace
                   || RegistryReadable(dir) != true;
        }

        /// <summary>
        /// Switch the loader off if files of the protection have gone while CWAN was open.
        /// <see cref="LoaderGuard.Begin"/> does it before it can refuse anything, and a
        /// window after a change that failed earlier than that. Looks twice, because a
        /// virus scanner may have the toolkit open for a moment.
        /// </summary>
        /// <returns>
        /// What came of it, null if the loader was off, the protection is whole, or this
        /// isn't a folder CWAN may switch off
        /// </returns>
        public static OffResult? SwitchOffIfBroken(GameInstance inst, InPlaceMirror? mirror = null)
        {
            var dir = inst.GameDir;
            bool broken() => LoaderSwitch.IsInPlace(dir) && !LoaderSwitch.LooksWhole(dir);
            if (!broken()
                || !Applies(inst, mirror)
                // Nothing switches a copy on again, so not for another store's IL2CPP build
                || (CopyMetadata.Read(dir).State == FolderState.Copy && !WobblyLife.HasXboxConfig(dir)))
            {
                return null;
            }
            BeforeSecondLook?.Invoke();
            Thread.Sleep(TimeSpan.FromMilliseconds(LoaderSwitch.RetryDelay.TotalMilliseconds / 4));
            return broken() ? LoaderSwitch.Off(dir, true) : null;
        }

        /// <summary>
        /// Whether opening the registry is fine after <see cref="Check"/>: it is there to
        /// read, or there is none to restore and an empty one is right
        /// </summary>
        private static bool SafeToOpen(GameInstance  inst,
                                       CheckResult   check,
                                       InPlaceMirror mirror)
        {
            // Removing all mods took the registry away, and opening it would bring CWAN back
            if (check.Unmodded)
            {
                return false;
            }
            var dir = inst.GameDir;
            if (!Applies(inst, mirror))
            {
                return true;
            }
            if (!Directory.Exists(dir))
            {
                return false;
            }
            var (state, meta) = CopyMetadata.Read(dir);
            return RegistryReadable(dir) switch
            {
                true  => true,
                null  => false,
                false => state == FolderState.InPlace && MayOpenRegistry(dir, meta!, mirror),
            };
        }

        private static void Say(IInPlaceAsker       asker,
                                IEnumerable<string> messages,
                                string?             keptDir)
        {
            var lines = messages.Where(m => !string.IsNullOrEmpty(m)).ToList();
            // The folder is only spelled out when there's nothing else to say about it
            if (lines.Count == 0 && keptDir != null)
            {
                lines.Add(string.Format(Properties.Resources.XboxKeptFiles, keptDir));
            }
            if (lines.Count > 0)
            {
                asker.Tell(string.Join($"{Environment.NewLine}{Environment.NewLine}", lines), keptDir);
            }
        }
    }
}
