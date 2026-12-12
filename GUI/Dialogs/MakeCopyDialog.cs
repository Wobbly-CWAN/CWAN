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
        public MakeCopyDialog(GameInstanceManager manager, GameSource source)
        {
            this.manager = manager;
            this.source  = source;
            size         = GameInstanceManager.CopySize(source);
            copyFolder   = CopyLocation.DefaultFolder(source, size);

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

            var layout = new TableLayoutPanel()
            {
                ColumnCount = 3,
                AutoSize    = true,
                Dock        = DockStyle.Fill,
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 380));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            noticeLabel = new Label()
            {
                // Sized by hand in UpdateNotice: Mono keeps an auto-sized label
                // at its old height when its text changes several times in a row
                AutoSize = false,
                Width    = NoticeWidth,
                Margin   = new Padding(0, 0, 0, 12),
            };
            layout.Controls.Add(noticeLabel, 0, 0);
            layout.SetColumnSpan(noticeLabel, 3);

            // CWAN fork (D32): older versions from Steam, shown once the catalog lists some
            versionLabel = new Label()
            {
                Text     = Properties.Resources.MakeCopyDialogVersion,
                AutoSize = true,
                Anchor   = AnchorStyles.Left,
                Visible  = false,
            };
            layout.Controls.Add(versionLabel, 0, 1);
            versionBox = new ComboBox()
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Dock          = DockStyle.Fill,
                Visible       = false,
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
            };
            layout.Controls.Add(versionBox, 1, 1);
            layout.SetColumnSpan(versionBox, 2);

            layout.Controls.Add(new Label()
            {
                Text     = Properties.Resources.MakeCopyDialogName,
                AutoSize = true,
                Anchor   = AnchorStyles.Left,
            }, 0, 2);
            nameBox = new TextBox()
            {
                Text   = manager.SuggestCopyName(source, copyFolder),
                Dock   = DockStyle.Fill,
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
            };
            layout.Controls.Add(nameBox, 1, 2);
            layout.SetColumnSpan(nameBox, 2);

            layout.Controls.Add(new Label()
            {
                Text     = Properties.Resources.MakeCopyDialogFolder,
                AutoSize = true,
                Anchor   = AnchorStyles.Left,
            }, 0, 3);
            pathBox = new TextBox()
            {
                Text = GameInstanceManager.DefaultCopyPath(copyFolder, nameBox.Text),
                Dock = DockStyle.Fill,
            };
            pathBox.TextChanged += (s, e) =>
            {
                if (!settingPath)
                {
                    pathEdited = true;
                }
                UpdateNotice();
                UpdateFreeSpace();
            };
            layout.Controls.Add(pathBox, 1, 3);
            browseButton = new Button()
            {
                Text      = Properties.Resources.MakeCopyDialogBrowse,
                AutoSize  = true,
                FlatStyle = FlatStyle.Flat,
            };
            browseButton.Click += BrowseButton_Click;
            layout.Controls.Add(browseButton, 2, 3);

            // CWAN fork (D36): the player picks the drive, so say how much room it has
            freeSpaceLabel = new Label()
            {
                AutoSize = true,
                Anchor   = AnchorStyles.Left,
                Margin   = new Padding(3, 0, 3, 6),
            };
            layout.Controls.Add(freeSpaceLabel, 1, 4);
            layout.SetColumnSpan(freeSpaceLabel, 2);

            // CWAN fork (D35): Steam's Play button starts the unmodded game,
            // so give the copy its own way in
            shortcutsBox = new CheckBox()
            {
                Text     = Platform.IsWindows ? Properties.Resources.MakeCopyDialogShortcutsWindows
                                              : Properties.Resources.MakeCopyDialogShortcutsLinux,
                AutoSize = true,
                Checked  = true,
                Visible  = ShortcutFiles.DesktopFolder() != null || ShortcutFiles.MenuFolder() != null,
                Margin   = new Padding(3, 6, 3, 0),
            };
            layout.Controls.Add(shortcutsBox, 1, 5);
            layout.SetColumnSpan(shortcutsBox, 2);

            progressBar = new LabeledProgressBar()
            {
                Dock    = DockStyle.Fill,
                Minimum = 0,
                Maximum = 100,
                Visible = false,
                Margin  = new Padding(0, 12, 0, 0),
            };
            layout.Controls.Add(progressBar, 0, 6);
            layout.SetColumnSpan(progressBar, 3);

            var buttons = new FlowLayoutPanel()
            {
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize      = true,
                Dock          = DockStyle.Fill,
                Margin        = new Padding(0, 12, 0, 0),
            };
            cancelButton = new Button()
            {
                Text      = Properties.Resources.MakeCopyDialogCancel,
                AutoSize  = true,
                FlatStyle = FlatStyle.Flat,
            };
            cancelButton.Click += CancelButton_Click;
            okButton = new Button()
            {
                Text      = Properties.Resources.MakeCopyDialogOK,
                AutoSize  = true,
                FlatStyle = FlatStyle.Flat,
            };
            okButton.Click += OkButton_Click;
            buttons.Controls.Add(cancelButton);
            buttons.Controls.Add(okButton);
            layout.Controls.Add(buttons, 0, 7);
            layout.SetColumnSpan(buttons, 3);

            Controls.Add(layout);
            AcceptButton = okButton;
            CancelButton = cancelButton;
            this.ScaleFonts();
            UpdateNotice();
            UpdateFreeSpace();
            if (source.Kind == GameSourceKind.Steam)
            {
                Shown += (s, e) => LoadOlderVersions();
            }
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

        private SteamDepotBuild? ChosenBuild => (versionBox.SelectedItem as VersionChoice)?.Build;


        private async void LoadOlderVersions()
        {
            IReadOnlyList<SteamDepotBuild> builds;
            try
            {
                builds = await Task.Run(() => SteamDepots.Offered(SteamDepots.Load(source.Game, null), source.Game));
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
            noticeLabel.Text = versionBox?.SelectedItem is VersionChoice { Build: SteamDepotBuild build }
                ? string.Format(Properties.Resources.MakeCopyDialogDownloadNotice,
                                ManageGameInstancesDialog.DisplayName(source.Game),
                                build.Description,
                                Platform.FormatPath(pathBox?.Text ?? ""),
                                CkanModule.FmtSize(size))
                : string.Format(Properties.Resources.MakeCopyDialogNotice,
                                ManageGameInstancesDialog.DisplayName(source.Game),
                                source.VersionDescription,
                                Platform.FormatPath(source.GameDir),
                                Platform.FormatPath(pathBox?.Text ?? ""),
                                CkanModule.FmtSize(size));
            noticeLabel.Height = TextRenderer.MeasureText(noticeLabel.Text, noticeLabel.Font,
                                                          new System.Drawing.Size(noticeLabel.Width, int.MaxValue),
                                                          TextFormatFlags.WordBreak).Height
                                 // One spare line in case the label wraps a little differently
                                 + noticeLabel.Font.Height;
        }

        private const int NoticeWidth = 560;

        private void UpdateFreeSpace()
        {
            var path = pathBox.Text.Trim();
            if (path.Length > 0
                && Utilities.DefaultIfThrows(() => Path.GetFullPath(path)) is string full
                && CopyLocation.NearestExisting(full) is string existing
                && CopyLocation.FreeBytes(existing) is long free)
            {
                var enough = free >= size;
                freeSpaceLabel.Text = string.Format(enough ? Properties.Resources.MakeCopyDialogFreeSpace
                                                           : Properties.Resources.MakeCopyDialogNotEnoughSpace,
                                                    CkanModule.FmtSize(free), CkanModule.FmtSize(size));
                freeSpaceLabel.ForeColor = enough ? SystemColors.GrayText : Color.Red;
                freeSpaceLabel.Visible   = true;
            }
            else
            {
                freeSpaceLabel.Visible = false;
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
            var addShortcuts = shortcutsBox.Visible && shortcutsBox.Checked;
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
            => MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);

        private readonly GameInstanceManager manager;
        private readonly GameSource          source;
        private readonly long                size;
        private readonly Label               noticeLabel;
        private readonly Label               versionLabel;
        private readonly ComboBox            versionBox;
        private SteamQrLoginDialog?          qrDialog;
        private readonly TextBox             nameBox;
        private readonly TextBox             pathBox;
        private readonly Label    freeSpaceLabel;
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
