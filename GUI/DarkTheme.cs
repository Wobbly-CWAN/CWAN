using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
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

        /// <summary>CWAN fork: the dark theme's link colour, the one Mono's palette has too</summary>
        internal static readonly Color LinkColor = Color.FromArgb(0x6C, 0xB4, 0xFF);

        /// <summary>CWAN fork: behind what is under the mouse in Mono's dark menus</summary>
        internal static readonly Color MenuHighlight = Color.FromArgb(0x2F, 0x5A, 0x85);

        private static readonly ILog log = LogManager.GetLogger(typeof(DarkTheme));

        /// <summary>
        /// CWAN fork: true on Mono when the desktop's windows are dark, after CompleteMonoPalette
        /// </summary>
        internal static bool MonoDark { get; private set; }

        /// <summary>CWAN fork: the screen's scale on Mono; tests replace it</summary>
        internal static Func<float> MonoScale = ScreenScale;

        private static float? screenScale;

        [ExcludeFromCodeCoverage]
        private static float ScreenScale()
        {
            if (screenScale is not float scale)
            {
                using (var g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    screenScale = scale = g.DpiX / 96f;
                }
            }
            return scale;
        }

        private static bool MonoScaled => Platform.IsMono && MonoScale() > 1.01f;

        /// <summary>
        /// CWAN fork: whether we draw on Mono's controls: dark ticks and lines, and check boxes
        /// that Mono would leave at their small size
        /// </summary>
        internal static bool MonoWalk => MonoDark || MonoScaled;

        private static readonly Dictionary<int, ImageList> monoChecks = new Dictionary<int, ImageList>();

        /// <summary>
        /// CWAN fork: Mono reads only a few colours from the desktop's theme and keeps the light
        /// ones for the rest, so on a dark desktop we set those too. Call before any window or
        /// control of ours is made.
        /// </summary>
        [ExcludeFromCodeCoverage]
        internal static void CompleteMonoPalette()
        {
            if (!Platform.IsMono)
            {
                return;
            }
            try
            {
                // This starts Mono's X11 back end, which is what reads GTK
                _ = SystemInformation.DoubleClickTime;
                var theme = typeof(Control).Assembly
                    .GetType("System.Windows.Forms.ThemeEngine")
                    ?.GetProperty("Current", BindingFlags.Static | BindingFlags.Public
                                             | BindingFlags.NonPublic)
                    ?.GetValue(null, null);
                if (theme == null || Util.ForcedColorMode == false)
                {
                    return;
                }
                if (Util.ForcedColorMode == true)
                {
                    // Breeze-Dark's values, for where there is no dark desktop to read
                    var back = Color.FromArgb(0x20, 0x23, 0x26);
                    var fore = Color.FromArgb(0xFC, 0xFC, 0xFC);
                    if (!SetColors(theme, new Dictionary<string, Color>
                        {
                            { "Control",     back },
                            { "ButtonFace",  back },
                            { "Menu",        back },
                            { "ControlText", fore },
                            { "MenuText",    fore },
                        }))
                    {
                        return;
                    }
                }
                if (!NeedsMonoPalette(SystemColors.Control, SystemColors.Window))
                {
                    MonoDark = Util.DarkColors;
                    if (MonoDark)
                    {
                        UseOurMenus();
                    }
                    return;
                }
                if (!SetColors(theme, MonoPalette(SystemColors.Control, SystemColors.ControlText)))
                {
                    return;
                }
                DarkenScrollBarTrack(theme);
                MonoDark = true;
                UseOurMenus();
            }
            catch (Exception exc)
            {
                log.Debug("Could not set Mono's dark colours", exc);
            }
        }

        /// <summary>
        /// CWAN fork: for the menus that are given no renderer of their own, so that all of
        /// them have the dark colours
        /// </summary>
        [ExcludeFromCodeCoverage]
        private static void UseOurMenus()
            => ToolStripManager.Renderer = new FlatToolStripRenderer();

        /// <summary>CWAN fork: set all of them, or none when one can't be set</summary>
        [ExcludeFromCodeCoverage]
        private static bool SetColors(object theme, IReadOnlyDictionary<string, Color> colors)
        {
            var properties = colors.Keys
                                   .Select(key => theme.GetType().GetProperty("Color" + key))
                                   .ToArray();
            if (properties.Any(p => p == null || !p.CanWrite))
            {
                log.Debug("Mono's theme lacks a colour we would set");
                return false;
            }
            foreach (var property in properties)
            {
                property!.SetValue(theme, colors[property.Name.Substring("Color".Length)], null);
            }
            return true;
        }

        /// <summary>
        /// CWAN fork: Mono fills a scroll bar's track with a hatch of the bar's colour and white,
        /// kept in a cache, so we swap that one brush
        /// </summary>
        [ExcludeFromCodeCoverage]
        private static void DarkenScrollBarTrack(object theme)
        {
            try
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public
                                           | BindingFlags.NonPublic;
                object? pool = null;
                for (var type = theme.GetType(); type != null && pool == null; type = type.BaseType)
                {
                    pool = type.GetField("ResPool", flags | BindingFlags.DeclaredOnly)?.GetValue(theme);
                }
                if (pool == null)
                {
                    return;
                }
                var brush = pool.GetType()
                                .GetMethod("GetHatchBrush", flags, null,
                                           new Type[] { typeof(HatchStyle), typeof(Color), typeof(Color) },
                                           null)
                                ?.Invoke(pool, new object[]
                                  {
                                      HatchStyle.Percent50, SystemColors.ScrollBar, Color.White
                                  });
                if (brush != null
                    && pool.GetType().GetField("hatchbrushes", flags)?.GetValue(pool) is Hashtable table)
                {
                    var key = table.Keys.Cast<object>()
                                        .FirstOrDefault(k => ReferenceEquals(table[k], brush));
                    if (key != null)
                    {
                        table[key] = new HatchBrush(HatchStyle.Percent50,
                                                    SystemColors.ScrollBar, SystemColors.ScrollBar);
                    }
                }
            }
            catch (Exception exc)
            {
                log.Debug("Could not darken the scroll bar tracks", exc);
            }
        }

        /// <summary>CWAN fork: a dark window whose lists and text boxes would stay light</summary>
        internal static bool NeedsMonoPalette(Color control, Color window)
            => control.GetBrightness() < 0.5f && window.GetBrightness() >= 0.5f;

        /// <summary>
        /// CWAN fork: the colours Mono doesn't read, made from the desktop's two. Its four shades
        /// are replaced too, the dark one hides disabled text and our outlines.
        /// </summary>
        internal static IReadOnlyDictionary<string, Color> MonoPalette(Color control, Color text)
        {
            var window = Blend(control, Color.Black, 65);
            var line   = Blend(text, control, 40);
            return new Dictionary<string, Color>
            {
                { "Window",            window },
                { "AppWorkspace",      window },
                { "WindowText",        text },
                { "InfoText",          text },
                { "WindowFrame",       line },
                { "GrayText",          Blend(text, control, 50) },
                { "ScrollBar",         Blend(control, Color.Black, 80) },
                { "Info",              Blend(control, Color.White, 88) },
                { "HotTrack",          LinkColor },
                { "ControlDark",       line },
                { "ControlDarkDark",   Blend(control, Color.Black, 40) },
                { "ControlLight",      Blend(control, Color.White, 90) },
                { "ControlLightLight", Blend(control, Color.White, 80) },
            };
        }

        /// <summary>CWAN fork: p percent of a, the rest of b</summary>
        internal static Color Blend(Color a, Color b, int p)
            => Color.FromArgb((a.R * p + b.R * (100 - p)) / 100,
                              (a.G * p + b.G * (100 - p)) / 100,
                              (a.B * p + b.B * (100 - p)) / 100);

        private static readonly ConditionalWeakTable<Control, object> seen =
            new ConditionalWeakTable<Control, object>();

        private static readonly ConditionalWeakTable<ToolTip, object> seenTips =
            new ConditionalWeakTable<ToolTip, object>();

        /// <summary>CWAN fork: darken every window that opens from now on, modal ones too</summary>
        internal static void Watch()
        {
            if (Active || MonoWalk)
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
            if (!(Active || MonoWalk) || seen.TryGetValue(root, out _))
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

        /// <summary>
        /// CWAN fork: a RichTextBox colours only the text it has at that moment, and what is put
        /// in later is black, also on a dark window. So give it the box's colour again.
        /// </summary>
        internal static void KeepTextColour(RichTextBox box)
        {
            if (Util.DarkColors)
            {
                // Nothing opens a link here, and its blue can't be read on dark
                box.DetectUrls = false;
            }
            // Mono gives new text the box's colour
            if (Platform.IsMono)
            {
                return;
            }
            void Colour() => box.ForeColor = box.ForeColor;
            box.TextChanged += (s, e) =>
            {
                if (box.IsHandleCreated)
                {
                    Colour();
                }
            };
            // The text from before the window is put in after this event
            box.HandleCreated += (s, e) => box.BeginInvoke(new Action(Colour));
        }

        private static void StyleOne(Control c)
        {
            if (MonoWalk)
            {
                StyleOneMono(c);
                return;
            }
            if (c is Button b && WantsFlat(b.FlatStyle, b.GetType() == typeof(Button)))
            {
                Flatten(b);
            }
            if (c is Button { FlatStyle: FlatStyle.Flat } off && off is not BarButton)
            {
                GreyWhenOff(off);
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

        /// <summary>
        /// CWAN fork: Mono paints the rest from the palette; only its black ticks and tree lines
        /// are left
        /// </summary>
        [ExcludeFromCodeCoverage]
        private static void StyleOneMono(Control c)
        {
            if (c is DataGridView grid)
            {
                grid.CellPainting += PaintCheckBoxCell;
                grid.Invalidate();
            }
            if (c is ListView { CheckBoxes: true, StateImageList: null } list)
            {
                // Mono needs a handle to tell the DPI
                if (list.IsHandleCreated)
                {
                    SetMonoCheckImages(list);
                }
                else
                {
                    void OnHandle(object? sender, EventArgs e)
                    {
                        list.HandleCreated -= OnHandle;
                        SetMonoCheckImages(list);
                    }
                    list.HandleCreated += OnHandle;
                }
            }
            if (MonoDark && c is TreeView tree)
            {
                tree.LineColor = SystemColors.GrayText;
            }
            if (MonoDark && c is Button { FlatStyle: FlatStyle.Flat } flat && flat is not BarButton)
            {
                if (flat.FlatAppearance.BorderColor.IsEmpty)
                {
                    flat.FlatAppearance.BorderColor = SystemColors.ControlDark;
                }
                void Hover()
                {
                    // Mono makes these from the button's colour, and see-through counts as white
                    var clear = flat.BackColor.A < 255;
                    flat.FlatAppearance.MouseOverBackColor = clear ? Blend(SystemColors.Control, Color.White, 85)
                                                                   : Color.Empty;
                    flat.FlatAppearance.MouseDownBackColor = clear ? Blend(SystemColors.Control, Color.White, 75)
                                                                   : Color.Empty;
                }
                Hover();
                flat.BackColorChanged += (s, e) => Hover();
            }
        }

        [ExcludeFromCodeCoverage]
        private static void SetMonoCheckImages(ListView list)
        {
            var dpi = Util.DpiOf(list);
            if (!monoChecks.TryGetValue(dpi, out ImageList? images))
            {
                monoChecks.Add(dpi, images = CheckImages(dpi));
            }
            list.StateImageList ??= images;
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
                if (MonoScaled)
                {
                    // Mono's box stays small; ours grows around the same centre
                    var side = Math.Min(MonoBoxSide(MonoScale()), e.CellBounds.Height - 2);
                    box = new Rectangle(box.X + ((box.Width  - side) / 2),
                                        box.Y + ((box.Height - side) / 2),
                                        side, side);
                }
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

        /// <summary>CWAN fork: the side of a check box on Mono at a scale</summary>
        internal static int MonoBoxSide(float scale)
            => Math.Max(13, (int)Math.Round(13 * scale));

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
            var side = s - 2 * m;
            // On Mono the three kinds of check box are the same size
            if (Platform.IsMono && dpi > 97)
            {
                side = Math.Min(s, MonoBoxSide(dpi / 96f));
                m    = (s - side) / 2;
            }
            var box = new Rectangle(m, m, side, side);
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

        /// <summary>CWAN fork: .NET's dark buttons look the same switched off, unless they have a colour of their own</summary>
        internal static void GreyWhenOff(Button b)
        {
            var greyed = false;
            void Update()
            {
                if (!b.Enabled)
                {
                    if (b.ForeColor == SystemColors.ControlText)
                    {
                        greyed = true;
                        // .NET notices only a colour that changes
                        b.BackColor = SystemColors.Window;
                        b.BackColor = SystemColors.Control;
                        b.ForeColor = SystemColors.GrayText;
                    }
                }
                else if (greyed)
                {
                    greyed = false;
                    if (b.ForeColor == SystemColors.GrayText)
                    {
                        b.ResetForeColor();
                        // .NET notices only a colour that changes, and the parent's is mostly Control too
                        b.BackColor = SystemColors.GrayText;
                        b.ResetBackColor();
                        b.UseVisualStyleBackColor = true;
                    }
                }
            }
            Update();
            b.EnabledChanged += (s, e) => Update();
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
