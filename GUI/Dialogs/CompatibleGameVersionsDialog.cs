using System;
using System.Linq;
using System.ComponentModel;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Drawing;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using CKAN.Versioning;

namespace CKAN.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class CompatibleGameVersionsDialog : Form
    {
        private readonly GameInstance _inst;

        /// <summary>
        /// Initialize the compatible game versions dialog
        /// </summary>
        /// <param name="inst">Game instance</param>
        /// <param name="centerScreen">true to center the dialog on the screen, false to center on the parent</param>
        public CompatibleGameVersionsDialog(GameInstance inst, bool centerScreen)
        {
            _inst = inst;
            InitializeComponent();
            WarningLabel.ForeColor = QueuePanel.ErrorColor;
            this.ScaleFonts();

            if (centerScreen)
            {
                StartPosition = FormStartPosition.CenterScreen;
            }

            var compatibleVersions = inst.CompatibleVersions;

            ActualGameVersionLabel.Text  = inst.Version()
                                               ?.ToString()
                                               ?? Properties.Resources.CompatibleGameVersionsDialogNone;
            ActualInstancePathLabel.Text = Platform.FormatPath(inst.GameDir);
            var knownVersions = inst.Game.KnownVersions;
            var majorVersions = MajorVersions(knownVersions).ToArray();
            var compatibleVersionsLeftOthers = compatibleVersions.Except(knownVersions)
                                                                 .Except(majorVersions)
                                                                 .ToArray();

            SortAndAddVersionsToList(compatibleVersionsLeftOthers, compatibleVersions);
            SortAndAddVersionsToList(majorVersions,                compatibleVersions);
            SortAndAddVersionsToList(knownVersions,                compatibleVersions);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            ClearSelectionButton.SizeChanged                 += (sender, args) => MakeRoomForClearSelection();
            AddVersionToListButton.SizeChanged               += (sender, args) => MakeRoomForClearSelection();
            SaveButton.SizeChanged                           += (sender, args) => MakeRoomForClearSelection();
            CancelChooseCompatibleVersionsButton.SizeChanged += (sender, args) => MakeRoomForClearSelection();
            MakeRoomForClearSelection();
            // Nothing covers them
            CancelChooseCompatibleVersionsButton.BringToFront();
            SaveButton.BringToFront();
        }

        /// <summary>
        /// CWAN fork: large text makes "Clear selection" wider, over what is right of it,
        /// and the buttons taller and wider, over the list, the edge and each other
        /// </summary>
        private void MakeRoomForClearSelection()
        {
            if (makingRoom)
            {
                return;
            }
            makingRoom = true;
            var scale = Util.ScaleOf(this);
            var g6    = (int)Math.Round(6  * scale);
            var m12   = (int)Math.Round(12 * scale);

            var dx        = Math.Max(0, ClearSelectionButton.Right + g6 - AddVersionLabel.Left);
            var box       = AddVersionToListTextBox.Bounds;
            var add       = AddVersionToListButton.Left;
            var overshoot = AddVersionToListButton.Right + dx + m12 - MainContentsPanel.ClientSize.Width;
            if (dx > 0 || overshoot > 0)
            {
                if (overshoot > 0)
                {
                    Width += overshoot;
                }
                // After widening, which moves what is anchored to the right
                AddVersionLabel.Left        += dx;
                AddVersionToListTextBox.SetBounds(box.X + dx, AddVersionToListTextBox.Top,
                                                  box.Width, AddVersionToListTextBox.Height);
                AddVersionToListButton.Left  = add + dx;
            }

            // The buttons at the bottom grow upwards
            var top = Math.Min(ClearSelectionButton.Top, AddVersionToListButton.Top);
            var up  = SelectedVersionsCheckedListBox.Bottom + g6 - top;
            if (up > 0)
            {
                SelectedVersionsCheckedListBox.Height -= up;
            }

            var want = SaveButton.Left - g6 - CancelChooseCompatibleVersionsButton.Width;
            if (CancelChooseCompatibleVersionsButton.Left > want)
            {
                CancelChooseCompatibleVersionsButton.Left = want;
            }
            makingRoom = false;
        }

        private bool makingRoom;

        /// <summary>
        /// Open the user guide when the user presses F1
        /// </summary>
        protected override void OnHelpRequested(HelpEventArgs evt)
        {
            evt.Handled = Util.TryOpenWebPage(HelpURLs.CompatibleGameVersions);
        }

        /// <summary>
        /// Open the user guide when the user clicks the help button
        /// </summary>
        protected override void OnHelpButtonClicked(CancelEventArgs evt)
        {
            evt.Cancel = Util.TryOpenWebPage(HelpURLs.CompatibleGameVersions);
        }

        private void ShowMessage(string msg)
        {
            if (string.IsNullOrEmpty(msg))
            {
                MessageLabel.Text = "";
                MessageLabel.Visible = false;
            }
            else
            {
                MessageLabel.Text = msg;
                MessageLabel.Visible = true;
                MessageLabel.Height = CreateGraphics().LabelStringHeight(MessageLabel);
                Height += MessageLabel.Height;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (MessageLabel.Visible)
            {
                MessageLabel.Height = CreateGraphics().LabelStringHeight(MessageLabel);
            }
        }

        private void CompatibleGameVersionsDialog_Shown(object? sender, EventArgs? e)
        {
            if (_inst.CompatibleVersionsAreFromDifferentGameVersion)
            {
                CancelChooseCompatibleVersionsButton.Visible = false;
                if (_inst.GameVersionWhenCompatibleVersionsWereStored == null)
                {
                    ShowMessage(Properties.Resources.CompatibleGameVersionsDialogDefaultedDetails);
                }
                else
                {
                    ActualGameVersionLabel.Text = string.Format(
                        Properties.Resources.CompatibleGameVersionsDialogVersionDetails,
                        _inst.Version(),
                        _inst.GameVersionWhenCompatibleVersionsWereStored);
                    ActualGameVersionLabel.ForeColor = QueuePanel.ErrorColor;
                    ShowMessage(Properties.Resources.CompatibleGameVersionsDialogGameUpdatedDetails);
                }
            }
        }

        private static IEnumerable<GameVersion> MajorVersions(IReadOnlyCollection<GameVersion> knownVersions)
            => knownVersions.Select(v => v.ToVersionRange().Lower.Value)
                            .Select(v => new GameVersion(v.Major, v.Minor))
                            .Distinct();

        private void SortAndAddVersionsToList(IReadOnlyCollection<GameVersion> versions,
                                              IReadOnlyCollection<GameVersion> compatibleVersions)
        {
            foreach (var version in versions.Where(v => v != _inst.Version())
                                            .Reverse())
            {
                SelectedVersionsCheckedListBox.Items.Add(version, compatibleVersions.Contains(version));
            }
        }

        private void AddVersionToListButton_Click(object? sender, EventArgs? e)
        {
            if (AddVersionToListTextBox.Text.Length == 0)
            {
                return;
            }
            if (AddVersionToListTextBox.Text.Equals("any",
                                                    StringComparison.CurrentCultureIgnoreCase))
            {
                MessageBox.Show(Properties.Resources.CompatibleGameVersionsDialogInvalidFormat,
                                Properties.Resources.CompatibleGameVersionsDialogErrorTitle,
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Error);
                return;
            }
            try
            {
                var version = GameVersion.Parse(AddVersionToListTextBox.Text);
                SelectedVersionsCheckedListBox.Items.Insert(0, version);
            }
            catch (FormatException)
            {
                MessageBox.Show(Properties.Resources.CompatibleGameVersionsDialogInvalidFormat,
                                Properties.Resources.CompatibleGameVersionsDialogErrorTitle,
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Error);
            }
        }

        private void ClearSelectionButton_Click(object? sender, EventArgs? e)
        {
            foreach (int index in SelectedVersionsCheckedListBox.CheckedIndices
                                                                .OfType<int>()
                                                                .ToArray())
            {
                SelectedVersionsCheckedListBox.SetItemChecked(index, false);
            }
        }

        private void CancelButton_Click(object? sender, EventArgs? e)
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }

        private void SaveButton_Click(object? sender, EventArgs? e)
        {
            _inst.SetCompatibleVersions(SelectedVersionsCheckedListBox.CheckedItems
                                                                      .Cast<GameVersion>()
                                                                      .ToList());

            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
