using System;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: a row of controls that wraps onto more rows when it gets too narrow.
    /// ToolStrip's overflow arrow is never drawn on Mono.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public class WrapBar : Panel
    {
        public WrapBar()
        {
            Dock    = DockStyle.Top;
            TabStop = false;
        }

        /// <summary>The control that takes the rest of its row</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Control? Stretch { get; set; }

        /// <summary>The least width of Stretch next to others, at 100%</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int MinStretch { get; set; }

        /// <summary>The least width of Stretch next to others in pixels, where it knows better</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Func<int>? StretchLeast { get; set; }

        /// <summary>The first control of the group at the right end</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Control? RightFrom { get; set; }

        /// <summary>A control glued to the one before it, like a split button's arrow</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Control? JoinToPrevious { get; set; }

        /// <summary>Set the sizes for a display scale</summary>
        internal void ApplyScale(float s)
        {
            scale = s;
            foreach (var button in Controls.OfType<BarButton>())
            {
                button.ApplyScale(s);
            }
            PerformLayout();
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            if (arranging)
            {
                return;
            }
            arranging = true;
            try
            {
                // Before the window is shown, nothing in it counts as visible
                var items = Controls.Cast<Control>()
                                    .Where(c => !Visible || c.Visible)
                                    .ToArray();
                var joined = JoinToPrevious == null ? -1 : Array.IndexOf(items, JoinToPrevious);
                // Not if the control it belongs to is hidden
                if (joined > 0 && Controls.GetChildIndex(items[joined - 1])
                                  != Controls.GetChildIndex(items[joined]) - 1)
                {
                    joined = -1;
                }
                var (bounds, height) = BarLayout.Arrange(
                    ClientSize.Width,
                    items.Select(c => c is BarButton b ? b.Measure() : c.Size).ToArray(),
                    Stretch   == null ? -1 : Array.IndexOf(items, Stretch),
                    Math.Max((int)(MinStretch * scale), StretchLeast?.Invoke() ?? 0),
                    RightFrom == null ? -1 : Array.IndexOf(items, RightFrom),
                    (int)(6 * scale),
                    (int)(4 * scale),
                    joined);
                for (int i = 0; i < items.Length; ++i)
                {
                    if (items[i].Bounds != bounds[i])
                    {
                        items[i].Bounds = bounds[i];
                    }
                }
                if (Height != height)
                {
                    Height = height;
                }
            }
            finally
            {
                arranging = false;
            }
        }

        private float scale = 1;
        private bool  arranging;
    }
}
