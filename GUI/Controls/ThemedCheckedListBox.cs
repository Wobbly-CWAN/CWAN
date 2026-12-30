using System;
using System.Drawing;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: a CheckedListBox whose check boxes are dark on a dark window
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public class ThemedCheckedListBox : CheckedListBox
    {
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (!(DarkTheme.Active || DarkTheme.MonoWalk) || e.Index < 0)
            {
                base.OnDrawItem(e);
                return;
            }
            var selected = (e.State & DrawItemState.Selected) != 0;
            using (var brush = new SolidBrush(selected ? SystemColors.Highlight : BackColor))
            {
                e.Graphics.FillRectangle(brush, e.Bounds);
            }
            var side = Math.Min(e.Bounds.Height - 2, 13 * Util.DpiOf(this) / 96);
            var box = new Rectangle(e.Bounds.X + 1, e.Bounds.Y + (e.Bounds.Height - side) / 2,
                                    side, side);
            var state = GetItemCheckState(e.Index);
            e.Graphics.FillRectangle(SystemBrushes.Window, box);
            using (var pen = new Pen(DarkTheme.Mix(SystemColors.WindowText, SystemColors.Window)))
            {
                e.Graphics.DrawRectangle(pen, box.X, box.Y, box.Width - 1, box.Height - 1);
            }
            if (state == CheckState.Checked)
            {
                DarkTheme.DrawTick(e.Graphics, box, SystemColors.WindowText);
            }
            else if (state == CheckState.Indeterminate)
            {
                using (var brush = new SolidBrush(DarkTheme.Mix(SystemColors.WindowText, SystemColors.Window)))
                {
                    e.Graphics.FillRectangle(brush, Rectangle.Inflate(box, -3, -3));
                }
            }
            var text = new Rectangle(box.Right + 3, e.Bounds.Y,
                                     e.Bounds.Right - box.Right - 3, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), e.Font, text,
                                  selected ? SystemColors.HighlightText : ForeColor,
                                  TextFormatFlags.Left
                                  | TextFormatFlags.VerticalCenter
                                  | TextFormatFlags.NoPrefix);
            e.DrawFocusRectangle();
        }
    }
}
