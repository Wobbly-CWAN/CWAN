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
        public DialogResult ShowYesNoDialog(Form parentForm, string text, string? yesText = null, string? noText = null,
                                            bool defaultNo = false)
        {
            task = new TaskCompletionSource<Tuple<DialogResult, bool>>();

            Util.Invoke(parentForm, () =>
            {
                Setup(text, yesText, noText);
                // CWAN fork: where saying yes removes something, Enter says no
                if (defaultNo)
                {
                    ActiveControl = NoButton;
                }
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
                SetupSuppressable(text, yesText, noText, suppressText);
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

        private void Setup(string text, string? yesText, string? noText)
        {
            var height = CreateGraphics().StringHeight(text, DescriptionLabel.Font, ClientSize.Width - 25) + (2 * 54);
            DescriptionLabel.Text = text;
            DescriptionLabel.TextAlign = text.Contains("\n")
                ? HorizontalAlignment.Left
                : HorizontalAlignment.Center;
            DescriptionLabel.ScrollBars = height < maxHeight
                ? ScrollBars.None
                : ScrollBars.Vertical;
            YesButton.Text = yesText ?? defaultYes;
            NoButton.Text  = noText  ?? defaultNo;
            SuppressCheckbox.Visible = false;
            GiveButtonsTheRow(true);
            ClientSize = new Size(
                ClientSize.Width,
                Math.Min(maxHeight, height)
            );
            ActiveControl = YesButton;
        }

        private void SetupSuppressable(string text, string? yesText, string? noText, string suppressText)
        {
            Setup(text, yesText, noText);
            GiveButtonsTheRow(false);
            SuppressCheckbox.Checked = false;
            SuppressCheckbox.Text = suppressText;
            SuppressCheckbox.Visible = true;
        }

        /// <summary>
        /// CWAN fork: under Mono each half of the row has a fixed width, and a long button
        /// wraps although the checkbox's half is empty
        /// </summary>
        private void GiveButtonsTheRow(bool all)
        {
            if (Platform.IsMono)
            {
                BottomButtonPanel.ColumnStyles[0].Width = all ? 0F   : 50F;
                BottomButtonPanel.ColumnStyles[1].Width = all ? 100F : 50F;
            }
        }

        private static int maxHeight => (int)(Util.TextScaleFactor * 600);
        private TaskCompletionSource<Tuple<DialogResult, bool>>? task;
        private readonly string defaultYes;
        private readonly string defaultNo;
    }
}
