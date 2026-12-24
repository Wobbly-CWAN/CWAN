using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Windows.Forms;
using System.IO;
using System.Drawing;
using CKAN.Games;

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
        public ManageGameInstancesDialog(GameInstanceManager mgr,
                                         bool                centerScreen,
                                         IUser               user)
        {
            manager = mgr;
            this.user = user;
            InitializeComponent();
            InstanceListContextMenuStrip.ScaleFonts();
            AddNewMenu.ScaleFonts();
            this.ScaleFonts();
            DialogResult = DialogResult.Cancel;

            // CWAN fork (D26): texts for the controls that upstream doesn't have
            HeaderLabel.Text              = Properties.Resources.ManageGameInstancesHeader;
            GameInstallStatus.Text        = Properties.Resources.ManageGameInstancesStatusColumn;
            AddSourceMenuItem.Text        = Properties.Resources.ManageGameInstancesAddSource;
            AddToCKANMenuItem.Text        = Properties.Resources.ManageGameInstancesAddExisting;
            UpgradeMenuItem.Text          = Properties.Resources.ManageGameInstancesUpgrade;
            RollbackMenuItem.Text         = Properties.Resources.ManageGameInstancesRollback;
            // Game sources are always listed, nothing to import
            ImportFromSteamMenuItem.Visible = false;
            // Upgrade and roll back, as links under the list for the selected copy,
            // one per line (Mono draws a label with two links wrongly)
            GameInstancesListView.Height -= UpgradeLinkLabel.Height + RollbackLinkLabel.Height + 4;
            UpgradeLinkLabel.Location  = new Point(GameInstancesListView.Left,
                                                   GameInstancesListView.Bottom + 4);
            RollbackLinkLabel.Location = new Point(GameInstancesListView.Left,
                                                   UpgradeLinkLabel.Bottom);
            UpgradeLinkLabel.Width = RollbackLinkLabel.Width = GameInstancesListView.Width;
            UpgradeLinkLabel.LinkClicked  += (s, e) => UpgradeMenuItem_Click(s, e);
            RollbackLinkLabel.LinkClicked += (s, e) => RollbackMenuItem_Click(s, e);
            Controls.Add(UpgradeLinkLabel);
            Controls.Add(RollbackLinkLabel);
            // Added to the form by now, so they have its back colour
            UpgradeLinkLabel.KeepLinkReadable();
            RollbackLinkLabel.KeepLinkReadable();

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

            UpdateInstancesList();
            if ((manager.Instances.Count == 0
                     // First start: the game to copy is preselected, so OK makes the copy
                     ? GameInstancesListView.Items.OfType<ListViewItem>()
                                          .FirstOrDefault(lvi => lvi.Tag is InstanceRow { Source: not null })
                     : GameInstancesListView.Items.OfType<ListViewItem>()
                                          .FirstOrDefault(lvi => lvi.Tag is InstanceRow { Instance: GameInstance i }
                                                                 && i.Equals(manager.CurrentInstance)))
                is ListViewItem toSelect)
            {
                toSelect.Selected = true;
            }
            UpdateButtonState();
        }

        /// <summary>
        /// The game instance or game source a list row stands for
        /// </summary>
        private sealed class InstanceRow
        {
            public InstanceRow(GameSource source)
            {
                Source = source;
            }

            public InstanceRow(GameInstance instance, CopyMetadata? meta, GameSource? source)
            {
                Instance = instance;
                Meta     = meta;
                Source   = null;
                Parent   = source;
            }

            /// <summary>Set for a game source row</summary>
            public readonly GameSource?   Source;

            /// <summary>Set for an instance row</summary>
            public readonly GameInstance? Instance;

            /// <summary>Set for a modded copy</summary>
            public readonly CopyMetadata? Meta;

            /// <summary>The source a modded copy was made from, if it's still there</summary>
            public readonly GameSource?   Parent;

            public bool UpdateAvailable
                => Meta != null && Parent is { Valid: true, Version: GameVersion v }
                   && (Meta.Version != v.ToString()
                       || (Meta.BuildHash != null && Parent.BuildHash != null
                           && Meta.BuildHash != Parent.BuildHash));
        }

        private GameInstance? SelectedInstance
            => GameInstancesListView.SelectedItems.Count > 0
               && GameInstancesListView.SelectedItems[0] is { Tag: InstanceRow { Instance: GameInstance inst } }
                   ? inst
                   : null;

        private InstanceRow? SelectedRow
            => GameInstancesListView.SelectedItems.Count > 0
               && GameInstancesListView.SelectedItems[0] is { Tag: InstanceRow row }
                   ? row
                   : null;

        public void UpdateInstancesList()
        {
            GameInstancesListView.Items.Clear();
            UpdateButtonState();

            var allSameGame = manager.Instances.Select(i => i.Value.Game).Distinct().Count() <= 1;
            var hasPlayTime = manager.Instances.Any(instance => (instance.Value.playTime?.Time ?? TimeSpan.Zero) > TimeSpan.Zero);

            AddOrRemoveColumn(GameInstancesListView, Game, !allSameGame, GameInstallVersion.Index);
            AddOrRemoveColumn(GameInstancesListView, GamePlayTime, hasPlayTime, GameInstallPath.Index);

            var sources = manager.FindSources();
            var instances = manager.Instances.Values
                                   .OrderByDescending(inst => inst.Game.FirstReleaseDate)
                                   .ThenByDescending(inst => inst.Version())
                                   .ThenBy(inst => inst.Name)
                                   .Select(inst => (inst, meta: inst.Game is ICopyBasedGame
                                                                    ? CopyMetadata.Load(inst.GameDir)
                                                                    : null))
                                   .ToList();
            var items = new List<ListViewItem>();
            var listed = new HashSet<GameInstance>();
            foreach (var src in sources)
            {
                items.Add(new ListViewItem(sourceRowItems(src, !allSameGame, hasPlayTime))
                {
                    Tag  = new InstanceRow(src),
                    Font = new Font(GameInstancesListView.Font, FontStyle.Bold),
                });
                foreach (var (inst, meta) in instances.Where(t => t.meta?.SourcePath is string p
                                                                  && src.IsAt(p)))
                {
                    var row = new InstanceRow(inst, meta, src);
                    items.Add(new ListViewItem(rowItems(row, !allSameGame, hasPlayTime))
                    {
                        Tag = row,
                    });
                    listed.Add(inst);
                }
            }
            var others = instances.Where(t => !listed.Contains(t.inst)).ToList();
            if (others.Count > 0 && sources.Count > 0)
            {
                items.Add(new ListViewItem(Properties.Resources.ManageGameInstancesOtherInstances)
                {
                    Font = new Font(GameInstancesListView.Font, FontStyle.Bold),
                });
            }
            foreach (var (inst, meta) in others)
            {
                var row = new InstanceRow(inst, meta, null);
                items.Add(new ListViewItem(rowItems(row, !allSameGame, hasPlayTime))
                {
                    Tag = row,
                });
            }
            GameInstancesListView.Items.AddRange(items.ToArray());

            GameInstancesListView.AutoResizeColumns(ColumnHeaderAutoResizeStyle.ColumnContent);
            GameInstancesListView.AutoResizeColumns(ColumnHeaderAutoResizeStyle.HeaderSize);
            // CWAN fork
            UpdateNotFoundPanel();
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

        private string[] sourceRowItems(GameSource src, bool includeGame, bool includePlayTime)
        {
            var list = new List<string>
            {
                string.Format(src.Kind switch
                              {
                                  GameSourceKind.Steam => Properties.Resources.ManageGameInstancesSourceSteam,
                                  _                    => Properties.Resources.ManageGameInstancesSourceAdded,
                              },
                              DisplayName(src.Game)),
            };
            if (includeGame)
            {
                list.Add(src.Game.ShortName);
            }
            list.Add(src.VersionDescription);
            list.Add(Properties.Resources.ManageGameInstancesStatusSource);
            if (includePlayTime)
            {
                list.Add("");
            }
            list.Add(Platform.FormatPath(src.GameDir));
            return list.ToArray();
        }

        private string[] rowItems(InstanceRow row, bool includeGame, bool includePlayTime)
        {
            var instance = row.Instance!;
            var name = !instance.Valid
                           ? string.Format(Properties.Resources.ManageGameInstancesNameColumnInvalid, instance.Name)
                           : !(manager.CurrentInstance?.Equals(instance) ?? false) && instance.IsMaybeLocked
                               ? string.Format(Properties.Resources.ManageGameInstancesNameColumnLocked, instance.Name)
                               : instance.Name;
            var list = new List<string>
            {
                row.Parent != null ? $"   └ {name}" : name,
            };

            if (includeGame)
            {
                list.Add(instance.Game.ShortName);
            }

            list.Add(row.Meta != null
                         ? GameSource.DescribeVersion(row.Meta.Version, row.Meta.BuildHash)
                         : FormatVersion(instance.Version(), instance.Game));

            list.Add(row.Meta == null
                         ? ""
                         : string.Join("; ",
                                       new string?[]
                                       {
                                           row.Parent == null
                                               ? Properties.Resources.ManageGameInstancesStatusSourceMissing
                                               : row.UpdateAvailable
                                                   ? string.Format(Properties.Resources.ManageGameInstancesStatusUpdate,
                                                                   row.Parent.VersionDescription)
                                                   : Properties.Resources.ManageGameInstancesStatusUpToDate,
                                           row.Meta.PendingToolkitInstall
                                               ? Properties.Resources.ManageGameInstancesStatusNoToolkit
                                               : null,
                                       }.OfType<string>()));

            if (includePlayTime)
            {
                list.Add(instance.playTime?.ToString() ?? "");
            }

            list.Add(Platform.FormatPath(instance.GameDir));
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

        private static string FormatVersion(GameVersion? v, IGame game)
            => v == null
                ? Properties.Resources.CompatibleGameVersionsDialogNone
                // KSP's BUILD component is not useful visually,
                // but other games' fourth number tells patches apart
                : v.WithoutBuildUnlessUsedBy(game).ToString() ?? "";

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

        private void UseSelectedInstance()
        {
            switch (SelectedRow)
            {
                case InstanceRow { Source: GameSource src }:
                    MakeCopy(src);
                    break;

                case InstanceRow { Instance: GameInstance inst }:
                    if (inst.Valid)
                    {
                        manager.SetCurrentInstance(inst.Name);
                        DialogResult = DialogResult.OK;
                        Close();
                    }
                    else
                    {
                        user.RaiseError(Properties.Resources.ManageGameInstancesNotValid,
                                        inst.GameDir);
                    }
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
                InstanceListContextMenuStrip.Show(this, new Point(e.X, e.Y));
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
            if ((SelectedRow?.Source?.GameDir ?? SelectedInstance?.GameDir) is string path)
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
            if (SelectedRow is InstanceRow { Instance: GameInstance inst, Parent: GameSource src, UpdateAvailable: true })
            {
                ChangeVersion(inst, src);
            }
        }

        private void RollbackMenuItem_Click(object? sender, EventArgs? e)
        {
            if (SelectedRow is InstanceRow { Instance: GameInstance inst, Meta: not null }
                && InstanceUpgrader.LatestRollback(inst.GameDir) != null)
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
                                     .FirstOrDefault(lvi => lvi.Tag is InstanceRow { Instance: GameInstance i }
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

        private void UpdateCopyActionsLink(InstanceRow? row)
        {
            var copy = row is { Instance: GameInstance, Meta: not null };
            SetCopyActionLink(UpgradeLinkLabel,
                              copy && row is { UpdateAvailable: true, Parent: GameSource src }
                                  ? string.Format(Properties.Resources.ManageGameInstancesUpdateLinkText,
                                                  src.VersionDescription)
                                  : null,
                              Properties.Resources.ManageGameInstancesUpgrade);
            SetCopyActionLink(RollbackLinkLabel,
                              copy && row?.Instance is GameInstance inst
                                   && InstanceUpgrader.LatestRollback(inst.GameDir) is RollbackInfo rb
                                  ? string.Format(Properties.Resources.ManageGameInstancesRollbackLinkText,
                                                  rb.Description)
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
                case InstanceRow { Source: { Kind: GameSourceKind.Added } src }:
                    manager.RemoveSource(src.GameDir);
                    break;

                case InstanceRow { Instance: GameInstance inst }:
                    // CWAN fork (D35): shortcuts would start a copy CWAN no longer shows
                    CopyShortcuts.Remove(inst.GameDir);
                    manager.RemoveInstance(inst.Name);
                    break;
            }
            UpdateInstancesList();
        }

        private void UpdateButtonState()
        {
            var row  = SelectedRow;
            var inst = row?.Instance;
            SelectButton.Text = row?.Source != null
                                    ? Properties.Resources.ManageGameInstancesMakeCopy
                                    : Properties.Resources.ManageGameInstancesSelect;
            SelectButton.Enabled = row != null;
            RenameButton.Enabled = SetAsDefaultCheckbox.Enabled
                                 = CloneGameInstanceMenuItem.Enabled
                                 = inst != null;
            ForgetButton.Enabled = (inst != null && inst.Name != manager.CurrentInstance?.Name)
                                   || row?.Source?.Kind == GameSourceKind.Added;
            UpgradeMenuItem.Visible = row is { UpdateAvailable: true };
            RollbackMenuItem.Visible = row is { Meta: not null, Instance: GameInstance i }
                                       && InstanceUpgrader.LatestRollback(i.GameDir) != null;
            UpdateCopyActionsLink(row);
        }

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
