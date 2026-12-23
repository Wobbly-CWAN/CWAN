using System.Threading.Tasks;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

// Main.Instance is obsolete, but SettingsDialog has no other way to it
#pragma warning disable 0618

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the "Auto-Updates" box, for a client that can only say what's new
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class SettingsDialog
    {
        private void ShowVersionInfo(bool check)
        {
            var versionCheck = Main.Instance?.VersionCheck ?? VersionCheck.Default(null);
            LocalVersionLabel.Text              = ClientRelease.Running?.ToString() ?? Meta.GetVersion();
            CheckUpdateOnLaunchCheckbox.Enabled = true;
            // We publish no dev builds
            DevBuildsCheckbox.Visible           = false;
            CheckForUpdatesButton.Enabled       = !check;
            InstallUpdateButton.Text            = Properties.Resources.SettingsVersionOpenPage;
            ShowLatestVersion(versionCheck);
            if (check)
            {
                // Never download on the UI thread
                Task.Run(() =>
                {
                    var worked = versionCheck.Refresh(force: true);
                    Util.AsyncInvoke(this, () => VersionChecked(versionCheck, worked));
                });
            }
        }

        private void VersionChecked(VersionCheck versionCheck, bool worked)
        {
            if (IsDisposed)
            {
                return;
            }
            CheckForUpdatesButton.Enabled = true;
            ShowLatestVersion(versionCheck);
            if (!worked)
            {
                LatestVersionLabel.Text = Properties.Resources.SettingsVersionCheckFailed;
            }
        }

        private void ShowLatestVersion(VersionCheck versionCheck)
        {
            if (versionCheck.Latest is { } latest)
            {
                LatestVersionLabel.Text = latest.ToString();
            }
            else
            {
                // Back to "???"
                new SingleAssemblyComponentResourceManager(typeof(SettingsDialog))
                    .ApplyResources(LatestVersionLabel, LatestVersionLabel.Name);
            }
            InstallUpdateButton.Enabled = versionCheck.Available != null;
        }
    }
}
