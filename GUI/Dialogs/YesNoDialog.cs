using System;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using CKAN.GUI.Attributes;

namespace CKAN.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class YesNoDialog : Form
    {
        public YesNoDialog()
        {
            InitializeComponent();
            this.ScaleFonts();
            defaultYes = YesButton.Text;
            defaultNo  = NoButton.Text;
        }

        [ForbidGUICalls]
        public DialogResult ShowYesNoDialog(Form parentForm, string text, string? yesText = null, string? noText = null)
        {
            task = new TaskCompletionSource<Tuple<DialogResult, bool>>();

            Util.Invoke(parentForm, () =>
            {
                Setup(text, yesText, noText);
                task.SetResult(new Tuple<DialogResult, bool>(ShowDialog(parentForm), SuppressCheckbox.Checked));
            });

            return task.Task.Result.Item1;
        }

        [ForbidGUICalls]
        public Tuple<DialogResult, bool> ShowSuppressableYesNoDialog(Form parentForm, string text, string suppressText, string? yesText = null, string? noText = null)
        {
            task = new TaskCompletionSource<Tuple<DialogResult, bool>>();

            Util.Invoke(parentForm, () =>
            {
                Setup(text, yesText, noText, suppressText);
                task.SetResult(new Tuple<DialogResult, bool>(ShowDialog(parentForm), SuppressCheckbox.Checked));
            });

            return task.Task.Result;
        }

        /// <summary>CWAN fork: ask without a main window, for "cwan play" from a shortcut</summary>
        public DialogResult ShowAlone(string text, string yesText, string noText)
        {
            Text            = Meta.ProductName;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox     = false;
            MaximizeBox     = false;
            ShowInTaskbar   = true;
            StartPosition   = FormStartPosition.CenterScreen;
            TopMost         = true;
            Setup(text, yesText, noText);
            Shown += (sender, e) =>
            {
                // The shortcut starts CWAN minimised, and Windows may do that to its first window
                WindowState = FormWindowState.Normal;
                Activate();
            };
            return ShowDialog();
        }

        private void Setup(string text, string? yesText, string? noText, string? suppressText = null)
        {
            int estimate;
            using (var g = CreateGraphics())
            {
                estimate = g.StringHeight(text, DescriptionLabel.Font, ClientSize.Width - 25) + (2 * 54);
            }
            DescriptionLabel.ScrollBars = ScrollBars.None;
            DescriptionLabel.Text = text;
            DescriptionLabel.TextAlign = text.Contains("\n")
                ? HorizontalAlignment.Left
                : HorizontalAlignment.Center;
            YesButton.Text = yesText ?? defaultYes;
            NoButton.Text  = noText  ?? defaultNo;
            SuppressCheckbox.Visible = suppressText != null;
            if (suppressText != null)
            {
                SuppressCheckbox.Checked = false;
                SuppressCheckbox.Text = suppressText;
            }
            ClientSize = new Size(ClientSize.Width, Math.Min(maxHeight, estimate));
            PerformLayout();
            // The buttons can wrap to a second row, so ask the bottom panel how tall it is
            var (height, scroll) = FitHeight(estimate,
                                             WrappedHeight(DescriptionLabel),
                                             panel1.Top + BottomButtonPanel.Height,
                                             maxHeight);
            ClientSize = new Size(ClientSize.Width, height);
            PerformLayout();
            // Never let the buttons cover the end of the text
            panel1.Height = BottomButtonPanel.Top - panel1.Top;
            DescriptionLabel.ScrollBars = scroll
                ? ScrollBars.Vertical
                : ScrollBars.None;
            ActiveControl = YesButton;
        }

        /// <summary>
        /// CWAN fork: how tall the text is as the box itself wraps it, long paths included.
        /// Graphics.MeasureString can come out too low for those.
        /// </summary>
        private static int WrappedHeight(TextBox box)
        {
            if (box.TextLength == 0)
            {
                return 0;
            }
            // Only a box with a handle wraps its text
            _ = box.Handle;
            return box.GetPositionFromCharIndex(box.TextLength - 1).Y
                   - box.GetPositionFromCharIndex(0).Y
                   + box.Font.Height
                   + 4;
        }

        /// <summary>
        /// CWAN fork: the dialog's height, and whether its text needs a scrollbar
        /// </summary>
        /// <param name="estimate">The height guessed from the text, never gone below up to the maximum</param>
        /// <param name="textHeight">The height of the wrapped text</param>
        /// <param name="chrome">The height of everything around the text</param>
        /// <param name="maximum">The tallest the dialog gets</param>
        internal static (int height, bool scroll) FitHeight(int estimate, int textHeight,
                                                            int chrome,   int maximum)
        {
            var needed = textHeight + chrome;
            var height = Math.Min(maximum, Math.Max(estimate, needed));
            return (height, estimate >= maximum || needed > height);
        }

        private static int maxHeight => (int)(Util.TextScaleFactor * 600);
        private TaskCompletionSource<Tuple<DialogResult, bool>>? task;
        private readonly string defaultYes;
        private readonly string defaultNo;
    }
}
