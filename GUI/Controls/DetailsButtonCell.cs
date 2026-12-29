using System.Drawing;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the button in each row that opens the mod's details, in the row's colours
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    internal class DetailsButtonCell : DataGridViewTextBoxCell
    {
        protected override void Paint(Graphics                        graphics,
                                      Rectangle                       clipBounds,
                                      Rectangle                       cellBounds,
                                      int                             rowIndex,
                                      DataGridViewElementStates       elementState,
                                      object?                         value,
                                      object?                         formattedValue,
                                      string?                         errorText,
                                      DataGridViewCellStyle           cellStyle,
                                      DataGridViewAdvancedBorderStyle advancedBorderStyle,
                                      DataGridViewPaintParts          paintParts)
        {
            base.Paint(graphics, clipBounds, cellBounds, rowIndex, elementState,
                       value, formattedValue, errorText, cellStyle, advancedBorderStyle,
                       DataGridViewPaintParts.Background
                       | DataGridViewPaintParts.SelectionBackground
                       | DataGridViewPaintParts.Border);

            var button = Rectangle.Inflate(cellBounds, -margin, -margin);
            if (button.Width <= 0 || button.Height <= 0)
            {
                return;
            }
            // Mono doesn't say in elementState that the row is selected
            var selected = (elementState & DataGridViewElementStates.Selected) != 0
                           || (DataGridView?.Rows.GetRowState(rowIndex) & DataGridViewElementStates.Selected) > 0;
            using (var brush = new SolidBrush(selected ? cellStyle.SelectionBackColor
                                                       : cellStyle.BackColor))
            {
                graphics.FillRectangle(brush, button);
            }
            using (var pen = new Pen(SystemColors.ControlDark))
            {
                graphics.DrawRectangle(pen, button.X, button.Y, button.Width - 1, button.Height - 1);
            }
            TextRenderer.DrawText(graphics, Properties.Resources.ManageModsDetailsButton,
                                  cellStyle.Font, button,
                                  selected ? cellStyle.SelectionForeColor : cellStyle.ForeColor,
                                  TextFormatFlags.SingleLine
                                  | TextFormatFlags.HorizontalCenter
                                  | TextFormatFlags.VerticalCenter
                                  | TextFormatFlags.EndEllipsis
                                  | TextFormatFlags.NoPrefix);
            if (DataGridView is { Focused: true } grid && grid.CurrentCell == this)
            {
                ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(button, -2, -2));
            }
        }

        private const int margin = 2;
    }
}
