using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the two rows over the mod list, the actions and the tabs
    /// </summary>
    public partial class ManageMods
    {
        internal ModTab CurrentTab => currentTab;

        /// <summary>The toolbar's "Manage instances..." was pressed</summary>
        public event Action? ManageInstances;

        /// <summary>
        /// Show a tab's mods. The search box keeps what's typed, so it searches inside the tab.
        /// </summary>
        internal void SetTab(ModTab tab)
        {
            currentTab = tab;
            foreach (var (button, buttonTab) in TabButtons)
            {
                button.Selected = buttonTab == tab;
            }
            if (MainModList == null || currentInstance == null)
            {
                return;
            }
            var selected = SelectedModule;
            MainModList.SetTab(ModTabs.SearchFor(tab, ModuleLabelList.ModuleLabels, currentInstance));
            // Keep the selected mod if it's still there, else select none
            if (selected == null
                || !ModGrid.Rows.Cast<DataGridViewRow>()
                                .Any(row => (row.Tag as GUIMod)?.Identifier == selected.Identifier))
            {
                ModGrid.CurrentCell = null;
                ModGrid.ClearSelection();
            }
            setInstalledColumnsVisible(MainModList.HasAnyInstalled
                                       && !SearchesExcludeInstalled(MainModList.MergedSearches.ToList())
                                       && MainModList.HasVisibleInstalled());
        }

        private (BarButton button, ModTab tab)[] TabButtons => new (BarButton, ModTab)[]
        {
            (TabAllButton,       ModTab.All),
            (TabAvailableButton, ModTab.Available),
            (TabInstalledButton, ModTab.Installed),
            (TabUpdatesButton,   ModTab.Updates),
        };

        private void InitBars()
        {
            PlayMenu.Renderer        = new FlatToolStripRenderer();
            MoreFiltersMenu.Renderer = new FlatToolStripRenderer();
            // Refilled when it opens. A menu without items doesn't open.
            PlayMenu.Items.AddRange(new ToolStripItem[]
            {
                CommandLinesToolStripSeparator,
                EditCommandLinesToolStripMenuItem,
            });
            PlayMenu.Opening += (sender, e) =>
            {
                FillPlayMenu();
                e.Cancel = false;
            };
            MoreFiltersMenu.Items.AddRange(new ToolStripItem[]
            {
                FilterNewButton,
                FilterReplaceableButton,
                FilterCachedButton,
                FilterUncachedButton,
                FilterIncompatibleButton,
                new ToolStripSeparator(),
                FilterAllButton,
                tagFilterToolStripSeparator,
                FilterTagsToolButton,
                FilterLabelsToolButton,
            });
            MoreFiltersMenu.Opening += FilterMenu_Opening;
            PlayMenu.ScaleFonts();
            MoreFiltersMenu.ScaleFonts();

            PlayButton.Text    = OldText("LaunchGameToolStripMenuItem.Text");
            PlayButton.Glyph   = EmbeddedImages.ksp;
            PlayButton.Click  += LaunchGameToolStripMenuItem_Click;
            PlayMenuButton.ArrowOnly      = true;
            PlayMenuButton.Menu           = PlayMenu;
            PlayMenuButton.AccessibleName = Properties.Resources.ManageModsPlayMenuName;
            UpdateAllButton.Text    = OldText("UpdateAllToolButton.Text");
            UpdateAllButton.Glyph   = EmbeddedImages.update;
            UpdateAllButton.Accent  = UpdateButtonCell.updateBack;
            UpdateAllButton.Enabled = false;
            UpdateAllButton.Click  += UpdateAllToolButton_Click;
            RefreshButton.Text   = OldText("RefreshToolButton.Text");
            RefreshButton.Glyph  = EmbeddedImages.refresh;
            RefreshButton.Click += RefreshToolButton_Click;
            ToolTip.SetToolTip(RefreshButton, OldText("RefreshToolButton.ToolTipText"));
            InstancesButton.Text   = Properties.Resources.ManageModsInstancesButton;
            InstancesButton.Click += (sender, e) => ManageInstances?.Invoke();
            ToolTip.SetToolTip(InstancesButton, Properties.Resources.ManageModsInstancesButtonTip);
            EditModSearches.Dock = DockStyle.None;
            AddInOrder(ActionBar, PlayButton, PlayMenuButton, InstancesButton,
                       UpdateAllButton, RefreshButton, EditModSearches);
            ActionBar.JoinToPrevious = PlayMenuButton;
            ActionBar.Stretch    = EditModSearches;
            ActionBar.MinStretch = 220;
            // Its box stays readable next to the buttons, whatever the font makes of the label
            ActionBar.StretchLeast = () => EditModSearches.WidthForBox(searchBoxLeast);

            foreach (var (button, tab, text, tip) in new (BarButton, ModTab, string, string)[]
            {
                (TabAllButton,       ModTab.All,
                 Properties.Resources.ManageModsTabAll,
                 Properties.Resources.ManageModsTabAllTip),
                (TabAvailableButton, ModTab.Available,
                 Properties.Resources.ManageModsTabAvailable,
                 Properties.Resources.ManageModsTabAvailableTip),
                (TabInstalledButton, ModTab.Installed,
                 Properties.Resources.ManageModsTabInstalled,
                 Properties.Resources.ManageModsTabInstalledTip),
                (TabUpdatesButton,   ModTab.Updates,
                 Properties.Resources.ManageModsTabUpdates,
                 Properties.Resources.ManageModsTabUpdatesTip),
            })
            {
                button.Text           = text;
                button.AccessibleRole = AccessibleRole.PageTab;
                button.Selected       = tab == currentTab;
                button.Click         += (sender, e) => SetTab(tab);
                ToolTip.SetToolTip(button, tip);
            }
            MoreFiltersButton.Text = Properties.Resources.ManageModsMoreFilters;
            MoreFiltersButton.Menu = MoreFiltersMenu;
            ColumnsButton.Text   = OldText("ColumnsToolButton.Text");
            ColumnsButton.Click += ColumnsButton_Click;
            // Down opens this menu too, instead of moving the focus
            ColumnsButton.PreviewKeyDown += (sender, e) => e.IsInputKey |= e.KeyData == Keys.Down;
            ColumnsButton.KeyDown        += (sender, e) =>
            {
                if (e.KeyData == Keys.Down)
                {
                    e.Handled = true;
                    ColumnsButton_Click(sender, e);
                }
            };
            AddInOrder(TabBar, TabAllButton, TabAvailableButton, TabInstalledButton,
                       TabUpdatesButton, MoreFiltersButton, ViewTilesButton, ViewTableButton,
                       ColumnsButton);
            TabBar.RightFrom = ViewTilesButton;

            // Docked controls are laid out last to first, so the actions end up on top
            ActionBar.TabIndex = 0;
            TabBar.TabIndex    = 1;
            hiddenTagsLabelsLinkList.TabIndex = ModGrid.TabIndex + 1;
            Controls.Add(TabBar);
            Controls.Add(ActionBar);
        }

        private static void AddInOrder(WrapBar bar, params Control[] controls)
        {
            for (int i = 0; i < controls.Length; ++i)
            {
                controls[i].TabIndex = i;
            }
            bar.Controls.AddRange(controls);
        }

        /// <summary>A text of the old toolbar, which is translated already</summary>
        internal static string OldText(string key)
            => (new SingleAssemblyComponentResourceManager(typeof(ManageMods)).GetString(key) ?? "")
                   .Replace("&", "");

        /// <summary>The least width of the search box next to the toolbar's buttons, at 100%</summary>
        internal const int SearchBoxLeast = 120;

        private int searchBoxLeast = SearchBoxLeast;

        private void ScaleBars()
        {
            var s = Util.ScaleOf(this) * Util.TextScaleFactor;
            searchBoxLeast = (int)(SearchBoxLeast * s);
            ActionBar.ApplyScale(s);
            EditModSearches.AlignRows(PlayButton.Measure().Height);
            ActionBar.PerformLayout();
            TabBar.ApplyScale(s);
            TileView.ApplyScale(s);
        }

        private void SetUpdateAll(int count)
        {
            UpdateAllButton.Enabled = count > 0;
            UpdateAllButton.Text    = count > 0
                ? string.Format(Properties.Resources.ManageModsUpdateAllCount, count)
                : OldText("UpdateAllToolButton.Text");
            ActionBar.PerformLayout();
        }

        /// <summary>The mods with an update that isn't held</summary>
        private int UnheldUpdateCount
            => MainModList?.Modules.Count(mod => mod.HasUpdate
                                                 && (!Main.Instance?.LabelsHeld(mod.Identifier) ?? true))
               ?? 0;

        private ModTab currentTab = ModTab.All;

        private readonly WrapBar   ActionBar          = new WrapBar();
        private readonly BarButton PlayButton         = new BarButton();
        private readonly BarButton PlayMenuButton     = new BarButton();
        private readonly BarButton InstancesButton    = new BarButton();
        private readonly BarButton UpdateAllButton    = new BarButton();
        private readonly BarButton RefreshButton      = new BarButton();
        private readonly WrapBar   TabBar             = new WrapBar();
        private readonly BarButton TabAllButton       = new BarButton();
        private readonly BarButton TabAvailableButton = new BarButton();
        private readonly BarButton TabInstalledButton = new BarButton();
        private readonly BarButton TabUpdatesButton   = new BarButton();
        private readonly BarButton MoreFiltersButton  = new BarButton();
        private readonly BarButton ColumnsButton      = new BarButton();
        private readonly ContextMenuStrip PlayMenu        = new ContextMenuStrip();
        private readonly ContextMenuStrip MoreFiltersMenu = new ContextMenuStrip();
    }
}
