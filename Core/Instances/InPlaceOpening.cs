using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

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
            if (check.Question != CheckQuestion.None
                && check.QuestionText != null
                && user.RaiseYesNoDialog(check.QuestionText)
                // The check asks only with a download cache
                && manager.Cache is NetModuleCache cache)
            {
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
                    return new InPlaceOpened(regMgr, check);
                }
                // Success is only said when the repair says it
                Say(user, tell,
                    repair.Ok ? new string[] { repair.Text } : Array.Empty<string>(),
                    repair.Ok ? null : repair.Text,
                    repair.KeptDir);
            }
            return new InPlaceOpened(regMgr, check);
        }

        /// <summary>
        /// For a window after a change that failed or was refused. Files may have gone while
        /// CWAN was open, and a refused change switches nothing off.
        /// </summary>
        /// <returns>Whether the loader was on without the whole protection</returns>
        public static bool SwitchOffIfBroken(GameInstance inst)
        {
            var dir = inst.GameDir;
            if (!LoaderSwitch.IsInPlace(dir) || LoaderSwitch.LooksWhole(dir))
            {
                return false;
            }
            // If this can't move it, ModsOff says not to start the game
            LoaderSwitch.Off(dir, true);
            return true;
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
