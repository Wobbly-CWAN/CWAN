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
        private Label WhatsNewLabel = null!;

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
            // A new row between the description and the pictures
            ModInfoTable.RowCount = 7;
            ModInfoTable.RowStyles.Insert(4, new RowStyle(SizeType.Absolute, 0));
            ModInfoTable.SetRow(ModInfoTabControl, 6);
            ModInfoTable.SetRow(ScreenshotStrip, 5);
            ModInfoTable.Controls.Add(WhatsNewLabel, 0, 4);
            ModInfoTable.ResumeLayout();
        }

        /// <summary>The row's text; "" takes the row away. Only the details page shows it.</summary>
        internal void SetWhatsNewText(string text)
        {
            if (!wide)
            {
                text = "";
            }
            if (WhatsNewLabel.Text == text)
            {
                return;
            }
            ModInfoTable.SuspendLayout();
            WhatsNewLabel.Text = text;
            ModInfoTable.RowStyles[ModInfoTable.GetRow(WhatsNewLabel)]
                = text.Length > 0 ? new RowStyle(SizeType.AutoSize)
                                  : new RowStyle(SizeType.Absolute, 0);
            ModInfoTable.ResumeLayout();
            FitDescription();
        }

        private void UpdateWhatsNew(GUIMod? gmod)
            => SetWhatsNewText(WhatsNew.For(gmod, media));

        // Height of the row as laid out; 0 without text and on the side panel
        private int NewsHeight
            => WhatsNewLabel == null || WhatsNewLabel.Text.Length == 0
                   ? 0
                   : ModInfoTable.GetRowHeights()[ModInfoTable.GetRow(WhatsNewLabel)];
    }
}
