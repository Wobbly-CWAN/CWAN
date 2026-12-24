using System;
using System.Drawing;
using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: places what is under the list by the size of its text.
    /// The Designer's fixed places overlap or hide it when the text is larger.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class ManageGameInstancesDialog
    {
        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            LayoutUnderList();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            LayoutUnderList();
            WidenForButtons();
        }

        private void LayoutUnderList()
        {
            if (!layoutReady || arranging)
            {
                return;
            }
            arranging = true;
            LayoutButtons();
            var left   = GameInstancesListView.Left;
            var top    = GameInstancesListView.Top;
            var width  = ClientSize.Width - (2 * left);
            var bottom = SelectButton.Top - 6;
            // Windows draws nothing at all if the line doesn't fit in the label
            var link   = Math.Max(20, UpgradeLinkLabel.Font.Height + 4);
            GameInstancesListView.SetBounds(left, top, width,
                                            Math.Max(bottom - top - (2 * link) - 4, 40));
            UpgradeLinkLabel.SetBounds(left, GameInstancesListView.Bottom + 4, width, link);
            RollbackLinkLabel.SetBounds(left, UpgradeLinkLabel.Bottom, width, link);
            if (notFoundPanel != null)
            {
                notFoundPanel.Bounds = GameInstancesListView.Bounds;
            }
            arranging = false;
        }

        /// <summary>Side by side from the right, each as wide as its text needs</summary>
        private void LayoutButtons()
        {
            // 12 in the Designer, so this is how much the form was scaled
            var margin = GameInstancesListView.Left;
            var scale  = margin / 12f;
            var right  = ClientSize.Width - margin;
            var bottom = ClientSize.Height - margin;
            foreach (var (button, minWidth, padding) in new (Button, int, int)[]
                     {
                         (SelectButton, 140, 16),
                         // Room for the arrow
                         (AddNewButton, 160, 32),
                         (RenameButton,  80, 16),
                         (ForgetButton,  80, 16),
                     })
            {
                var text   = TextRenderer.MeasureText(button.Text, button.Font);
                var width  = Math.Max((int)(minWidth * scale), text.Width + (int)(padding * scale));
                var height = Math.Max((int)(23 * scale), text.Height + 7);
                button.SetBounds(right - width, bottom - height, width, height);
                right = button.Left - ButtonGap;
            }
            SetAsDefaultCheckbox.Top = bottom - ((SelectButton.Height + SetAsDefaultCheckbox.Height) / 2);
        }

        /// <summary>Large text can need a wider window for the buttons</summary>
        private void WidenForButtons()
        {
            var missing = SetAsDefaultCheckbox.Right + ButtonGap - ForgetButton.Left;
            if (missing > 0)
            {
                var area  = Screen.FromControl(this).WorkingArea;
                var width = Math.Max(Width, Math.Min(Width + missing, area.Width));
                MinimumSize = new Size(width, MinimumSize.Height);
                Width       = width;
                Left        = Math.Max(area.Left, Math.Min(Left, area.Right - width));
            }
        }

        private const int ButtonGap = 6;

        private bool layoutReady;
        private bool arranging;
    }
}
