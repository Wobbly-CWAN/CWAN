using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using log4net;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: darkens what stays light on a dark window
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    internal static class DarkTheme
    {
        /// <summary>
        /// CWAN fork: true when windows are dark and we must darken what the system leaves light.
        /// Only read it after Application.SetColorMode, so never in a static initialiser.
        /// </summary>
        internal static bool Active => active.Value;

        private static readonly Lazy<bool> active = new Lazy<bool>(
            #if NET10_0_OR_GREATER
            () => Platform.IsWindows && Util.DarkColors && !SystemInformation.HighContrast);
            #else
            () => false);
            #endif

        /// <summary>CWAN fork: the mod tiles' colours, built per paint so a theme change shows</summary>
        internal static TilePalette Tiles
            => TilePalette.From(SystemColors.Control, SystemColors.ControlText,
                                SystemInformation.HighContrast,
                                SystemColors.Window, SystemColors.WindowText,
                                SystemColors.Highlight, SystemColors.HighlightText);

        private static readonly ILog log = LogManager.GetLogger(typeof(DarkTheme));

        private static readonly ConditionalWeakTable<Control, object> seen =
            new ConditionalWeakTable<Control, object>();

        private static readonly ConditionalWeakTable<ToolTip, object> seenTips =
            new ConditionalWeakTable<ToolTip, object>();

        /// <summary>CWAN fork: darken every window that opens from now on, modal ones too</summary>
        internal static void Watch()
        {
            if (Active)
            {
                Application.Idle += (sender, e) =>
                {
                    foreach (var form in Application.OpenForms.Cast<Form>().ToArray())
                    {
                        Apply(form);
                    }
                };
            }
        }

        /// <summary>CWAN fork: darken a control, its children and the ones added later, once</summary>
        internal static void Apply(Control root)
        {
            if (!Active || seen.TryGetValue(root, out _))
            {
                return;
            }
            seen.Add(root, new object());
            StyleOne(root);
            foreach (Control child in root.Controls)
            {
                Apply(child);
            }
            root.ControlAdded += (sender, e) =>
            {
                if (e.Control != null)
                {
                    Apply(e.Control);
                }
            };
        }

        private static void StyleOne(Control c)
        {
            if (c is Button b && WantsFlat(b.FlatStyle, b.GetType() == typeof(Button)))
            {
                Flatten(b);
            }
            // A flat combo box is painted by .NET, frame and drop button too
            if (c is ComboBox combo && (combo.FlatStyle == FlatStyle.Standard
                                        || combo.FlatStyle == FlatStyle.System))
            {
                combo.FlatStyle = FlatStyle.Flat;
            }
            // A flat box is dark only on the system's own Control colour
            if (c is CheckBox { Appearance: Appearance.Normal }
                  or RadioButton { Appearance: Appearance.Normal })
            {
                var box = (ButtonBase)c;
                if (WantsFlatBox(box.FlatStyle))
                {
                    box.FlatStyle = FlatStyle.Flat;
                }
                if (box.FlatStyle == FlatStyle.Flat)
                {
                    if (NeedsSolidBack(box.BackColor, SolidBehind(box)))
                    {
                        box.BackColor = SystemColors.Control;
                    }
                    else if (box.BackColor.A == 255 && box.BackColor != SystemColors.Control)
                    {
                        log.DebugFormat("{0} stays light on {1}", box.Name, box.BackColor);
                    }
                }
            }
            if (c is DataGridView grid)
            {
                grid.EnableHeadersVisualStyles = false;
                foreach (DataGridViewColumn column in grid.Columns)
                {
                    FlattenCheckBoxes(column);
                }
                grid.ColumnAdded += (sender, e) => FlattenCheckBoxes(e.Column);
                grid.CellPainting += PaintCheckBoxCell;
                // A dialog is styled after its first paint, and a new handler repaints nothing
                grid.Invalidate();
            }
            var ours = typeof(DarkTheme).Assembly;
            for (var type = c.GetType(); type != null && type.Assembly == ours; type = type.BaseType)
            {
                foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.DeclaredOnly
                                                     | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (field.FieldType == typeof(ToolTip) && field.GetValue(c) is ToolTip tip)
                    {
                        Style(tip);
                    }
                }
            }
        }

        private static void FlattenCheckBoxes(DataGridViewColumn column)
        {
            if (column is DataGridViewCheckBoxColumn checkBoxes)
            {
                // A flat box is drawn in the cell's own colours
                checkBoxes.FlatStyle = FlatStyle.Flat;
            }
        }

        /// <summary>
        /// CWAN fork: a flat check box cell is filled with a very light version of the cell colour,
        /// so .NET paints the rest of the cell and we draw the box
        /// </summary>
        private static void PaintCheckBoxCell(object? sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.Handled
                || sender is not DataGridView grid
                || e.RowIndex < 0 || e.ColumnIndex < 0
                || e.Graphics == null
                || e.CellStyle == null)
            {
                return;
            }
            var cell = grid.Rows.SharedRow(e.RowIndex).Cells[e.ColumnIndex];
            if (!IsPlainCheckCell(cell.GetType()))
            {
                return;
            }
            var content = cell.GetContentBounds(e.RowIndex);
            if (content.Width <= 0 || content.Height <= 0)
            {
                return;
            }
            e.Paint(e.ClipBounds, e.PaintParts & ~DataGridViewPaintParts.ContentForeground);
            if ((e.PaintParts & DataGridViewPaintParts.ContentForeground) != 0)
            {
                var selected = (e.State & DataGridViewElementStates.Selected) != 0;
                var fore = selected ? e.CellStyle.SelectionForeColor : e.CellStyle.ForeColor;
                var back = selected ? e.CellStyle.SelectionBackColor : e.CellStyle.BackColor;
                // Where .NET puts its box, so the click target doesn't move
                var box = new Rectangle(e.CellBounds.X + content.X - 1,
                                        e.CellBounds.Y + content.Y - 1,
                                        content.Width + 1,
                                        content.Height + 1);
                using (var pen = new Pen(Mix(fore, back)))
                {
                    e.Graphics.DrawRectangle(pen, box.X, box.Y, box.Width - 1, box.Height - 1);
                }
                if (e.FormattedValue is true || e.FormattedValue is CheckState.Checked)
                {
                    DrawTick(e.Graphics, box, fore);
                }
                else if (e.FormattedValue is CheckState.Indeterminate)
                {
                    using (var brush = new SolidBrush(Mix(fore, back)))
                    {
                        e.Graphics.FillRectangle(brush, Rectangle.Inflate(box, -3, -3));
                    }
                }
            }
            e.Handled = true;
        }

        /// <summary>CWAN fork: subclasses of the check box cell paint themselves</summary>
        internal static bool IsPlainCheckCell(Type type)
            => type == typeof(DataGridViewCheckBoxCell);

        /// <summary>CWAN fork: 60% of a, 40% of b</summary>
        internal static Color Mix(Color a, Color b)
            => Color.FromArgb((a.R * 3 + b.R * 2) / 5,
                              (a.G * 3 + b.G * 2) / 5,
                              (a.B * 3 + b.B * 2) / 5);

        /// <summary>CWAN fork: a check mark inside box</summary>
        internal static void DrawTick(Graphics g, Rectangle box, Color color)
        {
            var mode = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(color, Math.Max(1.6f, box.Width / 7f))
                             {
                                 StartCap = LineCap.Round,
                                 EndCap   = LineCap.Round,
                                 LineJoin = LineJoin.Round,
                             })
            {
                g.DrawLines(pen, new PointF[]
                {
                    new PointF(box.X + 0.22f * box.Width, box.Y + 0.52f * box.Height),
                    new PointF(box.X + 0.42f * box.Width, box.Y + 0.72f * box.Height),
                    new PointF(box.X + 0.80f * box.Width, box.Y + 0.28f * box.Height),
                });
            }
            g.SmoothingMode = mode;
        }

        /// <summary>CWAN fork: the unchecked and checked images of a list's check boxes</summary>
        internal static ImageList CheckImages(int dpi)
        {
            var s = 16 * dpi / 96;
            var images = new ImageList()
            {
                ImageSize  = new Size(s, s),
                ColorDepth = ColorDepth.Depth32Bit,
            };
            // Without a handle the list only keeps a reference to each bitmap, and we dispose them
            _ = images.Handle;
            var m = Math.Max(1, s / 8);
            var box = new Rectangle(m, m, s - 2 * m, s - 2 * m);
            foreach (var isChecked in new bool[] { false, true })
            {
                using (var bitmap = new Bitmap(s, s, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bitmap))
                    using (var pen = new Pen(Mix(SystemColors.WindowText, SystemColors.Window)))
                    {
                        g.Clear(Color.Transparent);
                        // Filled, not just an outline, because list rows are coloured
                        g.FillRectangle(SystemBrushes.Window, box);
                        g.DrawRectangle(pen, box.X, box.Y, box.Width - 1, box.Height - 1);
                        if (isChecked)
                        {
                            DrawTick(g, box, SystemColors.WindowText);
                        }
                    }
                    images.Images.Add(bitmap);
                }
            }
            return images;
        }

        /// <summary>CWAN fork: subclasses of Button draw themselves</summary>
        internal static bool WantsFlat(FlatStyle style, bool isPlainButton)
            => isPlainButton && (style == FlatStyle.Standard || style == FlatStyle.System);

        /// <summary>CWAN fork: a check box or radio button the theme would draw</summary>
        internal static bool WantsFlatBox(FlatStyle style)
            => style == FlatStyle.Standard || style == FlatStyle.System;

        /// <summary>CWAN fork: see-through over Control, so naming that colour changes no pixel behind it</summary>
        internal static bool NeedsSolidBack(Color own, Color? behind)
            => own.A < 255 && behind == SystemColors.Control;

        private static Color? SolidBehind(Control c)
        {
            for (var parent = c.Parent; parent != null; parent = parent.Parent)
            {
                if (parent.BackgroundImage != null)
                {
                    return null;
                }
                if (parent.BackColor.A == 255)
                {
                    return parent.BackColor;
                }
            }
            return null;
        }

        /// <summary>CWAN fork: a themed button stays light on a dark window where the theme has no dark look</summary>
        internal static void Flatten(Button b)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = SystemColors.ControlDark;
            // A button with its own colour keeps it
            if (b.UseVisualStyleBackColor)
            {
                b.UseVisualStyleBackColor = false;
                b.BackColor = SystemColors.Control;
                b.ForeColor = SystemColors.ControlText;
            }
        }

        /// <summary>CWAN fork: draw a tool tip ourselves in the system's colours</summary>
        internal static void Style(ToolTip tip)
        {
            if (seenTips.TryGetValue(tip, out _))
            {
                return;
            }
            seenTips.Add(tip, new object());
            tip.OwnerDraw = true;
            tip.BackColor = SystemColors.Info;
            tip.ForeColor = SystemColors.InfoText;
            tip.Draw += DrawTip;
        }

        private static void DrawTip(object? sender, DrawToolTipEventArgs e)
        {
            if (sender is ToolTip tip)
            {
                e.DrawBackground();
                e.DrawBorder();
                // Without the padding the tip window has no room for
                const TextFormatFlags flags = TextFormatFlags.Left
                                              | TextFormatFlags.NoPrefix
                                              | TextFormatFlags.NoPadding;
                var size = TextRenderer.MeasureText(e.Graphics, e.ToolTipText, e.Font, Size.Empty, flags);
                var box  = new Rectangle(e.Bounds.X + Math.Max(0, (e.Bounds.Width  - size.Width)  / 2),
                                         e.Bounds.Y + Math.Max(0, (e.Bounds.Height - size.Height) / 2),
                                         size.Width, size.Height);
                TextRenderer.DrawText(e.Graphics, e.ToolTipText, e.Font, box, tip.ForeColor, flags);
            }
        }
    }
}
