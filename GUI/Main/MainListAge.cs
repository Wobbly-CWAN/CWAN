using System;
using System.Drawing;
using System.Linq;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: when the mod list can't be refreshed, show the saved one and how old it is
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class Main
    {
        private VersionNoticeBar? listAgeBar;
        // The last refresh didn't work
        private bool              listIsOld;
        // What Wait_OnOk has to do after a failure page
        private bool              savedListAfterOk;

        /// <summary>True if there's a list of mods on disk for this game that can be read</summary>
        private bool HasSavedList()
        {
            if (CurrentInstance == null)
            {
                return false;
            }
            var registry = RegistryManager.Instance(CurrentInstance, repoData).registry;
            repoData.Prepopulate(registry.Repositories.Values.ToList(), null);
            return registry.HasAnyAvailable();
        }

        private bool SavedListOnScreen
            => ManageMods.MainModList != null && Equals(ManageMods.LoadedInstance, CurrentInstance);

        private void ShowSavedList()
        {
            listIsOld = true;
            if (FailedRefresh.ShowSaved(SavedListOnScreen) == AfterFailedRefresh.KeepList)
            {
                // Reloading would drop the player's ticks
                EnableMainWindow();
                HideWaitDialog();
                ShowListAge();
            }
            else
            {
                // It calls ShowListAge when it's done
                RefreshModList(false);
            }
        }

        private void ShowListAge()
        {
            if (!listIsOld || CurrentInstance == null)
            {
                HideListAge();
                return;
            }
            var repos = RegistryManager.Instance(CurrentInstance, repoData)
                                       .registry.Repositories.Values.ToList();
            var text  = HasSavedList() && repoData.SavedListTime(repos) is DateTime time
                            ? string.Format(Properties.Resources.ListAgeStrip,
                                            time.ToString("g"), ListAge.Text(DateTime.Now - time))
                            : Properties.Resources.ListAgeNoList;
            if (listAgeBar == null)
            {
                listAgeBar = new VersionNoticeBar() { Name = "ListAgeStrip" };
                Controls.Add(listAgeBar);
                // Under the menu and above everything else
                Controls.SetChildIndex(listAgeBar, noticeBarIndex);
                if (Platform.IsMono)
                {
                    listAgeBar.ScaleFonts();
                }
            }
            listAgeBar.Show(text, Properties.Resources.ListAgeTryAgain,
                            () =>
                            {
                                if (!Wait.Busy)
                                {
                                    UpdateRepo();
                                }
                            },
                            Color.FromArgb(255, 236, 140));
        }

        private void HideListAge()
            => listAgeBar?.Dismiss();
    }
}
