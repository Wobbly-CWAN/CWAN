using System.Windows.Forms;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the page with a mod's details, a tab beside the mod list
    /// </summary>
    public partial class Main
    {
        private const string detailsTabName = "ModDetailsTabPage";

        private void InitDetails()
        {
            ManageMods.OpenDetails += ShowModDetails;
            ManageMods.NavChanged  += (back, forward) =>
            {
                navBack    = back;
                navForward = forward;
                detailsPage?.SetNav(back, forward);
            };
        }

        private bool DetailsPageSelected
            => ModDetailsTabPage != null && MainTabControl.SelectedTab == ModDetailsTabPage;

        // Made when first needed, so its controls are made under a window that exists (Mono)
        private ModDetailsPage EnsureDetailsPage()
        {
            if (detailsPage != null)
            {
                return detailsPage;
            }
            var page = new ModDetailsPage()
            {
                Dock  = DockStyle.Fill,
                Media = media,
            };
            page.Back                 += CloseModDetails;
            page.NavBack              += ManageMods.NavGoBackward;
            page.NavForward           += ManageMods.NavGoForward;
            page.OnDownloadClick      += ModInfo_OnDownloadClick;
            page.AddRemoveModuleLabel += ManageMods.TagsLabelsLinkList_AddRemoveModuleLabel;
            page.ShowHideTag          += ManageMods.TagsLabelsLinkList_ShowHideTag;
            page.OnChangeFilter       += (search, merge) =>
            {
                CloseModDetails();
                ManageMods.Filter(search, merge);
            };
            page.ModuleDoubleClicked  += ManageMods.ResetFilterAndSelectModOnList;
            page.SetNav(navBack, navForward);

            ModDetailsTabPage = new TabPage()
            {
                Name                    = detailsTabName,
                Padding                 = ManageModsTabPage.Padding,
                UseVisualStyleBackColor = ManageModsTabPage.UseVisualStyleBackColor,
            };
            ModDetailsTabPage.Controls.Add(page);
            tabController.m_TabPages.Add(detailsTabName, ModDetailsTabPage);
            detailsPage = page;
            return page;
        }

        private void ShowModDetails(GUIMod mod)
        {
            if (Wait.Busy)
            {
                return;
            }
            var page = EnsureDetailsPage();
            LoadModDetails(mod);
            tabController.ShowTab(detailsTabName, 1);
            page.FocusBack();
        }

        private void LoadModDetails(GUIMod mod)
        {
            if (detailsPage != null)
            {
                detailsPage.SelectedModule = mod;
                tabController.RenameTab(detailsTabName, mod.Name.Replace("&", "&&"));
            }
        }

        private void CloseModDetails()
        {
            tabController.ShowTab(ManageModsTabPage.Name);
            tabController.HideTab(detailsTabName);
            ManageMods.FocusList();
        }

        /// <summary>
        /// The mod list is about to be loaded again, so what the page shows is out of date
        /// </summary>
        private void DiscardModDetails()
        {
            if (ModDetailsTabPage == null || !MainTabControl.TabPages.Contains(ModDetailsTabPage))
            {
                return;
            }
            if (DetailsPageSelected)
            {
                CloseModDetails();
            }
            else
            {
                tabController.HideTab(detailsTabName);
            }
        }

        private TabPage?        ModDetailsTabPage;
        private ModDetailsPage? detailsPage;
        private bool            navBack;
        private bool            navForward;
    }
}
