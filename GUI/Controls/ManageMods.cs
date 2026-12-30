using System;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Windows.Forms;
using System.ComponentModel;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using Autofac;
using log4net;

using CKAN.Configuration;
using CKAN.IO;
using CKAN.Extensions;
using CKAN.Instances;
using CKAN.Versioning;
using CKAN.GUI.Attributes;

namespace CKAN.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class ManageMods : UserControl, ISearchableControl
    {
        public ManageMods()
        {
            InitializeComponent();
            // CWAN fork: the widths at 96 DPI, to scale from
            RememberColumnWidths();
            ModGrid.ScaleFonts();
            // CWAN fork (D47)
            InitIconColumn();
            // CWAN fork: the button that opens a mod's details, before the columns are put in order
            InitDetailsColumn();
            // CWAN fork: the installed and latest versions right after the name. Only on screen,
            // the columns stay where they are.
            InstalledVersion.DisplayIndex = DetailsCol.DisplayIndex + 1;
            LatestVersion.DisplayIndex    = DetailsCol.DisplayIndex + 2;
            ModListContextMenuStrip.ScaleFonts();
            ModListHeaderContextMenuStrip.ScaleFonts();
            if (Util.DarkMode)
            {
                ModGrid.BorderStyle = BorderStyle.None;
            }
            uninstallingStyle = new DataGridViewCellStyle()
            {
                Font = new Font(ModGrid.Font, FontStyle.Strikeout),
            };

            ToolTip.SetToolTip(InstallAllCheckbox, Properties.Resources.ManageModsInstallAllCheckboxTooltip);
            // CWAN fork: one click here would mark every mod for removal
            InstallAllCheckbox.Visible = false;
            ToolTip.ScaleFonts();
            FilterReplaceableButton.ToolTipText     = Properties.Resources.FilterLinkToolTip;
            FilterCachedButton.ToolTipText          = Properties.Resources.FilterLinkToolTip;
            FilterUncachedButton.ToolTipText        = Properties.Resources.FilterLinkToolTip;
            FilterNewButton.ToolTipText             = Properties.Resources.FilterLinkToolTip;
            FilterIncompatibleButton.ToolTipText    = Properties.Resources.FilterLinkToolTip;

            // CWAN fork: the buttons over the list, and the tabs
            InitBars();
            // CWAN fork: the other view of the list
            InitTiles();
            ModGrid.SelectionChanged += new EventHandler(
                                            Util.Debounce<EventArgs>((sender, e) => {},
                                                                     (sender, e) => false,
                                                                     (sender, e) => false,
                                                                     (sender, e) => Util.Invoke(this, () => ModGrid_SelectionChanged(sender, e)),
                                                                     100));

            ModGrid.Resize += new EventHandler(Util.Debounce<EventArgs>(
                                  (sender, e) => Util.Invoke(this, () =>
                                  {
                                      // Expand/contract large columns to use the available space efficiently
                                      ModName.AutoSizeMode       = DataGridViewAutoSizeColumnMode.Fill;
                                      Author.AutoSizeMode        = DataGridViewAutoSizeColumnMode.Fill;
                                      LatestVersion.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
                                      Description.AutoSizeMode   = DataGridViewAutoSizeColumnMode.Fill;
                                  }),
                                  (sender, e) => false,
                                  (sender, e) => false,
                                  (sender, e) => Util.Invoke(this, () =>
                                  {
                                      // Now make them resizable again
                                      ModName.AutoSizeMode       = DataGridViewAutoSizeColumnMode.NotSet;
                                      Author.AutoSizeMode        = DataGridViewAutoSizeColumnMode.NotSet;
                                      LatestVersion.AutoSizeMode = DataGridViewAutoSizeColumnMode.NotSet;
                                      Description.AutoSizeMode   = DataGridViewAutoSizeColumnMode.NotSet;
                                  }),
                                  250));

            repoData = ServiceLocator.Container.Resolve<RepositoryDataManager>();

            navHistory = new NavigationHistory<GUIMod>();

            // Initialize navigation. This should be called as late as
            // possible, once the UI is "settled" from its initial load.
            NavInit();

            FilterTagsToolButton.DropDown.Renderer = new FlatToolStripRenderer();
            FilterLabelsToolButton.DropDown.Renderer = new FlatToolStripRenderer();
            ModListContextMenuStrip.Renderer = new FlatToolStripRenderer();
            ModListHeaderContextMenuStrip.Renderer = new FlatToolStripRenderer();
            LabelsContextMenuStrip.Renderer = new FlatToolStripRenderer();

            if (Platform.IsMono)
            {
                // Mono renders all blank cells if we add padding
                ModGrid.DefaultCellStyle.Padding = new Padding(0);
                // Mono doesn't resize column headers correctly
                ModGrid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
                ResizeColumnHeaders();
                ModGrid.ColumnWidthChanged += (sender, e) => ResizeColumnHeaders();
                // Mono leaves the scroll bars behind when the window is resized under a mod's page
                Util.RelayoutWhenShown(ModGrid);
            }
        }

        private void ResizeColumnHeaders()
        {
            var g = CreateGraphics();
            ModGrid.ColumnHeadersHeight = ModGrid.Columns.OfType<DataGridViewColumn>().Max(col =>
                ModGrid.ColumnHeadersDefaultCellStyle.Padding.Vertical
                + g.StringHeight(col.HeaderText,
                                 col.HeaderCell?.Style?.Font
                                               ?? ModGrid.ColumnHeadersDefaultCellStyle.Font
                                               ?? SystemFonts.DefaultFont,
                                 col.Width - (2 * ModGrid.ColumnHeadersDefaultCellStyle.Padding.Horizontal)));
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(ManageMods));
        private readonly RepositoryDataManager repoData;
        private DateTime lastSearchTime;
        private string? lastSearchKey;
        private readonly NavigationHistory<GUIMod> navHistory;
        private readonly DataGridViewCellStyle uninstallingStyle;

        private List<ModChange>?            currentChangeSet;
        private Dictionary<GUIMod, string>? conflicts;
        private bool freezeChangeSet = false;

        public event Action<string>?                      RaiseMessage;
        public event Action<string>?                      RaiseError;
        public event Action<string>?                      SetStatusBar;
        public event Action?                              ClearStatusBar;
        public event Action<string>?                      LaunchGame;
        public event Action?                              EditCommandLines;
        public event Action<IReadOnlyCollection<GUIMod>>? DownloadModules;

        public ModList? MainModList
        {
            get;
            [ForbidGUICalls]
            private set;
        }

        /// <summary>CWAN fork: the game whose list is loaded</summary>
        internal GameInstance? LoadedInstance
        {
            get;
            [ForbidGUICalls]
            private set;
        }

        private IEnumerable<(DataGridViewColumn, bool)> SortColumnsAndDescending
            => SortColumnNames.Zip(descending)
                              .Select(tuple => ModGrid.Columns[tuple.First]
                                               is DataGridViewColumn col
                                                   ? ((DataGridViewColumn, bool)?)(col, tuple.Second)
                                                   : null)
                              .OfType<(DataGridViewColumn, bool)>();

        private List<string> SortColumnNames
        {
            get
            {
                if (guiConfig == null)
                {
                    return new List<string>();
                }
                // Make sure we don't return any column the GUI doesn't know about.
                var unknownCols = guiConfig.SortColumns.Where(col => !ModGrid.Columns.Contains(col))
                                                       .ToList();
                foreach (var unknownCol in unknownCols)
                {
                    int index = guiConfig.SortColumns.IndexOf(unknownCol);
                    guiConfig.SortColumns.RemoveAt(index);
                    guiConfig.MultiSortDescending.RemoveAt(index);
                }
                return guiConfig.SortColumns;
            }
        }

        private static GUIConfiguration?    guiConfig       => Main.Instance?.configuration;
        private static GameInstance?        currentInstance => Main.Instance?.CurrentInstance;
        private static GameInstanceManager? manager         => Main.Instance?.Manager;
        private static IUser?               user            => Main.Instance?.currentUser;

        private List<bool> descending => guiConfig?.MultiSortDescending ?? new List<bool>();

        public event Action<GUIMod?>? OnSelectedModuleChanged;
        public event Action<List<ModChange>?, Dictionary<GUIMod, string>?>? OnChangeSetChanged;
        public event Action? OnRegistryChanged;

        public event Action<List<ModChange>?, Dictionary<GUIMod, string>?>? StartChangeSet;
        /// <summary>CWAN fork: install the waiting changes</summary>
        public event Action<List<ModChange>>? ApplyChangeSet;
        /// <summary>CWAN fork: the player should see the queue</summary>
        public event Action? ShowQueue;
        public event Action<IEnumerable<GUIMod>>? LabelsAfterUpdate;

        private void EditModSearches_ShowError(string error)
        {
            RaiseError?.Invoke(error);
        }

        private List<ModChange>? ChangeSet
        {
            get => currentChangeSet;
            [ForbidGUICalls]
            set
            {
                var orig = currentChangeSet;
                currentChangeSet = value;
                if (!ReferenceEquals(orig, value))
                {
                    ChangeSetUpdated();
                }
            }
        }

        [ForbidGUICalls]
        private void ChangeSetUpdated()
        {
            Util.Invoke(this, () =>
            {
                if (ChangeSet == null || ChangeSet.Count == 0)
                {
                    InstallAllCheckbox.Checked = true;
                }
                OnChangeSetChanged?.Invoke(ChangeSet, Conflicts);

                var removing = changeIdentifiersOfType(GUIModChangeType.Remove)
                               .Except(changeIdentifiersOfType(GUIModChangeType.Install))
                               .ToHashSet();
                if (MainModList != null)
                {
                    // CWAN fork: updates the player didn't pick, and who needs them
                    var comesAlong = (ChangeSet ?? Enumerable.Empty<ModChange>())
                        .OfType<ModUpgrade>()
                        .Where(ch => !ch.IsUserRequested)
                        .GroupBy(ch => ch.Mod.identifier)
                        .ToDictionary(grp => grp.Key,
                                      grp => string.Join(", ", grp.SelectMany(ch => ch.Reasons)
                                                                  .OfType<SelectionReason.RelationshipReason>()
                                                                  .Select(r => r.Parent.name)
                                                                  .Distinct()));
                    foreach ((string ident, DataGridViewRow row) in MainModList.full_list_of_mod_rows)
                    {
                        if (row.Cells[UpdateCol.Index] is UpdateButtonCell button)
                        {
                            var names = comesAlong.TryGetValue(ident, out var parents) ? parents : null;
                            var changed = button.ComesAlongFor != names;
                            button.ComesAlongFor = names;
                            SetUpdateCellToolTip(row);
                            if (changed && ModGrid.Rows.Contains(row) && row.Index >= 0)
                            {
                                ModGrid.InvalidateCell(button);
                            }
                        }
                        if (removing.Contains(ident))
                        {
                            // Set strikeout font for rows being uninstalled
                            row.DefaultCellStyle = uninstallingStyle;
                        }
                        else if (row.DefaultCellStyle == uninstallingStyle)
                        {
                            // Clear strikeout font for rows not being uninstalled
                            row.DefaultCellStyle = null;
                        }
                    }
                }
            });
        }

        /// <summary>
        /// CWAN fork: what clicking the update button does. A conflict's text goes first.
        /// </summary>
        private void SetUpdateCellToolTip(DataGridViewRow row)
        {
            if (row.Cells[UpdateCol.Index] is UpdateButtonCell button
                && row.Tag is GUIMod gmod)
            {
                button.ToolTipText =
                    Conflicts != null && Conflicts.TryGetValue(gmod, out var conflictText)
                        ? conflictText
                    : button.ComesAlongFor != null
                        ? string.Format(Properties.Resources.ManageModsUpdateComesAlongToolTip,
                                        button.ComesAlongFor)
                    : button.Value is true
                        ? Properties.Resources.ManageModsUpdateQueuedToolTip
                    : (gmod.ChosenUpdate ?? gmod.HeldUpdate) is CkanModule update
                        ? string.Format(Properties.Resources.ManageModsUpdateButtonToolTip,
                                        gmod.Name, update.version)
                        : "";
            }
        }

        private IEnumerable<string> changeIdentifiersOfType(GUIModChangeType changeType)
            => (currentChangeSet ?? Enumerable.Empty<ModChange>())
                .Where(ch => ch?.ChangeType == changeType)
                .Select(ch => ch.Mod.identifier);

        private Dictionary<GUIMod, string>? Conflicts
        {
            get => conflicts;
            [ForbidGUICalls]
            set
            {
                var orig = conflicts;
                conflicts = value;
                if (orig != value)
                {
                    Util.Invoke(this, () => ConflictsUpdated(orig));
                }
            }
        }

        private void ConflictsUpdated(Dictionary<GUIMod, string>? prevConflicts)
        {
            if (Conflicts == null)
            {
                // Clear status bar if no conflicts
                ClearStatusBar?.Invoke();
            }

            if (currentInstance != null)
            {
                var registry = RegistryManager.Instance(currentInstance, repoData).registry;
                if (prevConflicts != null)
                {
                    // Mark old conflicts as non-conflicted
                    // (rows that are _still_ conflicted will be marked as such in the next loop)
                    foreach (GUIMod guiMod in prevConflicts.Keys)
                    {
                        SetUnsetRowConflicted(guiMod, false, null, currentInstance, registry);
                    }
                }
                if (Conflicts != null)
                {
                    // Mark current conflicts as conflicted
                    foreach ((GUIMod guiMod, string conflict_text) in Conflicts)
                    {
                        SetUnsetRowConflicted(guiMod, true, conflict_text, currentInstance, registry);
                    }
                }
            }
            TileView.Invalidate();
        }

        private void SetUnsetRowConflicted(GUIMod       guiMod,
                                           bool         conflicted,
                                           string?      tooltip,
                                           GameInstance inst,
                                           Registry     registry)
        {
            if (MainModList?.ReapplyLabels(guiMod, conflicted, inst, registry)
                is DataGridViewRow row
                && ModGrid.Rows.Contains(row)
                && row.Index >= 0)
            {
                foreach (var cell in row.Cells.OfType<DataGridViewCell>()
                                              .Where(c => c.ColumnIndex != Description.Index))
                {
                    cell.ToolTipText = tooltip;
                }
                // CWAN fork: the latest version cell has a tooltip of its own
                if (tooltip == null && row.Tag is GUIMod rowMod)
                {
                    ModList.SetLatestVersionCell(row, rowMod);
                    SetUpdateCellToolTip(row);
                }
                if (row.Visible)
                {
                    ModGrid.InvalidateRow(row.Index);
                }
            }
        }

        private void RefreshToolButton_Click(object? sender, EventArgs? e)
        {
            // If user is holding Shift or Ctrl, force a full update
            Main.Instance?.UpdateRepo(ModifierKeys.HasAnyFlag(Keys.Control, Keys.Shift));
        }

        #region Filter dropdown

        private void FilterMenu_Opening(object? sender, CancelEventArgs? e)
        {
            // The menu items' dropdowns can't be accessed if they're empty
            FilterTagsToolButton_DropDown_Opening(null, null);
            FilterLabelsToolButton_DropDown_Opening(null, null);
        }

        private void FilterTagsToolButton_DropDown_Opening(object? sender, CancelEventArgs? e)
        {
            if (currentInstance != null)
            {
                var registry = RegistryManager.Instance(currentInstance, repoData).registry;
                FilterTagsToolButton.DropDownItems.Clear();
                FilterTagsToolButton.DropDownItems.AddRange(
                    registry.Tags.OrderBy(kvp => kvp.Key)
                                 .Select(kvp => AddMouseDownHandler(new ToolStripMenuItem(
                                                    $"{kvp.Key} ({kvp.Value.ModuleIdentifiers.Count})")
                                                {
                                                    Tag         = kvp.Value,
                                                    ToolTipText = Properties.Resources.FilterLinkToolTip,
                                                }, tagFilterButton_Click))
                                 .OfType<ToolStripItem>()
                                 .Append(untaggedFilterToolStripSeparator)
                                 .Append(AddMouseDownHandler(new ToolStripMenuItem(
                                             string.Format(Properties.Resources.MainLabelsUntagged,
                                                           registry.Untagged.Count))
                                         {
                                             Tag = null
                                         }, tagFilterButton_Click))
                                 .ToArray());
            }
        }

        private void FilterLabelsToolButton_DropDown_Opening(object? sender, CancelEventArgs? e)
        {
            if (currentInstance != null)
            {
                FilterLabelsToolButton.DropDownItems.Clear();
                FilterLabelsToolButton.DropDownItems.AddRange(
                    ModuleLabelList.ModuleLabels
                                   .LabelsFor(currentInstance.Name)
                                   .Select(mlbl => AddMouseDownHandler(new ToolStripMenuItem(
                                                       $"{mlbl.Name} ({mlbl.ModuleCount(currentInstance.Game)})")
                                                   {
                                                       Tag         = mlbl,
                                                       BackColor   = mlbl.Color ?? Color.Transparent,
                                                       ForeColor   = mlbl.Color?.ForeColorForBackColor()
                                                                               ?? SystemColors.ControlText,
                                                       ToolTipText = Properties.Resources.FilterLinkToolTip,
                                                   }, customFilterButton_Click))
                                   .ToArray());
                FilterLabelsToolButton.DropDownItems.Add(FilterLabelsToolStripSeparator);
                FilterLabelsToolButton.DropDownItems.Add(FilterLabelsEditToolStripMenuItem);
            }
        }

        #endregion

        #region Filter right click menu

        private void LabelsContextMenuStrip_Opening(object? sender, CancelEventArgs? e)
        {
            if (e != null && currentInstance != null
                && SelectedModules.ToArray() is { Length: > 0 } and var modules)
            {
                LabelsContextMenuStrip.Items.Clear();
                foreach (var mlbl in ModuleLabelList.ModuleLabels.LabelsFor(currentInstance.Name))
                {
                    var idents = mlbl.IdentifiersFor(currentInstance.Game)
                                     .ToHashSet();
                    var groups = modules.GroupBy(m => idents.Contains(m.Identifier))
                                        .OrderBy(grp => grp.Key)
                                        .ToArray();
                    foreach (var grp in groups)
                    {
                        LabelsContextMenuStrip.Items.Add(
                            new ToolStripMenuItem(groups.Length == 1
                                                      ? mlbl.Name
                                                      : string.Format(
                                                            grp.Key
                                                                ? Properties.Resources.ManageModsLabelRemoveMultiple
                                                                : Properties.Resources.ManageModsLabelAddMultiple,
                                                            mlbl.Name, grp.Count()),
                                                  null, labelMenuItem_Click)
                            {
                                BackColor    = mlbl.Color ?? Color.Transparent,
                                ForeColor    = mlbl.Color?.ForeColorForBackColor()
                                                         ?? SystemColors.ControlText,
                                Checked      = grp.Key,
                                CheckOnClick = true,
                                Tag          = (label:   mlbl,
                                                modules: grp.ToArray()),
                            });
                    }
                }
                LabelsContextMenuStrip.Items.Add(labelsToolStripSeparator);
                LabelsContextMenuStrip.Items.Add(editLabelsToolStripMenuItem);
                e.Cancel = false;
            }
        }

        private void labelMenuItem_Click(object? sender, EventArgs? e)
        {
            if (currentInstance != null && SelectedModule != null
                && sender is ToolStripMenuItem { Tag: (ModuleLabel mlbl, GUIMod[] modules) })
            {
                ToggleModuleLabel(mlbl, currentInstance, modules);
            }
        }

        private void editLabelsToolStripMenuItem_Click(object? sender, EventArgs? e)
        {
            if (user != null && manager != null && currentInstance != null)
            {
                var eld = new EditLabelsDialog(user, manager, ModuleLabelList.ModuleLabels);
                eld.ShowDialog(this);
                eld.Dispose();
                ModuleLabelList.ModuleLabels.Save(ModuleLabelList.DefaultPath);
                var registry = RegistryManager.Instance(currentInstance, repoData).registry;
                if (MainModList != null)
                {
                    foreach (var module in MainModList.Modules)
                    {
                        MainModList.ReapplyLabels(module, Conflicts?.ContainsKey(module) ?? false,
                                                  currentInstance, registry);
                    }
                    UpdateHiddenTagsAndLabels();
                    MainModList.ResetHasUpdate(currentInstance, registry, ChangeSet, ModGrid.Rows);
                    SetUpdateAll(UnheldUpdateCount);
                    UpdateCol.Visible = UpdateAllButton.Enabled || AnyHeldUpdate;
                    // CWAN fork: holds may have changed
                    UpdateChangeSetAndConflicts(currentInstance, registry);
                }
            }
        }

        private static ToolStripMenuItem AddMouseDownHandler(ToolStripMenuItem item, MouseEventHandler handler)
        {
            item.MouseDown += handler;
            return item;
        }

        #endregion

        private void tagFilterButton_Click(object? sender, MouseEventArgs? e)
        {
            var clicked = sender as ToolStripMenuItem;
            var merge = ModifierKeys.HasAnyFlag(Keys.Control, Keys.Shift) || e?.Button == MouseButtons.Middle;
            Filter(ModList.FilterToSavedSearch(currentInstance!, GUIModFilter.Tag, ModuleLabelList.ModuleLabels, clicked?.Tag as ModuleTag, null), merge);
        }

        private void customFilterButton_Click(object? sender, MouseEventArgs? e)
        {
            var clicked = sender as ToolStripMenuItem;
            var merge = ModifierKeys.HasAnyFlag(Keys.Control, Keys.Shift) || e?.Button == MouseButtons.Middle;
            Filter(ModList.FilterToSavedSearch(currentInstance!, GUIModFilter.CustomLabel, ModuleLabelList.ModuleLabels, null, clicked?.Tag as ModuleLabel), merge);
        }

        private void FilterReplaceableButton_Click(object? sender, MouseEventArgs? e)
        {
            var merge = ModifierKeys.HasAnyFlag(Keys.Control, Keys.Shift) || e?.Button == MouseButtons.Middle;
            Filter(ModList.FilterToSavedSearch(currentInstance!, GUIModFilter.Replaceable, ModuleLabelList.ModuleLabels), merge);
        }

        private void FilterCachedButton_Click(object? sender, MouseEventArgs? e)
        {
            var merge = ModifierKeys.HasAnyFlag(Keys.Control, Keys.Shift) || e?.Button == MouseButtons.Middle;
            Filter(ModList.FilterToSavedSearch(currentInstance!, GUIModFilter.Cached, ModuleLabelList.ModuleLabels), merge);
        }

        private void FilterUncachedButton_Click(object? sender, MouseEventArgs? e)
        {
            var merge = ModifierKeys.HasAnyFlag(Keys.Control, Keys.Shift) || e?.Button == MouseButtons.Middle;
            Filter(ModList.FilterToSavedSearch(currentInstance!, GUIModFilter.Uncached, ModuleLabelList.ModuleLabels), merge);
        }

        private void FilterNewButton_Click(object? sender, MouseEventArgs? e)
        {
            var merge = ModifierKeys.HasAnyFlag(Keys.Control, Keys.Shift) || e?.Button == MouseButtons.Middle;
            Filter(ModList.FilterToSavedSearch(currentInstance!, GUIModFilter.NewInRepository, ModuleLabelList.ModuleLabels), merge);
        }

        private void FilterIncompatibleButton_Click(object? sender, MouseEventArgs? e)
        {
            var merge = ModifierKeys.HasAnyFlag(Keys.Control, Keys.Shift) || e?.Button == MouseButtons.Middle;
            Filter(ModList.FilterToSavedSearch(currentInstance!, GUIModFilter.Incompatible, ModuleLabelList.ModuleLabels), merge);
        }

        private void FilterAllButton_Click(object? sender, MouseEventArgs? e)
        {
            // CWAN fork: no tab, so also the mods for other game versions. Filter goes to All mods.
            Filter(ModList.FilterToSavedSearch(currentInstance!, GUIModFilter.All, ModuleLabelList.ModuleLabels), false);
            SetTab(ModTab.Everything);
        }

        /// <summary>
        /// Called when the ModGrid filter (all, compatible, incompatible...) is changed.
        /// </summary>
        /// <param name="search">Search string</param>
        /// <param name="merge">If true, merge with current searches, else replace</param>
        public void Filter(SavedSearch search, bool merge)
        {
            if (currentInstance != null)
            {
                var searches = search.Values
                                     .Select(s => ModSearch.Parse(ModuleLabelList.ModuleLabels, currentInstance!, s))
                                     .OfType<ModSearch>()
                                     .ToList();

                Util.Invoke(ModGrid, () =>
                {
                    if (merge)
                    {
                        EditModSearches.MergeSearches(searches);
                    }
                    else
                    {
                        // CWAN fork: show all of what was asked for
                        if (currentTab != ModTab.All)
                        {
                            SetTab(ModTab.All);
                        }
                        EditModSearches.SetSearches(searches);
                    }
                    ShowHideColumns(searches);
                });
            }
        }

        public void SetSearches(List<ModSearch> searches)
        {
            Util.Invoke(ModGrid, () =>
            {
                MainModList?.SetSearches(searches);
                EditModSearches.SetSearches(searches);
                ShowHideColumns(searches);
            });
        }

        private void ShowHideColumns(List<ModSearch> searches)
        {
            // Ask the configuration which columns to show.
            foreach (DataGridViewColumn col in ModGrid.Columns)
            {
                // Some columns are always shown, and others are handled by UpdateModsList()
                if (col.Name != "Installed" && col.Name != "UpdateCol" && col.Name != "ReplaceCol"
                    && !installedColumns.Contains(col))
                {
                    col.Visible = !guiConfig?.HiddenColumnNames.Contains(col.Name) ?? true;
                }
            }

            // If these columns aren't hidden by the user, show them if the search includes installed modules
            setInstalledColumnsVisible((MainModList?.HasAnyInstalled ?? false)
                                       && !SearchesExcludeInstalled(searches)
                                       && MainModList.HasVisibleInstalled());
            // CWAN fork (D47)
            ShowHideIconColumn();
            // CWAN fork: the view the player chose
            if (guiConfig != null)
            {
                SetView(guiConfig.ModListTiles, save: false);
            }
        }

        private DataGridViewColumn[] installedColumns => new DataGridViewColumn[]
        {
            AutoInstalled, InstalledVersion, InstallDate,
        };

        private void setInstalledColumnsVisible(bool visible)
        {
            if (guiConfig != null)
            {
                var hiddenColumnNames = guiConfig.HiddenColumnNames;
                foreach (var col in installedColumns)
                {
                    col.Visible = visible && !hiddenColumnNames.Contains(col.Name);
                }
            }
        }

        private static bool SearchesExcludeInstalled(List<ModSearch>? searches)
            => searches is { Count: > 0 }
               && searches.All(s => s.Installed == false);

        public void MarkAllUpdates()
        {
            if (MainModList != null)
            {
                WithFrozenChangeset(() =>
                {
                    var checkboxes = MainModList.full_list_of_mod_rows
                                                .Values
                                                .Where(row => row.Tag is GUIMod { Identifier: string ident, HasUpdate: true }
                                                              && (!Main.Instance?.LabelsHeld(ident) ?? false))
                                                .SelectWithCatch(row => row.Cells[UpdateCol.Index],
                                                                 (row, exc) => null)
                                                .OfType<DataGridViewCheckBoxCell>();
                    foreach (var checkbox in checkboxes)
                    {
                        checkbox.Value = true;
                    }
                    ModGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);

                    // only sort by Update column if checkbox in settings checked
                    if (guiConfig?.AutoSortByUpdate ?? false)
                    {
                        // Retain their current sort as secondaries
                        AddSort(UpdateCol, true);
                        UpdateFilters();
                        // Select the top row and scroll the list to it.
                        if (//ModGrid.Rows is [DataGridViewRow row, ..]
                            ModGrid.Rows.Count > 0
                            && ModGrid.Rows[0] is DataGridViewRow row)
                        {
                            ModGrid.CurrentCell = row.Cells[SelectableColumnIndex()];
                        }
                    }
                });
                // CWAN fork: say which updates a held mod is in the way of
                if (MainModList.Modules.Where(mod => mod.HeldUpdate != null && !mod.UpdateHeldToo)
                                       .Select(mod => string.Format(Properties.Resources.ManageModsNotUpdatedHeld,
                                                                    $"{mod.HeldUpdate?.name} {mod.HeldUpdate?.version}",
                                                                    string.Join(", ", mod.HeldNeeded.Select(m => $"{m.name} {m.version}"))))
                                       .ToArray()
                    is { Length: > 0 } leftOut)
                {
                    SetStatusBar?.Invoke(string.Join("; ", leftOut));
                }
            }
        }

        /// <summary>CWAN fork: true if a mod has an update that only a held mod is in the way of</summary>
        private bool AnyHeldUpdate => MainModList?.Modules.Any(mod => mod.HeldUpdate != null) ?? false;

        // CWAN fork: text, Yes button, No button. Tests put their own answer here.
        internal static Func<string, string, string, bool> AskYesNo =
            (text, yes, no) => Main.Instance?.YesNoDialog(text, yes, no) ?? false;

        /// <summary>
        /// CWAN fork: a hand-picked version newer than the best one that leaves the held mods alone,
        /// or any version if none does
        /// </summary>
        private static bool PickNeedsHeld(GUIMod gmod)
            => gmod.SelectedMod is CkanModule picked
               && (Equals(gmod.LatestCompatibleMod, gmod.HeldInstallTarget)
                   || Equals(picked, gmod.HeldInstallTarget)
                   || (gmod.LatestCompatibleMod is CkanModule best && picked.version > best.version));

        /// <summary>
        /// CWAN fork: a ticked update needs an update of a mod that the player holds. Ask what to do.
        /// </summary>
        /// <returns>true to go on with an update, false if there's nothing to update</returns>
        private static bool AskHeldUpdate(GUIMod gmod)
        {
            var target = (gmod.PickedByHand && !Equals(gmod.SelectedMod, gmod.InstalledMod?.Module)
                              ? gmod.SelectedMod : null)
                         ?? gmod.HeldUpdate ?? gmod.HeldInstallTarget ?? gmod.LatestCompatibleMod;
            // A new mod can have an older version that goes with the held mod
            var older  = gmod.HeldInstall && !Equals(gmod.LatestCompatibleMod, gmod.HeldInstallTarget)
                             ? gmod.LatestCompatibleMod
                             : null;
            gmod.UpdateHeldToo = AskYesNo(
                string.Format(gmod.HeldInstall ? Properties.Resources.ManageModsInstallNeedsHeld
                                               : Properties.Resources.ManageModsUpdateNeedsHeld,
                              $"{target?.name} {target?.version}",
                              string.Join(", ", gmod.HeldNeeded.Select(m => $"{m.name} {m.version}")),
                              string.Join(", ", gmod.HeldNeeded.Select(m => $"{m.name} {gmod.InstalledVersionOf(m.identifier)}"))),
                gmod.HeldInstall ? Properties.Resources.ManageModsInstallNeedsHeldYes
                                 : Properties.Resources.ManageModsUpdateNeedsHeldYes,
                older != null ? string.Format(Properties.Resources.ManageModsInstallOlderInstead, older.version)
                              : Properties.Resources.ManageModsUpdateNeedsHeldNo);
            gmod.OlderInsteadOfHeld = !gmod.UpdateHeldToo && older != null;
            return gmod.UpdateHeldToo || gmod.HasUpdate || older != null;
        }

        private void UpdateAllToolButton_Click(object? sender, EventArgs? e)
        {
            MarkAllUpdates();
        }

        /// <summary>
        /// CWAN fork: install what waits, or show why that can't be done
        /// </summary>
        internal void ApplyPending()
        {
            if (ChangeSet is { Count: > 0 } changes)
            {
                if (HasConflicts)
                {
                    ShowQueue?.Invoke();
                }
                else
                {
                    ApplyChangeSet?.Invoke(changes);
                }
            }
        }

        /// <summary>CWAN fork: the installed version of a mod in the list, if any</summary>
        internal ModuleVersion? InstalledVersionOf(string identifier)
            => MainModList != null
               && MainModList.full_list_of_mod_rows.TryGetValue(identifier, out DataGridViewRow? row)
               && row.Tag is GUIMod gmod
                   ? gmod.InstalledMod?.Module.version
                   : null;

        internal void FocusList() => (TilesShown ? (Control)TileView : ModGrid).Focus();

        private void FillPlayMenu()
        {
            if (guiConfig != null)
            {
                PlayMenu.Items.Clear();
                PlayMenu.Items.AddRange(
                    PlayItems(manager?.CurrentInstance, guiConfig.CommandLines,
                              manager?.SteamLibrary.Games.Length > 0,
                              LaunchGameToolStripMenuItem_Click, OpenSteamOrSay, OpenPage)
                        .Append(CommandLinesToolStripSeparator)
                        .Append(EditCommandLinesToolStripMenuItem)
                        .ToArray());
            }
        }

        private bool OpenSteamOrSay(string url)
        {
            var opened = OpenSteam(url);
            if (!opened)
            {
                RaiseError?.Invoke(Properties.Resources.ManageModsSteamDidntOpen);
            }
            return opened;
        }

        /// <summary>Opens Steam's addresses; tests replace it</summary>
        internal Func<string, bool> OpenSteam = url => Utilities.ProcessStartURL(url);

        /// <summary>Opens pages of the website; tests replace it</summary>
        internal Action<string> OpenPage = url => Utilities.ProcessStartURL(url);

        /// <summary>
        /// CWAN fork: the ways to start the game, over "Edit command lines". The first one
        /// is what Play starts, and has the tick.
        /// </summary>
        internal static IEnumerable<ToolStripItem> PlayItems(GameInstance?         inst,
                                                             IReadOnlyList<string> savedLines,
                                                             bool                  hasSteamGames,
                                                             EventHandler          play,
                                                             Func<string, bool>    openSteam,
                                                             Action<string>        openPage)
        {
            var cmdLines = RealLines(inst, savedLines);
            // CWAN fork: the play time notes tell lines apart only beside a Steam line
            var choice = cmdLines.Any(SteamLibrary.IsSteamCmdLine) && hasSteamGames;
            var wobbly = inst?.Game is Games.WobblyLife.WobblyLife;
            foreach (var (cmdLine, i) in cmdLines.Select((c, i) => (c, i)))
            {
                var steam = choice && SteamLibrary.IsSteamCmdLine(cmdLine);
                var ownXbox = wobbly && inst != null
                              && Games.WobblyLife.WobblyLife.IsOwnXboxCommandLine(inst.GameDir, cmdLine);
                yield return new ToolStripMenuItem(ownXbox ? Properties.Resources.ManageModsPlayXboxApp
                                                           : CmdLineLabel(wobbly, cmdLine),
                                                   null, play)
                {
                    Tag     = cmdLine,
                    Checked = i == 0,
                    ShortcutKeyDisplayString = steam ? Properties.Resources.ManageModsSteamPlayTimeYesTooltip : "",
                    // CWAN fork: the Xbox app's command means nothing to a player
                    ToolTipText = string.Join(Environment.NewLine, new string?[]
                    {
                        ownXbox ? null : cmdLine,
                        choice && !steam ? Properties.Resources.ManageModsPlayNoPlayTime : null,
                    }.OfType<string>()),
                };
            }
            // The Xbox app's game is the normal game itself, and a base game starts as it is
            if (wobbly && inst != null
                && CopyMetadata.LoadActive(inst.GameDir) is { InPlace: false, SourceKind: GameSourceKind.Steam }
                && inst.Game is Games.WobblyLife.WobblyLife game)
            {
                yield return new ToolStripSeparator();
                yield return new ToolStripMenuItem(Properties.Resources.ManageModsPlayWithoutMods, null,
                                                   (sender, e) => openSteam($"steam://rungameid/{game.SteamAppId}"))
                {
                    Name = "PlayWithoutMods",
                };
            }
            // CWAN fork: the Xbox app's game has no second copy to start without mods
            if (wobbly && inst != null
                && CopyMetadata.IsInPlaceGame(inst.GameDir)
                && !InPlaceHealth.IsNormalGame(inst))
            {
                yield return new ToolStripSeparator();
                yield return new ToolStripMenuItem(Properties.Resources.ManageModsPlayRemoveFirst, null,
                                                   (sender, e) => openPage(HelpURLs.RemoveMods))
                {
                    Name        = "RemoveModsFirst",
                    ToolTipText = Properties.Resources.ManageModsPlayRemoveFirstTip,
                };
            }
        }

        /// <summary>CWAN fork: the lines as they will really be started, each once</summary>
        private static IReadOnlyList<string> RealLines(GameInstance? inst, IEnumerable<string> cmdLines)
            => inst?.Game is Games.WobblyLife.WobblyLife
                   ? cmdLines.Select(c => Games.WobblyLife.WobblyLife.LaunchCommand(inst.GameDir, c))
                             .Distinct().ToArray()
                   : cmdLines.ToArray();

        /// <summary>What the Play button's tooltip says, empty if the edition isn't known</summary>
        internal static string PlayTip(GameInstance? inst, IEnumerable<string>? cmdLines)
            => inst?.Game is Games.WobblyLife.WobblyLife
               // One added by hand may have no mods
               && CopyMetadata.LoadActive(inst.GameDir) != null
               // The Xbox app's game whose mods are all gone
               && !InPlaceHealth.IsNormalGame(inst)
               && cmdLines != null
               && RealLines(inst, cmdLines).FirstOrDefault() is string first
               && Games.WobblyLife.WobblyLife.EditionName(first) is string edition
                   ? string.Format(Properties.Resources.ManageModsPlayTip, edition)
                   : "";

        /// <summary>
        /// Show which edition a command line starts, as Steam names them, and who can join
        /// </summary>
        private static string CmdLineLabel(bool wobbly, string cmdLine)
            => !wobbly ? cmdLine
               : Games.WobblyLife.WobblyLife.PlainEdition(cmdLine) switch
                 {
                     // CWAN fork: an exe alone says nothing a player needs, so only the edition
                     "Crossplay"      => Properties.Resources.ManageModsPlayCrossplay,
                     "Steam Workshop" => Properties.Resources.ManageModsPlaySteam,
                     _ => Games.WobblyLife.WobblyLife.EditionName(cmdLine) is string edition
                              ? $"{edition}: {cmdLine}"
                              : cmdLine,
                 };

        private void LaunchGameToolStripMenuItem_Click(object? sender, EventArgs? e)
        {
            // A command line from the drop-down, or the first one for the button itself
            if (((sender as ToolStripItem)?.Tag as string
                 ?? guiConfig?.CommandLines.FirstOrDefault()) is string cmd)
            {
                StartGame(cmd);
            }
        }

        /// <summary>Everything that Apply would do now, dependencies included</summary>
        public List<ModChange> PendingChangeSet => currentChangeSet ?? new List<ModChange>();
        public bool HasConflicts => Conflicts is { Count: > 0 };

        /// <summary>Start the game as the Play button does</summary>
        public void StartGame(string cmd)
        {
            if (!SteamLibrary.IsSteamCmdLine(cmd))
            {
                SetPlayButtonActiveInactive(true);
            }
            LaunchGame?.Invoke(cmd);
        }

        public void OnGameExit()
        {
            SetPlayButtonActiveInactive(false);
        }

        private void SetPlayButtonActiveInactive(bool playing)
        {
            PlayButton.Text = playing
                ? Properties.Resources.ManageModsPlaying
                : OldText("LaunchGameToolStripMenuItem.Text");
            PlayButton.Enabled     = !playing;
            PlayMenuButton.Enabled = !playing;
            ActionBar.PerformLayout();
        }

        private void EditCommandLinesToolStripMenuItem_Click(object? sender, EventArgs? e)
        {
            EditCommandLines?.Invoke();
        }

        private void ModGrid_SelectionChanged(object? sender, EventArgs? e)
        {
            // Skip if already disposed (i.e. after the form has been closed).
            // Needed for TransparentTextBoxes
            if (IsDisposed)
            {
                return;
            }

            var module = SelectedModule;
            OnSelectedModuleChanged?.Invoke(module);
            if (module != null)
            {
                NavSelectMod(module);
            }
        }

        /// <summary>
        /// Called when there's a click on the ModGrid header row.
        /// Handles sorting and the header right click context menu.
        /// </summary>
        private void ModGrid_HeaderMouseClick(object? sender, DataGridViewCellMouseEventArgs? e)
        {
            // Left click -> sort by new column / change sorting direction.
            if (e?.Button == MouseButtons.Left)
            {
                if (IsIconColumn(e.ColumnIndex) || e.ColumnIndex == DetailsCol.Index)
                {
                    // CWAN fork (D47): icons and Details buttons don't sort
                    return;
                }
                if (ModifierKeys.HasFlag(Keys.Shift))
                {
                    AddSort(ModGrid.Columns[e.ColumnIndex]);
                }
                else
                {
                    SetSort(ModGrid.Columns[e.ColumnIndex]);
                }
                UpdateFilters();
            }
            // Right click -> Bring up context menu to change visibility of columns.
            else if (e?.Button == MouseButtons.Right)
            {
                ShowHeaderContextMenu();
            }
        }

        private void ModGrid_DataError(object? sender, DataGridViewDataErrorEventArgs e)
        {
            // The grid sometimes raises this after a column becomes visible when some of its cells have null values.
            // Log and ignore it.
            log.Debug(string.Format("ModGrid_DataError: row {0}, col {1}, value {2}",
                                    ModGrid.Rows[e.RowIndex].Tag,
                                    ModGrid.Columns[e.ColumnIndex].HeaderText,
                                    Utilities.DefaultIfThrows(() => ModGrid.Rows[e.RowIndex].Cells[e.ColumnIndex])?.Value),
                      e.Exception);
        }

        private void ShowHeaderContextMenu(bool   columns = true,
                                           bool   tags    = true,
                                           Point? at      = null)
        {
            if (!columns && !tags)
            {
                // Don't show a blank menu
                return;
            }

            // Start from scratch: clear the entire item list, then add all options again
            ModListHeaderContextMenuStrip.Items.Clear();

            if (columns)
            {
                // Add columns
                ModListHeaderContextMenuStrip.Items.AddRange(
                    ModGrid.Columns
                           .OfType<DataGridViewColumn>()
                           .Where(col => col.Name is not "Installed"
                                                 and not "UpdateCol"
                                                 and not "ReplaceCol")
                           // CWAN fork (D47): no icons for games without a media index
                           .Where(col => !IsIconColumn(col.Index) || media != null)
                           .Select(col => new ToolStripMenuItem()
                           {
                               Name    = col.Name,
                               // CWAN fork: the Details column has no header text
                               Text    = col == DetailsCol ? Properties.Resources.ManageModsDetailsButton
                                                           : col.HeaderText,
                               Checked = col.Visible,
                               Tag     = col
                           })
                           .ToArray());
            }

            if (columns && tags)
            {
                // Separator
                ModListHeaderContextMenuStrip.Items.Add(new ToolStripSeparator());
            }

            if (tags && currentInstance != null)
            {
                // Add tags
                var registry = RegistryManager.Instance(currentInstance, repoData).registry;
                ModListHeaderContextMenuStrip.Items.AddRange(
                    registry.Tags.OrderBy(kvp => kvp.Key)
                    .Select(kvp => new ToolStripMenuItem()
                    {
                        Name    = kvp.Key,
                        Text    = kvp.Key,
                        Checked = !ModuleTagList.ModuleTags.HiddenTags.Contains(kvp.Key),
                        Tag     = kvp.Value,
                    })
                    .ToArray()
                );
            }

            // Show the context menu on cursor position.
            // CWAN fork: or where the caller says
            ModListHeaderContextMenuStrip.Show(at ?? Cursor.Position);
        }

        // CWAN fork: the columns, without having to know about the header's right click
        private void ColumnsButton_Click(object? sender, EventArgs? e)
        {
            ShowHeaderContextMenu(tags: false,
                                  at: ColumnsButton.PointToScreen(new Point(0, ColumnsButton.Height)));
        }

        /// <summary>
        /// Called if a ToolStripButton of the header context menu is pressed.
        /// </summary>
        private void ModListHeaderContextMenuStrip_ItemClicked(object? sender, ToolStripItemClickedEventArgs? e)
        {
            // ClickedItem is of type ToolStripItem, we need ToolStripButton.
            var clickedItem = e?.ClickedItem as ToolStripMenuItem;

            if (clickedItem?.Tag is DataGridViewColumn col)
            {
                col.Visible = !clickedItem.Checked;
                guiConfig?.SetColumnVisibility(col.Name, !clickedItem.Checked);
            }
            else if (clickedItem?.Tag is ModuleTag tag)
            {
                if (!clickedItem.Checked)
                {
                    ModuleTagList.ModuleTags.HiddenTags.Remove(tag.Name);
                }
                else
                {
                    ModuleTagList.ModuleTags.HiddenTags.Add(tag.Name);
                }
                ModuleTagList.ModuleTags.Save(ModuleTagList.DefaultPath);
                UpdateFilters();
                UpdateHiddenTagsAndLabels();
            }
        }

        /// <summary>
        /// Called on key down when the mod list is focused.
        /// Makes the Home/End keys go to the top/bottom of the list respectively.
        /// </summary>
        private void ModGrid_KeyDown(object? sender, KeyEventArgs? e)
        {
            switch (e)
            {
                case { KeyCode: Keys.A, Control: true}:
                    for (int row = 0; row <  ModGrid.Rows.Count; ++row)
                    {
                        ModGrid.Rows[row].Selected = true;
                    }
                    e.Handled = true;
                    break;

                case { KeyCode: Keys.Home, Control: var c, Shift: var s }:
                    var origSel1 = ModGrid.SelectedRows.OfType<DataGridViewRow>().ToArray();
                    var bottomRow = ModGrid.CurrentRow;
                    // First row.
                    // Handles for empty filters
                    if (//ModGrid.Rows is [DataGridViewRow top, ..]
                        ModGrid.Rows.Count > 0
                        && ModGrid.Rows[0] is DataGridViewRow top)
                    {
                        ModGrid.CurrentCell = top.Cells[SelectableColumnIndex()];
                    }
                    if (s && bottomRow is { Index: int maxIndex })
                    {
                        ModGrid.SelectRows(0, maxIndex);
                    }
                    if (c)
                    {
                        ModGrid.SelectRows(origSel1);
                    }
                    e.Handled = true;
                    break;

                case { KeyCode: Keys.End, Control: var c, Shift: var s }:
                    var origSel2 = ModGrid.SelectedRows.OfType<DataGridViewRow>().ToArray();
                    var topRow = ModGrid.CurrentRow;
                    // Last row.
                    // Handles for empty filters
                    if (//ModGrid.Rows is [.., DataGridViewRow bottom]
                        ModGrid.Rows.Count > 0
                        && ModGrid.Rows[^1] is DataGridViewRow bottom)
                    {
                        ModGrid.CurrentCell = bottom.Cells[SelectableColumnIndex()];
                    }
                    if (s && topRow is { Index: int minIndex })
                    {
                        ModGrid.SelectRows(minIndex, ModGrid.Rows.Count - 1);
                    }
                    if (c)
                    {
                        ModGrid.SelectRows(origSel2);
                    }
                    e.Handled = true;
                    break;

                case { KeyCode: Keys.Space }:
                    // If they've selected one row and focused one of the checkbox columns,
                    // don't intercept
                    if (ModGrid.SelectedRows   is { Count: > 1 }
                        || ModGrid.CurrentCell is { ColumnIndex: > 3 })
                    {
                        // Toggle Update column if enabled, otherwise Install
                        var cols = Enumerable.Range(Installed.Index,
                                                    UpdateCol.Index - Installed.Index + 1)
                                             // Don't toggle auto-installed on space
                                             .Except(Enumerable.Repeat(AutoInstalled.Index, 1))
                                             .Reverse()
                                             .ToArray();
                        WithFrozenChangeset(() =>
                        {
                            foreach (var row in ModGrid.SelectedRows.OfType<DataGridViewRow>())
                            {
                                if (cols.Select(col => row.Cells[col])
                                        .OfType<DataGridViewCheckBoxCell>()
                                        .FirstOrDefault()
                                    is DataGridViewCheckBoxCell cell)
                                {
                                    // Need to change the state here, because the user hasn't clicked on a checkbox
                                    cell.Value = cell.Value is false;
                                }
                            }
                        });
                        ModGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                        e.Handled = true;
                    }
                    break;

                case { KeyCode: Keys.Apps }:
                    ShowModContextMenu();
                    e.Handled = true;
                    break;
            }
        }

        /// <summary>
        /// Called on key press when the mod is focused. Scrolls to the first mod with name
        /// beginning with the key pressed. If more than one unique keys are pressed in under
        /// a second, it searches for the combination of the keys pressed. If the same key is
        /// being pressed repeatedly, it cycles through mods names beginning with that key.
        /// If space is pressed, the checkbox at the current row is toggled.
        /// </summary>
        private void ModGrid_KeyPress(object? sender, KeyPressEventArgs? e)
        {
            // Only search for letters and numbers
            if (e is { KeyChar: char c }
                && c.ToString() is string key
                && !CkanModule.nonAlphaNumsAnyLanguage.IsMatch(key))
            {
                // Determine time passed since last key press.
                if (DateTime.Now - lastSearchTime is { TotalSeconds: < 1 })
                {
                    // Last keypress was < 1 sec ago, so combine the last and current keys.
                    key = lastSearchKey + key;
                }

                // Remember the current time and key.
                lastSearchTime = DateTime.Now;
                lastSearchKey = key;

                if (key.Distinct().Count() == 1)
                {
                    // Treat repeating and single keypresses the same.
                    key = key[..1];
                }

                FocusMod(key, false);
                e.Handled = true;
            }
        }

        /// <summary>
        /// I'm pretty sure this is what gets called when the user clicks on a ticky in the mod list.
        /// </summary>
        private void ModGrid_CellContentClick(object? sender, DataGridViewCellEventArgs? e)
        {
            ModGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        }

        private void ModGrid_CellMouseDoubleClick(object? sender, DataGridViewCellMouseEventArgs? e)
        {
            if (e?.Button != MouseButtons.Left)
            {
                return;
            }
            if (e.RowIndex < 0)
            {
                return;
            }
            // CWAN fork: the other boxes are clicked on their own. Toggling Installed too
            // would mark the mod for removal.
            if (e.ColumnIndex == UpdateCol.Index
                || e.ColumnIndex == ReplaceCol.Index
                || e.ColumnIndex == AutoInstalled.Index)
            {
                return;
            }

            DataGridViewRow row = ModGrid.Rows[e.RowIndex];
            // CWAN fork: anywhere else than the boxes, a double click opens the details
            if (e.ColumnIndex != Installed.Index)
            {
                OpenDetailsOf(row.Tag as GUIMod);
                return;
            }
            if (//row.Cells is not [DataGridViewCheckBoxCell cell, ..]
                row.Cells.Count < 1
                || row.Cells[0] is not DataGridViewCheckBoxCell cell)
            {
                return;
            }

            // Need to change the state here, because the user hasn't clicked on a checkbox.
            cell.Value = cell.Value is false;
            ModGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        }

        private void ModGrid_CellValueChanged(object? sender, DataGridViewCellEventArgs? e)
        {
            if (e?.RowIndex >= 0)
            {
                CellValueChanged(ModGrid.Rows?[e.RowIndex], e.ColumnIndex);
            }
        }

        // CWAN fork: also called for a row that the filter took out of the grid, which raises no event
        private void CellValueChanged(DataGridViewRow? row, int columnIndex)
        {
            if (currentInstance != null && row != null)
            {
                switch (row?.Cells[columnIndex])
                {
                    case DataGridViewLinkCell linkCell:
                        // Launch URLs if found in grid
                        if (linkCell.Value?.ToString() is { Length: > 0 } cmd)
                        {
                            Utilities.ProcessStartURL(cmd);
                        }
                        break;

                    case DataGridViewCheckBoxCell checkCell:
                        // checked is a keyword in C#
                        var nowChecked = checkCell.Value is true;
                        if (row?.Tag is GUIMod gmod)
                        {
                            switch (ModGrid.Columns[columnIndex].Name)
                            {
                                case "Installed":
                                    if (!nowChecked)
                                    {
                                        gmod.UpdateHeldToo &= gmod.IsInstalled;
                                        gmod.OlderInsteadOfHeld = false;
                                    }
                                    else if (!freezeChangeSet
                                             && gmod is { HeldInstall: true, UpdateHeldToo: false }
                                             && !gmod.OlderInsteadOfHeld
                                             // Not if an older version was picked in the Versions tab
                                             && (!gmod.PickedByHand || PickNeedsHeld(gmod))
                                             && !AskHeldUpdate(gmod))
                                    {
                                        checkCell.Value  = false;
                                        gmod.SelectedMod = null;
                                        if (Platform.IsWindows)
                                        {
                                            // The box can look ticked without this, see guiModule_PropertyChanged
                                            ModGrid.RefreshEdit();
                                        }
                                        break;
                                    }
                                    else if (!freezeChangeSet
                                             && gmod is { HeldInstall: true, UpdateHeldToo: false, PickedByHand: true }
                                             && PickNeedsHeld(gmod))
                                    {
                                        // The answer was to install the older version instead
                                        gmod.PickedByHand = false;
                                        gmod.SelectedMod  = gmod.LatestCompatibleMod;
                                        break;
                                    }
                                    gmod.SelectedMod = nowChecked
                                        // CWAN fork: the player agreed to update the held mod too
                                        ? (gmod is { UpdateHeldToo: true, PickedByHand: false, IsInstalled: false }
                                               ? gmod.HeldInstallTarget
                                               : null)
                                          ?? gmod.SelectedMod
                                          ?? gmod.InstalledMod?.Module
                                          ?? gmod.InstallChoice
                                        : null;
                                    break;
                                case "UpdateCol":
                                    if (!nowChecked)
                                    {
                                        gmod.UpdateHeldToo = false;
                                    }
                                    else if (!freezeChangeSet
                                             && gmod is { HeldUpdate: not null, UpdateHeldToo: false }
                                             // Not if a version was picked in the Versions tab
                                             && (gmod.SelectedMod?.Equals(gmod.InstalledMod?.Module) ?? true)
                                             && !AskHeldUpdate(gmod))
                                    {
                                        checkCell.Value = false;
                                        if (Platform.IsWindows)
                                        {
                                            // The box can look ticked without this, see guiModule_PropertyChanged
                                            ModGrid.RefreshEdit();
                                        }
                                        break;
                                    }
                                    gmod.SelectedMod = nowChecked
                                        ? gmod.SelectedMod != null
                                          && (gmod.InstalledMod == null
                                              || gmod.InstalledMod.Module.version < gmod.SelectedMod.version)
                                            ? gmod.SelectedMod
                                            : gmod.ChosenUpdate
                                        : gmod.InstalledMod?.Module;

                                    if (gmod.SelectedMod == gmod.LatestCompatibleMod
                                        || gmod.SelectedMod == gmod.ChosenUpdate)
                                    {
                                        // Reinstall, force update without change
                                        UpdateChangeSetAndConflicts(currentInstance,
                                            RegistryManager.Instance(currentInstance, repoData).registry);
                                    }
                                    break;
                                case "AutoInstalled":
                                    gmod.SetAutoInstallChecked(row, AutoInstalled);
                                    OnRegistryChanged?.Invoke();
                                    break;
                                case "ReplaceCol":
                                    UpdateChangeSetAndConflicts(currentInstance,
                                        RegistryManager.Instance(currentInstance, repoData).registry);
                                    break;
                            }
                        }
                        break;
                }
            }
        }

        private void guiModule_PropertyChanged(object? sender, PropertyChangedEventArgs? e)
        {
            if (currentInstance != null
                && sender is GUIMod gmod
                && MainModList != null
                && MainModList.full_list_of_mod_rows.TryGetValue(gmod.Identifier,
                                                                 out DataGridViewRow? row))
            {
                switch (e?.PropertyName)
                {
                    case nameof(GUIMod.SelectedMod):
                        Util.Invoke(this, () =>
                        {
                            if (!freezeChangeSet
                                && gmod is { PickedByHand: true, UpdateHeldToo: false, HeldUpdate: not null,
                                             InstalledMod: { Module: CkanModule current },
                                             SelectedMod: CkanModule picked }
                                && picked.version > (gmod.UpdateTarget ?? current).version
                                && !(AskHeldUpdate(gmod) && gmod.UpdateHeldToo))
                            {
                                // CWAN fork: the held mod stays, so only what goes with it
                                gmod.PickedByHand = false;
                                gmod.SelectedMod  = gmod.UpdateTarget ?? current;
                                return;
                            }
                            if (row.Cells[Installed.Index] is DataGridViewCheckBoxCell instCell)
                            {
                                bool newVal = gmod.SelectedMod != null;
                                if (instCell.Value is bool b && b != newVal)
                                {
                                    instCell.Value = newVal;
                                }
                                else if (newVal && !freezeChangeSet
                                         && gmod is { HeldInstall: true, UpdateHeldToo: false, PickedByHand: true }
                                         && PickNeedsHeld(gmod))
                                {
                                    // CWAN fork: ticked already, so the box doesn't change and won't ask
                                    var goOn = AskHeldUpdate(gmod);
                                    if (!gmod.UpdateHeldToo)
                                    {
                                        gmod.PickedByHand = false;
                                        gmod.SelectedMod  = goOn ? gmod.LatestCompatibleMod : null;
                                        return;
                                    }
                                }
                            }
                            if (row.Cells[UpdateCol.Index] is DataGridViewCheckBoxCell upgCell)
                            {
                                bool newVal = gmod.SelectedMod != null
                                              && (gmod.InstalledMod == null
                                                  || gmod.InstalledMod.Module.version < gmod.SelectedMod.version);
                                if (upgCell.Value is bool b && b != newVal)
                                {
                                    upgCell.Value = newVal;
                                }
                            }

                            if (Platform.IsWindows)
                            {
                                // This call is needed to force the UI to update on Windows,
                                // otherwise the checkboxes can look checked when unchecked or vice versa.
                                // Unfortunately, it crashes on Mono.
                                ModGrid.RefreshEdit();
                            }
                            // Update the changeset
                            UpdateChangeSetAndConflicts(currentInstance,
                                RegistryManager.Instance(currentInstance, repoData).registry);
                        });
                        break;

                    case nameof(GUIMod.IsAutoInstalled):
                        // Update the changeset
                        UpdateChangeSetAndConflicts(currentInstance,
                            RegistryManager.Instance(currentInstance, repoData).registry);
                        break;

                    case nameof(GUIMod.IsCached):
                        row.Visible = MainModList.IsVisible(gmod, currentInstance,
                                                            RegistryManager.Instance(currentInstance, repoData).registry);
                        if (row.Visible && !ModGrid.Rows.Contains(row))
                        {
                            // UpdateFilters only adds visible rows, so we may need to add if newly visible
                            ModGrid.Rows.Add(row);
                        }
                        SyncTiles();
                        break;
                }
            }
        }

        public void RemoveChangesetItem(ModChange change)
        {
            if (currentInstance != null
                && currentChangeSet != null
                && currentChangeSet.Contains(change)
                && change.IsRemovable
                && MainModList != null
                && MainModList.full_list_of_mod_rows.TryGetValue(change.Mod.identifier,
                                                                 out DataGridViewRow? row)
                && row.Tag is GUIMod guiMod)
            {
                if (change.IsAutoRemoval)
                {
                    guiMod.SetAutoInstallChecked(row, AutoInstalled, false);
                    OnRegistryChanged?.Invoke();
                }
                else if (change.IsUserRequested)
                {
                    guiMod.SelectedMod = guiMod.InstalledMod?.Module;
                    switch (change.ChangeType)
                    {
                        case GUIModChangeType.Remove:
                            if (row.Cells[Installed.Index] is DataGridViewCheckBoxCell instCell)
                            {
                                instCell.Value = true;
                            }
                            break;
                        case GUIModChangeType.Install:
                            if (row.Cells[Installed.Index] is DataGridViewCheckBoxCell rmCell)
                            {
                                rmCell.Value = false;
                            }
                            break;
                        case GUIModChangeType.Replace:
                            if (row.Cells[ReplaceCol.Index] is DataGridViewCheckBoxCell checkCell)
                            {
                                checkCell.Value = false;
                            }
                            break;
                        case GUIModChangeType.Update:
                            if (row.Cells[UpdateCol.Index] is DataGridViewCheckBoxCell updateCell)
                            {
                                updateCell.Value = false;
                            }
                            break;
                    }
                }
                UpdateChangeSetAndConflicts(
                    currentInstance, RegistryManager.Instance(currentInstance, repoData).registry);
            }
        }

        private void ModGrid_GotFocus(object? sender, EventArgs? e)
        {
            Util.Invoke(this, () =>
            {
                // Give the selected row the standard highlight color
                ModGrid.RowsDefaultCellStyle.SelectionBackColor = SystemColors.Highlight;
                ModGrid.RowsDefaultCellStyle.SelectionForeColor = SystemColors.HighlightText;
            });
        }

        private void ModGrid_LostFocus(object? sender, EventArgs? e)
        {
            Util.Invoke(this, () =>
            {
                // Gray out the selected row so you can tell the mod list is not focused
                ModGrid.RowsDefaultCellStyle.SelectionBackColor = SystemColors.Control;
                ModGrid.RowsDefaultCellStyle.SelectionForeColor = SystemColors.ControlText;
            });
        }

        private void InstallAllCheckbox_CheckedChanged(object? sender, EventArgs? e)
        {
            if (ChangeSet?.Where(ch => ch.ChangeType == GUIModChangeType.Install)
                          .Select(ch => ch.Mod)
                          .ToArray()
                is { Length: > 0 } installing
                && Main.Instance?.YesNoDialog(string.Format(Properties.Resources.InstallAllCheckboxConfirmation,
                                                            string.Join(Environment.NewLine,
                                                                        installing.Select(i => $"- {i}"))),
                                              Properties.Resources.InstallAllCheckboxConfirmationYes,
                                              Properties.Resources.InstallAllCheckboxConfirmationNo)
                   is false)
            {
                InstallAllCheckbox.CheckedChanged -= InstallAllCheckbox_CheckedChanged;
                InstallAllCheckbox.Checked = !InstallAllCheckbox.Checked;
                InstallAllCheckbox.CheckedChanged += InstallAllCheckbox_CheckedChanged;
            }
            else
            {
                WithFrozenChangeset(() =>
                {
                    if (InstallAllCheckbox.Checked)
                    {
                        // Reset changeset
                        ClearChangeSet();
                    }
                    else if (MainModList != null)
                    {
                        // Uninstall all and cancel upgrades
                        foreach (var row in MainModList.full_list_of_mod_rows.Values)
                        {
                            if (row.Tag is GUIMod gmod)
                            {
                                gmod.SelectedMod = null;
                            }
                        }
                    }
                });
            }
        }

        public void ClearChangeSet()
        {
            if (MainModList != null)
            {
                WithFrozenChangeset(() =>
                {
                    foreach (DataGridViewRow row in MainModList.full_list_of_mod_rows.Values)
                    {
                        if (row.Tag is GUIMod gmod)
                        {
                            gmod.SelectedMod = gmod.InstalledMod?.Module;
                        }
                        if (row.Cells[ReplaceCol.Index] is DataGridViewCheckBoxCell checkCell)
                        {
                            checkCell.Value = false;
                        }
                        if (row.Cells[UpdateCol.Index] is DataGridViewCheckBoxCell updateCell)
                        {
                            updateCell.Value = false;
                        }
                    }
                    if (ChangeSet != null && currentInstance != null)
                    {
                        var registry  = RegistryManager.Instance(currentInstance, repoData).registry;
                        var removable = registry.FindRemovableAutoInstalled(currentInstance)
                                                .Select(im => im.Module)
                                                .ToHashSet();
                        removable.RemoveWhere(m => removable.Any(other => other.depends is List<RelationshipDescriptor> deps
                                                                          && deps.Any(dep => dep.MatchesAny(new CkanModule[] { m },
                                                                                                            null, null))));
                        // Marking a mod as AutoInstalled can immediately queue it for removal if there is no dependent mod.
                        // Reset the state of the AutoInstalled checkbox for these by deducing it from the changeset.
                        var noLongerUsed = ChangeSet.Where(ch => ch.ChangeType == GUIModChangeType.Remove
                                                                 && ch.Reasons.Any(r => r is SelectionReason.NoLongerUsed))
                                                    .Select(ch => ch.Mod)
                                                    .Intersect(removable)
                                                    .ToArray();
                        foreach (var mod in noLongerUsed)
                        {
                            if (MainModList.full_list_of_mod_rows.TryGetValue(mod.identifier, out DataGridViewRow? row)
                                && row.Tag is GUIMod gmod)
                            {
                                gmod.SetAutoInstallChecked(row, AutoInstalled, false);
                            }
                        }
                    }
                });
            }
        }

        /// <summary>
        /// CWAN fork (D112): untick these mods, so the changeset removes them
        /// </summary>
        public void MarkForRemoval(IEnumerable<string> identifiers)
        {
            if (MainModList != null)
            {
                WithFrozenChangeset(() =>
                {
                    foreach (var ident in identifiers)
                    {
                        if (MainModList.full_list_of_mod_rows.TryGetValue(ident, out var row)
                            && row.Tag is GUIMod gmod)
                        {
                            gmod.SelectedMod = null;
                        }
                    }
                });
            }
        }

        private void WithFrozenChangeset(Action action)
        {
            if (freezeChangeSet)
            {
                // Already frozen by some outer block, let it handle the cleanup
                action.Invoke();
            }
            else
            {
                freezeChangeSet = true;
                try
                {
                    action.Invoke();
                }
                finally
                {
                    // Don't let anything ever prevent us from unfreezing the changeset
                    freezeChangeSet = false;
                    ModGrid.Refresh();
                    if (currentInstance != null)
                    {
                        UpdateChangeSetAndConflicts(currentInstance,
                                                    RegistryManager.Instance(currentInstance, repoData).registry);
                    }
                }
            }
        }

        /// <summary>
        /// Find a column of the grid that can contain the CurrentCell.
        /// Can't be hidden or an exception is thrown.
        /// Shouldn't be a checkbox because we don't want the space bar to toggle.
        /// </summary>
        /// <returns>
        /// Index of the column to use.
        /// </returns>
        private int SelectableColumnIndex()
            // First try the currently active cell's column
            => ModGrid.CurrentCell?.ColumnIndex
                // If there's no currently active cell, use the first visible non-checkbox column
                ?? ModGrid.Columns.Cast<DataGridViewColumn>()
                    .FirstOrDefault(c => c is DataGridViewTextBoxColumn && c.Visible)?.Index
                // Otherwise use the Installed checkbox column since it can't be hidden
                ?? Installed.Index;

        public void FocusMod(string key, bool exactMatch, bool showAsFirst = false)
        {
            // CWAN fork: the hidden grid under the tiles may have no current row
            if (ModGrid.CurrentRow != null || TilesShown)
            {
                var currentIndex = ModGrid.CurrentRow?.Index ?? -1;
                DataGridViewRow? first_match = null;

                var does_name_begin_with_key = new Func<DataGridViewRow, bool>(row =>
                {
                    var mod = row.Tag as GUIMod;
                    bool row_match;
                    if (exactMatch)
                    {
                        row_match = mod?.Name == key
                                    || string.Equals(mod?.Identifier, key, StringComparison.OrdinalIgnoreCase);
                    }
                    else
                    {
                        row_match = mod != null
                                    && (mod.Name.StartsWith(key, StringComparison.OrdinalIgnoreCase)
                                        || mod.Abbrevation.StartsWith(key, StringComparison.OrdinalIgnoreCase)
                                        || mod.Identifier.StartsWith(key, StringComparison.OrdinalIgnoreCase));
                    }

                    if (row_match && first_match == null)
                    {
                        // Remember the first match to allow cycling back to it if necessary.
                        first_match = row;
                    }

                    if (key.Length == 1 && row_match && row.Index <= currentIndex)
                    {
                        // Keep going forward if it's a single key match and not ahead of the current row.
                        return false;
                    }

                    return row_match;
                });

                ModGrid.ClearSelection();
                var match = ModGrid.Rows
                                   .OfType<DataGridViewRow>()
                                   .Where(row => row.Visible)
                                   .FirstOrDefault(does_name_begin_with_key);
                if (match == null && first_match != null)
                {
                    // If there were no matches after the first match, cycle over to the beginning.
                    match = first_match;
                }

                if (match != null)
                {
                    match.Selected = true;

                    ModGrid.CurrentCell = match.Cells[SelectableColumnIndex()];
                    if (showAsFirst)
                    {
                        ModGrid.FirstDisplayedScrollingRowIndex = match.Index;
                    }
                }
                else
                {
                    RaiseMessage?.Invoke(Properties.Resources.MainNotFound);
                }
            }
        }

        private void ModGrid_MouseDown(object? sender, MouseEventArgs e)
        {
            // Ignore header column to prevent errors
            if (ModGrid.HitTest(e.X, e.Y) is { Type:     DataGridViewHitTestType.Cell,
                                               RowIndex: > -1 and int rowIndex }
                && ModGrid.Rows[rowIndex] is DataGridViewRow row
                && e is { Button: MouseButtons.Right})
            {
                if (!row.Selected
                    && !ModifierKeys.HasAnyFlag(Keys.Control, Keys.Shift))
                {
                    ModGrid.ClearSelection();
                    row.Selected = true;
                }

                // Show the context menu
                ShowModContextMenu();
            }
        }

        private bool ShowModContextMenu(Point? at = null)
        {
            if (SelectedModules.ToArray() is { Length: > 0 } and var modules)
            {
                var downloadable = modules.Where(m => !m.Module.IsMetapackage)
                                          .ToArray();
                // Set the menu options
                downloadContentsToolStripMenuItem.Enabled = downloadable.Any(m => !m.IsCached);
                purgeContentsToolStripMenuItem.Enabled    = downloadable.Any(m =>  m.IsCached);
                reinstallToolStripMenuItem.Enabled        = modules.Any(m => m.IsInstalled && !m.IsAutodetected);
                ModListContextMenuStrip.Show(at ?? Cursor.Position);
                return true;
            }
            return false;
        }

        private void ModGrid_Resize(object? sender, EventArgs? e)
        {
            InstallAllCheckbox.Top = ModGrid.Top - InstallAllCheckbox.Height;
        }

        private void reinstallToolStripMenuItem_Click(object? sender, EventArgs? e)
        {
            if (SelectedModules.Where(m => m.IsInstalled && !m.IsAutodetected)
                               .Select(m => m.Module)
                               .ToArray()
                is { Length: > 0 } and var modules
                && currentInstance != null)
            {
                var registry = RegistryManager.Instance(currentInstance, repoData).registry;
                var config = ServiceLocator.Container.Resolve<IConfiguration>();
                StartChangeSet?.Invoke(
                    modules.Select(module =>
                                       // "Upgrade" to latest metadata for same module version
                                       // (avoids removing and re-installing dependencies)
                                       new ModReinstall(registry.GetModuleByVersion(module.identifier,
                                                                                    module.version)
                                                        ?? module,
                                                        true, false, true, config)
                                       as ModChange)
                           .ToList(),
                    null);
            }
        }

        [ForbidGUICalls]
        public Dictionary<string, GUIMod> AllGUIMods()
            => (MainModList?.Modules ?? Enumerable.Empty<GUIMod>())
                   .ToDictionary(guiMod => guiMod.Identifier,
                                 guiMod => guiMod);

        private void purgeContentsToolStripMenuItem_Click(object? sender, EventArgs? e)
        {
            // Purge other versions as well since the user is likely to want that
            // and has no other way to achieve it
            if (currentInstance != null && manager?.Cache != null
                && SelectedModules.Where(m => !m.Module.IsMetapackage
                                              && m.IsCached)
                                  .ToArray()
                   is { Length: > 0 } modules)
            {
                UseWaitCursor = true;
                var reg = RegistryManager.Instance(currentInstance, repoData).registry;
                manager.Cache.Purge(
                    modules.SelectMany(m => Enumerable.Repeat(m.Module, 1)
                                                      .Concat(Utilities.DefaultIfThrows(
                                                                  () => reg.AvailableByIdentifier(m.Identifier))
                                                              ?? Enumerable.Empty<CkanModule>())
                                                      .Distinct())
                           .ToArray());
                UseWaitCursor = false;
            }
        }

        private void downloadContentsToolStripMenuItem_Click(object? sender, EventArgs? e)
        {
            if (SelectedModules.Where(m => !m.Module.IsMetapackage
                                           && !m.IsCached)
                               .ToArray()
                is { Length: > 0 } modules)
            {
                DownloadModules?.Invoke(modules);
            }
        }

        private void EditModSearches_ApplySearches(List<ModSearch> searches)
        {
            MainModList?.SetSearches(searches);

            // If these columns aren't hidden by the user, show them if the search includes installed modules
            setInstalledColumnsVisible((MainModList?.HasAnyInstalled ?? false)
                                       && !SearchesExcludeInstalled(searches)
                                       && MainModList.HasVisibleInstalled());
        }

        private void EditModSearches_SurrenderFocus()
        {
            Util.Invoke(this, FocusList);
        }

        [ForbidGUICalls]
        private void UpdateFilters()
        {
            Util.Invoke(this, _UpdateFilters);
        }

        private void _UpdateFilters()
        {
            if (ModGrid == null || MainModList?.full_list_of_mod_rows == null || currentInstance == null)
            {
                return;
            }

            // Each time a row in DataGridViewRow is changed, DataGridViewRow updates the view. Which is slow.
            // To make the filtering process faster, Copy the list of rows. Filter out the hidden and replace the
            // rows in DataGridView.

            var rows = new DataGridViewRow[MainModList.full_list_of_mod_rows.Count];
            MainModList.full_list_of_mod_rows.Values.CopyTo(rows, 0);
            // Try to remember the current scroll position and selected mod
            var scroll_col = Math.Max(0, ModGrid.FirstDisplayedScrollingColumnIndex);
            GUIMod? selected_mod = null;
            if (ModGrid.CurrentRow != null)
            {
                selected_mod = ModGrid.CurrentRow.Tag as GUIMod;
            }

            var registry = RegistryManager.Instance(currentInstance, repoData).registry;
            // The tiles follow once the new rows are in
            syncingSelection = true;
            try
            {
                ModGrid.Rows.Clear();
                var instName = currentInstance.Name;
                var instGame = currentInstance.Game;
                rows.AsParallel().ForAll(row =>
                    row.Visible = row.Tag is GUIMod gmod
                    && MainModList.IsVisible(gmod, currentInstance, registry));
                ApplyHeaderGlyphs();
                ModGrid.Rows.AddRange(Sort(rows.Where(row => row.Visible)).ToArray());

                // CWAN fork: how many updates wait, on their tab
                var updates = MainModList.CountModsByFilter(currentInstance, GUIModFilter.InstalledUpdateAvailable);
                TabUpdatesButton.Text = updates > 0
                    ? string.Format(Properties.Resources.ManageModsTabUpdatesCount, updates)
                    : Properties.Resources.ManageModsTabUpdates;
                TabBar.PerformLayout();

                // Find and select the previously selected row
                if (selected_mod != null)
                {
                    var selected_row = ModGrid.Rows.Cast<DataGridViewRow>()
                        .FirstOrDefault(row => selected_mod.Identifier.Equals((row.Tag as GUIMod)?.Identifier));
                    if (selected_row != null)
                    {
                        ModGrid.CurrentCell = selected_row.Cells[scroll_col];
                    }
                }
            }
            finally
            {
                syncingSelection = false;
            }
            SyncTiles();
            if (TilesShown)
            {
                if (TileView.Current >= 0)
                {
                    TileView.EnsureVisible(TileView.Current);
                }
                else
                {
                    // Nothing selected: start at the top, as the table does
                    TileView.ScrollToTop();
                }
            }
        }

        [ForbidGUICalls]
        public void Update(object? sender, DoWorkEventArgs? e)
        {
            if (e != null)
            {
                e.Result = _UpdateModsList(e.Argument as Dictionary<string, bool>);
            }
        }

        [ForbidGUICalls]
        private bool _UpdateModsList(Dictionary<string, bool>? old_modules = null)
        {
            if (currentInstance == null || guiConfig == null || manager?.Cache == null)
            {
                return false;
            }

            log.Info("Updating the mod list");

            var regMgr = RegistryManager.Instance(currentInstance, repoData);
            IRegistryQuerier registry = regMgr.registry;

            repoData.Prepopulate(
                registry.Repositories.Values.ToList(),
                new ProgressImmediate<int>(p => user?.RaiseProgress(
                    Properties.Resources.LoadingCachedRepoData, p)));

            if (!regMgr.registry.HasAnyAvailable())
            {
                // Abort the refresh so we can update the repo data
                return false;
            }

            RaiseMessage?.Invoke(Properties.Resources.MainRepoScanning);
            regMgr.ScanUnmanagedFiles();

            RaiseMessage?.Invoke(Properties.Resources.MainModListLoadingInstalled);

            var guiMods = ModList.GetGUIMods(registry, repoData, currentInstance,
                                             ModuleLabelList.ModuleLabels, manager.Cache, guiConfig)
                                 .ToHashSet();

            foreach (var gmod in MainModList?.full_list_of_mod_rows
                                            ?.Values
                                             .Select(row => row.Tag)
                                             .OfType<GUIMod>()
                                            ?? Enumerable.Empty<GUIMod>())
            {
                gmod.PropertyChanged -= guiModule_PropertyChanged;
            }
            foreach (var gmod in guiMods)
            {
                gmod.PropertyChanged += guiModule_PropertyChanged;
            }

            RaiseMessage?.Invoke(Properties.Resources.MainModListPreservingNew);
            var toNotify = new HashSet<GUIMod>();
            if (old_modules != null)
            {
                foreach (GUIMod gm in guiMods)
                {
                    if (old_modules.TryGetValue(gm.Identifier, out bool oldIncompat))
                    {
                        // Found it; check if newly compatible
                        if (!gm.IsIncompatible && oldIncompat)
                        {
                            gm.IsNew = true;
                            toNotify.Add(gm);
                        }
                    }
                    else
                    {
                        // Newly indexed, show regardless of compatibility
                        gm.IsNew = true;
                    }
                }
            }
            else if (MainModList != null)
            {
                // Copy the new mod flag from the old list.
                var oldNewMods = MainModList.Modules.Where(m => m.IsNew)
                                                    .ToHashSet();
                foreach (var guiMod in guiMods.Intersect(oldNewMods))
                {
                    guiMod.IsNew = true;
                }
            }
            LabelsAfterUpdate?.Invoke(toNotify);

            RaiseMessage?.Invoke(Properties.Resources.MainModListPopulatingList);
            // Update our mod listing
            MainModList = new ModList(guiMods, currentInstance,
                                      ModuleLabelList.ModuleLabels, ModuleTagList.ModuleTags,
                                      guiConfig,
                                      CreateGraphics(), ChangeSet);
            // CWAN fork: the chosen tab outlives the list
            MainModList.SetTab(ModTabs.SearchFor(currentTab, ModuleLabelList.ModuleLabels, currentInstance));
            MainModList.ModFiltersUpdated += UpdateFilters;

            UpdateChangeSetAndConflicts(currentInstance, registry);

            RaiseMessage?.Invoke(Properties.Resources.MainModListUpdatingFilters);

            var unheldUpdates      = UnheldUpdateCount;
            var has_unheld_updates = unheldUpdates > 0;
            Util.Invoke(this, () =>
            {
                FilterReplaceableButton.Text = string.Format(Properties.Resources.MainModListReplaceable,
                    MainModList.CountModsByFilter(currentInstance, GUIModFilter.Replaceable));
                FilterCachedButton.Text = string.Format(Properties.Resources.MainModListCached,
                    MainModList.CountModsByFilter(currentInstance, GUIModFilter.Cached));
                FilterUncachedButton.Text = string.Format(Properties.Resources.MainModListUncached,
                    MainModList.CountModsByFilter(currentInstance, GUIModFilter.Uncached));
                FilterNewButton.Text = string.Format(Properties.Resources.MainModListNewlyCompatible,
                    MainModList.CountModsByFilter(currentInstance, GUIModFilter.NewInRepository));
                FilterIncompatibleButton.Text = string.Format(Properties.Resources.MainModListIncompatible,
                    MainModList.CountModsByFilter(currentInstance, GUIModFilter.Incompatible));
                FilterAllButton.Text = string.Format(Properties.Resources.MainModListAll,
                    MainModList.CountModsByFilter(currentInstance, GUIModFilter.All));

                SetUpdateAll(unheldUpdates);
            });

            UpdateFilters();

            Util.Invoke(ModGrid, () =>
            {
                // Fit small columns to their contents at load
                ModGrid.AutoResizeColumn(InstalledVersion.Index,  DataGridViewAutoSizeColumnMode.AllCellsExceptHeader);
                ModGrid.AutoResizeColumn(LatestVersion.Index,     DataGridViewAutoSizeColumnMode.AllCellsExceptHeader);
                ModGrid.AutoResizeColumn(GameCompatibility.Index, DataGridViewAutoSizeColumnMode.AllCellsExceptHeader);
                ModGrid.AutoResizeColumn(DownloadSize.Index,      DataGridViewAutoSizeColumnMode.AllCellsExceptHeader);
                ModGrid.AutoResizeColumn(InstallSize.Index,       DataGridViewAutoSizeColumnMode.AllCellsExceptHeader);
                ModGrid.AutoResizeColumn(ReleaseDate.Index,       DataGridViewAutoSizeColumnMode.AllCellsExceptHeader);
                ModGrid.AutoResizeColumn(InstallDate.Index,       DataGridViewAutoSizeColumnMode.AllCellsExceptHeader);
                ModGrid.AutoResizeColumn(DownloadCount.Index,     DataGridViewAutoSizeColumnMode.AllCellsExceptHeader);

                // Hide update and replacement columns if not needed.
                // Write it to the configuration, else they are hidden again after a filter change.
                // After the update / replacement, they are hidden again.
                UpdateCol.Visible  = has_unheld_updates || AnyHeldUpdate;
                ReplaceCol.Visible = MainModList.Modules.Any(mod => mod.IsInstalled && mod.HasReplacement);
            });

            UpdateHiddenTagsAndLabels();

            var timeSinceUpdate = guiConfig.RefreshOnStartup ? TimeSpan.Zero
                                                             : repoData.LastUpdate(registry.Repositories.Values);
            Util.Invoke(this, () =>
            {
                string tip;
                if (timeSinceUpdate < RepositoryDataManager.TimeTillStale)
                {
                    RefreshButton.Glyph = EmbeddedImages.refresh;
                    tip = OldText("RefreshToolButton.ToolTipText");
                }
                else if (timeSinceUpdate < RepositoryDataManager.TimeTillVeryStale)
                {
                    // Gradually turn the dot from yellow to red as the user ignores it longer and longer
                    RefreshButton.Glyph = Util.LerpBitmaps(
                        EmbeddedImages.refreshStale,
                        EmbeddedImages.refreshVeryStale,
                        (float)((timeSinceUpdate - RepositoryDataManager.TimeTillStale).TotalSeconds
                                / (RepositoryDataManager.TimeTillVeryStale
                                   - RepositoryDataManager.TimeTillStale).TotalSeconds));
                    tip = string.Format(Properties.Resources.ManageModsRefreshStaleToolTip,
                                                                  Math.Round(timeSinceUpdate.TotalDays));
                }
                else
                {
                    RefreshButton.Glyph = EmbeddedImages.refreshVeryStale;
                    tip = string.Format(Properties.Resources.ManageModsRefreshVeryStaleToolTip,
                                                                  Math.Round(timeSinceUpdate.TotalDays));
                }
                // CWAN fork: also when it's refreshed at every start
                if (repoData.SavedListTime(registry.Repositories.Values) is DateTime checkedAt)
                {
                    tip += Environment.NewLine
                        + string.Format(Properties.Resources.ManageModsLastChecked, checkedAt.ToString("g"));
                }
                ToolTip.SetToolTip(RefreshButton, tip);
                ActionBar.PerformLayout();
            });

            ClearStatusBar?.Invoke();
            Util.Invoke(this, FocusList);
            // CWAN fork
            LoadedInstance = currentInstance;
            return true;
        }

        private void ModGrid_CurrentCellDirtyStateChanged(object? sender, EventArgs? e)
        {
            ModGrid_CellContentClick(sender, null);
        }

        private void SetSort(DataGridViewColumn col)
        {
            if (//SortColumnNames is [string colName]
                SortColumnNames.Count == 1
                && SortColumnNames[0] is string colName
                && colName == col.Name)
            {
                descending[0] = !descending[0];
            }
            else
            {
                SortColumnNames.Clear();
                descending.Clear();
                AddSort(col);
            }
        }

        private void AddSort(DataGridViewColumn col, bool atStart = false)
        {
            if (SortColumnNames.Count > 0 && SortColumnNames[^1] == col.Name)
            {
                descending[^1] = !descending[^1];
            }
            else
            {
                int middlePosition = SortColumnNames.IndexOf(col.Name);
                if (middlePosition > -1)
                {
                    SortColumnNames.RemoveAt(middlePosition);
                    descending.RemoveAt(middlePosition);
                }
                if (atStart)
                {
                    SortColumnNames.Insert(0, col.Name);
                    descending.Insert(0, false);
                }
                else
                {
                    SortColumnNames.Add(col.Name);
                    descending.Add(false);
                }
            }
        }

        private IEnumerable<DataGridViewRow> Sort(IEnumerable<DataGridViewRow> rows)
        {
            var sorted = rows.ToList();
            sorted.Sort(CompareRows);
            return sorted;
        }

        private void ApplyHeaderGlyphs()
        {
            foreach (DataGridViewColumn col in ModGrid.Columns)
            {
                col.HeaderCell.SortGlyphDirection = SortOrder.None;
            }
            for (int i = 0; i < SortColumnNames.Count; ++i)
            {
                if (ModGrid.Columns[SortColumnNames[i]] is DataGridViewColumn col)
                {
                    col.HeaderCell.SortGlyphDirection = descending[i]
                        ? SortOrder.Descending : SortOrder.Ascending;
                }
            }
        }

        private int CompareRows(DataGridViewRow a, DataGridViewRow b)
        {
            // CWAN fork: matches in the name come first
            if (MainModList != null && a.Tag is GUIMod first && b.Tag is GUIMod second
                && MainModList.NameRank(first).CompareTo(MainModList.NameRank(second)) is not 0 and var rank)
            {
                return rank;
            }
            foreach (var (col, desc) in SortColumnsAndDescending)
            {
                if (CompareColumn(a, b, col) is not 0 and var val)
                {
                    return desc ? -val : val;
                }
            }
            return CompareColumn(a, b, ModName);
        }

        /// <summary>
        /// Compare two rows based on one of their columns
        /// </summary>
        /// <param name="a">First row</param>
        /// <param name="b">Second row</param>
        /// <param name="col">The column to compare</param>
        /// <returns>
        /// -1 if a&lt;b, 1 if a&gt;b, 0 if a==b
        /// </returns>
        private int CompareColumn(DataGridViewRow a, DataGridViewRow b, DataGridViewColumn col)
        {
            var cellA = a.Cells[col.Index];
            var cellB = b.Cells[col.Index];
            if (col is DataGridViewCheckBoxColumn)
            {
                // Checked < non-"-" text < unchecked < "-" text
                if (cellA is DataGridViewCheckBoxCell checkboxA
                    && checkboxA.Value is bool valA)
                {
                    return cellB is DataGridViewCheckBoxCell checkboxB
                           && checkboxB.Value is bool valB
                               ? -valA.CompareTo(valB)
                               : valA || (cellB.Value is "-") ? -1 : 1;
                }
                else
                {
                    return cellB is DataGridViewCheckBoxCell ? -CompareColumn(b, a, col)
                         : cellA.Value == cellB.Value ? 0
                         : cellA.Value is "-" ? 1
                         : cellB.Value is "-" ? -1
                         : (cellA.Value as string ?? "").CompareTo(cellB.Value as string ?? "");
                }
            }
            else if (a.Tag is GUIMod gmodA && b.Tag is GUIMod gmodB)
            {
                return col.Name switch
                {
                    "ModName"           => gmodA.Name.CompareTo(gmodB.Name),
                    "GameCompatibility" => GameCompatComparison(a, b),
                    "InstallDate"       => CompareToNullable(gmodA.InstallDate, gmodB.InstallDate),
                    "ReleaseDate"       => CompareToNullable(gmodA.Module.release_date, gmodB.Module.release_date),
                    "DownloadSize"      => gmodA.Module.download_size.CompareTo(gmodB.Module.download_size),
                    "InstallSize"       => gmodA.Module.install_size.CompareTo(gmodB.Module.install_size),
                    "DownloadCount"     => CompareToNullable(gmodA.DownloadCount, gmodB.DownloadCount),
                    _                   => ((cellA.Value as string) ?? "").CompareTo(((cellB.Value as string) ?? "")),
                };
            }
            return 0;
        }

        private static int CompareToNullable<T>(T? a, T? b) where T : struct, IComparable
            => a.HasValue ? b.HasValue ? a.Value.CompareTo(b.Value)
                                       : 1
                          : b.HasValue ? -1
                                       : 0;

        /// <summary>
        /// Compare two rows' GameVersions as max versions.
        /// GameVersion.CompareTo sorts IsAny to the beginning instead
        /// of the end, and we can't change that without breaking many things.
        /// Similarly, 1.8 should sort after 1.8.0.
        /// </summary>
        /// <param name="a">First row to compare</param>
        /// <param name="b">Second row to compare</param>
        /// <returns>
        /// Positive to sort as a lessthan b, negative to sort as b lessthan a
        /// </returns>
        private int GameCompatComparison(DataGridViewRow a, DataGridViewRow b)
        {
            var verA = (a.Tag as GUIMod)?.GameCompatibilityVersion;
            var verB = (b.Tag as GUIMod)?.GameCompatibilityVersion;
            if (verA == null)
            {
                return verB == null ? 0 : -1;
            }
            else if (verB == null)
            {
                return 1;
            }
            var majorCompare = VersionPieceCompare(verA.IsMajorDefined, verA.Major, verB.IsMajorDefined, verB.Major);
            if (majorCompare != 0)
            {
                return majorCompare;
            }
            else
            {
                var minorCompare = VersionPieceCompare(verA.IsMinorDefined, verA.Minor, verB.IsMinorDefined, verB.Minor);
                if (minorCompare != 0)
                {
                    return minorCompare;
                }
                else
                {
                    var patchCompare = VersionPieceCompare(verA.IsPatchDefined, verA.Patch, verB.IsPatchDefined, verB.Patch);
                    return patchCompare != 0
                        ? patchCompare
                        : VersionPieceCompare(verA.IsBuildDefined, verA.Build, verB.IsBuildDefined, verB.Build);
                }
            }
        }

        /// <summary>
        /// Compare pieces of two versions, each of which may be undefined,
        /// sorting undefined toward the end.
        /// </summary>
        /// <param name="definedA">true if the first version piece is defined, false if undefined</param>
        /// <param name="valA">Value of the first version piece</param>
        /// <param name="definedB">true if the second version piece is defined, false if undefined</param>
        /// <param name="valB">Value of the second version piece</param>
        /// <returns>
        /// Positive to sort a lessthan b, negative to sort b lessthan a
        /// </returns>
        private static int VersionPieceCompare(bool definedA, int valA, bool definedB, int valB)
            => definedA
                ? (definedB ? valA.CompareTo(valB) : -1)
                : (definedB ? 1                    :  0);

        public void ResetFilterAndSelectModOnList(CkanModule module)
        {
            EditModSearches.Clear();
            // CWAN fork: go to a tab that has it
            SetTab(ModTab.All);
            if (MainModList != null
                && MainModList.full_list_of_mod_rows.TryGetValue(module.identifier, out DataGridViewRow? row)
                && !row.Visible)
            {
                SetTab(ModTab.Everything);
            }
            FocusMod(module.identifier, true);
        }

        public GUIMod? SelectedModule => SelectedModules.FirstOrDefault();

        public IEnumerable<GUIMod> SelectedModules => ModGrid.SelectedRows
                                                             .OfType<DataGridViewRow>()
                                                             .Select(r => r.Tag)
                                                             .OfType<GUIMod>();

        public void CloseSearch(Point screenCoords)
        {
            EditModSearches.CloseSearch(screenCoords);
        }

        public void ParentMoved()
        {
            EditModSearches.ParentMoved();
        }

        #region Hidden tags and labels links

        [ForbidGUICalls]
        private void UpdateHiddenTagsAndLabels()
        {
            if (currentInstance != null)
            {
                var registry = RegistryManager.Instance(currentInstance, repoData).registry;
                var tags = ModuleTagList.ModuleTags.HiddenTags
                                                   .Intersect(registry.Tags.Keys)
                                                   .OrderDescending()
                                                   .Select(tagName => registry.Tags[tagName])
                                                   .ToList();
                var labels = ModuleLabelList.ModuleLabels.LabelsFor(currentInstance.Name)
                                                         .Where(l => l.Hide && l.ModuleCount(currentInstance.Game) > 0)
                                                         .ToList();
                hiddenTagsLabelsLinkList.UpdateTagsAndLabels(tags, labels);
                Util.Invoke(hiddenTagsLabelsLinkList, () =>
                {
                    hiddenTagsLabelsLinkList.Visible = tags.Count > 0 || labels.Count > 0;
                    if (tags.Count > 0 || labels.Count > 0)
                    {
                        hiddenTagsLabelsLinkList.Controls.Add(new Label()
                        {
                            Text = tags.Count   == 0 ? Properties.Resources.ManageModsHiddenLabels
                                 : labels.Count == 0 ? Properties.Resources.ManageModsHiddenTags
                                 :                     Properties.Resources.ManageModsHiddenLabelsAndTags,
                            AutoSize = true,
                            Padding  = new Padding(0),
                            Margin   = new Padding(0, 2, 0, 2),
                        });
                    }
                });
            }
        }

        private void hiddenTagsLabelsLinkList_TagClicked(ModuleTag tag, bool merge)
        {
            ShowHeaderContextMenu(columns: false);
        }

        private void hiddenTagsLabelsLinkList_LabelClicked(ModuleLabel label, bool merge)
        {
            Filter(ModList.FilterToSavedSearch(currentInstance!, GUIModFilter.CustomLabel, ModuleLabelList.ModuleLabels, null, label),
                   merge);
        }

        public void TagsLabelsLinkList_ShowHideTag(ModuleTag t)
        {
            if (!ModuleTagList.ModuleTags.HiddenTags.Remove(t.Name))
            {
                ModuleTagList.ModuleTags.HiddenTags.Add(t.Name);
            }
            ModuleTagList.ModuleTags.Save(ModuleTagList.DefaultPath);
            UpdateFilters();
            UpdateHiddenTagsAndLabels();
        }

        public void TagsLabelsLinkList_AddRemoveModuleLabel(ModuleLabel l)
        {
            if (SelectedModule != null && currentInstance != null)
            {
                ToggleModuleLabel(l, currentInstance, SelectedModule);
            }
        }

        private void ToggleModuleLabel(ModuleLabel label, GameInstance instance,
                                       IEnumerable<GUIMod> modules)
        {
            var registry = RegistryManager.Instance(instance, repoData).registry;
            foreach (var module in modules)
            {
                if (label.ContainsModule(instance.Game, module.Identifier))
                {
                    label.Remove(instance.Game, module.Identifier);
                }
                else
                {
                    label.Add(instance.Game, module.Identifier);
                }
                MainModList?.ReapplyLabels(module, Conflicts?.ContainsKey(module) ?? false,
                                           instance, registry);
                if (module == SelectedModule)
                {
                    OnSelectedModuleChanged?.Invoke(module);
                }
            }
            ModuleLabelList.ModuleLabels.Save(ModuleLabelList.DefaultPath);
            UpdateHiddenTagsAndLabels();
            if (label.HoldVersion || label.IgnoreMissingFiles)
            {
                MainModList?.ResetHasUpdate(instance, registry, ChangeSet, ModGrid.Rows);
                SetUpdateAll(UnheldUpdateCount);
                UpdateCol.Visible = UpdateAllButton.Enabled || AnyHeldUpdate;
                // CWAN fork: a hold changes which versions of new mods are picked
                UpdateChangeSetAndConflicts(instance, registry);
            }
            TileView.Invalidate();
        }

        private void ToggleModuleLabel(ModuleLabel label, GameInstance instance,
                                       GUIMod module)
        {
            ToggleModuleLabel(label, instance, Enumerable.Repeat(module, 1));
        }

        #endregion

        #region Navigation History

        private void NavInit()
        {
            navHistory.OnHistoryChange += NavOnHistoryChange;
            var currentMod = SelectedModule;
            if (currentMod != null)
            {
                navHistory.AddToHistory(currentMod);
            }
        }

        private void NavSelectMod(GUIMod module)
        {
            navHistory.AddToHistory(module);
        }

        public void NavGoBackward()
        {
            if (navHistory.TryGoBackward(out GUIMod? newCurrentItem))
            {
                NavGoToMod(newCurrentItem);
            }
        }

        public void NavGoForward()
        {
            if (navHistory.TryGoForward(out GUIMod? newCurrentItem))
            {
                NavGoToMod(newCurrentItem);
            }
        }

        private void NavGoToMod(GUIMod module)
        {
            // Focusing on a mod also causes navigation, but we don't want
            // this to affect the history, so we switch to read-only mode.
            FocusMod(module.Name, true);
        }

        private void NavOnHistoryChange()
        {
            NavChanged?.Invoke(navHistory.CanNavigateBackward, navHistory.CanNavigateForward);
        }

        #endregion

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                // CWAN fork: the current row's details. Here, because Mono's grid moves
                // to the next row before it raises KeyDown.
                case Keys.Enter when ModGrid.Focused:
                    OpenDetailsOf(ModGrid.CurrentRow?.Tag as GUIMod);
                    return true;

                case Keys.Enter when TileView.Focused:
                    OpenDetailsOf(TileView.CurrentMod);
                    return true;

                case Keys.Control | Keys.S:
                    ApplyPending();

                    return true;

                // CWAN fork: the tabs
                case Keys.Control | Keys.D1:
                    return ShowTabByKey(ModTab.All);
                case Keys.Control | Keys.D2:
                    return ShowTabByKey(ModTab.Available);
                case Keys.Control | Keys.D3:
                    return ShowTabByKey(ModTab.Installed);
                case Keys.Control | Keys.D4:
                    return ShowTabByKey(ModTab.Updates);
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        private bool ShowTabByKey(ModTab tab)
        {
            SetTab(tab);
            FocusList();
            return true;
        }

        public void FocusSearch(bool expandCollapse = false)
        {
            ActiveControl = EditModSearches;
            EditModSearches.Focus();
            if (expandCollapse)
            {
                EditModSearches.ExpandCollapse();
            }
        }

        /// <summary>
        /// CWAN fork: whether to close with mods ticked, "no" unless the player says otherwise.
        /// Tests replace it.
        /// </summary>
        internal static Func<string, bool> AskQuit = text
            => Main.Instance?.YesNoDialog(text, Properties.Resources.MainQuitAnyway,
                                          Properties.Resources.MainGoBack, true)
               ?? false;

        public bool AllowClose()
        {
            if (Conflicts != null && Conflicts.Count != 0)
            {
                // Ask if they want to resolve conflicts
                string confDescrip = string.Join(", ", Conflicts.Select(kvp => kvp.Value));
                if (!AskQuit(string.Format(Properties.Resources.MainQuitWithConflicts, confDescrip)))
                {
                    return false;
                }
            }
            else if (ChangeSet?.Any() ?? false)
            {
                // Ask if they want to discard the change set
                string changeDescrip = string.Join(Environment.NewLine,
                                                   ChangeSet.GroupBy(ch => ch.ChangeType, ch => ch.Mod.name)
                                                            .Select(grp => $"{grp.Key}: " + string.Join(", ", grp)));
                if (!AskQuit(string.Format(Properties.Resources.MainQuitWithUnappliedChanges, changeDescrip)))
                {
                    return false;
                }
            }
            return true;
        }

        public void InstanceUpdated()
        {
            Conflicts = null;
            ChangeSet = null;
            ModGrid.CurrentCell = null;
            // CWAN fork: another game's mods mustn't stay up, if its own list doesn't load
            if (LoadedInstance != null && !LoadedInstance.Equals(currentInstance))
            {
                MainModList    = null;
                LoadedInstance = null;
                ClearList();
            }
            SetPlayButtonActiveInactive(false);
            UpdatePlayTip();
        }

        /// <summary>CWAN fork: the Play button says what it starts</summary>
        public void UpdatePlayTip()
        {
            var tip = PlayTip(manager?.CurrentInstance, guiConfig?.CommandLines);
            ToolTip.SetToolTip(PlayButton, tip);
            PlayButton.AccessibleDescription = tip;
        }

        /// <summary>CWAN fork: the list's mod of that identifier, if any</summary>
        internal GUIMod? ModFor(string identifier)
            => MainModList != null
               && MainModList.full_list_of_mod_rows.TryGetValue(identifier, out DataGridViewRow? row)
                   ? row.Tag as GUIMod
                   : null;

        public HashSet<ModChange> ComputeUserChangeSet()
            => currentInstance == null
                ? new HashSet<ModChange>()
                : MainModList?.ComputeUserChangeSet(
                      RegistryManager.Instance(currentInstance, repoData).registry,
                      currentInstance, UpdateCol, ReplaceCol)
                  ?? new HashSet<ModChange>();

        [ForbidGUICalls]
        public void UpdateChangeSetAndConflicts(GameInstance inst, IRegistryQuerier registry)
        {
            if (freezeChangeSet)
            {
                log.Debug("Skipping refresh because changeset is frozen");
                return;
            }

            if (MainModList == null || manager?.Cache == null)
            {
                return;
            }

            List<ModChange>? full_change_set = null;
            Dictionary<GUIMod, string>? new_conflicts = null;

            var user_change_set = MainModList.ComputeUserChangeSet(registry, inst, UpdateCol, ReplaceCol);
            try
            {
                // Set the target versions of upgrading mods based on what's actually allowed
                // CWAN fork: only the chosen ones. The updates they need come and go with them.
                foreach (var ch in user_change_set.OfType<ModUpgrade>()
                                                  .Where(ch => ch.IsUserRequested))
                {
                    if (MainModList.full_list_of_mod_rows[ch.Mod.identifier].Tag is GUIMod gmod)
                    {
                       // This setter calls UpdateChangeSetAndConflicts, so there's a risk of
                       // an infinite loop here. Tread lightly!
                       gmod.SelectedMod = ch.targetMod;
                    }
                }
                // CWAN fork: and of the new mods, whose version may have been picked again.
                // The second time through picks the same one, so this ends too.
                foreach (var ch in user_change_set.Where(ch => ch.ChangeType == GUIModChangeType.Install
                                                               && registry.InstalledModule(ch.Mod.identifier) == null))
                {
                    if (MainModList.full_list_of_mod_rows[ch.Mod.identifier].Tag is GUIMod gmod)
                    {
                        gmod.SelectedMod = ch.Mod;
                    }
                }
                var tuple = ModList.ComputeFullChangeSetFromUserChangeSet(registry, user_change_set,
                                                                          ServiceLocator.Container.Resolve<IConfiguration>(), inst);
                full_change_set = tuple.Item1.ToList();
                new_conflicts = tuple.Item2.ToDictionary(
                    item => new GUIMod(item.Key, repoData, registry, inst.StabilityToleranceConfig,
                                       inst, manager.Cache, null,
                                       guiConfig?.HideEpochs ?? false,
                                       guiConfig?.HideV      ?? false),
                    item => item.Value);
                if (new_conflicts.Count > 0)
                {
                    SetStatusBar?.Invoke(string.Join("; ", tuple.Item3));
                }
                else
                {
                    // Clear the conflict area if no conflicts
                    ClearStatusBar?.Invoke();
                }
            }
            catch (DependenciesNotSatisfiedKraken k)
            {
                RaiseError?.Invoke(k.Message);
                var identifiers = k.unsatisfied
                                   .SelectMany(uns => uns.depends.Select(rr => rr.source.identifier))
                                   .Distinct();

                foreach (var ident in identifiers)
                {
                    // Uncheck the box
                    if (MainModList.full_list_of_mod_rows[ident].Tag is GUIMod gmod)
                    {
                        gmod.SelectedMod = null;
                    }
                }
            }

            catch (InconsistentKraken k)
            {
                // CWAN fork: a new mod needs something that doesn't exist
                RaiseError?.Invoke(k.Message);
                var picker = new InstallPicker(registry, inst, Array.Empty<string>());
                foreach (var ch in user_change_set.Where(ch => ch.ChangeType == GUIModChangeType.Install
                                                               && registry.InstalledModule(ch.Mod.identifier) == null
                                                               && !picker.CanInstall(ch.Mod))
                                                  .ToArray())
                {
                    if (MainModList.full_list_of_mod_rows[ch.Mod.identifier].Tag is GUIMod gmod)
                    {
                        gmod.SelectedMod = null;
                    }
                }
                // Unticking has worked out the changes of the others
                return;
            }

            Conflicts = new_conflicts;
            ChangeSet = full_change_set;
        }

    }
}
