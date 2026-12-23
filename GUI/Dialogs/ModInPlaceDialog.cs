using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using log4net;

using CKAN.GUI.Attributes;

using CKAN.Instances;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: say what adding mods to the game itself means, then do it
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public class ModInPlaceDialog : Form
    {
        public ModInPlaceDialog(GameInstanceManager          manager,
                                GameSource                   source,
                                Func<IUser?, InPlaceModding> newModding,
                                string?                      userAgent)
        {
            this.source     = source;
            this.newModding = newModding;
            this.userAgent  = userAgent;
            ask             = AskNamed;
            tell            = TellBox;

            Text            = Properties.Resources.ModInPlaceTitle;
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
            texts = new FlowLayoutPanel()
            {
                Name          = "Texts",
                FlowDirection = FlowDirection.TopDown,
                WrapContents  = false,
                AutoSize      = true,
                Margin        = new Padding(0),
            };
            var paragraphs = new (Label label, bool bold, string text)[]
            {
                (new Label(), true,  Properties.Resources.ModInPlaceQuestion),
                (new Label(), false, Properties.Resources.ModInPlaceQuestionText),
                (new Label(), true,  Properties.Resources.ModInPlaceWorlds),
                (new Label(), false, Properties.Resources.ModInPlaceWorldsText),
                (new Label(), true,  Properties.Resources.ModInPlaceUpdates),
                (new Label(), false, Properties.Resources.ModInPlaceUpdatesText),
                (new Label(), false, Properties.Resources.ModInPlaceEveryone),
            };
            statusLabel = new Label()
            {
                Name        = "Status",
                AutoSize    = true,
                MaximumSize = new Size(TextWidth, 0),
                UseMnemonic = false,
                Visible     = false,
            };
            progressBar = new LabeledProgressBar()
            {
                Name    = "Progress",
                Width   = TextWidth,
                Style   = ProgressBarStyle.Marquee,
                Visible = false,
            };
            layout.Controls.Add(texts);
            layout.Controls.Add(statusLabel);
            layout.Controls.Add(progressBar);

            var buttons = new FlowLayoutPanel()
            {
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize      = true,
                Dock          = DockStyle.Fill,
                Margin        = new Padding(0, 12, 0, 0),
            };
            cancelButton = new Button()
            {
                Name      = "Cancel",
                Text      = Properties.Resources.MainInPlaceCancel,
                AutoSize  = true,
                FlatStyle = FlatStyle.Flat,
            };
            cancelButton.Click += (s, e) => Close();
            addButton = new Button()
            {
                Name      = "Add",
                Text      = Properties.Resources.ManageGameInstancesAddMods,
                AutoSize  = true,
                FlatStyle = FlatStyle.Flat,
            };
            addButton.Click += AddButton_Click;
            buttons.Controls.Add(cancelButton);
            buttons.Controls.Add(addButton);
            layout.Controls.Add(buttons);

            Controls.Add(layout);
            AcceptButton = addButton;
            CancelButton = cancelButton;
            this.ScaleFonts();

            // Fonts first, then the texts: Mono keeps an auto-sized label's old height
            foreach (var (label, bold, text) in paragraphs)
            {
                label.AutoSize    = true;
                label.UseMnemonic = false;
                label.MaximumSize = new Size(TextWidth, 0);
                label.Margin      = new Padding(3, 0, 3, bold ? 2 : 10);
                texts.Controls.Add(label);
                if (!Platform.IsMono)
                {
                    label.ScaleFonts();
                }
                if (bold)
                {
                    label.Font = new Font(label.Font, FontStyle.Bold);
                }
                label.Text = text;
            }
        }

        /// <summary>The game with its mods on, once done</summary>
        public GameInstance? Instance { get; private set; }

        private async void AddButton_Click(object? sender, EventArgs e)
        {
            texts.Visible      = false;
            addButton.Visible  = false;
            statusLabel.Text   = Properties.Resources.MainInPlaceChecking;
            statusLabel.Visible = progressBar.Visible = true;
            state = Cancellable;
            var dialogUser = new DialogUser(this);
            var token      = cancel.Token;
            try
            {
                var inst = await Task.Run(() =>
                {
                    var modding = newModding(dialogUser);
                    // A catalog that couldn't be updated is in the log; last time's may do
                    modding.Prepare(source, dialogUser, userAgent, token);
                    prepared?.Invoke();
                    if (Interlocked.CompareExchange(ref state, Enabling, Cancellable) != Cancellable)
                    {
                        return null;
                    }
                    Util.Invoke(this, () => cancelButton.Enabled = false);
                    return modding.Enable(source);
                });
                state = Done;
                if (inst != null && !closed)
                {
                    Instance     = inst;
                    DialogResult = DialogResult.OK;
                    Close();
                }
            }
            catch (Exception exc) when (exc is OperationCanceledException or CancelledActionKraken)
            {
                state = Done;
                if (!closed)
                {
                    Close();
                }
            }
            catch (Exception exc)
            {
                state = Done;
                log.Warn($"Could not add mods to {source.GameDir}", exc);
                if (!closed)
                {
                    ShowFailure(exc.Message);
                }
            }
        }

        private void ShowFailure(string message)
        {
            progressBar.Visible  = false;
            statusLabel.Text     = message;
            cancelButton.Text    = Properties.Resources.ModInPlaceClose;
            cancelButton.Enabled = true;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Once Enable has begun it runs to its end
            if (Interlocked.CompareExchange(ref state, Cancelled, Cancellable) == Enabling)
            {
                e.Cancel = true;
                return;
            }
            cancel.Cancel();
            if (Instance == null)
            {
                DialogResult = DialogResult.Cancel;
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            closed = true;
            base.OnFormClosed(e);
        }

        [ForbidGUICalls]
        private bool AskNamed(string text, string yes, string no)
        {
            var answer = false;
            Util.Invoke(this, () =>
            {
                using (var dialog = new YesNoDialog())
                {
                    answer = dialog.ShowYesNoDialog(this, text, yes, no) == DialogResult.Yes;
                }
            });
            return answer;
        }

        [ForbidGUICalls]
        private void TellBox(string message)
            => Util.Invoke(this, () => MessageBox.Show(this, message, Text,
                                                       MessageBoxButtons.OK, MessageBoxIcon.Information));

        /// <summary>
        /// What <see cref="InPlaceModding"/> asks and says, on top of this window
        /// </summary>
        private sealed class DialogUser : IUser
        {
            public DialogUser(ModInPlaceDialog dialog)
            {
                this.dialog = dialog;
            }

            public bool Headless => false;

            [ForbidGUICalls]
            public bool RaiseYesNoDialog(string question)
                => question == CKAN.Properties.Resources.XboxHandModsQuestion
                       ? dialog.ask(question,
                                    Properties.Resources.ModInPlaceMoveThem,
                                    Properties.Resources.MainInPlaceCancel)
                       : dialog.ask(question,
                                    Properties.Resources.MainInPlaceOk,
                                    Properties.Resources.MainInPlaceCancel);

            public int RaiseSelectionDialog(string message, params object[] args) => -1;

            [ForbidGUICalls]
            public void RaiseError(string message, params object[] args)
            {
                var text = string.Format(message, args);
                log.Warn(text);
                // The catalog's troubles are only logged
                if (dialog.state == Enabling)
                {
                    dialog.tell(text);
                }
            }

            [ForbidGUICalls]
            public void RaiseMessage(string message, params object[] args)
            {
                var text = string.Format(message, args);
                log.Info(text);
                if (text == CKAN.Properties.Resources.XboxTwoWorldSets)
                {
                    dialog.tell(text);
                }
            }

            public void RaiseProgress(string message, int percent) { }

            public void RaiseProgress(ByteRateCounter rateCounter) { }

            private readonly ModInPlaceDialog dialog;
        }

        // Set in tests, which have nobody to press a button
        internal Func<string, string, string, bool> ask;
        internal Action<string>                     tell;
        internal Action?                            prepared;

        private const int TextWidth = 520;

        private const int Idle        = 0;
        private const int Cancellable = 1;
        private const int Cancelled   = 2;
        private const int Enabling    = 3;
        private const int Done        = 4;
        private int state = Idle;
        private bool closed;

        private readonly GameSource                   source;
        private readonly Func<IUser?, InPlaceModding> newModding;
        private readonly string?                      userAgent;
        private readonly CancellationTokenSource      cancel = new CancellationTokenSource();
        private readonly FlowLayoutPanel              texts;
        private readonly Label                        statusLabel;
        private readonly LabeledProgressBar           progressBar;
        private readonly Button                       addButton;
        private readonly Button                       cancelButton;

        private static readonly ILog log = LogManager.GetLogger(typeof(ModInPlaceDialog));
    }
}
