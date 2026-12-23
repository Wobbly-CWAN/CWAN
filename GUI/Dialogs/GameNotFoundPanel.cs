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
        public GameNotFoundPanel(int width, Action browse)
        {
            FlowDirection = FlowDirection.TopDown;
            WrapContents  = false;
            AutoScroll    = true;
            Padding       = new Padding(16);
            BorderStyle   = BorderStyle.FixedSingle;
            BackColor     = SystemColors.Window;
            ForeColor     = SystemColors.WindowText;

            Controls.Add(Paragraph(Properties.Resources.GameNotFoundTitle, width, FontStyle.Bold));
            Controls.Add(Paragraph(Properties.Resources.GameNotFoundSteam, width));
            Controls.Add(Paragraph(Properties.Resources.GameNotFoundOther, width));
            Controls.Add(Paragraph(Properties.Resources.GameNotFoundXbox,  width));

            var button = new Button()
            {
                AutoSize  = true,
                FlatStyle = FlatStyle.Flat,
                Text      = Properties.Resources.GameNotFoundBrowse,
            };
            button.Click += (sender, e) => browse();
            Controls.Add(button);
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
