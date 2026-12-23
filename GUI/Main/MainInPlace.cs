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
            ActiveModInfo = null;
            tabController.RenameTab(WaitTabPage.Name, Properties.Resources.MainLoadingGameInstance);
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
                                                      TellAboutMods, userAgent: userAgent,
                                                      cancelToken: cancelTokenSrc.Token);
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
                case RegistryInUseKraken kraken:
                    if (YesNoDialog(kraken.Message,
                                    Properties.Resources.MainDeleteLockfileYes,
                                    Properties.Resources.MainDeleteLockfileNo))
                    {
                        try
                        {
                            File.Delete(kraken.lockfilePath);
                            OpenInPlaceGame(inst);
                            return;
                        }
                        catch (System.Exception exc) when (exc is IOException or System.UnauthorizedAccessException)
                        {
                            // Still held
                            log.Warn("Could not delete the lock file", exc);
                        }
                    }
                    LeaveGame();
                    FailWaitDialog(Properties.Resources.MainFailedHeadline, kraken.Message);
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
            }
        }

        /// <summary>
        /// Show no game. Nothing is written to the one that couldn't be opened.
        /// </summary>
        private void LeaveGame()
        {
            needRegistrySave = false;
            configuration    = null;
            Manager.SetCurrentInstance((GameInstance?)null);
            ManageMods.ModGrid.Rows.Clear();
            ManageMods.Enabled = false;
            Text = $"{Meta.ProductName} {Meta.GetVersion()}";
            minimizeNotifyIcon.Text = Meta.ProductName;
            StatusInstanceLabel.Text = "";
        }

        [ForbidGUICalls]
        private void TellAboutMods(string message, string? keptDir)
        {
            currentUser.RaiseMessage("{0}", message);
            if (keptDir == null)
            {
                Util.Invoke(this, () => MessageBox.Show(this, message, Meta.ProductName,
                                                        MessageBoxButtons.OK,
                                                        MessageBoxIcon.Information));
            }
            else if (YesNoDialog(message,
                                 Properties.Resources.MainInPlaceShowFiles,
                                 Properties.Resources.MainInPlaceOk))
            {
                Utilities.ProcessStartURL(keptDir);
            }
        }

        /// <returns>Whether the current game's loader had to be switched off now</returns>
        private bool SwitchedOffBrokenLoader()
            => CurrentInstance is GameInstance inst
               && InPlaceHealth.Applies(inst)
               && InPlaceHealth.SwitchOffIfBroken(inst);

        /// <returns>
        /// What to say if the current game is modded in place and its mods are off now
        /// </returns>
        private string? ModsOffText()
            => CurrentInstance is GameInstance inst
               && InPlaceHealth.Applies(inst)
               && InPlaceHealth.ModsOff(inst, RegistryManager.Instance(inst, repoData).registry)
                   is Problem problem
                   ? problem.Text
                   : null;
    }
}
