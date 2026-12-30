using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: WinForms doesn't scale the grid's columns
    /// </summary>
    public partial class ManageMods
    {
        /// <summary>
        /// Set the column widths for a display scale. Always from the designer's widths,
        /// so calling it twice does no harm.
        /// </summary>
        internal void ApplyColumnScale(float factor)
        {
            foreach (var (column, (width, minimum)) in designWidths.Select(kvp => (kvp.Key, kvp.Value)))
            {
                var newWidth   = (int)Math.Round(width   * factor);
                var newMinimum = (int)Math.Round(minimum * factor);
                if (column is DataGridViewCheckBoxColumn)
                {
                    // Room for the header's text, within reason
                    newWidth = Math.Max(newWidth,
                                        Math.Min(HeaderWidth(column, factor),
                                                 (int)Math.Round(80 * factor)));
                }
                if (column == UpdateCol)
                {
                    // The whole button, however wide its text
                    newWidth = Math.Max(newWidth, UpdateButtonWidth(factor));
                }
                if (column == DetailsCol)
                {
                    newWidth = Math.Max(newWidth, DetailsButtonWidth(factor));
                }
                newWidth = Math.Max(newWidth, newMinimum);
                // A width under the minimum is raised to it
                if (newWidth >= column.Width)
                {
                    column.Width        = newWidth;
                    column.MinimumWidth = newMinimum;
                }
                else
                {
                    column.MinimumWidth = newMinimum;
                    column.Width        = newWidth;
                }
            }
            // Its width follows the font already, but a narrow one would wrap or cut its header
            if (IconColumn != null)
            {
                IconColumn.Width = Math.Max(IconSize + 8,
                                            TextRenderer.MeasureText(
                                                IconColumn.HeaderText,
                                                ModGrid.ColumnHeadersDefaultCellStyle.Font ?? ModGrid.Font).Width
                                            + (int)Math.Round(12 * factor));
            }
        }

        private int HeaderWidth(DataGridViewColumn column, float factor)
            => TextRenderer.MeasureText(column.HeaderText,
                                        ModGrid.ColumnHeadersDefaultCellStyle.Font ?? ModGrid.Font)
                           .Width
               + ModGrid.ColumnHeadersDefaultCellStyle.Padding.Horizontal
               + (int)Math.Round(8 * factor);

        private int UpdateButtonWidth(float factor)
            => Math.Max(TextRenderer.MeasureText(Properties.Resources.ManageModsUpdateButton,
                                                 ModGrid.Font).Width,
                        TextRenderer.MeasureText(Properties.Resources.ManageModsUpdateQueued,
                                                 ModGrid.Font).Width)
               + (int)Math.Round(20 * factor);

        private void RememberColumnWidths()
        {
            // The icon column isn't here yet, its width already follows the font
            designWidths = ModGrid.Columns.Cast<DataGridViewColumn>()
                                          .ToDictionary(c => c,
                                                        c => (c.Width, c.MinimumWidth));
        }

        private void ScaleColumnsForDisplay()
        {
            ApplyColumnScale(Util.ScaleOf(this) * Util.TextScaleFactor);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ScaleColumnsForDisplay();
            ScaleBars();
        }

        #if NET5_0_OR_GREATER
        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            ScaleColumnsForDisplay();
            ScaleBars();
        }
        #endif

        private Dictionary<DataGridViewColumn, (int Width, int Minimum)> designWidths
            = new Dictionary<DataGridViewColumn, (int Width, int Minimum)>();
    }
}
