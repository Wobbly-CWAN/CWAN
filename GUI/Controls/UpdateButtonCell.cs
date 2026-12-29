using System;
using System.Drawing;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the Update column's check box, drawn as a button that says Update or Queued.
    /// Still a check box cell, so sorting, Space, Update all and undo work as before.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    internal class UpdateButtonCell : DataGridViewCheckBoxCell
    {
        /// <summary>
        /// Names of the mods that need this update, or null
        /// </summary>
        public string? ComesAlongFor { get; set; }

        internal enum Look { Update, Queued }

        internal Look CurrentLook => Value is true || ComesAlongFor != null ? Look.Queued
                                                                            : Look.Update;

        internal string ButtonText => CurrentLook == Look.Queued
                                          ? Properties.Resources.ManageModsUpdateQueued
                                          : Properties.Resources.ManageModsUpdateButton;

        /// <summary>
        /// Nearly the whole cell, so a click anywhere on the button counts
        /// </summary>
        protected override Rectangle GetContentBounds(Graphics              graphics,
                                                      DataGridViewCellStyle cellStyle,
                                                      int                   rowIndex)
        {
            if (DataGridView == null || rowIndex < 0)
            {
                return Rectangle.Empty;
            }
            var size = GetSize(rowIndex);
            return new Rectangle(margin, margin,
                                 Math.Max(0, size.Width  - (2 * margin)),
                                 Math.Max(0, size.Height - (2 * margin)));
        }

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

            var queued = CurrentLook == Look.Queued;
            var button = Rectangle.Inflate(cellBounds, -margin, -margin);
            if (button.Width <= 0 || button.Height <= 0)
            {
                return;
            }
            using (var brush = new SolidBrush(queued ? queuedBack : updateBack))
            {
                graphics.FillRectangle(brush, button);
            }
            using (var pen = new Pen(!queued       ? updateBorder
                                     : Util.DarkColors ? queuedDarkBorder
                                                     : queuedBack))
            {
                graphics.DrawRectangle(pen, button.X, button.Y, button.Width - 1, button.Height - 1);
            }
            TextRenderer.DrawText(graphics, ButtonText, cellStyle.Font, button,
                                  queued ? Color.White : Color.Black,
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

        protected override Size GetPreferredSize(Graphics              graphics,
                                                 DataGridViewCellStyle cellStyle,
                                                 int                   rowIndex,
                                                 Size                  constraintSize)
        {
            var scale = DataGridView is DataGridView grid
                            ? Util.ScaleOf(grid) * Util.TextScaleFactor
                            : 1;
            var font = cellStyle.Font ?? Control.DefaultFont;
            var text = TextRenderer.MeasureText(graphics, ButtonText, font);
            return new Size(text.Width            + (int)Math.Round(16 * scale),
                            font.Height           + (int)Math.Round(8  * scale));
        }

        // A double click queues once, it doesn't take it back
        protected override void OnContentDoubleClick(DataGridViewCellEventArgs e)
        {
        }

        public override object Clone()
        {
            var cell = (UpdateButtonCell)base.Clone();
            cell.ComesAlongFor = ComesAlongFor;
            return cell;
        }

        private const int margin = 2;

        internal static readonly Color updateBack       = Color.FromArgb(0xFF, 0xBF, 0x2F);
        internal static readonly Color updateBorder     = Color.FromArgb(0xC9, 0x8F, 0x00);
        internal static readonly Color queuedBack       = Color.FromArgb(0x14, 0x21, 0x3D);
        internal static readonly Color queuedDarkBorder = Color.FromArgb(0x8F, 0xB3, 0xE8);
    }
}
