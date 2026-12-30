using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the link after the line in the status bar. It goes as soon as the line
    /// changes, and while it shows, Tab reaches it and Enter opens it.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    internal sealed class DoneLink : ToolStripStatusLabel
    {
        /// <summary>Put the link right after the line in its status bar</summary>
        public DoneLink(StatusStrip strip, ToolStripStatusLabel line)
        {
            this.strip = strip;
            this.line  = line;
            Name       = "HowToLink";
            Text       = Properties.Resources.MainHowToUseThem;
            IsLink     = true;
            Available  = false;
            strip.Items.Insert(strip.Items.IndexOf(line) + 1, this);
            line.TextChanged += (sender, e) => Put(null);
            Click            += (sender, e) => open?.Invoke();
            if (Platform.IsMono)
            {
                // The mark that shows where the keyboard is
                strip.GotFocus  += (sender, e) => Select();
                strip.LostFocus += (sender, e) => Unmark();
            }
        }

        /// <summary>
        /// Mono walks Tab into a strip without giving it the focus, so Tab stayed there and
        /// Enter went elsewhere. The window passes its keys here first.
        /// </summary>
        /// <returns>Whether the key was for the link</returns>
        public bool MonoKey(Control window, Keys keyData)
        {
            if (!Platform.IsMono || !Available)
            {
                return false;
            }
            if (keyData == Keys.Return && strip.Focused)
            {
                PerformClick();
                return true;
            }
            if (keyData is Keys.Tab or (Keys.Tab | Keys.Shift)
                && TabOrder.Neighbour(window, keyData == Keys.Tab) is Control next
                && (strip.Focused || next == strip))
            {
                next.Select();
                if (!next.Focused)
                {
                    next.Focus();
                }
                return true;
            }
            return false;
        }

        private void Unmark()
            => typeof(ToolStripItem).GetMethod("Dismiss", BindingFlags.Instance | BindingFlags.NonPublic)
                                    ?.Invoke(this, new object[] { ToolStripDropDownCloseReason.Keyboard });

        // Mono's strips are made to take no focus
        private void MonoTakesFocus(bool on)
        {
            if (!on && strip.Focused)
            {
                strip.FindForm()?.SelectNextControl(strip, true, true, true, true);
            }
            typeof(Control).GetMethod("SetStyle", BindingFlags.Instance | BindingFlags.NonPublic)!
                           .Invoke(strip, new object[] { ControlStyles.Selectable, on });
        }

        // Mono's labels can't be selected, so the keyboard would pass this one
        public override bool CanSelect => Available;

        /// <summary>Show the link for what this opens, or hide it for null</summary>
        public void Put(Action? opens)
        {
            open = opens;
            var on = opens != null;
            // A line that takes all the room would push the link to the far end
            line.Spring   = !on;
            strip.TabStop = on;
            Font          = line.Font;
            // Read here, as the colour mode is set by now
            LinkColor     = VisitedLinkColor = ActiveLinkColor =
                DrawnHere ? DarkTheme.LinkColor : strip.BackColor.LinkColorForBackColor();
            Available     = on;
            if (Platform.IsMono)
            {
                MonoTakesFocus(on);
            }
            // Mono gives an item its parent only when the strip is laid out, and an item
            // that was never shown has none to ask for that
            strip.PerformLayout();
        }

        // .NET's dark renderer dims a light text colour, to about 1.2:1 for the usual link blue
        private static bool DrawnHere => Platform.IsWindows && Util.DarkColors
                                         && !SystemInformation.HighContrast;

        protected override void OnPaint(PaintEventArgs e)
        {
            if (!DrawnHere || Owner is not ToolStrip owner)
            {
                base.OnPaint(e);
                return;
            }
            // One colour in every state, so no highlight behind it: the link colour can't
            // be read on that. Under the mouse and with the keyboard on it, a dotted frame.
            using (var underlined = new Font(Font, FontStyle.Underline))
            {
                TextRenderer.DrawText(e.Graphics, Text, underlined, ContentRectangle, LinkColor,
                                      TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                                      | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
            if (Selected)
            {
                using (var frame = new Pen(LinkColor) { DashStyle = DashStyle.Dot })
                {
                    e.Graphics.DrawRectangle(frame, 0, 0, Width - 1, Height - 1);
                }
            }
        }

        private readonly StatusStrip          strip;
        private readonly ToolStripStatusLabel line;
        private Action?                       open;
    }
}
