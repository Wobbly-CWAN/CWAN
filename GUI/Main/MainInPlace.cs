using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using CKAN.GUI.Attributes;
using CKAN.Instances;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: a game modded in place is looked at before its registry is opened.
    /// Opening a lost registry makes an empty one, which the next scan saves in the place of
    /// the real one, before that can be restored.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class Main
    {
        /// <returns>The registry, or null if the game has to be looked at first</returns>
        [ForbidGUICalls]
        private RegistryManager? OpenRegistryUnlessInPlace(GameInstance inst)
            => InPlaceHealth.Applies(inst) ? null
                                           : RegistryManager.Instance(inst, repoData);

        /// <summary>
        /// Look at a game modded in place on the Wait screen, as that may repair it, and
        /// go on to <see cref="CurrentInstanceOpened"/> if it can be opened
        /// </summary>
        private void OpenInPlaceGame(GameInstance inst)
        {
            DiscardModDetails();
            ActiveModInfo = null;
            HideModsOffStrip();
            tabController.RenameTab(WaitTabPage.Name, Properties.Resources.MainInPlaceChecking);
            ShowWaitDialog();
            DisableMainWindow();
            Wait.StartWaiting(LookAtInPlaceGame, PostLookAtInPlaceGame, true, inst);
        }

        [ForbidGUICalls]
        private void LookAtInPlaceGame(object? sender, DoWorkEventArgs? e)
        {
            if (e?.Argument is GameInstance inst)
            {
                var cancelTokenSrc = new CancellationTokenSource();
                Wait.OnCancel += cancelTokenSrc.Cancel;
                e.Result = InPlaceHealth.OpenInWindow(Manager, inst, repoData, currentUser,
                                                      this, userAgent: userAgent,
                                                      cancelToken: cancelTokenSrc.Token,
                                                      installsToolkit: true);
            }
        }

        private void PostLookAtInPlaceGame(object? sender, RunWorkerCompletedEventArgs? e)
        {
            if (CurrentInstance is not GameInstance inst)
            {
                return;
            }
            switch (e?.Error)
            {
                // CWAN fork: nobody can tell whether it is held, or the folder can't be written: the same
                // question as for a copy, so the player isn't left with only "Try again" (D130)
                case RegistryInUseKraken undecided when undecided.State == LockState.Unknown:
                    if (LockQuestion(undecided))
                    {
                        OpenInPlaceGame(inst);
                        return;
                    }
                    LeaveGame();
                    FailWaitDialog(Properties.Resources.MainFailedHeadline, Properties.Resources.MainLockLeft);
                    return;

                // Someone is at work on it, maybe on another account: no lock file question,
                // as a lock whose process is gone clears itself
                case RegistryInUseKraken:
                    var busy = new Problem(ProblemCode.T25).Text;
                    if (YesNoDialog(busy,
                                    Properties.Resources.MainInPlaceTryAgain,
                                    Properties.Resources.MainInPlaceGoBack))
                    {
                        OpenInPlaceGame(inst);
                        return;
                    }
                    LeaveGame();
                    FailWaitDialog(Properties.Resources.MainFailedHeadline, busy);
                    return;

                case RegistryVersionNotSupportedKraken kraken:
                    currentUser.RaiseError("{0}", kraken.Message);
                    if (CheckForCKANUpdate())
                    {
                        UpdateCKAN();
                    }
                    else
                    {
                        LeaveGame();
                        FailWaitDialog(Properties.Resources.MainFailedHeadline, kraken.Message);
                    }
                    return;

                case System.Exception exc:
                    log.Error($"Could not look at {inst.GameDir}", exc);
                    currentUser.RaiseError("{0}", exc.Message);
                    LeaveGame();
                    FailWaitDialog(Properties.Resources.MainFailedHeadline, exc.Message);
                    return;
            }
            var opened = e?.Result as InPlaceOpened;
            if (opened?.RegMgr is RegistryManager regMgr)
            {
                // The player has just heard that the mods are off; a pending first install
                // would only fail again and say so again
                skipToolkitInstall = opened.Check.Problem?.Code == ProblemCode.T23
                                     || opened.Check.Repaired;
                HideWaitDialog();
                EnableMainWindow();
                CurrentInstanceOpened(regMgr);
                return;
            }
            LeaveGame();
            if (opened?.Check.Problem is Problem problem)
            {
                FailWaitDialog(Properties.Resources.MainFailedHeadline, problem.Text);
            }
            else
            {
                HideWaitDialog();
                EnableMainWindow();
                if (opened?.Check.Unmodded ?? false)
                {
                    ShowGamesAfterRemoval();
                }
            }
        }

        /// <summary>
        /// Play on a game modded in place: the look before the start may repair it, so it
        /// runs on the Wait screen. Then go on as for any game.
        /// </summary>
        private void LookBeforeLaunch(GameInstance inst, string command)
        {
            if (Wait.Busy)
            {
                ManageMods.OnGameExit();
                return;
            }
            var rewrites = InPlaceHealth.MayRewrite(inst);
            DiscardModDetails();
            ActiveModInfo = null;
            HideModsOffStrip();
            tabController.RenameTab(WaitTabPage.Name, Properties.Resources.MainInPlaceChecking);
            ShowWaitDialog();
            DisableMainWindow();
            Wait.StartWaiting((sender, e) =>
                              {
                                  if (e != null)
                                  {
                                      var cancelTokenSrc = new CancellationTokenSource();
                                      Wait.OnCancel += cancelTokenSrc.Cancel;
                                      e.Result = InPlaceHealth.PlayInWindow(
                                          Manager, inst, repoData, currentUser, this,
                                          userAgent: userAgent,
                                          cancelToken: cancelTokenSrc.Token);
                                  }
                              },
                              (sender, e) => PostLookBeforeLaunch(inst, command, rewrites, e),
                              true, null);
        }

        private void PostLookBeforeLaunch(GameInstance                inst,
                                          string                      command,
                                          bool                        rewrites,
                                          RunWorkerCompletedEventArgs? e)
        {
            HideWaitDialog();
            EnableMainWindow();
            if (e?.Error is System.Exception exc)
            {
                log.Error($"Could not look at {inst.GameDir}", exc);
                ManageMods.OnGameExit();
                currentUser.RaiseError("{0}", exc.Message);
                UpdateModsOffStrip();
                return;
            }
            var check = e?.Result as CheckResult;
            if (check is { Unmodded: true })
            {
                ManageMods.OnGameExit();
                LeaveGame();
                ShowGamesAfterRemoval();
                return;
            }
            if (rewrites || check is { Repaired: true })
            {
                // Read the list again first; the start goes on once it is read
                ManageMods.OnGameExit();
                if (check is { CanPlay: true })
                {
                    playAfterInstall = command;
                }
                skipToolkitInstall = check?.Problem?.Code == ProblemCode.T23;
                RefreshModList(false);
                return;
            }
            UpdateModsOffStrip();
            if (check is not { CanPlay: true })
            {
                ManageMods.OnGameExit();
                return;
            }
            LaunchLookedAt(command);
        }

        /// <summary>
        /// Show no game. Nothing is written to the one that couldn't be opened.
        /// </summary>
        private void LeaveGame()
        {
            needRegistrySave = false;
            configuration    = null;
            HideModsOffStrip();
            Manager.SetCurrentInstance((GameInstance?)null);
            ManageMods.ClearList();
            ManageMods.Enabled = false;
            Text = $"{Meta.ProductName} {Meta.GetVersion()}";
            minimizeNotifyIcon.Text = Meta.ProductName;
            StatusInstanceLabel.Text = "";
        }

        /// <returns>Whether the current game's loader had to be switched off now</returns>
        private bool SwitchedOffBrokenLoader()
            => CurrentInstance is GameInstance inst
               && InPlaceHealth.SwitchOffIfBroken(inst) != null;

        /// <returns>
        /// Why the current game is modded in place and its mods are off now, null if not
        /// </returns>
        private Problem? ModsOffProblem()
            => CurrentInstance is GameInstance inst
                   ? ModsOffStrip.Problem(inst, repoData)
                   : null;
    }
}
