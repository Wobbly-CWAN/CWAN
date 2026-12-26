using System;
using System.Drawing;
using System.Linq;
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
            FitScreen();
            LayoutUnderList();
            WidenForButtons();
        }

        /// <summary>
        /// Scaling can make the window larger than the screen, and then the buttons at the
        /// bottom or the right are out of reach. A window that fits can still open partly
        /// off the screen, so it's moved onto it either way.
        /// </summary>
        private void FitScreen()
        {
            var area = Screen.FromControl(this).WorkingArea;
            if (Width > area.Width || Height > area.Height)
            {
                MinimumSize = new Size(Math.Min(MinimumSize.Width,  area.Width),
                                       Math.Min(MinimumSize.Height, area.Height));
                Size        = new Size(Math.Min(Width,  area.Width),
                                       Math.Min(Height, area.Height));
            }
            Location = new Point(Math.Max(area.Left, Math.Min(Left, area.Right  - Width)),
                                 Math.Max(area.Top,  Math.Min(Top,  area.Bottom - Height)));
        }

        private void LayoutUnderList()
        {
            if (!layoutReady || arranging)
            {
                return;
            }
            arranging = true;
            var bottom = LayoutButtons() - 6;
            var left   = GameInstancesListView.Left;
            var top    = GameInstancesListView.Top;
            var width  = ClientSize.Width - (2 * left);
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

        /// <summary>
        /// Side by side from the right, each as wide as its text needs. What doesn't fit
        /// goes on a row above, the checkbox too.
        /// </summary>
        /// <returns>The top of the highest row</returns>
        private int LayoutButtons()
        {
            var margin = GameInstancesListView.Left;
            var right  = ClientSize.Width - margin;
            var bottom = ClientSize.Height - margin;
            // One row unless the text needs more than the window has
            var oneRow = RowWidth() <= ClientSize.Width;
            foreach (var button in ButtonsFromRight)
            {
                var size = SizeFor(button);
                if (!oneRow && right - size.Width < margin && right < ClientSize.Width - margin)
                {
                    right   = ClientSize.Width - margin;
                    bottom -= size.Height + ButtonGap;
                }
                button.SetBounds(right - size.Width, bottom - size.Height, size.Width, size.Height);
                right = button.Left - ButtonGap;
            }
            if (!oneRow && right < SetAsDefaultCheckbox.Right)
            {
                bottom -= ForgetButton.Height + ButtonGap;
            }
            SetAsDefaultCheckbox.Top = bottom - ((ForgetButton.Height + SetAsDefaultCheckbox.Height) / 2);
            return Math.Min(ForgetButton.Top, SetAsDefaultCheckbox.Top);
        }

        private Size SizeFor(Button button)
        {
            // 12 in the Designer, so this is how much the form was scaled
            var scale = GameInstancesListView.Left / 12f;
            var (minWidth, padding) = button == SelectButton ? (140, 16)
                                      // Room for the arrow
                                    : button == AddNewButton ? (160, 32)
                                                             : (80, 16);
            var text = TextRenderer.MeasureText(button.Text, button.Font);
            return new Size(Math.Max((int)(minWidth * scale), text.Width + (int)(padding * scale)),
                            Math.Max((int)(23 * scale), text.Height + 7));
        }

        /// <summary>How wide the inside of the window must be for the checkbox and all buttons side by side</summary>
        private int RowWidth()
            => SetAsDefaultCheckbox.Right + GameInstancesListView.Left
               + ButtonsFromRight.Sum(button => SizeFor(button).Width + ButtonGap);

        /// <summary>Large text can need a wider window for the buttons</summary>
        private void WidenForButtons()
        {
            var missing = RowWidth() - ClientSize.Width;
            if (missing > 0)
            {
                var area  = Screen.FromControl(this).WorkingArea;
                var width = Math.Max(Width, Math.Min(Width + missing, area.Width));
                MinimumSize = new Size(width, MinimumSize.Height);
                Width       = width;
                Left        = Math.Max(area.Left, Math.Min(Left, area.Right - width));
            }
        }

        private Button[] ButtonsFromRight
            => new Button[] { SelectButton, AddNewButton, RenameButton, ForgetButton };

        private const int ButtonGap = 6;

        private bool layoutReady;
        private bool arranging;
    }
}
