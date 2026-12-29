using System;
using System.Windows.Forms;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the line that names the page, in place of the row of tabs
    /// </summary>
    public partial class Main
    {
        private void InitPageHeader()
        {
            pageHeader = new PageHeader() { TabIndex = 1 };
            // Docked controls are laid out last to first: added last, so it is above the pages
            splitContainer1.Panel1.Controls.Add(pageHeader);
            foreach (var page in tabController.m_TabPages.Values)
            {
                page.TextChanged += (sender, e) => UpdatePageHeader();
            }
            UpdatePageHeader();
        }

        private void UpdatePageHeader()
        {
            if (pageHeader == null)
            {
                return;
            }
            var page = MainTabControl.SelectedTab;
            if (page == null || page == ManageModsTabPage || page == ModDetailsTabPage)
            {
                pageHeader.SetPage(null, null);
            }
            else
            {
                pageHeader.SetPage(page.Text.Replace("&&", "&"), BackFor(page));
            }
        }

        // Only pages that just show things; the others have their own ways out
        private Action? BackFor(TabPage page)
            => page == PlayTimeTabPage            ? PlayTime_Done
             : page == UnmanagedFilesTabPage      ? UnmanagedFiles_Done
             : page == InstallationHistoryTabPage ? InstallationHistory_Done
             : page == DownloadStatisticsTabPage  ? () => DownloadStatisticsOKButton_Click(null, null)
             : (Action?)null;

        private PageHeader? pageHeader;
    }
}
