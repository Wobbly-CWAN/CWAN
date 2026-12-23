using System;
using System.Drawing;
using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: what to do when no Wobbly Life was found
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public sealed class GameNotFoundPanel : FlowLayoutPanel
    {
        public GameNotFoundPanel(int width, Action lookAgain, Action browse)
        {
            FlowDirection = FlowDirection.TopDown;
            WrapContents  = false;
            AutoScroll    = true;
            Padding       = new Padding(16);
            BorderStyle   = BorderStyle.FixedSingle;
            BackColor     = SystemColors.Window;
            ForeColor     = SystemColors.WindowText;

            Controls.Add(Paragraph(Properties.Resources.GameNotFoundTitle, width, FontStyle.Bold));
            Controls.Add(Paragraph(Properties.Resources.GameNotFoundInstall, width));
            Controls.Add(Paragraph(Properties.Resources.GameNotFoundOther, width));

            Controls.Add(PanelButton(Properties.Resources.ManageGameInstancesLookAgain, lookAgain));
            Controls.Add(PanelButton(Properties.Resources.GameNotFoundBrowse, browse));
        }

        private static Button PanelButton(string text, Action click)
        {
            var button = new Button()
            {
                AutoSize  = true,
                FlatStyle = FlatStyle.Flat,
                Text      = text,
            };
            button.Click += (sender, e) => click();
            return button;
        }

        // Set the text once: Mono keeps the old height when an auto-sized label changes
        private static Label Paragraph(string text, int width, FontStyle style = FontStyle.Regular)
            => new Label()
            {
                AutoSize    = true,
                MaximumSize = new Size(width - 48, 0),
                Margin      = new Padding(3, 0, 3, 10),
                Font        = new Font(SystemFonts.DefaultFont, style),
                Text        = text,
            };
    }
}
