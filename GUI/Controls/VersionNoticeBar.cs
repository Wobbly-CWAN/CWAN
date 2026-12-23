using System;
using System.Drawing;
using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: a strip with a sentence and two buttons, for news about CWAN itself
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public sealed class VersionNoticeBar : Panel
    {
        public VersionNoticeBar()
        {
            Dock     = DockStyle.Top;
            Padding  = new Padding(8, 6, 8, 6);
            Visible  = false;
            // Behind everything else in the tab order, so it doesn't take the focus
            TabIndex = 100;

            label = new Label()
            {
                AutoSize    = false,
                Dock        = DockStyle.Fill,
                TextAlign   = ContentAlignment.MiddleLeft,
                UseMnemonic = false,
            };
            mainButton  = NewButton(() => onMain?.Invoke());
            otherButton = NewButton(() => onOther?.Invoke());
            buttons = new FlowLayoutPanel()
            {
                Dock         = DockStyle.Right,
                WrapContents = false,
            };
            buttons.Controls.Add(mainButton);
            buttons.Controls.Add(otherButton);

            // The last one added is docked first
            Controls.Add(label);
            Controls.Add(buttons);
        }

        /// <summary>
        /// Whether there's a notice up. Visible is also false while the window is hidden.
        /// </summary>
        public bool Showing { get; private set; }

        public void Show(string text,
                         string mainButton,  Action onMain,
                         string otherButton, Action onOther,
                         bool   serious)
        {
            label.Text            = text;
            this.mainButton.Text  = mainButton;
            this.onMain           = onMain;
            this.otherButton.Text = otherButton;
            this.onOther          = onOther;
            BackColor = serious ? Color.FromArgb(255, 214, 214) : SystemColors.Info;
            ForeColor = serious ? Color.Black                   : SystemColors.InfoText;
            Showing   = true;
            Visible   = true;
            FitHeight();
        }

        public void Dismiss()
        {
            Showing = false;
            Visible = false;
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            FitHeight();
        }

        // By hand, because Mono keeps a stale height for auto-sized labels
        private void FitHeight()
        {
            // OnResize can be called before the constructor is done
            if (label == null || buttons == null)
            {
                return;
            }
            var buttonsSize = buttons.PreferredSize;
            buttons.Width = buttonsSize.Width;
            var labelWidth = Math.Max(1, ClientSize.Width - Padding.Horizontal - buttonsSize.Width);
            var textHeight = TextRenderer.MeasureText(label.Text, label.Font,
                                                      new Size(labelWidth, 0),
                                                      TextFormatFlags.WordBreak
                                                      | TextFormatFlags.NoPrefix)
                                         .Height;
            var height = Math.Max(textHeight, buttonsSize.Height) + Padding.Vertical;
            if (Height != height)
            {
                Height = height;
                // Mono ignores a height change made while the parent is laying out,
                // which leaves a gap under the strip, so ask again afterwards
                if (IsHandleCreated)
                {
                    BeginInvoke(new MethodInvoker(() => Parent?.PerformLayout()));
                }
            }
        }

        private static Button NewButton(Action onClick)
        {
            var button = new Button()
            {
                AutoSize  = true,
                FlatStyle = FlatStyle.Flat,
            };
            button.Click += (sender, e) => onClick();
            return button;
        }

        private readonly Label           label;
        private readonly FlowLayoutPanel buttons;
        private readonly Button          mainButton;
        private readonly Button          otherButton;
        private Action?                  onMain;
        private Action?                  onOther;
    }
}
