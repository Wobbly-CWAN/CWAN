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
        /// found, ask the one question and repair on a yes. The registry is opened only
        /// after the look, which may have to restore it first.
        /// </summary>
        /// <param name="manager">Knows the Xbox installs, and has the download cache</param>
        /// <param name="inst">The game</param>
        /// <param name="repoData">The catalogs</param>
        /// <param name="user">Asks the question, shows problems and a repair's progress</param>
        /// <param name="tell">
        /// Shows news that isn't a problem. The second argument is the folder that files
        /// were moved to, null if none were.
        /// </param>
        /// <param name="mirror">What was kept outside the game</param>
        /// <param name="repositories">The catalogs of a game whose list was lost</param>
        /// <param name="userAgent">For downloads</param>
        /// <param name="cancelToken">Cancels a repair</param>
        /// <exception cref="RegistryInUseKraken">Another CWAN has the game</exception>
        public static InPlaceOpened OpenInWindow(GameInstanceManager              manager,
                                                 GameInstance                     inst,
                                                 RepositoryDataManager            repoData,
                                                 IUser                            user,
                                                 Action<string, string?>          tell,
                                                 InPlaceMirror?                   mirror       = null,
                                                 IReadOnlyCollection<Repository>? repositories = null,
                                                 string?                          userAgent    = null,
                                                 CancellationToken                cancelToken  = default)
        {
            mirror ??= InPlaceMirror.Default();
            var check = Check(manager, inst, repoData, user, true, mirror, repositories,
                              userAgent, cancelToken);
            Say(user, tell, check.Messages, check.Problem?.Text, check.KeptDir);
            if (!SafeToOpen(inst, check, mirror))
            {
                return new InPlaceOpened(null, check);
            }
            var regMgr = RegistryManager.Instance(inst, repoData, repositories);
            AskAndRepair(manager, inst, regMgr, repoData, user, tell, check, mirror,
                         userAgent, cancelToken);
            return new InPlaceOpened(regMgr, check);
        }

        /// <summary>Ask the check's one question, and repair on a yes</summary>
        /// <returns>false if the repair was refused or stopped, and why has been said</returns>
        private static bool AskAndRepair(GameInstanceManager     manager,
                                         GameInstance            inst,
                                         RegistryManager         regMgr,
                                         RepositoryDataManager   repoData,
                                         IUser                   user,
                                         Action<string, string?> tell,
                                         CheckResult             check,
                                         InPlaceMirror           mirror,
                                         string?                 userAgent,
                                         CancellationToken       cancelToken)
        {
            if (check.Question == CheckQuestion.None
                || check.QuestionText == null
                // The text says what is wrong; Yes and No need something to answer
                || !user.RaiseYesNoDialog($"{check.QuestionText} {AskText(check.Question)}")
                // The check asks only with a download cache
                || manager.Cache is not NetModuleCache cache)
            {
                return true;
            }
            check.Repaired = true;
            RepairResult repair;
            try
            {
                repair = new InPlaceRecovery(inst, regMgr, cache, manager.Configuration, user,
                                             repoData, mirror, userAgent, cancelToken)
                             .Run();
            }
            catch (InPlaceRefusedKraken kraken)
            {
                user.RaiseError("{0}", kraken.Message);
                return false;
            }
            // Success is only said when the repair says it
            Say(user, tell,
                repair.Ok ? new string[] { repair.Text } : Array.Empty<string>(),
                repair.Ok ? null : repair.Text,
                repair.KeptDir);
            return repair.Ok || repair.Outcome == RepairOutcome.ModsFailed;
        }

        /// <summary>
        /// The first look when a window's Play button is used on a game modded in place,
        /// which may repair it, and so belongs on a screen that shows the progress. News
        /// and why the game can't start are said, and the one question is asked: always
        /// while the mods are off, else once for the same missing files.
        /// </summary>
        /// <returns>CanPlay says whether to go on to the start</returns>
        public static CheckResult PlayInWindow(GameInstanceManager              manager,
                                               GameInstance                     inst,
                                               RepositoryDataManager            repoData,
                                               IUser                            user,
                                               Action<string, string?>          tell,
                                               InPlaceMirror?                   mirror       = null,
                                               IReadOnlyCollection<Repository>? repositories = null,
                                               string?                          userAgent    = null,
                                               CancellationToken                cancelToken  = default)
        {
            mirror ??= InPlaceMirror.Default();
            var check = BeforePlay(manager, inst, repoData, user, mirror, repositories,
                                   userAgent, cancelToken);
            var ask = check.Question != CheckQuestion.None && !cancelToken.IsCancellationRequested;
            Say(user, tell, check.Messages,
                // The question says what is wrong
                ask ? null : check.Problem?.Text,
                check.KeptDir);
            if (!ask)
            {
                asked.TryRemove(inst.GameDir, out _);
            }
            if (!ask && !check.CanPlay)
            {
                return check;
            }
            // Neither a repair nor a start is possible, so no question before this
            if (LoaderGuard.InUse(inst.Game, inst.GameDir) is { Code: ProblemCode.T7 } running)
            {
                return Refuse(user, check, running.Text);
            }
            if (ask && (!check.CanPlay || FirstTimeAsked(inst, check)))
            {
                var regMgr = RegistryManager.Instance(inst, repoData, repositories);
                if (!AskAndRepair(manager, inst, regMgr, repoData, user, tell, check, mirror,
                                  userAgent, cancelToken))
                {
                    check.CanPlay = false;
                    return check;
                }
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

        private static string AskText(CheckQuestion question)
            => question == CheckQuestion.UpdateToolkit ? Properties.Resources.XboxAskUpdateToolkit
                                                       : Properties.Resources.XboxAskPutModsBack;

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

        private static void Say(IUser                   user,
                                Action<string, string?> tell,
                                IEnumerable<string>     messages,
                                string?                 problem,
                                string?                 keptDir)
        {
            if (!string.IsNullOrEmpty(problem))
            {
                user.RaiseError("{0}", problem!);
            }
            var lines = messages.Where(m => !string.IsNullOrEmpty(m)).ToList();
            if (keptDir != null)
            {
                lines.Add(string.Format(Properties.Resources.XboxKeptFiles, keptDir));
            }
            if (lines.Count > 0)
            {
                tell(string.Join($"{Environment.NewLine}{Environment.NewLine}", lines), keptDir);
            }
        }
    }
}
