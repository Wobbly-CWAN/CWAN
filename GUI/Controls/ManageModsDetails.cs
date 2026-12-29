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

        /// <summary>What the details page may offer for this mod: what its row offers</summary>
        internal DetailsActions DetailsActionsFor(GUIMod mod, QueueRow? queued)
        {
            var row = RowOf(mod.Identifier);
            var gm  = row?.Tag as GUIMod ?? mod;
            return DetailsActions.For(gm.IsInstalled,
                                      row?.Cells[Installed.Index] is DataGridViewCheckBoxCell,
                                      row?.Cells[UpdateCol.Index] is UpdateButtonCell,
                                      gm.LatestVersion, queued);
        }

        /// <summary>Tick or untick the mod's Installed box, as a click in the list does</summary>
        internal void SetInstalledBox(GUIMod mod, bool value) => SetBox(mod, Installed, value);

        /// <summary>Press the mod's Update button, as a click in the list does</summary>
        internal void SetUpdateBox(GUIMod mod, bool value)    => SetBox(mod, UpdateCol, value);

        private void SetBox(GUIMod mod, DataGridViewColumn column, bool value)
        {
            if (RowOf(mod.Identifier) is DataGridViewRow row
                && row.Cells[column.Index] is DataGridViewCheckBoxCell cell
                && (cell.Value is true) != value)
            {
                cell.Value = value;
                if (row.DataGridView == null)
                {
                    // Filtered out of the list: no event, so do what the event does
                    CellValueChanged(row, column.Index);
                }
                else
                {
                    ModGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                }
            }
        }

        private DataGridViewRow? RowOf(string identifier)
            => MainModList != null
               && MainModList.full_list_of_mod_rows.TryGetValue(identifier, out DataGridViewRow? row)
                   ? row : null;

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
