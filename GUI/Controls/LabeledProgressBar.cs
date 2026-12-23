using System;
using System.Drawing;
using System.Windows.Forms;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// https://stackoverflow.com/a/40824778
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public class LabeledProgressBar : ProgressBar
    {
        public LabeledProgressBar()
            : base()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint,
                     true);
            Text = "";
            marqueeTimer.Tick += MarqueeTick;
        }

        [Bindable(false)]
        [Browsable(true)]
        [DefaultValue("")]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        [EditorBrowsable(EditorBrowsableState.Always)]
        // If we use override instead of new, the nullability never matches (!)
        public new string Text {
            get => base.Text;
            [MemberNotNull(nameof(textSize))]
            set
            {
                base.Text = value;
                textSize  = TextRenderer.MeasureText(Text, Font);
                Invalidate();
            }
        }

        [Bindable(false)]
        [Browsable(true)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        [EditorBrowsable(EditorBrowsableState.Always)]
        // If we use override instead of new, the nullability never matches (!)
        public new Font Font
        {
            get => base.Font;
            [MemberNotNull(nameof(textSize))]
            set
            {
                base.Font = value;
                textSize  = TextRenderer.MeasureText(Text, Font);
            }
        }

        /// <summary>
        /// CWAN fork: where the filled part is. For a marquee a block that moves with the
        /// time, because a control that paints itself gets no moving one from Windows.
        /// </summary>
        internal static Rectangle Filled(Rectangle bar, ProgressBarStyle style,
                                         double fraction, int milliseconds)
        {
            if (style != ProgressBarStyle.Marquee)
            {
                return new Rectangle(bar.X, bar.Y, (int)(bar.Width * fraction), bar.Height);
            }
            var block = Math.Max(bar.Width / 4, 1);
            // In from the left, out at the right
            var left  = (int)((long)(bar.Width + block) * (milliseconds % MarqueePeriod) / MarqueePeriod) - block;
            return Rectangle.Intersect(bar, new Rectangle(bar.X + left, bar.Y, block, bar.Height));
        }

        private const int MarqueePeriod = 2000;

        private Rectangle Filled(Rectangle bar)
            => Filled(bar, Style, (double)(Value - Minimum) / (Maximum - Minimum),
                      Environment.TickCount & int.MaxValue);

        /// <summary>Paint again soon, for as long as there is a marquee to be seen</summary>
        private void KeepMoving()
        {
            if (Style == ProgressBarStyle.Marquee && !marqueeTimer.Enabled)
            {
                marqueeTimer.Start();
            }
        }

        private void MarqueeTick(object? sender, EventArgs e)
        {
            if (Style != ProgressBarStyle.Marquee || !Visible)
            {
                // The next paint starts it again
                marqueeTimer.Stop();
            }
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                marqueeTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            KeepMoving();
            if (ProgressBarRenderer.IsSupported
                // ProgressBarRenderer draws the wrong background color in net10's dark mode
                && !Util.DarkMode)
            {
                ProgressBarRenderer.DrawHorizontalBar(e.Graphics, ClientRectangle);
                ProgressBarRenderer.DrawHorizontalChunks(e.Graphics, Filled(ClientRectangle));
            }
            else
            {
                const int borderWidth = 1;
                var innerRect = Rectangle.Inflate(ClientRectangle, -2 * borderWidth,
                                                                   -2 * borderWidth);
                innerRect.Offset(borderWidth, borderWidth);
                e.Graphics.DrawRectangle(SystemPens.ControlDark, ClientRectangle);
                e.Graphics.FillRectangle(SystemBrushes.Control, innerRect);
                e.Graphics.FillRectangle(SystemBrushes.Highlight, Filled(innerRect));
            }
            TextRenderer.DrawText(e.Graphics, Text, Font,
                                  new Point((Width  - textSize.Width)  / 2,
                                            (Height - textSize.Height) / 2),
                                  SystemColors.ControlText);
        }

        private Size textSize;
        private readonly Timer marqueeTimer = new Timer() { Interval = 40 };
    }
}
