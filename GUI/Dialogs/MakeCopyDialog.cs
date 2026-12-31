using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using CKAN.Instances;
using CKAN.IO;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork (D26): make a modded copy of a game source, saying plainly that a copy is made,
    /// of which version, where it goes, how big it is and what happens to the saves
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public class MakeCopyDialog : Form
    {
        public MakeCopyDialog(GameInstanceManager manager, GameSource source,
                              Func<string, long?>? freeBytes = null,
                              Func<IReadOnlyList<SteamDepotBuild>>? olderVersions = null)
        {
            this.manager   = manager;
            this.source    = source;
            this.freeBytes = freeBytes ?? CopyLocation.FreeBytes;
            this.olderVersions = olderVersions
                                 ?? (() => SteamDepots.Offered(SteamDepots.Load(source.Game, null),
                                                               source.Game));
            tell           = ErrorBox;
            size           = GameInstanceManager.CopySize(source);
            copyFolder     = CopyLocation.DefaultFolder(source, size);

            Text            = Properties.Resources.MakeCopyDialogTitle;
            Icon            = EmbeddedImages.AppIcon;
            StartPosition   = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox     = false;
            MaximizeBox     = false;
            AutoScaleMode   = AutoScaleMode.Dpi;
            AutoSize        = true;
            AutoSizeMode    = AutoSizeMode.GrowAndShrink;
            Padding         = new Padding(12);
            // Fonts first: the sizes below come from them
            this.ScaleFonts();
            // As wide as the text needs at any scale, but on the screen
            var width = Math.Min(34 * Font.Height,
                                 Screen.PrimaryScreen is Screen screen ? screen.WorkingArea.Width - 80
                                                                       : int.MaxValue);

            var layout = new TableLayoutPanel()
            {
                ColumnCount  = 1,
                AutoSize     = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Location     = new Point(Padding.Left, Padding.Top),
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));

            leadLabel = new Label()
            {
                Name        = "Lead",
                UseMnemonic = false,
                Font        = new Font(Font.FontFamily, Font.Size * 1.4f, FontStyle.Bold),
                Margin      = new Padding(0, 0, 0, 12),
            };
            SetWrapped(leadLabel, width, Properties.Resources.MakeCopyDialogLead);
            layout.Controls.Add(leadLabel);

            // CWAN fork (D36): the player picks the drive, so say how much room it has
            spaceLabel = new Label()
            {
                Name        = "Space",
                UseMnemonic = false,
                Margin      = new Padding(0, 0, 0, 8),
            };
            layout.Controls.Add(spaceLabel);

            // Said here, as the check box for it is under Options
            shortcutLabel = new Label()
            {
                Name        = "Shortcut",
                UseMnemonic = false,
                Margin      = new Padding(0, 0, 0, 8),
            };
            layout.Controls.Add(shortcutLabel);

            // For a version that has to be downloaded: what happens, and the QR code
            noticeLabel = new Label()
            {
                Name        = "Notice",
                UseMnemonic = false,
                Margin      = new Padding(0, 0, 0, 8),
                Visible     = false,
            };
            layout.Controls.Add(noticeLabel);

            progressBar = new LabeledProgressBar()
            {
                Dock    = DockStyle.Fill,
                Minimum = 0,
                Maximum = 100,
                Visible = false,
                Margin  = new Padding(0, 4, 0, 0),
            };
            layout.Controls.Add(progressBar);

            okButton = new Button()
            {
                Name      = "Create",
                Text      = Properties.Resources.MakeCopyDialogOK,
                FlatStyle = FlatStyle.Flat,
                TabIndex  = 0,
                Margin    = new Padding(0, 0, 8, 0),
            };
            okButton.Click += OkButton_Click;
            // Mono can't draw readable text on a blue button that is off
            okButton.EnabledChanged += (s, e) => ColourOkButton();
            ColourOkButton();
            cancelButton = new Button()
            {
                Name      = "Cancel",
                Text      = Properties.Resources.MakeCopyDialogCancel,
                AutoSize  = true,
                FlatStyle = FlatStyle.Flat,
                TabIndex  = 1,
                Margin    = new Padding(0),
            };
            cancelButton.Click += CancelButton_Click;
            var buttonHeight = (2 * Font.Height) + 8;
            var cancelWidth  = TextRenderer.MeasureText(cancelButton.Text, Font).Width + (3 * Font.Height);
            cancelButton.MinimumSize = new Size(cancelWidth, buttonHeight);
            okButton.Size            = new Size(width - cancelWidth - 8, buttonHeight);
            var buttons = new FlowLayoutPanel()
            {
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents  = false,
                AutoSize      = true,
                AutoSizeMode  = AutoSizeMode.GrowAndShrink,
                Margin        = new Padding(0, 8, 0, 8),
                TabIndex      = 0,
            };
            buttons.Controls.Add(okButton);
            buttons.Controls.Add(cancelButton);
            layout.Controls.Add(buttons);

            optionsButton = new Button()
            {
                Name           = "Options",
                AccessibleName = Properties.Resources.MakeCopyDialogOptions,
                AutoSize       = true,
                FlatStyle      = FlatStyle.Flat,
                Anchor         = AnchorStyles.Left,
                Margin         = new Padding(0),
                TabIndex       = 1,
            };
            optionsButton.FlatAppearance.BorderSize = 0;
            optionsButton.Click += (s, e) => ShowOptions(!OptionsOpen);
            layout.Controls.Add(optionsButton);

            options = new TableLayoutPanel()
            {
                ColumnCount  = 3,
                AutoSize     = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin       = new Padding(0, 8, 0, 0),
                Visible      = false,
                TabIndex     = 2,
            };
            var labelWidth = new[]
                {
                    Properties.Resources.MakeCopyDialogVersion,
                    Properties.Resources.MakeCopyDialogName,
                    Properties.Resources.MakeCopyDialogFolder,
                }
                .Max(t => TextRenderer.MeasureText(t, Font).Width) + 8;
            var browseWidth = TextRenderer.MeasureText(Properties.Resources.MakeCopyDialogBrowse, Font).Width
                              + (2 * Font.Height);
            options.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, labelWidth));
            options.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width - labelWidth - browseWidth));
            options.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, browseWidth));

            // CWAN fork (D32): older versions from Steam, shown once the catalog lists some
            versionLabel = new Label()
            {
                Text     = Properties.Resources.MakeCopyDialogVersion,
                AutoSize = true,
                Anchor   = AnchorStyles.Left,
                Visible  = false,
            };
            options.Controls.Add(versionLabel, 0, 0);
            versionBox = new ComboBox()
            {
                Name           = "Version",
                AccessibleName = Properties.Resources.MakeCopyDialogVersion.TrimEnd(':'),
                DropDownStyle  = ComboBoxStyle.DropDownList,
                Dock           = DockStyle.Fill,
                Visible        = false,
                TabIndex       = 0,
            };
            versionBox.Items.Add(new VersionChoice(source, null));
            versionBox.SelectedIndex = 0;
            versionBox.SelectedIndexChanged += (s, e) =>
            {
                if (!nameEdited)
                {
                    settingName = true;
                    nameBox!.Text = ChosenBuild is SteamDepotBuild b && b.Version != null
                                        ? manager.SuggestCopyName(b.Version, copyFolder)
                                        : manager.SuggestCopyName(source, copyFolder);
                    settingName = false;
                }
                UpdateNotice();
                if (ChosenBuild != null)
                {
                    ShowOptions(true);
                }
            };
            options.Controls.Add(versionBox, 1, 0);
            options.SetColumnSpan(versionBox, 2);

            options.Controls.Add(new Label()
            {
                Text     = Properties.Resources.MakeCopyDialogName,
                AutoSize = true,
                Anchor   = AnchorStyles.Left,
            }, 0, 1);
            nameBox = new TextBox()
            {
                Name           = "InstanceName",
                AccessibleName = Properties.Resources.MakeCopyDialogName.TrimEnd(':'),
                Text           = manager.SuggestCopyName(source, copyFolder),
                Dock           = DockStyle.Fill,
                TabIndex       = 1,
            };
            nameBox.TextChanged += (s, e) =>
            {
                if (!settingName)
                {
                    nameEdited = true;
                }
                if (!pathEdited)
                {
                    settingPath = true;
                    pathBox!.Text = GameInstanceManager.DefaultCopyPath(copyFolder, nameBox.Text);
                    settingPath = false;
                }
                UpdateNotice();
                OpenIfUnusable();
            };
            options.Controls.Add(nameBox, 1, 1);
            options.SetColumnSpan(nameBox, 2);

            options.Controls.Add(new Label()
            {
                Text     = Properties.Resources.MakeCopyDialogFolder,
                AutoSize = true,
                Anchor   = AnchorStyles.Left,
            }, 0, 2);
            pathBox = new TextBox()
            {
                Name           = "Folder",
                AccessibleName = Properties.Resources.MakeCopyDialogFolder.TrimEnd(':'),
                Text           = GameInstanceManager.DefaultCopyPath(copyFolder, nameBox.Text),
                Dock           = DockStyle.Fill,
                TabIndex       = 2,
            };
            pathBox.TextChanged += (s, e) =>
            {
                if (!settingPath)
                {
                    pathEdited = true;
                }
                UpdateNotice();
                UpdateFreeSpace();
                OpenIfUnusable();
            };
            options.Controls.Add(pathBox, 1, 2);
            browseButton = new Button()
            {
                Text      = Properties.Resources.MakeCopyDialogBrowse,
                AutoSize  = true,
                FlatStyle = FlatStyle.Flat,
                TabIndex  = 3,
            };
            browseButton.Click += BrowseButton_Click;
            options.Controls.Add(browseButton, 2, 2);

            // CWAN fork (D35): Steam's Play button starts the unmodded game,
            // so give the copy its own way in
            hasShortcuts = ShortcutFiles.DesktopFolder() != null || ShortcutFiles.MenuFolder() != null;
            shortcutsBox = new CheckBox()
            {
                Name        = "Shortcuts",
                Text        = Platform.IsWindows ? Properties.Resources.MakeCopyDialogShortcutsWindows
                                                 : Properties.Resources.MakeCopyDialogShortcutsLinux,
                AutoSize    = true,
                MaximumSize = new Size(width - 8, 0),
                Checked     = true,
                Visible     = hasShortcuts,
                Margin      = new Padding(3, 6, 3, 0),
                TabIndex    = 4,
            };
            WrapCheckBox(shortcutsBox, width - 8);
            shortcutsBox.CheckedChanged += (s, e) => UpdateShortcutNote(width);
            UpdateShortcutNote(width);
            options.Controls.Add(shortcutsBox, 0, 3);
            options.SetColumnSpan(shortcutsBox, 3);

            var moreLabel = new Label()
            {
                Name        = "More",
                UseMnemonic = false,
                Margin      = new Padding(3, 8, 3, 0),
            };
            SetWrapped(moreLabel, width - 6, Properties.Resources.MakeCopyDialogMore);
            options.Controls.Add(moreLabel, 0, 4);
            options.SetColumnSpan(moreLabel, 3);
            layout.Controls.Add(options);

            Controls.Add(layout);
            AcceptButton = okButton;
            CancelButton = cancelButton;
            ShowOptions(false);
            UpdateNotice();
            UpdateFreeSpace();
            OpenIfUnusable();
            ActiveControl = okButton;
            if (source.Kind == GameSourceKind.Steam)
            {
                Shown += (s, e) => LoadOlderVersions();
            }
        }

        /// <summary>Not Visible: that reads false under closed options</summary>
        internal bool AddShortcuts => hasShortcuts && shortcutsBox.Checked;

        /// <summary>True once the fields under Options show</summary>
        internal bool OptionsOpen { get; private set; }

        /// <summary>Shows an error; tests replace it</summary>
        internal Action<string> tell;

        private void ShowOptions(bool open)
        {
            OptionsOpen        = open;
            options.Visible    = open;
            optionsButton.Text = (open ? "\u25BE " : "\u25B8 ") + Properties.Resources.MakeCopyDialogOptions;
            if (IsHandleCreated && Visible)
            {
                // The window grows downwards: keep it on the screen
                PerformLayout();
                var area = Screen.FromControl(this).WorkingArea;
                Top = Math.Max(area.Top, Math.Min(Top, area.Bottom - Height));
            }
        }

        private void OpenIfUnusable()
        {
            var name = nameBox.Text.Trim();
            var path = pathBox.Text.Trim();
            if (name.Length == 0 || path.Length == 0 || manager.HasInstance(name)
                || Utilities.DefaultIfThrows(() => Path.GetFullPath(path)) == null)
            {
                ShowOptions(true);
            }
        }

        private void ColourOkButton()
        {
            var on = okButton.Enabled;
            okButton.UseVisualStyleBackColor = !on;
            // The blue of Apply and Install: the system's highlight has black text in dark mode
            okButton.BackColor = on ? QueuePanel.ApplyBack : SystemColors.Control;
            okButton.ForeColor = on ? Color.White          : SystemColors.ControlText;
        }

        private void UpdateShortcutNote(int width)
        {
            // Steam's Play button only starts Steam's own install, not a folder added by hand
            var text = string.Join(" ", new string?[]
            {
                AddShortcuts ? Properties.Resources.MakeCopyDialogShortcutNote : null,
                source.Kind == GameSourceKind.Steam ? Properties.Resources.MakeCopyDialogSteamPlay : null,
            }.OfType<string>());
            SetWrapped(shortcutLabel, width, text);
            shortcutLabel.Visible = text.Length > 0;
        }

        // Mono doesn't wrap an auto-sized check box, it cuts the text off
        private static void WrapCheckBox(CheckBox box, int width)
        {
            var mark = box.Font.Height + 8;
            var one  = TextRenderer.MeasureText(box.Text, box.Font).Width;
            if (one + mark <= width)
            {
                return;
            }
            var height = TextRenderer.MeasureText(box.Text, box.Font, new Size(width - mark, int.MaxValue),
                                                  TextFormatFlags.WordBreak).Height;
            box.AutoSize   = false;
            box.Size       = new Size(width, height + (box.Font.Height / 2));
            box.CheckAlign = ContentAlignment.TopLeft;
            box.TextAlign  = ContentAlignment.TopLeft;
        }

        // Sized by hand: Mono keeps an auto-sized label at its old height
        // when its text changes several times in a row
        private static void SetWrapped(Label label, int width, string text)
        {
            label.AutoSize = false;
            label.Text     = text;
            var height = TextRenderer.MeasureText(text, label.Font, new Size(width, int.MaxValue),
                                                  TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            // One spare line in case the label wraps a little differently
            label.Size = new Size(width, height > label.Font.Height * 3 / 2 ? height + label.Font.Height
                                                                            : height + 4);
        }

        /// <summary>A version to copy: the source's installed one, or a build to download</summary>
        private sealed class VersionChoice
        {
            public VersionChoice(GameSource source, SteamDepotBuild? build)
            {
                this.source = source;
                Build       = build;
            }

            public readonly SteamDepotBuild? Build;

            public override string ToString()
                => Build == null
                       ? string.Format(Properties.Resources.MakeCopyDialogInstalledVersion, source.VersionDescription)
                       : string.Format(Properties.Resources.MakeCopyDialogDownloadVersion, Build.Description);

            private readonly GameSource source;
        }

        /// <summary>A version that has to be downloaded, as the box lists it</summary>
        internal static object Downloaded(GameSource source, SteamDepotBuild build)
            => new VersionChoice(source, build);

        private SteamDepotBuild? ChosenBuild => (versionBox.SelectedItem as VersionChoice)?.Build;


        private async void LoadOlderVersions()
        {
            IReadOnlyList<SteamDepotBuild> builds;
            try
            {
                builds = await Task.Run(olderVersions);
            }
            catch
            {
                // Older versions are an extra; the installed one can always be copied
                return;
            }
            if (IsDisposed)
            {
                return;
            }
            foreach (var build in builds.Where(b => b.Version != source.Version?.ToString()
                                                     || (b.BuildHash != null && b.BuildHash != source.BuildHash)))
            {
                versionBox.Items.Add(new VersionChoice(source, build));
            }
            versionLabel.Visible = versionBox.Visible = versionBox.Items.Count > 1;
        }

        /// <summary>The copy, once made</summary>
        public GameInstance? Copy { get; private set; }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (copying)
            {
                // Closing mid-copy cancels it; the dialog closes when the copy has cleaned up
                cancel?.Cancel();
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

        private void UpdateNotice()
        {
            if (versionBox?.SelectedItem is VersionChoice { Build: SteamDepotBuild build })
            {
                SetWrapped(noticeLabel, leadLabel.Width,
                           string.Format(Properties.Resources.MakeCopyDialogDownloadNotice,
                                         ManageGameInstancesDialog.DisplayName(source.Game),
                                         build.Description,
                                         Platform.FormatPath(pathBox?.Text ?? ""),
                                         CkanModule.FmtSize(size)));
                noticeLabel.Visible = true;
            }
            else
            {
                noticeLabel.Visible = false;
                noticeLabel.Text    = "";
            }
        }

        private void UpdateFreeSpace()
        {
            var path = pathBox.Text.Trim();
            if (path.Length > 0
                && Utilities.DefaultIfThrows(() => Path.GetFullPath(path)) is string full
                && CopyLocation.NearestExisting(full) is string existing
                && freeBytes(existing) is long free)
            {
                var enough = free >= size;
                spaceLabel.ForeColor = enough ? SystemColors.ControlText : QueuePanel.ErrorColor;
                SetWrapped(spaceLabel, leadLabel.Width,
                           enough ? string.Format(Properties.Resources.MakeCopyDialogSpace,
                                                  CkanModule.FmtSize(size), CkanModule.FmtSize(free))
                                  : string.Format(Properties.Resources.MakeCopyDialogNotEnoughSpace,
                                                  CkanModule.FmtSize(free), CkanModule.FmtSize(size)));
                spaceLabel.Visible = true;
                if (!enough)
                {
                    ShowOptions(true);
                }
            }
            else
            {
                spaceLabel.Visible = false;
            }
        }

        private void BrowseButton_Click(object? sender, EventArgs? e)
        {
            using (var chooser = new FolderBrowserDialog()
                   {
                       Description         = Properties.Resources.MakeCopyDialogBrowseDescription,
                       RootFolder          = Environment.SpecialFolder.MyComputer,
                       ShowNewFolderButton = true,
                   })
            {
                if (chooser.ShowDialog(this) == DialogResult.OK)
                {
                    // A new folder for the copy inside the chosen one
                    pathBox.Text = Path.Combine(chooser.SelectedPath,
                                                Path.GetFileName(GameInstanceManager.DefaultCopyPath(copyFolder, nameBox.Text)));
                }
            }
        }

        private async void OkButton_Click(object? sender, EventArgs? e)
        {
            var name = nameBox.Text.Trim();
            var path = pathBox.Text.Trim();
            if (name.Length == 0)
            {
                ShowError(Properties.Resources.CloneFakeKspDialogEnterName);
                return;
            }
            if (path.Length == 0)
            {
                ShowError(Properties.Resources.CloneFakeKspDialogEnterPath);
                return;
            }
            if (manager.HasInstance(name))
            {
                ShowError(string.Format(Properties.Resources.MakeCopyDialogNameTaken, name));
                return;
            }
            copying = true;
            nameBox.Enabled = pathBox.Enabled = browseButton.Enabled = okButton.Enabled
                            = versionBox.Enabled = shortcutsBox.Enabled = false;
            progressBar.Value   = 0;
            progressBar.Visible = true;
            cancel = new CancellationTokenSource();
            var progress = new Progress<CopyProgress>(p => progressBar.Value = p.Percent);
            var build    = ChosenBuild;
            var token    = cancel.Token;
            var addShortcuts = AddShortcuts;
            try
            {
                Copy = await Task.Run(() =>
                {
                    var copy = build == null
                                   ? manager.CopyFromSource(source, name, path, progress, token)
                                   : manager.CopyFromSteamDepot(source, build, name, path,
                                                                dir => Download(build, dir, token));
                    if (addShortcuts)
                    {
                        CopyShortcuts.TryCreate(copy);
                    }
                    return copy;
                });
                copying = false;
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (OperationCanceledException)
            {
                copying = false;
                DialogResult = DialogResult.Cancel;
                Close();
            }
            catch (Exception exc)
            {
                copying = false;
                progressBar.Visible = false;
                nameBox.Enabled = pathBox.Enabled = browseButton.Enabled = okButton.Enabled
                                = versionBox.Enabled = shortcutsBox.Enabled = true;
                ShowError(exc.Message);
            }
            finally
            {
                CloseQrDialog();
                cancel.Dispose();
                cancel = null;
            }
        }

        /// <summary>
        /// Runs on a worker thread: fetch DepotDownloader if needed, then download the build,
        /// showing Steam's QR code until the player has scanned it
        /// </summary>
        private void Download(SteamDepotBuild build, string dir, CancellationToken token)
        {
            var exe = DepotDownloaderTool.Ensure(CKANPathUtils.AppDataPath, null, null);
            var parser = new DepotDownloaderTool.OutputParser();
            parser.QrCode += modules => Util.Invoke(this, () =>
            {
                if (qrDialog == null)
                {
                    qrDialog = new SteamQrLoginDialog(() => cancel?.Cancel());
                    qrDialog.Show(this);
                }
                qrDialog.ShowCode(modules);
            });
            parser.LoggedIn += () => Util.Invoke(this, CloseQrDialog);
            parser.Progress += pct => Util.Invoke(this, () => progressBar.Value = Math.Min(100, (int)pct));
            DepotDownloaderTool.Run(exe,
                                    DepotDownloaderTool.DownloadArguments(source.Game.SteamAppId,
                                                                          source.Game.SteamDepotId,
                                                                          build.ManifestFor(source.Game.SteamDepotId.ToString())!,
                                                                          dir),
                                    parser, token);
        }

        private void CloseQrDialog()
        {
            if (qrDialog != null)
            {
                qrDialog.Close();
                qrDialog.Dispose();
                qrDialog = null;
            }
        }

        private void CancelButton_Click(object? sender, EventArgs? e)
        {
            if (copying)
            {
                cancel?.Cancel();
                cancelButton.Enabled = false;
            }
            else
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        }

        private void ShowError(string message)
        {
            // Whatever is wrong can only be changed there
            ShowOptions(true);
            tell(message);
        }

        private void ErrorBox(string message)
            => MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);

        private readonly GameInstanceManager manager;
        private readonly GameSource          source;
        private readonly long                size;
        private readonly Label               leadLabel;
        private readonly Label               noticeLabel;
        private readonly Label               spaceLabel;
        private readonly Label               shortcutLabel;
        private readonly Button              optionsButton;
        private readonly TableLayoutPanel    options;
        private readonly Func<string, long?> freeBytes;
        private readonly Func<IReadOnlyList<SteamDepotBuild>> olderVersions;
        private readonly bool                hasShortcuts;
        private readonly Label               versionLabel;
        private readonly ComboBox            versionBox;
        private SteamQrLoginDialog?          qrDialog;
        private readonly TextBox             nameBox;
        private readonly TextBox             pathBox;
        private readonly CheckBox shortcutsBox;
        private readonly string   copyFolder;
        private readonly Button              browseButton;
        private readonly LabeledProgressBar  progressBar;
        private readonly Button              okButton;
        private readonly Button              cancelButton;
        private CancellationTokenSource?     cancel;
        private bool                         copying;
        private bool                         pathEdited;
        private bool                         nameEdited;
        private bool                         settingName;
        private bool                         settingPath;
    }
}
