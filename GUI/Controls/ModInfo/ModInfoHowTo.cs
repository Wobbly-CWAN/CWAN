using System.Drawing;
using System.Windows.Forms;

namespace CKAN.GUI
{
    public partial class ModInfo
    {
        /// <summary>
        /// CWAN fork: the details page shows "How to use it" above the description.
        /// Called after the other rows are added, as it goes in between them.
        /// </summary>
        private void InitHowTo()
        {
            HowTo = new HowToList()
            {
                Name      = "HowTo",
                Anchor    = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                ForeColor = SystemColors.ControlText,
                Visible   = false,
            };
            ModInfoTable.SuspendLayout();
            var row = ModInfoTable.GetRow(MetadataModuleDescriptionTextBox);
            ModInfoTable.RowCount += 1;
            for (var i = ModInfoTable.Controls.Count - 1; i >= 0; --i)
            {
                var c = ModInfoTable.Controls[i];
                if (ModInfoTable.GetRow(c) >= row)
                {
                    ModInfoTable.SetRow(c, ModInfoTable.GetRow(c) + 1);
                }
            }
            ModInfoTable.RowStyles.Insert(row, new RowStyle(SizeType.AutoSize));
            ModInfoTable.Controls.Add(HowTo, 0, row);
            ModInfoTable.ResumeLayout();
        }

        private void UpdateHowTo(GUIMod? gm)
        {
            HowTo.Font = MetadataModuleDescriptionTextBox.Font;
            HowTo.Show(Properties.Resources.ModDetailsHowTo,
                       wide ? gm?.Module.howto : null);
            if (wide)
            {
                FitReadingWidth();
                FitDescription();
            }
        }

        private HowToList HowTo = null!;
    }
}
