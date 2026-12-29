using System;
using System.Drawing;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: what a waiting update brings, on the details page
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class ModInfo
    {
        private Label  WhatsNewLabel = null!;
        private Button WhatsNewMore  = null!;
        /// <summary>Whether this mod's "Show all changes" was pressed</summary>
        private bool   whatsNewAll;
        // Kept apart from WhatsNewMore.Visible, which reads false under a hidden page
        private bool   whatsNewCut;
        // Keeps the page still while the button's press moves the focus
        private bool   holdScroll;

        private void InitWhatsNew()
        {
            ModInfoTable.SuspendLayout();
            // Always visible; without text it sits in a row of height 0
            WhatsNewLabel = new Label()
            {
                Name        = "WhatsNewLabel",
                AutoSize    = true,
                Dock        = DockStyle.Fill,
                UseMnemonic = false,
                ForeColor   = SystemColors.ControlText,
                Margin      = MetadataModuleAbstractLabel.Margin,
                Text        = "",
                TabStop     = false,
            };
            WhatsNewLabel.ScaleFontsNoHandle();
            WhatsNewMore = new Button()
            {
                Name                    = "WhatsNewMore",
                AutoSize                = false,
                Anchor                  = AnchorStyles.Top | AnchorStyles.Left,
                Margin                  = new Padding(MetadataModuleAbstractLabel.Margin.Left, 4, 0, 8),
                Text                    = Properties.Resources.ModInfoWhatsNewAll,
                UseVisualStyleBackColor = true,
                Visible                 = false,
            };
            WhatsNewMore.Click += WhatsNewMore_Click;
            QueuePanel.StylePlainButton(WhatsNewMore);
            WhatsNewMore.ScaleFontsNoHandle();
            // Two new rows between the description and the pictures
            ModInfoTable.RowCount = 8;
            ModInfoTable.RowStyles.Insert(4, new RowStyle(SizeType.Absolute, 0));
            ModInfoTable.RowStyles.Insert(5, new RowStyle(SizeType.Absolute, 0));
            ModInfoTable.SetRow(ModInfoTabControl, 7);
            ModInfoTable.SetRow(ScreenshotStrip, 6);
            // Tab reaches the button before the pictures and the tabs
            WhatsNewMore.TabIndex = ScreenshotStrip.TabIndex;
            ++ScreenshotStrip.TabIndex;
            ++ModInfoTabControl.TabIndex;
            ModInfoTable.Controls.Add(WhatsNewLabel, 0, 4);
            ModInfoTable.Controls.Add(WhatsNewMore, 0, 5);
            ModInfoTable.ResumeLayout();
        }

        /// <summary>
        /// The row's text; "" takes the row away. Only the details page shows it.
        /// cut adds the button for the rest.
        /// </summary>
        internal void SetWhatsNewText(string text, bool cut = false)
        {
            if (!wide)
            {
                text = "";
                cut  = false;
            }
            if (WhatsNewLabel.Text == text && whatsNewCut == cut)
            {
                return;
            }
            ModInfoTable.SuspendLayout();
            WhatsNewLabel.Text = text;
            ModInfoTable.RowStyles[ModInfoTable.GetRow(WhatsNewLabel)]
                = text.Length > 0 ? new RowStyle(SizeType.AutoSize)
                                  : new RowStyle(SizeType.Absolute, 0);
            ModInfoTable.RowStyles[ModInfoTable.GetRow(WhatsNewMore)]
                = cut ? new RowStyle(SizeType.AutoSize)
                      : new RowStyle(SizeType.Absolute, 0);
            whatsNewCut          = cut;
            WhatsNewMore.Visible = cut;
            ModInfoTable.ResumeLayout();
            if (wide)
            {
                FitReadingWidth();
            }
            FitDescription();
        }

        private void UpdateWhatsNew(GUIMod? gmod)
        {
            var text = WhatsNew.For(gmod, media, whatsNewAll ? 0 : WhatsNew.ShortLines, out var cut);
            SetWhatsNewText(text, cut);
        }

        private void WhatsNewMore_Click(object? sender, EventArgs e)
        {
            whatsNewAll = true;
            var top = -AutoScrollPosition.Y;
            holdScroll = true;
            try
            {
                // Before the focused button is hidden, or WinForms moves the focus by itself.
                // The description is the stop before the button and is on screen with it.
                if (WhatsNewMore.ContainsFocus && MetadataModuleDescriptionTextBox.Focus())
                {
                    MetadataModuleDescriptionTextBox.Select(0, 0);
                }
                UpdateWhatsNew(selectedModule);
            }
            finally
            {
                holdScroll = false;
            }
            if (wide && -AutoScrollPosition.Y != top)
            {
                AutoScrollPosition = new Point(0, top);
            }
        }

        // The button's padding doesn't scale by itself
        private void FitWhatsNewButton(float s)
        {
            var margin = new Padding(MetadataModuleAbstractLabel.Margin.Left,
                                     (int)Math.Round(4 * s), 0, (int)Math.Round(8 * s));
            var size   = new Size(TextRenderer.MeasureText(WhatsNewMore.Text, WhatsNewMore.Font).Width
                                  + (int)Math.Round(14 * s),
                                  WhatsNewMore.Font.Height + (int)Math.Round(10 * s));
            if (WhatsNewMore.Margin != margin)
            {
                WhatsNewMore.Margin = margin;
            }
            if (WhatsNewMore.Size != size)
            {
                WhatsNewMore.Size = size;
            }
        }

        // Height of the two rows as laid out; 0 without text and on the side panel
        private int NewsHeight
        {
            get
            {
                if (WhatsNewLabel == null || WhatsNewLabel.Text.Length == 0)
                {
                    return 0;
                }
                var heights = ModInfoTable.GetRowHeights();
                return heights[ModInfoTable.GetRow(WhatsNewLabel)]
                       + heights[ModInfoTable.GetRow(WhatsNewMore)];
            }
        }
    }
}
