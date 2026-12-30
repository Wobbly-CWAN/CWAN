using System;
using System.Drawing;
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
            LinkColor     = VisitedLinkColor = ActiveLinkColor = strip.BackColor.LinkColorForBackColor();
            Available     = on;
        }

        private readonly StatusStrip          strip;
        private readonly ToolStripStatusLabel line;
        private Action?                       open;
    }
}
