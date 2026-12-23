using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// Don't start the game while changes are waiting, without asking
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class Main
    {
        private string? playAfterInstall;

        /// <returns>true to go on and start the game</returns>
        private bool ReadyToPlayWithPendingChanges(string command)
        {
            var pending = PendingChanges.UserRequested(ManageMods.PendingChangeSet);
            if (Wait.Busy || pending.Count == 0)
            {
                return true;
            }
            var list = PendingChanges.Describe(pending);
            if (ManageMods.HasConflicts)
            {
                return YesNoDialog(string.Format(Properties.Resources.MainPlayPendingConflicts, list),
                                   Properties.Resources.MainPlayWithoutChanges,
                                   Properties.Resources.MainGoBack);
            }
            var installs = PendingChanges.OnlyInstalls(pending);
            // Not YesNoDialog(): closing the window must neither install nor play
            switch (yesNoDialog.ShowYesNoDialog(this,
                        string.Format(installs ? Properties.Resources.MainPlayPendingInstalls
                                               : Properties.Resources.MainPlayPendingChanges, list),
                        installs ? Properties.Resources.MainPlayInstallFirst : Properties.Resources.MainPlayChangeFirst,
                        installs ? Properties.Resources.MainPlayWithoutMods  : Properties.Resources.MainPlayWithoutChanges))
            {
                case DialogResult.Yes:
                    if (!Visible)
                    {
                        // Started from the tray icon
                        OpenWindow();
                    }
                    playAfterInstall = command;
                    Changeset_OnConfirmChanges(ManageMods.PendingChangeSet);
                    return false;
                case DialogResult.No:
                    return true;
                default:
                    return false;
            }
        }

        private void PlayIfPending()
        {
            if (playAfterInstall is string command && !Wait.Busy)
            {
                playAfterInstall = null;
                Util.Invoke(this, () => ManageMods.StartGame(command));
            }
        }
    }
}
