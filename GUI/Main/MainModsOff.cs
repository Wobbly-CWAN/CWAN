using System.ComponentModel;
using System.Drawing;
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
    /// CWAN fork: what the window offers while a game modded in place has its mods off,
    /// and "Remove all mods"
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class Main
    {
        private VersionNoticeBar?  modsOffBar;
        private ToolStripMenuItem? removeAllModsMenuItem;
        // The pending first install, once: the player has just been told that it failed
        private bool               skipToolkitInstall;

        private void UpdateModsOffStrip()
        {
            if (Wait.Busy || ModsOffProblem() == null)
            {
                HideModsOffStrip();
                return;
            }
            if (modsOffBar == null)
            {
                modsOffBar = new VersionNoticeBar() { Name = "ModsOffStrip" };
                Controls.Add(modsOffBar);
                // Under the menu and above everything else
                Controls.SetChildIndex(modsOffBar, 1);
                if (Platform.IsMono)
                {
                    modsOffBar.ScaleFonts();
                }
            }
            modsOffBar.Show(Properties.Resources.MainInPlaceModsOffHeadline,
                            Properties.Resources.MainInPlaceTurnOn, RepairOpenGame,
                            Color.FromArgb(255, 236, 140));
        }

        private void HideModsOffStrip()
            => modsOffBar?.Dismiss();

        /// <summary>
        /// Say that the mods are off after a change, and do what the player picks
        /// </summary>
        /// <returns>true if nothing was started, so the window goes on as it was</returns>
        private bool SayModsOff(Problem problem)
        {
            while (true)
            {
                switch (ModsOffDialog.Choose(this, InPlaceHealth.ModsOffText(problem, false),
                                             CheckQuestion.None, false))
                {
                    case ModsOffChoice.TryAgain:
                        RepairOpenGame();
                        return false;

                    case ModsOffChoice.RemoveAll:
                        if (ConfirmRemoveAll())
                        {
                            UnmodOpenGame();
                            return false;
                        }
                        break;

                    default:
                        UpdateModsOffStrip();
                        return true;
                }
            }
        }

        /// <summary>Put the open game's mods back on the Wait screen</summary>
        private void RepairOpenGame()
        {
            if (CurrentInstance is not GameInstance inst || Wait.Busy)
            {
                return;
            }
            HideModsOffStrip();
            tabController.RenameTab(WaitTabPage.Name, Properties.Resources.MainInPlaceChecking);
            ShowWaitDialog();
            DisableMainWindow();
            Wait.StartWaiting(RepairInPlaceGame, PostRepairInPlaceGame, true, inst);
        }

        [ForbidGUICalls]
        private void RepairInPlaceGame(object? sender, DoWorkEventArgs? e)
        {
            if (e?.Argument is GameInstance inst)
            {
                var cancelTokenSrc = new CancellationTokenSource();
                Wait.OnCancel += cancelTokenSrc.Cancel;
                e.Result = InPlaceHealth.RepairInWindow(Manager, inst, repoData, currentUser, this,
                                                        userAgent: userAgent,
                                                        cancelToken: cancelTokenSrc.Token);
            }
        }

        private void PostRepairInPlaceGame(object? sender, RunWorkerCompletedEventArgs? e)
        {
            HideWaitDialog();
            EnableMainWindow();
            if (e?.Error is System.Exception exc)
            {
                log.Error("Could not repair the game", exc);
                currentUser.RaiseError("{0}", exc.Message);
            }
            else if (e?.Result is CheckResult { Unmodded: true })
            {
                LeaveGame();
                ShowGamesAfterRemoval();
                return;
            }
            skipToolkitInstall = ModsOffProblem() != null;
            RefreshModList(false);
        }

        /// <summary>Remove all mods from the open game; the player has said yes</summary>
        private void UnmodOpenGame()
        {
            if (CurrentInstance is not GameInstance inst || Wait.Busy)
            {
                return;
            }
            var before = StateOf(inst);
            HideModsOffStrip();
            tabController.RenameTab(WaitTabPage.Name, Properties.Resources.MainInPlaceChecking);
            ShowWaitDialog();
            DisableMainWindow();
            Wait.StartWaiting((sender, e) =>
                              {
                                  if (e != null)
                                  {
                                      e.Result = InPlaceHealth.RemoveAllInWindow(
                                          Manager, inst, repoData, currentUser, this);
                                  }
                              },
                              (sender, e) => PostUnmodOpenGame(inst, before, e),
                              false, null);
        }

        private void PostUnmodOpenGame(GameInstance                 inst,
                                       LoaderState?                 before,
                                       RunWorkerCompletedEventArgs? e)
        {
            HideWaitDialog();
            EnableMainWindow();
            if (e?.Error is System.Exception exc)
            {
                log.Error($"Could not remove the mods from {inst.GameDir}", exc);
                currentUser.RaiseError("{0}", exc.Message);
            }
            else if (e?.Result is CheckResult { Unmodded: true })
            {
                tabController.HideTab(ChangesetTabPage.Name);
                LeaveGame();
                ShowGamesAfterRemoval();
                return;
            }
            if (StateOf(inst) != before)
            {
                // Halfway: the look at the game finishes it
                needRegistrySave = false;
                CurrentInstanceUpdated();
            }
            else
            {
                UpdateModsOffStrip();
            }
        }

        private static LoaderState? StateOf(GameInstance inst)
        {
            try
            {
                return LoaderSwitch.State(inst);
            }
            catch (System.Exception exc)
            {
                log.Warn($"Could not look at {inst.GameDir}", exc);
                return null;
            }
        }

        /// <summary>The games window, where the game shows up as one without mods</summary>
        private void ShowGamesAfterRemoval()
            => ManageGameInstancesToolStripMenuItem_Click(null, null);

        /// <summary>"Remove all mods..." in the File menu, for a game modded in place</summary>
        private void AddRemoveAllModsMenuItem()
        {
            removeAllModsMenuItem = new ToolStripMenuItem(Properties.Resources.MainInPlaceRemoveAllMenu)
            {
                Name      = "RemoveAllModsToolStripMenuItem",
                Available = false,
            };
            removeAllModsMenuItem.Click += (sender, e) =>
            {
                if (!Wait.Busy && ConfirmRemoveAll())
                {
                    UnmodOpenGame();
                }
            };
            FileToolStripMenuItem.DropDownItems.Insert(
                FileToolStripMenuItem.DropDownItems.IndexOf(OpenGameDirectoryToolStripMenuItem) + 1,
                removeAllModsMenuItem);
            FileToolStripMenuItem.DropDownOpening += (sender, e) => UpdateRemoveAllModsMenuItem();
        }

        private void UpdateRemoveAllModsMenuItem()
        {
            if (removeAllModsMenuItem != null)
            {
                removeAllModsMenuItem.Available = CurrentInstance is GameInstance inst
                                                  && CopyMetadata.IsInPlaceGame(inst.GameDir);
            }
        }
    }
}
