using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using CKAN.GUI.Attributes;

// Don't warn if we use our own obsolete properties
#pragma warning disable 0618

namespace CKAN.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class Main
    {
        [ForbidGUICalls]
        public void ShowWaitDialog()
        {
            Util.Invoke(this, () =>
            {
                tabController.ShowTab(WaitTabPage.Name, 2);
                StatusProgress.Value = 0;
                StatusProgress.Style = ProgressBarStyle.Marquee;
                StatusProgress.Visible = true;
            });
        }

        public void HideWaitDialog()
        {
            Util.Invoke(this, () =>
            {
                Wait.Finish();
                RecreateDialogs();

                tabController.HideTab(WaitTabPage.Name);
                tabController.SetActiveTab(ManageModsTabPage.Name);

                StatusProgress.Value = 0;
                StatusProgress.Style = ProgressBarStyle.Continuous;
                StatusProgress.Visible = false;
            });
        }

        /// <summary>
        /// Stay on log page and reset StatusProgress
        /// </summary>
        /// <param name="headline">CWAN fork: message above the progress bar and in the status bar</param>
        /// <param name="explanation">CWAN fork: plain words for the player, shown above the log</param>
        public void FailWaitDialog(string headline, string explanation)
        {
            Util.Invoke(this, () =>
            {
                StatusProgress.Visible = false;
                StatusLabel.ToolTipText = StatusLabel.Text = headline;
                RecreateDialogs();
                Wait.Fail(headline);
                Wait.ExplainFailure(explanation);
            });
        }

        public void Wait_OnRetry()
        {
            // CWAN fork: do the same thing again; the changeset tab is empty after e.g. the toolkit install
            if (lastInstall is InstallArgument again && !Wait.Busy)
            {
                DisableMainWindow();
                ShowWaitDialog();
                Wait.StartWaiting(InstallMods, PostInstallMods, true, again);
            }
            else
            {
                EnableMainWindow();
                tabController.ShowTab(ChangesetTabPage.Name, 1);
            }
        }

        public void Wait_OnOk()
        {
            // CWAN fork: after a failed refresh there's still the saved list
            if (savedListAfterOk)
            {
                savedListAfterOk = false;
                ShowSavedList();
                return;
            }
            EnableMainWindow();
            HideWaitDialog();
            // CWAN fork: the mods may be off after what was on this screen
            UpdateModsOffStrip();
        }
    }
}
