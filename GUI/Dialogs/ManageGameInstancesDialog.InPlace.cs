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
            FitScreen();
            LayoutUnderList();
            WidenForButtons();
            if (manager.XboxScanned && !scanning)
            {
                OfferCopyAtOpen();
            }
        }

        /// <summary>Opens the first-start window; tests replace it</summary>
        internal Action<GameSource> offerCopy;

        /// <summary>
        /// With one game found and nothing made from it yet there's nothing to choose here,
        /// so the window that makes the copy opens at once. Cancel leads back to the list.
        /// </summary>
        private void OfferCopyAtOpen()
        {
            var rows = GameInstancesListView.Items.OfType<ListViewItem>()
                                                  .Select(lvi => lvi.Tag)
                                                  .OfType<GameRow>()
                                                  .ToArray();
            if (!copyOffered
                && rows.Length == 1
                && rows[0] is { Primary: GameRowAction.MakeCopy, Source: GameSource src })
            {
                copyOffered = true;
                // Once this window is on the screen
                BeginInvoke(new Action(() =>
                {
                    offerCopy(src);
                    // Making the list again after Cancel leaves no game selected
                    if (!closed && DialogResult != DialogResult.OK)
                    {
                        SelectAtOpen();
                        UpdateButtonState();
                    }
                }));
            }
        }

        private bool copyOffered;

        /// <summary>
        /// Scaling can make the window larger than the screen, and then the buttons at the
        /// bottom or the right are out of reach. A window that fits can still open partly
        /// off the screen, so it's moved onto it either way.
        /// </summary>
        private void FitScreen()
        {
            var area = Screen.FromControl(this).WorkingArea;
            if (Width > area.Width || Height > area.Height)
            {
                MinimumSize = new Size(Math.Min(MinimumSize.Width,  area.Width),
                                       Math.Min(MinimumSize.Height, area.Height));
                Size        = new Size(Math.Min(Width,  area.Width),
                                       Math.Min(Height, area.Height));
            }
            Location = new Point(Math.Max(area.Left, Math.Min(Left, area.Right  - Width)),
                                 Math.Max(area.Top,  Math.Min(Top,  area.Bottom - Height)));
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
            var bottom = LayoutButtons() - 6;
            var left   = GameInstancesListView.Left;
            var top    = LayoutTop();
            GameInstancesListView.Top = top;
            // Not left to anchoring, which skips what is hidden while looking
            var width  = ClientSize.Width - (2 * left);
            GameInstancesListView.Width = width;
            var font   = SelectedStatusLabel.Font;
            var text   = GameInstancesListView.Items.OfType<ListViewItem>()
                                              .Select(lvi => lvi.Tag)
                                              .OfType<GameRow>()
                                              .Select(row => row.Status)
                                              // Or the hint that takes its place
                                              .Append(SelectedStatusLabel.Text)
                                              .Select(status => TextRenderer.MeasureText(status, font,
                                                                                      new Size(width, int.MaxValue),
                                                                                      TextFormatFlags.WordBreak).Height)
                                              .DefaultIfEmpty(0)
                                              .Max();
            // One spare line in case the label wraps a little differently
            var status = text + font.Height;
            var link   = Math.Max(20, UpgradeLinkLabel.Font.Height + 4);
            var links  = 2 * link;
            if (bottom - top - status - links - 4 < MinListHeight)
            {
                // Large text on a small screen: room only for what shows now,
                // and if that is still too much, the header gives way
                status = SelectedStatusLabel.Text.Length == 0
                             ? 0
                             : TextRenderer.MeasureText(SelectedStatusLabel.Text, font,
                                                        new Size(width, int.MaxValue),
                                                        TextFormatFlags.WordBreak).Height;
                links  = link * (RollbackLinkLabel.Visible || RemovingBar.Visible ? 2
                                 : UpgradeLinkLabel.Visible || RemoveAllLinkLabel.Visible ? 1
                                 : 0);
                if (bottom - top - status - links - 4 < MinListHeight)
                {
                    top = LayoutTop(false);
                    GameInstancesListView.Top = top;
                }
            }
            GameInstancesListView.Height = Math.Max(bottom - top - status - links - 4, MinListHeight);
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
        /// Above the list: the header, with Create and Add to its right, or on a row of
        /// their own below it if the header would get too narrow
        /// </summary>
        /// <returns>Where the list starts</returns>
        private int LayoutTop(bool header = true)
        {
            var margin = GameInstancesListView.Left;
            var scale  = margin / 12f;
            var top    = (int)(10 * scale);
            var create = SizeFor(CreateButton);
            var add    = SizeFor(AddNewButton);
            var high   = Math.Max(create.Height, add.Height);
            var right  = ClientSize.Width - margin;
            var width  = right - add.Width - ButtonGap - create.Width - (2 * ButtonGap) - margin;
            var beside = width >= 240 * scale;
            if (!beside)
            {
                width = ClientSize.Width - (2 * margin);
            }
            var text = TextRenderer.MeasureText(HeaderLabel.Text, HeaderLabel.Font,
                                                new Size(Math.Max(width - (int)(8 * scale), 1), int.MaxValue),
                                                TextFormatFlags.WordBreak).Height + 2;
            HeaderLabel.SetBounds(margin, top, width, header ? text : 0);
            var buttonTop = beside || !header ? top : HeaderLabel.Bottom + ButtonGap;
            AddNewButton.SetBounds(right - add.Width, buttonTop, add.Width, high);
            CreateButton.SetBounds(AddNewButton.Left - ButtonGap - create.Width, buttonTop, create.Width, high);
            return Math.Max(HeaderLabel.Bottom, AddNewButton.Bottom) + (int)(8 * scale);
        }

        /// <summary>
        /// Side by side from the right, each as wide as its text needs. What doesn't fit
        /// goes on a row above, the checkbox too.
        /// </summary>
        /// <returns>The top of the highest row</returns>
        private int LayoutButtons()
        {
            var margin = GameInstancesListView.Left;
            var right  = ClientSize.Width - margin;
            var bottom = ClientSize.Height - margin;
            // One row unless the text needs more than the window has
            var oneRow = RowWidth() <= ClientSize.Width;
            foreach (var button in ButtonsFromRight)
            {
                var size = SizeFor(button);
                if (!oneRow && right - size.Width < margin && right < ClientSize.Width - margin)
                {
                    right   = ClientSize.Width - margin;
                    bottom -= size.Height + ButtonGap;
                }
                button.SetBounds(right - size.Width, bottom - size.Height, size.Width, size.Height);
                right = button.Left - ButtonGap;
            }
            if (!oneRow && right < SetAsDefaultCheckbox.Right)
            {
                bottom -= ForgetButton.Height + ButtonGap;
            }
            SetAsDefaultCheckbox.Top = bottom - ((ForgetButton.Height + SetAsDefaultCheckbox.Height) / 2);
            return Math.Min(ForgetButton.Top, SetAsDefaultCheckbox.Top);
        }

        private Size SizeFor(Button button)
        {
            // 12 in the Designer, so this is how much the form was scaled
            var scale = GameInstancesListView.Left / 12f;
            var (minWidth, padding) = button == SelectButton ? (140, 16)
                                    : button == CreateButton ? (170, 24)
                                      // Room for the arrow
                                    : button == AddNewButton ? (70, 32)
                                    : button == ForgetButton ? (120, 16)
                                                             : (80, 16);
            var text = TextRenderer.MeasureText(button.Text, button.Font);
            return new Size(Math.Max((int)(minWidth * scale), text.Width + (int)(padding * scale)),
                            Math.Max((int)(23 * scale), text.Height + 11));
        }

        /// <summary>How wide the inside of the window must be for the checkbox and all buttons side by side</summary>
        private int RowWidth()
            => SetAsDefaultCheckbox.Right + GameInstancesListView.Left
               + ButtonsFromRight.Sum(button => SizeFor(button).Width + ButtonGap);

        /// <summary>Large text can need a wider window for the buttons</summary>
        private void WidenForButtons()
        {
            var topRow  = SizeFor(CreateButton).Width + SizeFor(AddNewButton).Width + ButtonGap
                          + (2 * GameInstancesListView.Left);
            var missing = Math.Max(RowWidth(), topRow) - ClientSize.Width;
            if (missing > 0)
            {
                var area  = Screen.FromControl(this).WorkingArea;
                var width = Math.Max(Width, Math.Min(Width + missing, area.Width));
                MinimumSize = new Size(width, MinimumSize.Height);
                Width       = width;
                Left        = Math.Max(area.Left, Math.Min(Left, area.Right - width));
            }
        }

        private Button[] ButtonsFromRight
            => new Button[] { SelectButton, RenameButton, ForgetButton };

        private const int ButtonGap = 6;

        private const int MinListHeight = 40;

        private void UpdateInPlaceControls(GameRow? row)
        {
            var status = row?.Status ?? "";
            // Why Create is grey, if the row has nothing to say
            if (status.Length == 0 && !CreateButton.Enabled && !scanning
                && HeaderLabel.Text != Properties.Resources.ManageGameInstancesHeaderPick)
            {
                var bases = BaseGameRows().Length;
                if (bases > 1)
                {
                    status = Properties.Resources.ManageGameInstancesHintPick;
                }
                else if (bases == 0)
                {
                    status = string.Format(Properties.Resources.ManageGameInstancesHintNone,
                                           AddNewButton.Text, AddSourceMenuItem.Text);
                }
            }
            SelectedStatusLabel.Text = status;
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
