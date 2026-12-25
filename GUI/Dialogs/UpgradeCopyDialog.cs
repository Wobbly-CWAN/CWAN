using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using Autofac;

using CKAN.Instances;
using CKAN.Versioning;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork (D14, D33): upgrade a modded copy to its source's newer game version,
    /// or roll it back to the version kept from before
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public class UpgradeCopyDialog : Form
    {
        /// <param name="manager">The instance manager</param>
        /// <param name="inst">The copy to upgrade or roll back</param>
        /// <param name="source">The source to upgrade from, or null to roll back</param>
        /// <param name="user">For errors</param>
        public UpgradeCopyDialog(GameInstanceManager manager, GameInstance inst,
                                 GameSource? source, IUser user)
        {
            this.manager = manager;
            this.inst    = inst;
            this.source  = source;
            this.user    = user;
            var meta     = CopyMetadata.LoadActive(inst.GameDir);
            if (meta is { InPlace: true })
            {
                // Never offered for these; a backstop
                throw new Kraken(CKAN.Properties.Resources.XboxVersionFixed);
            }
            rollback     = source == null ? InstanceUpgrader.LatestRollback(inst.GameDir) : null;
            var current  = GameSource.DescribeVersion(meta?.Version, meta?.BuildHash);

            Text            = source != null ? Properties.Resources.UpgradeCopyDialogUpgradeTitle
                                             : Properties.Resources.UpgradeCopyDialogRollbackTitle;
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
                ColumnCount = 1,
                AutoSize    = true,
                Dock        = DockStyle.Fill,
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 560));
            void AddRow(Control c)
            {
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.Controls.Add(c, 0, layout.RowCount++);
            }
            Label TextLabel(string text, Padding margin)
                => new Label()
                {
                    Text        = text,
                    AutoSize    = true,
                    MaximumSize = new System.Drawing.Size(556, 0),
                    Margin      = margin,
                };
            // CWAN fork (D130): going on is allowed, staying is the default
            var warning = PlayGuard.UpgradeProblem(
                              inst,
                              RegistryManager.ReadOnlyRegistry(
                                  inst, ServiceLocator.Container.Resolve<RepositoryDataManager>()),
                              source != null ? source.Version
                              : GameVersion.TryParse(rollback?.Version, out GameVersion? kept) ? kept
                              : null);
            void AddWarning()
            {
                if (warning != null)
                {
                    AddRow(TextLabel(warning, new Padding(0, 0, 0, 12)));
                }
            }

            if (source != null)
            {
                AddRow(TextLabel(string.Format(Properties.Resources.UpgradeCopyDialogUpgradeNotice,
                                               inst.Name, current, source.VersionDescription,
                                               Platform.FormatPath(source.GameDir)),
                                 new Padding(0, 0, 0, 12)));
                AddWarning();
                if (ModsReport(source) is { Length: > 0 } report)
                {
                    AddRow(TextLabel(report, new Padding(0, 0, 0, 12)));
                }
            }
            else if (rollback != null)
            {
                AddRow(TextLabel(string.Format(Properties.Resources.UpgradeCopyDialogRollbackNotice,
                                               inst.Name, current, rollback.Description),
                                 new Padding(0, 0, 0, 12)));
                AddWarning();
                preUpgradeSaves = new RadioButton()
                {
                    Text     = string.Format(Properties.Resources.UpgradeCopyDialogPreUpgradeSaves,
                                             rollback.CreatedUtc.ToLocalTime()),
                    AutoSize = true,
                    Checked  = true,
                };
                AddRow(preUpgradeSaves);
                AddRow(new RadioButton()
                {
                    Text     = Properties.Resources.UpgradeCopyDialogCurrentSaves,
                    AutoSize = true,
                });
                AddRow(TextLabel(Properties.Resources.UpgradeCopyDialogSavesKept,
                                 new Padding(0, 8, 0, 12)));
            }

            progressBar = new LabeledProgressBar()
            {
                Dock    = DockStyle.Fill,
                Minimum = 0,
                Maximum = 100,
                Visible = false,
            };
            AddRow(progressBar);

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
            cancelButton.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            okButton = new Button()
            {
                Text      = source != null ? Properties.Resources.UpgradeCopyDialogUpgrade
                                           : Properties.Resources.UpgradeCopyDialogRollback,
                AutoSize  = true,
                FlatStyle = FlatStyle.Flat,
                Enabled   = source != null || rollback != null,
            };
            okButton.Click += OkButton_Click;
            buttons.Controls.Add(cancelButton);
            buttons.Controls.Add(okButton);
            AddRow(buttons);

            Controls.Add(layout);
            AcceptButton = okButton;
            CancelButton = cancelButton;
            if (warning != null)
            {
                okButton.Text     = source != null ? Properties.Resources.UpgradeCopyDialogUpgradeAnyway
                                                   : Properties.Resources.UpgradeCopyDialogRollbackAnyway;
                cancelButton.Text = Properties.Resources.UpgradeCopyDialogStay;
                AcceptButton      = cancelButton;
                ActiveControl     = cancelButton;
            }
            this.ScaleFonts();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Stopping halfway would leave the copy for the journal to sort out; let it finish
            e.Cancel = working;
            base.OnFormClosing(e);
        }

        /// <summary>
        /// Which installed mods have a release for the new exact version
        /// </summary>
        private string ModsReport(GameSource src)
        {
            if (src.Version is not GameVersion newVersion)
            {
                return "";
            }
            try
            {
                var repoData = ServiceLocator.Container.Resolve<RepositoryDataManager>();
                var registry = RegistryManager.Instance(inst, repoData).registry;
                var criteria = new GameVersionCriteria(newVersion);
                var installed = registry.InstalledModules
                                        .Where(im => !im.Module.IsDLC)
                                        .Select(im => im.Module)
                                        .OrderBy(m => m.name)
                                        .ToList();
                if (installed.Count == 0)
                {
                    return "";
                }
                var ready = installed.Where(m => Utilities.DefaultIfThrows(
                                                     () => registry.LatestAvailable(m.identifier,
                                                                                    inst.StabilityToleranceConfig,
                                                                                    criteria))
                                                 != null)
                                     .ToList();
                var notReady = installed.Except(ready).ToList();
                return string.Format(Properties.Resources.UpgradeCopyDialogModsReport,
                                     newVersion,
                                     ready.Count == 0 ? Properties.Resources.UpgradeCopyDialogNone
                                                      : string.Join(", ", ready.Select(m => m.name)),
                                     notReady.Count == 0 ? Properties.Resources.UpgradeCopyDialogNone
                                                         : string.Join(", ", notReady.Select(m => m.name
                                                             + DelistedMods.ForGame(inst.Game)
                                                                           ?.Find(m.identifier, repoData,
                                                                                  registry.Repositories.Values)
                                                                           ?.Suffix())));
            }
            catch (Exception exc)
            {
                return exc.Message;
            }
        }

        private async void OkButton_Click(object? sender, EventArgs? e)
        {
            working = true;
            okButton.Enabled = cancelButton.Enabled = false;
            progressBar.Visible = true;
            progressBar.Style   = source != null ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee;
            var progress = new Progress<CopyProgress>(p => progressBar.Value = p.Percent);
            var restore  = preUpgradeSaves?.Checked ?? true;
            try
            {
                await Task.Run(() =>
                {
                    if (source != null)
                    {
                        InstanceUpgrader.Upgrade(manager, inst, source, progress,
                                                 SteamDepots.Redownloadable(source.Game, null));
                    }
                    else
                    {
                        InstanceUpgrader.Rollback(manager, inst, restore);
                    }
                });
                working = false;
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception exc)
            {
                working = false;
                progressBar.Visible = false;
                cancelButton.Enabled = true;
                user.RaiseError("{0}", exc.Message);
            }
        }

        private readonly GameInstanceManager manager;
        private readonly GameInstance        inst;
        private readonly GameSource?         source;
        private readonly RollbackInfo?       rollback;
        private readonly IUser               user;
        private readonly RadioButton?        preUpgradeSaves;
        private readonly LabeledProgressBar  progressBar;
        private readonly Button              okButton;
        private readonly Button              cancelButton;
        private bool                         working;
    }
}
