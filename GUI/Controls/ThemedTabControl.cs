using System;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// A TabControl that obeys system colors to look less awful in a dark theme
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public class ThemedTabControl : TabControl
    {
        public ThemedTabControl() : base()
        {
            // We need default rendering for dark mode
            if (!Util.DarkMode)
            {
                // Tell the base class that we want to draw things ourselves
                DrawMode = TabDrawMode.OwnerDrawFixed;
            }
            selfPaint = DarkTheme.Active;
        }

        // CWAN fork: in dark mode we paint the whole control, the row and the frame included.
        // Not with ControlStyles.UserPaint, which stops the font reaching the native control.
        private readonly bool selfPaint;

        /// <summary>
        /// CWAN fork: no row of tabs; the selected page takes the whole control.
        /// Set before the control is shown.
        /// </summary>
        [DefaultValue(false)]
        public bool HideHeaders { get; set; }

        public override Rectangle DisplayRectangle
            => HideHeaders ? ClientRectangle : base.DisplayRectangle;

        /// <summary>The tab under the pointer, or -1</summary>
        private int hot = -1;

        private const int WM_PAINT       = 0x000F,
                          WM_ERASEBKGND  = 0x0014,
                          WM_PRINTCLIENT = 0x0318,
                          TCM_ADJUSTRECT = 0x1328;

        [DllImport("user32.dll")]
        private static extern bool ValidateRect(IntPtr hWnd, IntPtr lpRect);

        protected override void WndProc(ref Message m)
        {
            if (HideHeaders && m.Msg == TCM_ADJUSTRECT)
            {
                m.Result = (IntPtr)1;
                return;
            }
            // Without the row, don't let Windows paint it under the page either
            if (selfPaint || (HideHeaders && Platform.IsWindows))
            {
                switch (m.Msg)
                {
                    case WM_ERASEBKGND:
                        m.Result = (IntPtr)1;
                        return;

                    case WM_PAINT when m.WParam == IntPtr.Zero:
                        using (var g = Graphics.FromHwnd(Handle))
                        {
                            PaintBuffered(g);
                        }
                        ValidateRect(Handle, IntPtr.Zero);
                        m.Result = IntPtr.Zero;
                        return;

                    case WM_PAINT:
                    case WM_PRINTCLIENT:
                        using (var g = Graphics.FromHdc(m.WParam))
                        {
                            PaintDark(g);
                        }
                        m.Result = IntPtr.Zero;
                        return;
                }
            }
            base.WndProc(ref m);
        }

        private void PaintBuffered(Graphics g)
        {
            if (ClientRectangle.Width > 0 && ClientRectangle.Height > 0)
            {
                using (var buf = BufferedGraphicsManager.Current.Allocate(g, ClientRectangle))
                {
                    PaintDark(buf.Graphics);
                    buf.Render(g);
                }
            }
        }

        private void PaintDark(Graphics g)
        {
            g.FillRectangle(SystemBrushes.Control, ClientRectangle);
            if (HideHeaders || TabCount == 0)
            {
                return;
            }
            var d     = DisplayRectangle;
            var frame = new Rectangle(d.X - 1, d.Y - 1, d.Width + 1, d.Height + 1);
            g.DrawRectangle(SystemPens.ControlDark, frame);
            // The selected tab last, on top of its neighbours
            var selected = SelectedIndex;
            for (int i = 0; i < TabCount; ++i)
            {
                if (i != selected)
                {
                    PaintTab(g, i, false, frame.Top);
                }
            }
            if (selected >= 0)
            {
                PaintTab(g, selected, true, frame.Top);
            }
        }

        private void PaintTab(Graphics g, int i, bool selected, int frameTop)
        {
            try
            {
                var page = TabPages[i];
                var r    = GetTabRect(i);
                var t    = selected ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, frameTop + 1)
                                    : Rectangle.FromLTRB(r.Left, r.Top + 2, r.Right, frameTop);
                g.FillRectangle(selected ? SystemBrushes.Control
                                : i == hot ? SystemBrushes.ControlDark
                                : SystemBrushes.ControlLight,
                                t);
                g.DrawLine(SystemPens.ControlDark, t.Left,      t.Top, t.Left,      t.Bottom - 1);
                g.DrawLine(SystemPens.ControlDark, t.Left,      t.Top, t.Right - 1, t.Top);
                g.DrawLine(SystemPens.ControlDark, t.Right - 1, t.Top, t.Right - 1, t.Bottom - 1);
                if (selected)
                {
                    var scale = Math.Max(1, DeviceDpi / 96);
                    g.FillRectangle(SystemBrushes.Highlight,
                                    new Rectangle(t.Left + 1, t.Top + 1, t.Width - 1, 2 * scale));
                }
                var textRect = DrawTabImage(g, r, page, selected);
                TextRenderer.DrawText(g, page.Text, Font, textRect,
                                      Enabled ? SystemColors.ControlText : SystemColors.GrayText,
                                      TextFormatFlags.HorizontalCenter
                                      | TextFormatFlags.VerticalCenter
                                      | TextFormatFlags.SingleLine);
                if (selected && Focused && ShowFocusCues)
                {
                    ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(r, -3, -3),
                                                    SystemColors.ControlText, SystemColors.Control);
                }
            }
            catch (ArgumentOutOfRangeException)
            {
                // No such tab page, oh well
            }
        }

        /// <summary>Draw a tab's picture, if it has one, and return what's left for its text</summary>
        private Rectangle DrawTabImage(Graphics g, Rectangle bounds, TabPage tabPage, bool selected)
        {
            var textRect = bounds;
            if (ImageList != null
                && (!string.IsNullOrEmpty(tabPage.ImageKey)
                        ? ImageList.Images.IndexOfKey(tabPage.ImageKey)
                        : tabPage.ImageIndex) is int imageIndex
                && imageIndex > -1)
            {
                var image = ImageList.Images[imageIndex];
                var offsetY = (bounds.Height - image.Height) / 2;
                // Tab is wider when selected, don't move image left 1px
                var offsetX = selected ? offsetY + 3
                                       : offsetY + 2;
                // e.Graphics.DrawImage doesn't work on Mono, but this does
                ImageList.Draw(g, bounds.Location + new Size(offsetX, offsetY), imageIndex);

                // Don't overlap text on image
                textRect.X     += image.Width;
                textRect.Width -= image.Width;
            }
            return textRect;
        }

        protected override void OnKeyDown(KeyEventArgs ke)
        {
            // CWAN fork: nothing switches pages that have no visible tabs
            if (!HideHeaders)
            {
                base.OnKeyDown(ke);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (selfPaint)
            {
                SetHot(Enumerable.Range(0, TabCount)
                                 .Where(i => GetTabRect(i).Contains(e.Location))
                                 .DefaultIfEmpty(-1)
                                 .First());
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (selfPaint)
            {
                SetHot(-1);
            }
        }

        private void SetHot(int tab)
        {
            if (tab != hot)
            {
                hot = tab;
                Invalidate();
            }
        }

        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            base.OnSelectedIndexChanged(e);
            Repaint();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Repaint();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Repaint();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Repaint();
        }

        private void Repaint()
        {
            if (selfPaint)
            {
                Invalidate();
            }
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            // Background
            Rectangle bgRect = e.Bounds;
            bgRect.Inflate(-2, -1);
            bgRect.Offset(0, 1);
            using (SolidBrush bgBrush = new SolidBrush(BackColor))
            {
                e.Graphics.FillRectangle(bgBrush, bgRect);
            }
            // e.Index can be invalid (!!), so we need try/catch
            try
            {
                var tabPage  = TabPages[e.Index];
                var textRect = DrawTabImage(e.Graphics, e.Bounds, tabPage,
                                            e.State == DrawItemState.Selected);

                // Text
                TextRenderer.DrawText(e.Graphics, tabPage.Text, tabPage.Font,
                                      textRect, tabPage.ForeColor);
            }
            catch (ArgumentOutOfRangeException)
            {
                // No such tab page, oh well
            }
            // Alert event subscribers
            base.OnDrawItem(e);
        }
    }
}
