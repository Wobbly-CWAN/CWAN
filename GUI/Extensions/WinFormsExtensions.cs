using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [ExcludeFromCodeCoverage]
    public static class WinFormsExtensions
    {
        /// <summary>
        /// GetControlFromPosition returns null if Control.Visible == false.
        /// This doesn't.
        /// </summary>
        /// <param name="panel">The table to inspect</param>
        /// <param name="column">The column of the control to retrieve</param>
        /// <param name="row">the row of the control to retrieve</param>
        /// <returns>The control at the given cell of the table</returns>
        public static Control? GetControlFromPositionEvenIfInvisible(this TableLayoutPanel panel,
                                                                     int                   column,
                                                                     int                   row)
            => panel.Controls.OfType<Control>()
                             .FirstOrDefault(ctl => panel.GetPositionFromControl(ctl)
                                                    is TableLayoutPanelCellPosition pos
                                                    && pos.Column == column
                                                    && pos.Row    == row);

        #region Icon sizing

        public static int ScaledWidth(this Graphics g, int w)
            => w * (int)g.DpiX / 96;

        public static int ScaledHeight(this Graphics g, int h)
            => h * (int)g.DpiY / 96;

        public static Size ScaledSize(this Graphics g, int w, int h)
            => new Size(g.ScaledWidth(w), g.ScaledHeight(h));

        public static Size ScaledSize(this Graphics g, Size size)
            => g.ScaledSize(size.Width, size.Height);

        #endregion

        /// <summary>
        /// CWAN fork: Mono draws fonts sized in points at the screen's DPI by itself, so
        /// multiplying by the DPI here would scale the text twice. It only needs a whole
        /// number of pixels: in between, Mono measures text shorter than it draws it.
        /// A libgdiplus that draws through pango gets there through MonoTextDpi.
        /// </summary>
        public static Font Scale(this Font f, int dpi)
            => new Font(f.FontFamily,
                        (float)(Math.Round(f.SizeInPoints * dpi / 72) * 72 / dpi),
                        f.Style);

        /// <summary>
        /// CWAN fork: link colours that can be read on the back colour, in dark mode too,
        /// now and whenever the back colour changes
        /// </summary>
        public static void KeepLinkReadable(this LinkLabel link)
        {
            void Colour()
            {
                link.LinkColor = link.BackColor.LinkColorForBackColor();
                // The default purple and pressed red can't be read on a dark back colour
                if (!link.BackColor.IsLight())
                {
                    link.VisitedLinkColor = link.ActiveLinkColor = link.LinkColor;
                }
            }
            Colour();
            link.BackColorChanged += (s, e) => Colour();
        }

        public static void ScaleFonts(this Control control)
            => control.ScaleFonts(() => (int)control.CreateGraphics().DpiX);

        /// <summary>
        /// CWAN fork: ScaleFonts for a control that is built in code and isn't in a window yet.
        /// CreateGraphics would make its window at once, outside its parent, and Mono only
        /// moves it into the parent later if the control is visible at that moment.
        /// A hidden one stays outside for good and is never drawn.
        /// </summary>
        public static void ScaleFontsNoHandle(this Control control)
            => control.ScaleFonts(() =>
               {
                   using (var g = Graphics.FromHwnd(IntPtr.Zero))
                   {
                       return (int)g.DpiX;
                   }
               });

        private static void ScaleFonts(this Control control, Func<int> monoDpi)
        {
            if (Platform.IsMono
                && monoDpi() is int dpi
                && dpi != 96)
            {
                control.Font = control.Font.Scale(dpi);
                if (control is DataGridView grid)
                {
                    grid.DefaultCellStyle.Font = grid.DefaultCellStyle.Font?.Scale(dpi);
                    grid.ColumnHeadersDefaultCellStyle.Font = grid.ColumnHeadersDefaultCellStyle.Font?.Scale(dpi);
                }
                if (control is ToolStrip strip)
                {
                    strip.ScaleToolTipFonts();
                }
            }
            else if (Util.TextScaleFactor is not 1f and var factor)
            {
                if (control is Form)
                {
                    control.SuspendLayout();
                    control.Scale(new SizeF(factor, factor));
                    control.ResumeLayout(true);
                }
                if (control is ToolStrip or ProgressBar or Label or TreeView)
                {
                    control.Font = new Font(control.Font.FontFamily,
                                            control.Font.Size * factor);
                }
            }
        }

        public static void ScaleFonts(this ToolStripItem item)
        {
            if (Platform.IsMono
                && (int)Graphics.FromImage(new Bitmap(1, 1)).DpiX is int dpi
                && dpi != 96)
            {
                item.Font = item.Font.Scale(dpi);
            }
            else if (Util.TextScaleFactor is not 1f and var factor)
            {
                item.Font = new Font(item.Font.FontFamily,
                                     item.Font.Size * factor);
            }
        }

        public static void ScaleFonts(this ToolTip tip)
        {
            if (Platform.IsMono
                && tip.GetType().GetField("tooltip_window",
                                          BindingFlags.Instance | BindingFlags.NonPublic)
                                ?.GetValue(tip)
                   is Control control)
            {
                control.ScaleFonts();
            }
        }

        public static void ScaleToolTipFonts(this ToolStrip strip)
        {
            if (Platform.IsMono
                && typeof(ToolStrip).GetProperty("ToolTipWindow",
                                                 BindingFlags.NonPublic | BindingFlags.Instance)
                                    ?.GetValue(strip)
                   is ToolTip tooltip)
            {
                tooltip.ScaleFonts();
                foreach (var item in strip.Items.OfType<ToolStripMenuItem>())
                {
                    item.DropDown.ScaleToolTipFonts();
                }
            }
        }

        public static Bitmap Inverted(this Bitmap bitmap)
        {
            using (var attr = new ImageAttributes())
            {
                attr.SetColorMatrix(new ColorMatrix(new float[][]
                                    {
                                        new float[] { -1,  0,  0, 0, 0 },
                                        new float[] {  0, -1,  0, 0, 0 },
                                        new float[] {  0,  0, -1, 0, 0 },
                                        new float[] {  0,  0,  0, 1, 0 },
                                        new float[] {  1,  1,  1, 0, 1 },
                                    }));
                var dest = new Bitmap(bitmap.Width, bitmap.Height);
                using (var g = Graphics.FromImage(dest))
                {
                    g.DrawImage(bitmap,
                                new Rectangle(0, 0, bitmap.Width, bitmap.Height),
                                0, 0, bitmap.Width, bitmap.Height,
                                GraphicsUnit.Pixel,
                                attr);
                }
                return dest;
            }
        }

        public static IEnumerable<string> WordWrap(this Graphics g,
                                                   string        orig,
                                                   float         maxPixelWidth,
                                                   Font?         font = null,
                                                   string        delim = " ")
        {
            font ??= SystemFonts.DefaultFont;
            var delims = new string[] { delim };
            var delimWidth = g.MeasureString(delim, font).Width;
            foreach (var line in orig.Split(new string[] {"\r\n", "\n"}, StringSplitOptions.None))
            {
                var piece      = "";
                var pieceWidth = 0f;
                foreach (var word in line.Split(delims, StringSplitOptions.None))
                {
                    var wordWidth = g.MeasureString(word, font).Width;
                    if (pieceWidth + (pieceWidth > 0 ? delimWidth : 0) + g.MeasureString(word, font).Width < maxPixelWidth)
                    {
                        piece      += (pieceWidth > 0 ? delim      : "") + word;
                        pieceWidth += (pieceWidth > 0 ? delimWidth :  0) + wordWidth;
                    }
                    else
                    {
                        yield return piece;
                        piece      = word;
                        pieceWidth = wordWidth;
                    }
                }
                if (piece is { Length: > 0 })
                {
                    yield return piece;
                }
            }
        }

        public static void SelectRows(this DataGridView grid, int start, int end)
        {
            for (int row = start; row <= end; ++row)
            {
                grid.Rows[row].Selected = true;
            }
        }

        public static void SelectRows(this DataGridView grid, IEnumerable<DataGridViewRow> rows)
        {
            foreach (var r in rows.Where(r => r.DataGridView == grid))
            {
                r.Selected = true;
            }
        }
    }
}
