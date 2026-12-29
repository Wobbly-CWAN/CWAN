using System;
using System.Drawing;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the name of the page that's up, with a back arrow where the page only shows things
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public class PageHeader : WrapBar
    {
        public PageHeader()
        {
            StyleBack(BackButton, toolTip);
            StyleTitle(TitleLabel);
            BackButton.Click   += (sender, e) => back?.Invoke();
            BackButton.TabIndex = 0;
            TitleLabel.TabIndex = 1;
            Controls.AddRange(new Control[] { BackButton, TitleLabel });
            Stretch    = TitleLabel;
            MinStretch = 200;
            toolTip.ScaleFonts();
            Visible = false;
        }

        /// <summary>The back arrow, here and on a mod's page</summary>
        internal static void StyleBack(BarButton button, ToolTip tips)
        {
            button.Glyph          = EmbeddedImages.backward;
            button.Text           = "";
            button.AccessibleName = Properties.Resources.ModDetailsBack;
            tips.SetToolTip(button, Properties.Resources.ModDetailsBack);
        }

        /// <summary>A page's title, here and on a mod's page</summary>
        internal static void StyleTitle(Label label)
        {
            label.AutoSize     = false;
            label.AutoEllipsis = true;
            label.UseMnemonic  = false;
            label.TextAlign    = ContentAlignment.MiddleLeft;
            label.ForeColor    = SystemColors.ControlText;
            // Bigger before scaling, or Mono measures it short
            label.Font = new Font(label.Font.FontFamily, label.Font.Size * 1.3f,
                                  FontStyle.Bold);
            label.ScaleFontsNoHandle();
        }

        /// <summary>Show a page's title, or nothing</summary>
        /// <param name="title">The title, or null to hide the whole header</param>
        /// <param name="goBack">What the arrow does, or null for no arrow</param>
        public void SetPage(string? title, Action? goBack)
        {
            back               = goBack;
            TitleLabel.Text    = title ?? "";
            // Assigned even if unchanged: under a hidden parent, Visible reads false whatever was set
            BackButton.Visible = goBack != null;
            Visible            = title != null;
            PerformLayout();
        }

        private void Rescale()
        {
            var s = Util.ScaleOf(this) * Util.TextScaleFactor;
            TitleLabel.Height = TitleLabel.Font.Height + (int)(8 * s);
            ApplyScale(s);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Rescale();
        }

        #if NET5_0_OR_GREATER
        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            Rescale();
        }
        #endif

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible)
            {
                // Before it is shown, the bar counts hidden buttons too
                PerformLayout();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                toolTip.Dispose();
            }
            base.Dispose(disposing);
        }

        private readonly BarButton BackButton = new BarButton();
        private readonly Label     TitleLabel = new Label();
        private readonly ToolTip   toolTip    = new ToolTip();

        private Action? back;
    }
}
