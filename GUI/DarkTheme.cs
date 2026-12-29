using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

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
            if (c is DataGridView grid)
            {
                grid.EnableHeadersVisualStyles = false;
                foreach (DataGridViewColumn column in grid.Columns)
                {
                    FlattenCheckBoxes(column);
                }
                grid.ColumnAdded += (sender, e) => FlattenCheckBoxes(e.Column);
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

        /// <summary>CWAN fork: subclasses of Button draw themselves</summary>
        internal static bool WantsFlat(FlatStyle style, bool isPlainButton)
            => isPlainButton && (style == FlatStyle.Standard || style == FlatStyle.System);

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
                var size = TextRenderer.MeasureText(e.Graphics, e.ToolTipText, e.Font);
                var box  = new Rectangle(e.Bounds.X + Math.Max(0, (e.Bounds.Width  - size.Width)  / 2),
                                         e.Bounds.Y + Math.Max(0, (e.Bounds.Height - size.Height) / 2),
                                         size.Width, size.Height);
                TextRenderer.DrawText(e.Graphics, e.ToolTipText, e.Font, box, tip.ForeColor,
                                      TextFormatFlags.Left | TextFormatFlags.NoPrefix);
            }
        }
    }
}
