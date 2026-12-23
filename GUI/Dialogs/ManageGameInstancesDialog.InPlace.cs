using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using log4net;

using CKAN.Instances;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: what the games window does for a game with mods in its own folder,
    /// and while it looks for the game
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class ManageGameInstancesDialog
    {
        /// <summary>
        /// True if the mods of the current instance's game were removed here,
        /// so the main window must let go of it
        /// </summary>
        public bool CurrentInstanceRemoved { get; private set; }

        private void BuildInPlaceControls()
        {
            RemoveAllLinkLabel.Name = "RemoveAllLinkLabel";
            RemoveAllLinkLabel.LinkClicked += (s, e) => RemoveAllMods();
            Controls.Add(RemoveAllLinkLabel);

            RemoveAllMenuItem.Text   = Properties.Resources.MainInPlaceRemoveAll;
            RemoveAllMenuItem.Click += (s, e) => RemoveAllMods();
            InstanceListContextMenuStrip.Items.Add(RemoveAllMenuItem);

            Controls.Add(SelectedStatusLabel);
            Controls.Add(RemovingBar);

            var looking = new Label()
            {
                Name     = "LookingLabel",
                AutoSize = true,
                Location = new Point(0, 4),
                Text     = Properties.Resources.ManageGameInstancesLooking,
            };
            scanPanel.Controls.Add(looking);
            scanPanel.Controls.Add(scanBar);
            Controls.Add(scanPanel);

            if (!Platform.IsMono)
            {
                // Under Mono the labels take the form's scaled font
                SelectedStatusLabel.ScaleFonts();
                RemoveAllLinkLabel.ScaleFonts();
                looking.ScaleFonts();
            }
            scanBar.Location = new Point(0, looking.PreferredHeight + 12);
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            LayoutUnderList();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // Large text needs a wider window for the buttons
            var spare = ForgetButton.Left - SetAsDefaultCheckbox.Right - ButtonGap;
            if (spare < 0)
            {
                MinimumSize = new Size(Width - spare, MinimumSize.Height);
            }
            LayoutUnderList();
        }

        /// <summary>
        /// Under the list: the selected row's whole status, then the links.
        /// Room for the longest status, so the list doesn't jump while picking.
        /// </summary>
        private void LayoutUnderList()
        {
            if (!layoutReady || arranging)
            {
                return;
            }
            arranging = true;
            LayoutButtons();
            var left   = GameInstancesListView.Left;
            var top    = GameInstancesListView.Top;
            // Not left to anchoring, which skips what is hidden while looking
            var width  = ClientSize.Width - (2 * left);
            GameInstancesListView.Width = HeaderLabel.Width = width;
            var bottom = Math.Min(ForgetButton.Top, SelectButton.Top) - 6;
            var font   = SelectedStatusLabel.Font;
            var text   = GameInstancesListView.Items.OfType<ListViewItem>()
                                              .Select(lvi => lvi.Tag)
                                              .OfType<GameRow>()
                                              .Select(row => TextRenderer.MeasureText(row.Status, font,
                                                                                      new Size(width, int.MaxValue),
                                                                                      TextFormatFlags.WordBreak).Height)
                                              .DefaultIfEmpty(0)
                                              .Max();
            // One spare line in case the label wraps a little differently
            var status = text + font.Height;
            var link   = Math.Max(20, UpgradeLinkLabel.Font.Height + 4);
            GameInstancesListView.Height = Math.Max(bottom - top - status - (2 * link) - 4, 40);
            SelectedStatusLabel.SetBounds(left, GameInstancesListView.Bottom + 4, width, status);
            UpgradeLinkLabel.SetBounds(left, SelectedStatusLabel.Bottom, width, link);
            RollbackLinkLabel.SetBounds(left, UpgradeLinkLabel.Bottom, width, link);
            RemoveAllLinkLabel.SetBounds(left, SelectedStatusLabel.Bottom, width, link);
            RemovingBar.SetBounds(left, UpgradeLinkLabel.Bottom, width, link - 4);
            scanPanel.SetBounds(left, top, width, Math.Max(bottom - top, 40));
            scanBar.Width = Math.Min(width, 360);
            if (notFoundPanel != null)
            {
                notFoundPanel.SetBounds(left, top, width, Math.Max(bottom - top, 40));
            }
            arranging = false;
        }

        /// <summary>
        /// Side by side from the right: the buttons grow with their texts and the text size,
        /// and would cover each other where the Designer put them
        /// </summary>
        private void LayoutButtons()
        {
            var right = ClientSize.Width - GameInstancesListView.Left;
            foreach (var button in new Control[] { SelectButton, AddNewButton, RenameButton, ForgetButton })
            {
                button.Left = right - button.Width;
                right       = button.Left - ButtonGap;
            }
        }

        private const int ButtonGap = 6;

        private void UpdateInPlaceControls(GameRow? row)
        {
            SelectedStatusLabel.Text = row?.Status ?? "";
            var unmod = row is { Kind: GameRowKind.InPlace, CanUnmod: true };
            RemoveAllMenuItem.Available = unmod;
            SetCopyActionLink(RemoveAllLinkLabel,
                              unmod ? "" : null,
                              Properties.Resources.MainInPlaceRemoveAll);
        }

        /// <summary>The one row with something to do, else as before</summary>
        private void SelectAtOpen()
        {
            var items = GameInstancesListView.Items.OfType<ListViewItem>()
                                             .Where(lvi => lvi.Tag is GameRow)
                                             .ToArray();
            var todo = items.Where(lvi => lvi.Tag is GameRow { Primary: not GameRowAction.None })
                            .ToArray();
            var pick = todo.Length == 1
                           ? todo[0]
                           : manager.Instances.Count == 0
                               // First start: the game to copy is preselected, so OK makes the copy
                               ? items.FirstOrDefault(lvi => lvi.Tag is GameRow { Kind: GameRowKind.Source })
                               : items.FirstOrDefault(lvi => lvi.Tag is GameRow { Instance: GameInstance i }
                                                             && i.Equals(manager.CurrentInstance));
            if (pick != null)
            {
                pick.Selected = true;
            }
        }

        private void SelectFolder(string? folder)
        {
            if (folder != null
                && GameInstancesListView.Items.OfType<ListViewItem>()
                                        .FirstOrDefault(lvi => lvi.Tag is GameRow row
                                                               && row.Folder.Equals(folder, Platform.PathComparison))
                    is ListViewItem item)
            {
                item.Selected = true;
            }
            UpdateButtonState();
        }

        private void SetScanning(bool on)
        {
            scanning              = on;
            scanPanel.Visible     = on;
            GameInstancesListView.Visible = HeaderLabel.Visible = !on;
            if (on)
            {
                if (notFoundPanel != null)
                {
                    notFoundPanel.Visible = false;
                }
                scanPanel.BringToFront();
                GameInstancesListView.Items.Clear();
            }
            UpdateButtonState();
        }

        /// <summary>
        /// Scan the drives off the UI thread, then fill the list. With recheck, also look
        /// at the entries whose folder was gone.
        /// </summary>
        private async void ScanThenFill(Action then, bool recheck = false)
        {
            if (scanning && scanStarted)
            {
                return;
            }
            SetScanning(true);
            scanStarted = true;
            Action? putBack = null;
            try
            {
                await Task.Run(() =>
                {
                    manager.FindSources();
                    if (recheck)
                    {
                        putBack = manager.RecheckUnavailable();
                    }
                });
            }
            catch (Exception exc)
            {
                log.Error("Could not look for the games", exc);
                manager.SkipXboxScan();
            }
            scanStarted = false;
            if (closed || IsDisposed)
            {
                return;
            }
            putBack?.Invoke();
            SetScanning(false);
            UpdateInstancesList();
            then();
            UpdateButtonState();
            // Hiding the list moved the focus away from it
            GameInstancesListView.Focus();
        }

        private void LookAgain()
        {
            var folder = SelectedRow?.Folder;
            manager.LookAgain();
            ScanThenFill(() =>
                         {
                             SelectFolder(folder);
                             if (SelectedRow == null)
                             {
                                 // Nothing was selected, or the game is in another folder now
                                 SelectAtOpen();
                             }
                         },
                         true);
        }

        private void Choose(GameRow row, GameInstance inst)
        {
            if (!inst.Valid)
            {
                user.RaiseError(Properties.Resources.ManageGameInstancesNotValid,
                                inst.GameDir);
                return;
            }
            // Choosing the open game again does nothing, but its mods may need a look
            if (row.Kind == GameRowKind.InPlace && inst.Equals(manager.CurrentInstance))
            {
                CurrentInstanceGameReplaced = true;
            }
            manager.SetCurrentInstance(inst.Name);
            DialogResult = DialogResult.OK;
            Close();
        }

        private void ModInPlace(GameSource src)
        {
            using (var dlg = new ModInPlaceDialog(manager, src, newModding, userAgent))
            {
                if (showModInPlace(dlg) == DialogResult.OK
                    && dlg.Instance is GameInstance inst)
                {
                    if (manager.Instances.Count == 1)
                    {
                        // The only game starts by default
                        manager.SetAutoStart(inst.Name);
                    }
                    if (inst.Equals(manager.CurrentInstance))
                    {
                        CurrentInstanceGameReplaced = true;
                    }
                    manager.SetCurrentInstance(inst.Name);
                    DialogResult = DialogResult.OK;
                    Close();
                }
                else
                {
                    UpdateInstancesList();
                    SelectFolder(src.GameDir);
                }
            }
        }

        private async void RemoveAllMods()
        {
            if (removing
                || SelectedRow is not { Kind: GameRowKind.InPlace, CanUnmod: true,
                                        Instance: GameInstance inst }
                || !ask(CKAN.Properties.Resources.XboxUnmodConfirm,
                        Properties.Resources.MainInPlaceRemoveAll,
                        Properties.Resources.MainInPlaceCancel,
                        true))
            {
                return;
            }
            var wasOpen = inst.Equals(manager.CurrentInstance);
            var before  = StateOf(inst);
            SetRemoving(true);
            UnmodResult? result = null;
            Exception?   failed = null;
            try
            {
                result = await Task.Run(() => newModding(null).Unmod(inst, false));
            }
            catch (Exception exc)
            {
                log.Warn($"Could not remove the mods from {inst.GameDir}", exc);
                failed = exc;
            }
            SetRemoving(false);
            if (closed || IsDisposed)
            {
                return;
            }
            if (result != null)
            {
                CurrentInstanceRemoved |= wasOpen;
                UpdateInstancesList();
                SelectFolder(inst.GameDir);
                TellRemoved(inst.GameDir, result);
            }
            else
            {
                // Halfway: the main window's look finishes it
                if (wasOpen && StateOf(inst) != before)
                {
                    CurrentInstanceGameReplaced = true;
                }
                if (failed is not CancelledActionKraken)
                {
                    user.RaiseError("{0}", failed!.Message);
                }
                UpdateInstancesList();
                SelectFolder(inst.GameDir);
            }
        }

        private static LoaderState? StateOf(GameInstance inst)
        {
            try
            {
                return LoaderSwitch.State(inst);
            }
            catch (Exception exc)
            {
                log.Warn($"Could not look at {inst.GameDir}", exc);
                return null;
            }
        }

        private void TellRemoved(string gameDir, UnmodResult result)
        {
            if (result.Extras.Count == 0)
            {
                tell(CKAN.Properties.Resources.XboxUnmodDone);
            }
            else if (ask($"{CKAN.Properties.Resources.XboxUnmodDone} {string.Format(CKAN.Properties.Resources.XboxUnmodExtras, result.Extras.Count)}",
                         Properties.Resources.MainInPlaceShowFiles,
                         Properties.Resources.MainInPlaceOk,
                         false))
            {
                openFolder(gameDir);
            }
        }

        private void SetRemoving(bool on)
        {
            removing = on;
            GameInstancesListView.Enabled = RemoveAllLinkLabel.Enabled = !on;
            RemovingBar.Visible = on;
            if (on)
            {
                RemovingBar.BringToFront();
            }
            UpdateButtonState();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (removing)
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            closed = true;
            base.OnFormClosed(e);
        }

        private bool AskNamed(string text, string yes, string no, bool defaultNo)
        {
            using (var dialog = new YesNoDialog())
            {
                return dialog.ShowYesNoDialog(this, text, yes, no, defaultNo) == DialogResult.Yes;
            }
        }

        private void TellBox(string message)
            => MessageBox.Show(this, message, Meta.ProductName,
                               MessageBoxButtons.OK, MessageBoxIcon.Information);

        private readonly string?               userAgent;
        private readonly RepositoryDataManager repoData;

        // Set in tests, which have nobody to press a button
        internal Func<string, string, string, bool, bool> ask;
        internal Action<string>                           tell;
        internal Action<string>                           openFolder;
        internal Func<IUser?, InPlaceModding>             newModding;
        internal Func<ModInPlaceDialog, DialogResult>     showModInPlace = dlg => dlg.ShowDialog();

        private readonly LinkLabel         RemoveAllLinkLabel = NewCopyActionLink();
        private readonly ToolStripMenuItem RemoveAllMenuItem  = new ToolStripMenuItem() { Name = "RemoveAllMenuItem" };

        private readonly Label SelectedStatusLabel = new Label()
        {
            Name        = "SelectedStatusLabel",
            AutoSize    = false,
            UseMnemonic = false,
        };

        private readonly Panel       scanPanel = new Panel() { Name = "ScanPanel", Visible = false };
        private readonly LabeledProgressBar scanBar = new LabeledProgressBar()
        {
            Style  = ProgressBarStyle.Marquee,
            Height = 18,
        };
        private readonly LabeledProgressBar RemovingBar = new LabeledProgressBar()
        {
            Name    = "RemovingBar",
            Style   = ProgressBarStyle.Marquee,
            Visible = false,
        };

        private bool layoutReady;
        private bool arranging;
        private bool scanning;
        private bool scanStarted;
        private bool removing;
        private bool closed;

        private static readonly ILog log = LogManager.GetLogger(typeof(ManageGameInstancesDialog));
    }
}
