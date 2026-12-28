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
    /// CWAN fork: WinForms scales neither the grid's columns nor what fits on the toolbar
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
        }

        #if NET5_0_OR_GREATER
        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            ScaleColumnsForDisplay();
            // The buttons' sizes changed too, so try them with their texts again
            compactBelow = 0;
            SetCompactToolbar(false);
            Toolbar.PerformLayout();
        }
        #endif

        /// <summary>
        /// Show Update all and Apply as pictures only if their texts don't fit
        /// </summary>
        private void FitToolbar()
        {
            if (fittingToolbar)
            {
                return;
            }
            fittingToolbar = true;
            try
            {
                if (compactBelow > 0 && Toolbar.Width > compactBelow)
                {
                    SetCompactToolbar(false);
                    Toolbar.PerformLayout();
                    compactBelow = 0;
                }
                if (compactBelow == 0 && Toolbar.Width > 0
                    && (UpdateAllToolButton.Placement != ToolStripItemPlacement.Main
                        || ApplyToolButton.Placement  != ToolStripItemPlacement.Main)
                    && UpdateAllToolButton.Available && ApplyToolButton.Available
                    && Toolbar.IsHandleCreated)
                {
                    compactBelow = Toolbar.Width;
                    SetCompactToolbar(true);
                    Toolbar.PerformLayout();
                }
            }
            finally
            {
                fittingToolbar = false;
            }
        }

        private void SetCompactToolbar(bool compact)
        {
            foreach (var button in new ToolStripItem[] { UpdateAllToolButton, ApplyToolButton })
            {
                button.DisplayStyle = compact ? ToolStripItemDisplayStyle.Image
                                              : ToolStripItemDisplayStyle.ImageAndText;
                button.ToolTipText  = compact ? button.Text : null;
            }
        }

        private Dictionary<DataGridViewColumn, (int Width, int Minimum)> designWidths
            = new Dictionary<DataGridViewColumn, (int Width, int Minimum)>();
        private bool fittingToolbar;
        private int  compactBelow;
    }
}
