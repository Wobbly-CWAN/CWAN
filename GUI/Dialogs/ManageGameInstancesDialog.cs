using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Windows.Forms;
using System.IO;
using System.Drawing;
using CKAN.Games;
using Autofac;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using CKAN.Instances;
using CKAN.Versioning;

namespace CKAN.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class ManageGameInstancesDialog : Form
    {
        /// <summary>
        /// Initialize the game instance selection window
        /// </summary>
        /// <param name="mgr">Game instance manager object to provide our game instances</param>
        /// <param name="centerScreen">true to center the window on the screen, false to center it on the parent</param>
        /// <param name="user">IUser object reference for raising dialogs</param>
        /// <param name="userAgent">For downloads, null for the usual one</param>
        /// <param name="repoData">The catalogs, null for the usual ones</param>
        public ManageGameInstancesDialog(GameInstanceManager mgr,
                                         bool                centerScreen,
                                         IUser               user,
                                         string?             userAgent = null,
                                         RepositoryDataManager? repoData = null)
        {
            manager = mgr;
            this.user = user;
            this.userAgent = userAgent;
            this.repoData  = repoData ?? ServiceLocator.Container.Resolve<RepositoryDataManager>();
            newModding     = dialogUser => new InPlaceModding(manager, this.repoData, user: dialogUser);
            ask            = AskNamed;
            tell           = TellBox;
            openFolder     = path => Utilities.ProcessStartURL(path);
            offerCopy      = MakeCopy;
            InitializeComponent();
            // Bold before the fonts are scaled, and again whenever the form's font changes
            CreateButton.Font = new Font(Font, FontStyle.Bold);
            FontChanged      += (s, e) => CreateButton.Font = new Font(Font, FontStyle.Bold);
            // Mono can't draw readable text on a blue button that is off
            CreateButton.EnabledChanged += (s, e) => ColourCreateButton();
            ColourCreateButton();
            InstanceListContextMenuStrip.ScaleFonts();
            AddNewMenu.ScaleFonts();
            this.ScaleFonts();
            DialogResult = DialogResult.Cancel;

            // CWAN fork (D26): texts for the controls that upstream doesn't have
            HeaderLabel.Text              = Properties.Resources.ManageGameInstancesHeader;
            GameInstallStatus.Text        = Properties.Resources.ManageGameInstancesStatusColumn;
            GameInstallType.Text          = Properties.Resources.ManageGameInstancesTypeColumn;
            CreateButton.Text             = Properties.Resources.ManageGameInstancesMakeCopy;
            // The translations of this one say "new instance", beside the new Create button
            AddNewButton.Text             = Properties.Resources.ManageGameInstancesAdd;
            AddSourceMenuItem.Text        = Properties.Resources.ManageGameInstancesAddSource;
            AddToCKANMenuItem.Text        = Properties.Resources.ManageGameInstancesAddExisting;
            UpgradeMenuItem.Text          = Properties.Resources.ManageGameInstancesUpgrade;
            RollbackMenuItem.Text         = Properties.Resources.ManageGameInstancesRollback;
            // Game sources are always listed, nothing to import
            ImportFromSteamMenuItem.Visible = false;
            // Upgrade and roll back, as links under the list for the selected copy,
            // one per line (Mono draws a label with two links wrongly)
            UpgradeLinkLabel.Name  = "UpgradeLinkLabel";
            RollbackLinkLabel.Name = "RollbackLinkLabel";
            UpgradeLinkLabel.LinkClicked  += (s, e) => UpgradeMenuItem_Click(s, e);
            RollbackLinkLabel.LinkClicked += (s, e) => RollbackMenuItem_Click(s, e);
            Controls.Add(UpgradeLinkLabel);
            Controls.Add(RollbackLinkLabel);
            // CWAN fork: the selected row's status, Remove all mods, and looking for the game
            BuildInPlaceControls();
            // Added to the form by now, so they have its back colour
            UpgradeLinkLabel.KeepLinkReadable();
            RollbackLinkLabel.KeepLinkReadable();
            RemoveAllLinkLabel.KeepLinkReadable();
            SetUpToolTips();

            instanceDialog.Filter = GameFolderFilter();
            instanceDialog.FileOk += InstanceFileOK;

            if (centerScreen)
            {
                StartPosition = FormStartPosition.CenterScreen;
            }

            if (manager.Instances.Count == 0)
            {
                // Registers nothing for copy-based games, which use sources instead
                manager.FindAndRegisterDefaultInstances();
            }

            // Set the renderer for the AddNewMenu
            AddNewMenu.Renderer = new FlatToolStripRenderer();
            InstanceListContextMenuStrip.Renderer = new FlatToolStripRenderer();

            // LayoutButtons sizes them
            SelectButton.AutoSize = AddNewButton.AutoSize = RenameButton.AutoSize = ForgetButton.AutoSize = false;
            CreateButton.AutoSize = false;
            layoutReady = true;
            if (manager.XboxScanned)
            {
                UpdateInstancesList();
                SelectAtOpen();
                UpdateButtonState();
            }
            else
            {
                // Looking scans every drive: not on the UI thread
                SetScanning(true);
                Shown += (s, e) => ScanThenFill(() =>
                {
                    SelectAtOpen();
                    OfferCopyAtOpen();
                });
            }
        }

        private void SetUpToolTips()
        {
            toolTip = new ToolTip(components)
            {
                AutoPopDelay = 10000,
                InitialDelay = 250,
                ReshowDelay  = 250,
                ShowAlways   = true,
            };
            toolTip.SetToolTip(CreateButton,         Properties.Resources.ManageGameInstancesTipCreate);
            toolTip.SetToolTip(ForgetButton,         Properties.Resources.ManageGameInstancesTipRemove);
            toolTip.SetToolTip(RenameButton,         Properties.Resources.ManageGameInstancesTipRename);
            toolTip.SetToolTip(SetAsDefaultCheckbox, Properties.Resources.ManageGameInstancesTipDefault);
            toolTip.ScaleFonts();
            AddToCKANMenuItem.ToolTipText         = Properties.Resources.ManageGameInstancesTipAddExisting;
            CloneGameInstanceMenuItem.ToolTipText = Properties.Resources.ManageGameInstancesTipDuplicate;
            AddSourceMenuItem.ToolTipText         = Properties.Resources.ManageGameInstancesTipAddSource;
        }

        private void ColourCreateButton()
        {
            var on = CreateButton.Enabled;
            CreateButton.UseVisualStyleBackColor = !on;
            CreateButton.BackColor = on ? SystemColors.Highlight     : SystemColors.Control;
            CreateButton.ForeColor = on ? SystemColors.HighlightText : SystemColors.ControlText;
        }

        /// <summary>
        /// The base game that Create copies: the picked one, else the one the picked row
        /// belongs to, else the only one. Null if there's no telling.
        /// </summary>
        internal GameSource? CreateSource(GameRow? row)
        {
            if (row is { Primary: GameRowAction.MakeCopy })
            {
                return row.Source;
            }
            var bases = BaseGameRows();
            return bases.FirstOrDefault(r => row?.Source != null && r.Source == row.Source)?.Source
                   ?? (bases.Length == 1 ? bases[0].Source : null);
        }

        /// <summary>The rows a modded instance can be created from</summary>
        private GameRow[] BaseGameRows()
            => GameInstancesListView.Items.OfType<ListViewItem>()
                                          .Select(lvi => lvi.Tag)
                                          .OfType<GameRow>()
                                          .Where(r => r.Primary == GameRowAction.MakeCopy)
                                          .ToArray();

        private void CreateButton_Click(object? sender, EventArgs? e)
        {
            if (CreateSource(SelectedRow) is GameSource src)
            {
                MakeCopy(src);
            }
        }

        private GameInstance? SelectedInstance => SelectedRow?.Instance;

        private GameRow? SelectedRow
            => GameInstancesListView.SelectedItems.Count > 0
               && GameInstancesListView.SelectedItems[0] is { Tag: GameRow row }
                   ? row
                   : null;

        public void UpdateInstancesList()
        {
            if (!manager.XboxScanned)
            {
                ScanThenFill(UpdateButtonState);
                return;
            }
            GameInstancesListView.Items.Clear();
            UpdateButtonState();

            var allSameGame = manager.Instances.Select(i => i.Value.Game).Distinct().Count() <= 1;
            var hasPlayTime = manager.Instances.Any(instance => (instance.Value.playTime?.Time ?? TimeSpan.Zero) > TimeSpan.Zero);

            AddOrRemoveColumn(GameInstancesListView, Game, !allSameGame, GameInstallVersion.Index);
            AddOrRemoveColumn(GameInstancesListView, GamePlayTime, hasPlayTime, GameInstallPath.Index);

            var rows = GameListModel.Rows(manager, repoData);
            // CWAN fork: with mods in the game itself, no copy is made
            var xbox = rows.Any(r => r.Kind == GameRowKind.InPlace
                                     || r.Source?.Kind == GameSourceKind.Xbox
                                     // A game with mods on, on a drive that is gone
                                     || r.Status == CKAN.Properties.Resources.XboxFolderGoneRemoved);
            HeaderLabel.Text = !xbox
                                   ? Properties.Resources.ManageGameInstancesHeader
                                   : rows.Any(r => r.Primary == GameRowAction.MakeCopy)
                                       ? Properties.Resources.ManageGameInstancesHeaderBoth
                                       : Properties.Resources.ManageGameInstancesHeaderPick;
            var items   = new List<ListViewItem>();
            var headed  = !rows.Any(r => r.Source != null);
            foreach (var row in rows)
            {
                if (!headed && row.Source == null)
                {
                    items.Add(new ListViewItem(Properties.Resources.ManageGameInstancesOtherInstances)
                    {
                        Font = new Font(GameInstancesListView.Font, FontStyle.Bold),
                    });
                    headed = true;
                }
                var item = new ListViewItem(rowItems(row, !allSameGame, hasPlayTime))
                {
                    Tag = row,
                };
                if (row.Kind == GameRowKind.Source
                    || (row.Kind == GameRowKind.InPlace && row.Source != null))
                {
                    item.Font = new Font(GameInstancesListView.Font, FontStyle.Bold);
                }
                items.Add(item);
            }
            GameInstancesListView.Items.AddRange(items.ToArray());

            FitColumns();
            // CWAN fork
            UpdateNotFoundPanel();
            // Lays out too. Create depends on what is in the list now.
            UpdateButtonState();
        }

        private const int MaxStatusWidth = 260;

        /// <summary>
        /// Wide enough for every text. AutoResizeColumns measures bold rows with the normal
        /// font, and gives the last column only the room that is left.
        /// </summary>
        private void FitColumns()
        {
            var list  = GameInstancesListView;
            var scale = Util.ScaleOf(this);
            list.AutoResizeColumns(ColumnHeaderAutoResizeStyle.ColumnContent);
            list.AutoResizeColumns(ColumnHeaderAutoResizeStyle.HeaderSize);
            foreach (var column in list.Columns.OfType<ColumnHeader>())
            {
                var text = list.Items.OfType<ListViewItem>()
                                     .Where(item => item.SubItems.Count > column.Index)
                                     .Select(item => TextRenderer.MeasureText(item.SubItems[column.Index].Text,
                                                                              item.Font).Width)
                                     .DefaultIfEmpty(0)
                                     .Max();
                column.Width = Math.Max(column.Width, text + (int)(8 * scale));
            }
            // The whole text is under the list
            GameInstallStatus.Width = Math.Min(GameInstallStatus.Width, (int)(MaxStatusWidth * scale));
        }

        /// <summary>
        /// Generate filter string for OpenFileDialog
        /// </summary>
        /// <returns>
        /// "Build metadata files (buildID.txt;buildID64.txt)|buildID.txt;buildID64.txt"
        /// </returns>
        public static string GameFolderFilter()
            => Properties.Resources.GameProgramFileDescription
                + "|" + string.Join(";", KnownGames.AllInstanceAnchorFiles);

        public bool HasSelections => SelectedRow != null;

        private void AddOrRemoveColumn(ListView listView, ColumnHeader column, bool condition, int index)
        {
            if (condition && !listView.Columns.Contains(column))
            {
                listView.Columns.Insert(index, column);
            }
            else if (!condition && listView.Columns.Contains(column))
            {
                listView.Columns.Remove(column);
            }
        }

        private string[] rowItems(GameRow row, bool includeGame, bool includePlayTime)
        {
            var instance = row.Instance;
            var name = row.Title;
            if (instance != null)
            {
                name = !instance.Valid
                           ? string.Format(Properties.Resources.ManageGameInstancesNameColumnInvalid, instance.Name)
                           : !(manager.CurrentInstance?.Equals(instance) ?? false) && instance.IsMaybeLocked
                               ? string.Format(Properties.Resources.ManageGameInstancesNameColumnLocked, instance.Name)
                               : instance.Name;
                if (row.Kind == GameRowKind.Copy && row.Source != null)
                {
                    name = $"   └ {name}";
                }
            }
            var list = new List<string> { name, row.Type };

            if (includeGame)
            {
                list.Add(instance?.Game.ShortName ?? row.Source?.Game.ShortName ?? "");
            }

            list.Add(instance != null && row.Version.Length == 0
                         ? Properties.Resources.CompatibleGameVersionsDialogNone
                         : row.Version);
            list.Add(row.Status);

            if (includePlayTime)
            {
                list.Add(instance?.playTime?.ToString() ?? "");
            }

            list.Add(Platform.FormatPath(row.Folder));
            return list.ToArray();
        }

        /// <summary>
        /// Open the user guide when the user presses F1
        /// </summary>
        protected override void OnHelpRequested(HelpEventArgs evt)
        {
            evt.Handled = Util.TryOpenWebPage(HelpURLs.ManageInstances);
        }

        /// <summary>
        /// Open the user guide when the user clicks the help button
        /// </summary>
        protected override void OnHelpButtonClicked(CancelEventArgs evt)
        {
            evt.Cancel = Util.TryOpenWebPage(HelpURLs.ManageInstances);
        }

        /// <summary>The game's name as players know it</summary>
        public static string DisplayName(IGame game)
            => game is ICopyBasedGame copyGame ? copyGame.DisplayName : game.ShortName;

        private void AddSourceMenuItem_Click(object? sender, EventArgs? e)
        {
            try
            {
                if (instanceDialog.ShowDialog(this) == DialogResult.OK
                    && File.Exists(instanceDialog.FileName)
                    && Path.GetDirectoryName(instanceDialog.FileName) is string path)
                {
                    manager.AddSource(path);
                    UpdateInstancesList();
                    // CWAN fork: the only game there is, ready to make the copy
                    if (SelectedRow == null && GameInstancesListView.Items.Count == 1)
                    {
                        GameInstancesListView.Items[0].Selected = true;
                    }
                }
            }
            catch (NotGameDirKraken k)
            {
                user.RaiseError(Properties.Resources.ManageGameInstancesNotValid,
                                k.path);
            }
            catch (Exception exc)
            {
                user.RaiseError("{0}", exc.Message);
            }
        }

        private void AddToCKANMenuItem_Click(object? sender, EventArgs? e)
        {
            try
            {
                if (instanceDialog.ShowDialog(this) == DialogResult.OK
                    && File.Exists(instanceDialog.FileName)
                    && Path.GetDirectoryName(instanceDialog.FileName) is string path)
                {
                    var instanceName = Path.GetFileName(path);
                    if (string.IsNullOrWhiteSpace(instanceName))
                    {
                        instanceName = path;
                    }
                    instanceName = manager.GetNextValidInstanceName(instanceName);
                    manager.AddInstance(path, instanceName, user);
                    UpdateInstancesList();
                }
            }
            catch (NotGameDirKraken k)
            {
                user.RaiseError(Properties.Resources.ManageGameInstancesNotValid,
                                k.path);
            }
            catch (Exception exc)
            {
                user.RaiseError("{0}", exc.Message);
            }
        }

        private void ImportFromSteamMenuItem_Click(object? sender, EventArgs? e)
        {
            var currentDirs = manager.Instances.Values
                                               .Select(inst => inst.GameDir)
                                               .ToHashSet(Platform.PathComparer);
            var toAdd = manager.FindDefaultInstances()
                               .Where(inst => !currentDirs.Contains(inst.GameDir));
            foreach (var inst in toAdd)
            {
                manager.AddInstance(inst);
            }
            UpdateInstancesList();
        }

        private void CloneGameInstanceMenuItem_Click(object? sender, EventArgs? e)
        {
            if (SelectedInstance is GameInstance inst)
            {
                var old_instance = manager.CurrentInstance;

                var result = new CloneGameInstanceDialog(manager, user, inst.Name).ShowDialog(this);
                if (result == DialogResult.OK && !Equals(old_instance, manager.CurrentInstance))
                {
                    DialogResult = DialogResult.OK;
                    Close();
                }

                UpdateInstancesList();
            }
        }

        private void SelectButton_Click(object? sender, EventArgs? e)
        {
            UseSelectedInstance();
        }

        /// <summary>What the big button, a double click and Enter do</summary>
        private void UseSelectedInstance()
        {
            switch (SelectedRow)
            {
                case { Primary: GameRowAction.ModInPlace, Source: GameSource src }:
                    ModInPlace(src);
                    break;

                case { Primary: GameRowAction.MakeCopy, Source: GameSource src }:
                    MakeCopy(src);
                    break;

                case { Primary: GameRowAction.LookAgain }:
                    LookAgain();
                    break;

                // Finish is Open too: the main window's look does the rest
                case { Primary: GameRowAction.Open or GameRowAction.Finish, Instance: GameInstance inst } row:
                    Choose(row, inst);
                    break;
            }
        }

        /// <summary>
        /// Make a modded copy of a game source, telling the user that's what happens (D26),
        /// then switch to it
        /// </summary>
        private void MakeCopy(GameSource src)
        {
            using (var dlg = new MakeCopyDialog(manager, src))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK
                    && dlg.Copy is GameInstance copy)
                {
                    if (manager.Instances.Count == 1)
                    {
                        // The only copy starts by default
                        manager.SetAutoStart(copy.Name);
                    }
                    manager.SetCurrentInstance(copy.Name);
                    DialogResult = DialogResult.OK;
                    Close();
                }
                else
                {
                    UpdateInstancesList();
                }
            }
        }

        private void SetAsDefaultCheckbox_Click(object? sender, EventArgs? e)
        {
            if (SetAsDefaultCheckbox.Checked)
            {
                manager.ClearAutoStart();
                SetAsDefaultCheckbox.Checked = false;
                return;
            }

            if (SelectedInstance is GameInstance inst)
            {
                try
                {
                    manager.SetAutoStart(inst.Name);
                    SetAsDefaultCheckbox.Checked = true;
                }
                catch (NotGameDirKraken k)
                {
                    user.RaiseError(Properties.Resources.ManageGameInstancesNotValid, k.path);
                }
            }
        }

        private void GameInstancesListView_SelectedIndexChanged(object? sender, EventArgs? e)
        {
            UpdateButtonState();
            SetAsDefaultCheckbox.Checked = SelectedInstance is GameInstance inst
                                           && (manager.Configuration.AutoStartInstance?.Equals(inst.Name) ?? false);
        }

        private void GameInstancesListView_DoubleClick(object sender, EventArgs r)
        {
            if (HasSelections)
            {
                UseSelectedInstance();
            }
        }

        private void GameInstancesListView_Click(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                InstanceListContextMenuStrip.Show(GameInstancesListView, e.Location);
            }
        }

        private void GameInstancesListView_KeyDown(object? sender, KeyEventArgs? e)
        {
            switch (e?.KeyCode)
            {
                case Keys.Apps:
                    InstanceListContextMenuStrip.Show(Cursor.Position);
                    e.Handled = true;
                    break;
            }
        }

        private void OpenDirectoryMenuItem_Click(object? sender, EventArgs? e)
        {
            if (SelectedRow?.Folder is string path)
            {
                if (!Directory.Exists(path))
                {
                    user.RaiseError(Properties.Resources.ManageGameInstancesDirectoryDeleted, path);
                }
                else
                {
                    Utilities.ProcessStartURL(path);
                }
            }
        }

        private void UpgradeMenuItem_Click(object? sender, EventArgs? e)
        {
            if (SelectedRow is { Instance: GameInstance inst, Source: GameSource src } row
                && CanUpgrade(row))
            {
                ChangeVersion(inst, src);
            }
        }

        private void RollbackMenuItem_Click(object? sender, EventArgs? e)
        {
            if (SelectedRow is { Instance: GameInstance inst } row
                && CanRollBack(row))
            {
                ChangeVersion(inst, null);
            }
        }

        /// <summary>Upgrade the copy to the source's version, or roll it back if source is null</summary>
        private void ChangeVersion(GameInstance inst, GameSource? src)
        {
            using (var dlg = new UpgradeCopyDialog(manager, inst, src, user))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK
                    && inst.Equals(manager.CurrentInstance))
                {
                    // The main window reloads its mod list for the new game version
                    CurrentInstanceGameReplaced = true;
                }
            }
            UpdateInstancesList();
            if (GameInstancesListView.Items.OfType<ListViewItem>()
                                     .FirstOrDefault(lvi => lvi.Tag is GameRow { Instance: GameInstance i }
                                                            && i.Equals(inst))
                is ListViewItem again)
            {
                again.Selected = true;
            }
        }

        /// <summary>
        /// True if the current instance was upgraded or rolled back,
        /// so the main window needs to reload it
        /// </summary>
        public bool CurrentInstanceGameReplaced { get; private set; }

        private readonly LinkLabel UpgradeLinkLabel  = NewCopyActionLink();
        private readonly LinkLabel RollbackLinkLabel = NewCopyActionLink();

        private static LinkLabel NewCopyActionLink()
            => new LinkLabel()
               {
                   AutoSize     = false,
                   Height       = 20,
                   AutoEllipsis = true,
                   Anchor       = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                   Visible      = false,
               };

        /// <summary>Show text followed by a link, or hide the label if text is null</summary>
        private static void SetCopyActionLink(LinkLabel label, string? text, string link)
        {
            label.Links.Clear();
            label.Visible = text != null;
            if (text != null)
            {
                label.Text = $"{text} {link}";
                label.Links.Add(text.Length + 1, link.Length);
            }
        }

        /// <summary>Upgrade and roll back are for copies only</summary>
        private static bool IsCopyRow(GameRow row)
            => row is { Kind: GameRowKind.Copy, Primary: GameRowAction.Open, Meta: not null }
               && row.Source?.Kind != GameSourceKind.Xbox;

        private static bool CanUpgrade(GameRow row)
            => IsCopyRow(row) && row.Source is GameSource src
               && GameListModel.UpdateAvailable(row.Meta!, src);

        private static bool CanRollBack(GameRow row)
            => IsCopyRow(row) && InstanceUpgrader.LatestRollback(row.Folder) != null;

        private void UpdateCopyActionsLink(GameRow? row)
        {
            SetCopyActionLink(UpgradeLinkLabel,
                              row != null && CanUpgrade(row)
                                  ? string.Format(Properties.Resources.ManageGameInstancesUpdateLinkText,
                                                  row.Source!.VersionDescription)
                                  : null,
                              Properties.Resources.ManageGameInstancesUpgrade);
            SetCopyActionLink(RollbackLinkLabel,
                              row != null && CanRollBack(row)
                                  ? string.Format(Properties.Resources.ManageGameInstancesRollbackLinkText,
                                                  InstanceUpgrader.LatestRollback(row.Folder)!.Description)
                                  : null,
                              Properties.Resources.ManageGameInstancesRollback);
        }

        private void RenameButton_Click(object? sender, EventArgs? e)
        {
            if (SelectedInstance is GameInstance inst)
            {
                // show the dialog, and only continue if the user selected "OK"
                var renameInstanceDialog = new RenameInstanceDialog();
                if (renameInstanceDialog.ShowRenameInstanceDialog(inst.Name) == DialogResult.OK)
                {
                    // proceed with instance rename
                    manager.RenameInstance(inst.Name, renameInstanceDialog.GetResult());
                    UpdateInstancesList();
                }
            }
        }

        private void Forget_Click(object? sender, EventArgs? e)
        {
            switch (SelectedRow)
            {
                case { Kind: GameRowKind.Source, Source: { Kind: GameSourceKind.Added } src }:
                    manager.RemoveSource(src.GameDir);
                    break;

                case { CanForget: true, Instance: GameInstance inst }:
                    // CWAN fork (D35): shortcuts would start a copy CWAN no longer shows
                    CopyShortcuts.Remove(inst.GameDir);
                    manager.RemoveInstance(inst.Name);
                    break;

                case { CanForget: true, Kind: GameRowKind.Unavailable } gone:
                    // CWAN fork: it may only be on an unplugged drive
                    if (!ask(string.Format(Properties.Resources.ManageGameInstancesForgetGone,
                                           gone.Title, AddNewButton.Text, AddToCKANMenuItem.Text),
                             Properties.Resources.ManageGameInstancesForgetGoneYes,
                             Properties.Resources.MainInPlaceCancel,
                             true))
                    {
                        return;
                    }
                    manager.RemoveInstance(gone.Title);
                    break;
            }
            UpdateInstancesList();
        }

        private void UpdateButtonState()
        {
            var row    = SelectedRow;
            var inst   = row?.Instance;
            var action = row?.Primary ?? GameRowAction.None;
            if (action == GameRowAction.Open && inst == null)
            {
                // A source that couldn't be read
                action = GameRowAction.None;
            }
            SelectButton.Text = action switch
                                {
                                    GameRowAction.ModInPlace => Properties.Resources.ManageGameInstancesAddMods,
                                    GameRowAction.Finish     => Properties.Resources.ManageGameInstancesFinish,
                                    GameRowAction.LookAgain  => Properties.Resources.ManageGameInstancesLookAgain,
                                    _                        => Properties.Resources.ManageGameInstancesOpen,
                                };
            toolTip?.SetToolTip(SelectButton, action == GameRowAction.Open
                                                  ? Properties.Resources.ManageGameInstancesTipOpen
                                                  : null);
            var idle = !scanning && !removing;
            SelectButton.Enabled = idle && action is not (GameRowAction.None or GameRowAction.MakeCopy);
            CreateButton.Enabled = idle && CreateSource(row) != null;
            // Enter on a base game still creates
            AcceptButton = action == GameRowAction.MakeCopy ? CreateButton : SelectButton;
            RenameButton.Enabled = idle && inst != null && row!.CanRename;
            SetAsDefaultCheckbox.Enabled = CloneGameInstanceMenuItem.Enabled = idle && inst != null;
            ForgetButton.Enabled = idle
                                   && ((inst != null && row!.CanForget
                                        && inst.Name != manager.CurrentInstance?.Name)
                                       || row is { Kind: GameRowKind.Unavailable, CanForget: true }
                                       || row is { Kind: GameRowKind.Source, Source: { Kind: GameSourceKind.Added } });
            AddNewButton.Enabled = idle;
            // The Xbox app updates its game, and nothing about it is copied
            var xbox = row != null
                       && (row.Kind == GameRowKind.InPlace
                           || row.Source?.Kind == GameSourceKind.Xbox
                           || row is { Kind: GameRowKind.Copy, Primary: GameRowAction.None });
            CloneGameInstanceMenuItem.Available = !xbox;
            UpgradeMenuItem.Available  = row != null && CanUpgrade(row);
            RollbackMenuItem.Available = row != null && CanRollBack(row);
            UpdateCopyActionsLink(row);
            UpdateInPlaceControls(row);
            LayoutUnderList();
            if (Visible)
            {
                WidenForButtons();
            }
        }

        private ToolTip? toolTip;

        private readonly GameInstanceManager manager;

        private readonly IUser               user;

        private readonly OpenFileDialog      instanceDialog = new OpenFileDialog()
        {
            AddExtension     = false,
            CheckFileExists  = false,
            CheckPathExists  = false,
            DereferenceLinks = false,
            InitialDirectory = Environment.CurrentDirectory,
            Multiselect      = false,
        };

        private void InstanceFileOK(object? sender, CancelEventArgs? e)
        {
            if (e != null && sender is OpenFileDialog dlg)
            {
                // OpenFileDialog always shows shortcuts (!!!!!),
                // so we have to re-enforce the filter ourselves
                var chosen  = Path.GetFileName(dlg.FileName);
                var allowed = KnownGames.AllInstanceAnchorFiles;
                if (!allowed.Contains(chosen, Platform.PathComparer))
                {
                    e.Cancel = true;
                    user.RaiseError(Properties.Resources.ManageGameInstancesInvalidFileSelected,
                                    chosen,
                                    string.Join(Environment.NewLine,
                                                allowed.Order()
                                                       .Select(f => $"  - {f}")));
                }
            }
        }
    }
}
