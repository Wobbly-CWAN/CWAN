using System;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: how the list opens a mod's details page
    /// </summary>
    public partial class ManageMods
    {
        public const string DetailsColumnName = "DetailsCol";

        /// <summary>The player wants to see this mod's details</summary>
        public event Action<GUIMod>? OpenDetails;

        /// <summary>Whether the history arrows have somewhere to go, back and forward</summary>
        public event Action<bool, bool>? NavChanged;

        private void InitDetailsColumn()
        {
            DetailsCol = new DataGridViewColumn(new DetailsButtonCell())
            {
                Name         = DetailsColumnName,
                HeaderText   = "",
                Resizable    = DataGridViewTriState.False,
                SortMode     = DataGridViewColumnSortMode.NotSortable,
                ReadOnly     = true,
                ValueType    = typeof(string),
                // The minimum first, the width can't be under it
                MinimumWidth = 2,
                Width        = 2,
            };
            // Right after the name. Mono's grid ignores DisplayIndex, so the column itself goes there,
            // and ModList.MakeRow puts the cell at the same place.
            ModGrid.Columns.Insert(ModName.Index + 1, DetailsCol);
            // Its width comes from its text alone
            designWidths[DetailsCol] = (2, 2);
            ModGrid.CellMouseClick += ModGrid_DetailsClick;

            var details = new ToolStripMenuItem(Properties.Resources.ManageModsDetailsButton, null,
                                                (sender, e) => OpenDetailsOf(SelectedModule))
            {
                Name = "detailsToolStripMenuItem",
            };
            ModListContextMenuStrip.Items.Insert(0, details);
            ModListContextMenuStrip.Items.Insert(1, new ToolStripSeparator());
        }

        private int DetailsButtonWidth(float factor)
            => TextRenderer.MeasureText(Properties.Resources.ManageModsDetailsButton,
                                        ModGrid.Font).Width
               + (int)Math.Round(20 * factor);

        private void ModGrid_DetailsClick(object? sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left
                && e.RowIndex >= 0 && e.RowIndex < ModGrid.Rows.Count
                && e.ColumnIndex == DetailsCol.Index)
            {
                OpenDetailsOf(ModGrid.Rows[e.RowIndex].Tag as GUIMod);
            }
        }

        private void OpenDetailsOf(GUIMod? mod)
        {
            if (mod != null)
            {
                OpenDetails?.Invoke(mod);
            }
        }

        private DataGridViewColumn DetailsCol = null!;
    }
}
