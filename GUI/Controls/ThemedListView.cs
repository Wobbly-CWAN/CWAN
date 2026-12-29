using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// A ListView that obeys system colors to look less awful in a dark theme
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public class ThemedListView : ListView
    {
        public ThemedListView() : base()
        {
            #if !NET10_0_OR_GREATER
            // Tell the base class that we want to draw things ourselves
            OwnerDraw = true;
            #endif
            #if NET10_0_OR_GREATER
            // CWAN fork: the native header can stay light in dark mode
            OwnerDraw = DarkTheme.Active;
            #endif

            // Don't flicker the entire listview when we change one row's background
            DoubleBuffered = true;
        }

        public void EnsureReadableGroupHeaders()
        {
            if (Platform.IsWindows && !BackColor.IsLight()
                && Groups.Count > 0)
            {
                // Windows forces ListViewGroup headers to use blue text, which is not readable on a dark background
                // 117,117,117 is the lightest dark gray, so it fits white text while also making the blue readable
                BackColor = Color.FromArgb(117, 117, 117);
            }
        }

        private HeaderFill? headerFill;

        private ImageList? darkChecks;

        /// <summary>
        /// CWAN fork: the system's check boxes stay white on a dark window, ours are a state image list
        /// </summary>
        protected override void CreateHandle()
        {
            if (DarkTheme.Active && (StateImageList == null || StateImageList == darkChecks))
            {
                // Before the handle exists this only stores the list; with a handle it would recreate it
                StateImageList = CheckBoxes ? (darkChecks ??= DarkTheme.CheckImages(Util.DpiOf(this)))
                                            : null;
            }
            base.CreateHandle();
        }

        /// <summary>CWAN fork: use this instead of CheckBoxes when it changes after the list is shown</summary>
        internal void SetCheckBoxes(bool value)
        {
            if (DarkTheme.Active && value && !CheckBoxes && IsHandleCreated && StateImageList == null)
            {
                // Check boxes are off, so this is a plain message, no new handle
                StateImageList = darkChecks ??= DarkTheme.CheckImages(Util.DpiOf(this));
            }
            CheckBoxes = value;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                darkChecks?.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (DarkTheme.Active)
            {
                var header = SendMessage(Handle, LVM_GETHEADER, IntPtr.Zero, IntPtr.Zero);
                if (header != IntPtr.Zero)
                {
                    headerFill = new HeaderFill();
                    headerFill.AssignHandle(header);
                }
            }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            headerFill?.ReleaseHandle();
            headerFill = null;
            base.OnHandleDestroyed(e);
        }

        /// <summary>
        /// CWAN fork: the part of the header right of the last column is not a column,
        /// so nothing owner draws it and the system paints it white
        /// </summary>
        private sealed class HeaderFill : NativeWindow
        {
            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg == WM_PAINT)
                {
                    Fill();
                }
            }

            private void Fill()
            {
                var count = (int)SendMessage(Handle, HDM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero);
                var right = 0;
                for (int i = 0; i < count; ++i)
                {
                    var item = new RECT();
                    SendMessage(Handle, HDM_GETITEMRECT, (IntPtr)i, ref item);
                    right = Math.Max(right, item.Right);
                }
                if (GetClientRect(Handle, out RECT client) && right < client.Right)
                {
                    using (var g = Graphics.FromHwnd(Handle))
                    {
                        g.FillRectangle(SystemBrushes.Control,
                                        Rectangle.FromLTRB(right, 0, client.Right, client.Bottom));
                        g.DrawLine(SystemPens.ControlDark,
                                   right, client.Bottom - 1, client.Right, client.Bottom - 1);
                    }
                }
            }
        }

        private const int WM_PAINT         = 0x000F,
                          LVM_GETHEADER    = 0x101F,
                          HDM_GETITEMCOUNT = 0x1200,
                          HDM_GETITEMRECT  = 0x1207;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref RECT lParam);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

        protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
        {
            // Background
            e.Graphics.FillRectangle(SystemBrushes.Control, e.Bounds);
            // Borders at the bottom and between header cells
            Rectangle rect = e.Bounds;
            rect.Inflate(1, 0);
            rect.Offset(0, -1);
            e.Graphics.DrawRectangle(SystemPens.ControlDark, rect);
            // Text
            if (DarkTheme.Active)
            {
                DrawHeaderText(e);
            }
            else
            {
                var replacementEventArgs = new DrawListViewColumnHeaderEventArgs(
                                               e.Graphics, e.Bounds, e.ColumnIndex, e.Header, e.State,
                                               e.BackColor.ForeColorForBackColor() ?? e.ForeColor,
                                               e.BackColor,
                                               Platform.IsMono
                                               && (int)e.Graphics.DpiX is int dpi
                                               && dpi != 96
                                               && e.Font is Font f
                                                   ? f.Scale(dpi)
                                                   : e.Font);
                replacementEventArgs.DrawText(TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            }
            // Alert event subscribers
            base.OnDrawColumnHeader(e);
        }

        /// <summary>
        /// CWAN fork: .NET's DrawText pads a header's text far more than the native header does,
        /// which cuts titles the columns were sized for. The background is ours here, so the
        /// text is in the system's colour.
        /// </summary>
        private void DrawHeaderText(DrawListViewColumnHeaderEventArgs e)
        {
            var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            var width = TextRenderer.MeasureText(e.Graphics, e.Header?.Text, e.Font, Size.Empty, flags).Width;
            // The margin gives way before the text is cut
            var pad = Math.Min(6 * Util.DpiOf(this) / 96, Math.Max(2, e.Bounds.Width - width - 2));
            var box = e.Header?.TextAlign switch
            {
                HorizontalAlignment.Right  => Rectangle.FromLTRB(e.Bounds.Left + 1, e.Bounds.Top,
                                                                 e.Bounds.Right - pad, e.Bounds.Bottom),
                HorizontalAlignment.Center => Rectangle.Inflate(e.Bounds, -1, 0),
                _                          => Rectangle.FromLTRB(e.Bounds.Left + pad, e.Bounds.Top,
                                                                 e.Bounds.Right - 1, e.Bounds.Bottom),
            };
            var align = e.Header?.TextAlign switch
            {
                HorizontalAlignment.Right  => TextFormatFlags.Right,
                HorizontalAlignment.Center => TextFormatFlags.HorizontalCenter,
                _                          => TextFormatFlags.Left,
            };
            TextRenderer.DrawText(e.Graphics, e.Header?.Text, e.Font, box, SystemColors.ControlText,
                                  align
                                  | TextFormatFlags.VerticalCenter
                                  | TextFormatFlags.SingleLine
                                  | TextFormatFlags.NoPrefix
                                  | TextFormatFlags.NoPadding
                                  | TextFormatFlags.EndEllipsis);
        }

        protected override void OnDrawItem(DrawListViewItemEventArgs e)
        {
            // Tell the base class that we changed our mind, it can draw the data rows
            e.DrawDefault = true;
        }

        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
        {
            // Tell the base class that we changed our mind, it can draw the data rows
            e.DrawDefault = true;
        }
    }
}
