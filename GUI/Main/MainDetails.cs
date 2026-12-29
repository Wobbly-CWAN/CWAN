using System;
using System.Linq;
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
            ManageMods.OpenDetails   += ShowModDetails;
            // CWAN fork: the tiles' Undo does what the page's does
            ManageMods.UndoRequested += UndoFromList;
            ManageMods.NavChanged  += (back, forward) =>
            {
                navBack    = back;
                navForward = forward;
                detailsPage?.SetNav(back, forward);
            };
        }

        private void UndoFromList(ModChange change)
        {
            if (!Wait.Busy)
            {
                QueuePanel_Undo(change);
            }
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
            page.InstallClicked       += () => DetailsAction(mod => ManageMods.SetInstalledBox(mod, true));
            page.UpdateClicked        += () => DetailsAction(mod => ManageMods.SetUpdateBox(mod, true));
            page.RemoveClicked        += () => DetailsAction(mod => ManageMods.SetInstalledBox(mod, false));
            page.UndoClicked          += UndoFromList;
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
                RefreshDetailsActions();
            }
        }

        private void DetailsAction(Action<GUIMod> action)
        {
            if (!Wait.Busy && detailsPage?.SelectedModule is GUIMod mod)
            {
                action(mod);
                // Nothing changed (a question answered with no, an error): the buttons stay right anyway
                RefreshDetailsActions();
            }
        }

        private void RefreshDetailsActions()
        {
            if (detailsPage?.SelectedModule is GUIMod mod)
            {
                var queued = queueModel?.Own.Concat(queueModel.Along)
                                            .FirstOrDefault(r => r.Identifier == mod.Identifier);
                detailsPage.SetActions(ManageMods.DetailsActionsFor(mod, queued));
            }
        }

        // The list isn't on screen while the page is
        private void FocusListOrPage()
        {
            if (DetailsPageSelected && detailsPage != null)
            {
                detailsPage.FocusActions();
            }
            else
            {
                ManageMods.FocusList();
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
