using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using log4net;

using CKAN.Instances;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: "Your normal worlds have changed", with where the backup is
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public sealed class WorldsChangedDialog : Form
    {
        /// <param name="what">What happened to the worlds</param>
        /// <param name="backup">The folder with the backup</param>
        /// <param name="missed">The last Play made no backup, so this is an older one</param>
        public WorldsChangedDialog(string what, string backup, bool missed = false)
        {
            this.backup     = backup;
            Text            = Meta.ProductName;
            Icon            = EmbeddedImages.AppIcon;
            StartPosition   = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox     = false;
            MaximizeBox     = false;
            ShowInTaskbar   = false;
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
            var heading  = new Label() { Name = "Heading" };
            var body     = new Label() { Name = "Body" };
            var backupIs = new Label() { Name = "BackupIs" };
            var advice   = new Label() { Name = "Advice" };
            path = new TextBox()
            {
                Name      = "BackupPath",
                // The system's one kind of slash; what is opened stays as it is
                Text      = Platform.FormatPath(backup),
                ReadOnly  = true,
                Multiline = true,
                WordWrap  = true,
                Margin    = new Padding(3, 0, 3, 8),
            };
            layout.Controls.Add(heading);
            layout.Controls.Add(body);
            layout.Controls.Add(backupIs);
            layout.Controls.Add(path);
            layout.Controls.Add(advice);
            var open  = AddButton(layout, "OpenBackup", Properties.Resources.WorldsDialogOpenBackup);
            var howTo = AddButton(layout, "HowTo",      Properties.Resources.WorldsDialogHowTo);
            var close = AddButton(layout, "Close",      Properties.Resources.WorldsDialogClose);
            open.Margin = new Padding(3, 8, 3, 3);
            var noFolder = new Label() { Name = "NoFolder", Visible = false };
            layout.Controls.Add(noFolder);

            open.Click += (s, e) =>
            {
                if (!OpenFolder(this.backup))
                {
                    noFolder.Visible = true;
                }
            };
            howTo.Click += (s, e) => OpenPage(HelpURLs.SteamCloud);
            close.Click += (s, e) => Close();

            Controls.Add(layout);
            AcceptButton = close;
            CancelButton = close;
            this.ScaleFonts();

            // A large screen scale makes the text larger, so the window gets wider with it
            textWidth = (int)(TextWidth * Util.ScaleOf(this));

            // Fonts first, then the texts: Mono keeps an auto-sized label's old height
            foreach (var (label, words) in new (Label, string)[]
                     {
                         (heading,  CKAN.Properties.Resources.WorldsChangedHeading),
                         (body,     what),
                         (backupIs, SteamWorldsText.Backup("", missed).TrimEnd()),
                         (advice,   CKAN.Properties.Resources.WorldsChangedAdvice),
                         (noFolder, Properties.Resources.WorldsDialogNoFolder),
                     })
            {
                label.AutoSize    = true;
                label.UseMnemonic = false;
                label.MaximumSize = new Size(textWidth, 0);
                label.Margin      = new Padding(3, 0, 3, label == backupIs ? 3 : 8);
                if (!Platform.IsMono)
                {
                    label.ScaleFonts();
                }
                if (label == heading)
                {
                    label.Font = new Font(label.Font, FontStyle.Bold);
                }
                label.Text = words;
            }
            noFolder.Margin = new Padding(3, 8, 3, 0);
            path.Width      = textWidth;

            // One height for all, as in the "mods are off" dialog
            var buttons = new Button[] { open, howTo, close };
            var padding = (int)(ButtonPadding * Util.ScaleOf(this));
            var height  = Math.Max(2 * Font.Height,
                                   buttons.Max(b => TextRenderer.MeasureText(b.Text, b.Font).Height
                                                    + (2 * padding)));
            foreach (var button in buttons)
            {
                button.Size = new Size(textWidth, height);
                Util.MarkFocusOnMono(button);
            }
            ActiveControl = close;
        }

        /// <summary>false if it didn't open; tests replace it</summary>
        internal Func<string, bool> OpenFolder = dir => Directory.Exists(dir)
                                                        && Utilities.ProcessStartURL(dir);

        /// <summary>Tests replace it</summary>
        internal Action<string> OpenPage = url => Utilities.ProcessStartURL(url);

        /// <summary>
        /// Show it without a main window, for "cwan play" from a shortcut
        /// </summary>
        public static void ShowAlone(WorldsNews news)
        {
            // What the window's start does: Mono's text follows the screen's DPI, and dark windows
            MonoTextDpi.Apply();
            MonoTextDpi.Restore();
            Application.EnableVisualStyles();
            try
            {
                Application.SetCompatibleTextRenderingDefault(false);
            }
            catch (InvalidOperationException exc)
            {
                // A question before the start has made a window already
                log.Debug("The text rendering was settled before", exc);
            }
            DarkTheme.CompleteMonoPalette();
            #if NET10_0_OR_GREATER
            if (Platform.IsWindows && Util.DarkMode)
            {
                Application.SetColorMode(Util.ForcedColorMode == true ? SystemColorMode.Dark
                                                                      : SystemColorMode.System);
            }
            #endif
            DarkTheme.Watch();
            using (var dialog = new WorldsChangedDialog(SteamWorldsText.What(news), news.Backup,
                                                        news.Missed))
            {
                dialog.StartPosition = FormStartPosition.CenterScreen;
                dialog.ShowInTaskbar = true;
                dialog.TopMost       = true;
                dialog.Shown += (sender, e) =>
                {
                    // The shortcut starts CWAN minimised, and Windows may do that to its first window
                    dialog.WindowState = FormWindowState.Normal;
                    dialog.Activate();
                };
                DarkTheme.Apply(dialog);
                dialog.ShowDialog();
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            // Only now are the font and the width final, and the box wraps the path
            path.Height = YesNoDialog.WrappedHeight(path) + (path.Height - path.ClientSize.Height) + 4;
        }

        private static Button AddButton(TableLayoutPanel layout, string name, string text)
        {
            var button = new Button()
            {
                Name      = name,
                Text      = text,
                Anchor    = AnchorStyles.Left | AnchorStyles.Right,
                FlatStyle = FlatStyle.Flat,
            };
            layout.Controls.Add(button);
            return button;
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(WorldsChangedDialog));

        private readonly string  backup;
        private readonly TextBox path;
        private readonly int     textWidth;

        private const int TextWidth     = 420;
        private const int ButtonPadding = 8;
    }
}
