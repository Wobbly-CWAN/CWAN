using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// A control for displaying and editing a search of mods.
    /// Contains several separate fields for searching different properties,
    /// plus a combined field that represents them all in a special syntax.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class EditModSearch : UserControl
    {
        /// <summary>
        /// Initialize a mod search editing control
        /// </summary>
        public EditModSearch()
        {
            InitializeComponent();

            ToolTip.SetToolTip(ExpandButton, Properties.Resources.EditModSearchTooltipExpandButton);
            ToolTip.ScaleFonts();

            // CWAN fork: names for a screen reader, or the box is "Or:" after the hidden label
            ExpandButton.AccessibleName          = Properties.Resources.EditModSearchExpandName;
            FilterCombinedTextBox.AccessibleName = Properties.Resources.EditModSearchBoxName;

            // TextBox resizes unpredictably at runtime, so we need special logic
            // to line up the button with it
            ExpandButton.Top    = FilterCombinedTextBox.Top;
            ExpandButton.Height = ExpandButton.Width = FilterCombinedTextBox.Height;
            // CWAN fork: CentreRow places them up and down
            FilterCombinedTextBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            ExpandButton.Anchor          = AnchorStyles.Top | AnchorStyles.Right;
            FilterCombinedTextBox.SizeChanged += (sender, e) => CentreRow();

            handler = Util.Debounce<EventArgs>(ImmediateHandler,
                                               SkipDelayIf,
                                               AbortIf,
                                               DelayedHandler);

            // Sharing handler combines the delay from both events
            FilterCombinedTextBox.TextChanged += (sender, e) => handler(sender, e);
            FilterCombinedTextBox.KeyDown     += (sender, e) => handler(sender, e);
        }

        /// <summary>
        /// Clear the input fields
        /// </summary>
        public void Clear()
        {
            FilterCombinedTextBox.Text = "";
        }

        /// <summary>
        /// Toggle whether the detailed controls are shown or hidden.
        /// </summary>
        public void ExpandCollapse()
        {
            ExpandButton.Checked = !ExpandButton.Checked;
        }

        /// <summary>
        /// Event fired when a search needs to be executed.
        /// </summary>
        public event Action<EditModSearch, ModSearch?>? ApplySearch;

        /// <summary>
        /// Event fired when user wants to switch focus away from this control.
        /// </summary>
        public event Action? SurrenderFocus;

        public event Action<string>? ShowError;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public ModSearch? Search
        {
            get => currentSearch;
            set
            {
                currentSearch = value;
                SearchToEditor();
                FilterCombinedTextBox.Text = currentSearch?.Combined ?? "";
            }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ShowLabel
        {
            set
            {
                FilterCombinedLabel.Visible = value;
                FilterOrLabel.Visible = !value;
                // CWAN fork: the name goes with the label shown
                FilterCombinedTextBox.AccessibleName = value ? Properties.Resources.EditModSearchBoxName
                                                             : Properties.Resources.EditModSearchOrName;
            }
        }

        /// <summary>CWAN fork: the search box's width, and the least it shrinks to</summary>
        internal int BoxWidth => FilterCombinedTextBox.Width;
        internal int BoxLeast => FilterCombinedTextBox.MinimumSize.Width;

        public Point ButtonLocation => Location + (Size)ExpandButton.Location;
        public Size  ButtonSize     => ExpandButton.Size;

        public void CloseSearch(Point screenCoords)
        {
            // Treat the entire main window as an uncheck button, and let
            // the actual checkbox handle unchecking itself
            var bounds = new Rectangle(ExpandButton.PointToScreen(new Point(0, 0)),
                                       ExpandButton.Size);
            if (!bounds.Contains(screenCoords))
            {
                ExpandButton.Checked = false;
            }
        }

        public void ParentMoved()
        {
            FormGeometryChanged();
        }

        /// <summary>
        /// CWAN fork: the height of the toolbar's buttons; the label, the box and its button sit in the middle
        /// </summary>
        internal void AlignRow(int rowHeight)
        {
            rowH = rowHeight;
            CentreRow();
        }

        private void CentreRow()
        {
            if (rowH <= 0 || centring)
            {
                return;
            }
            centring = true;
            try
            {
                var h = Math.Max(rowH, FilterCombinedTextBox.Height);
                if (Height != h)
                {
                    Height = h;
                }
                var top = (h - FilterCombinedTextBox.Height) / 2;
                if (FilterCombinedTextBox.Top != top)
                {
                    FilterCombinedTextBox.Top = top;
                }
                if (ExpandButton.Top != top)
                {
                    ExpandButton.Top = top;
                }
                if (ExpandButton.Height != FilterCombinedTextBox.Height)
                {
                    ExpandButton.Height = FilterCombinedTextBox.Height;
                }
                foreach (var label in new Label[] { FilterCombinedLabel, FilterOrLabel })
                {
                    var y = (h - label.Height) / 2;
                    if (label.Top != y)
                    {
                        label.Top = y;
                    }
                }
            }
            finally
            {
                centring = false;
            }
        }

        private int  rowH;
        private bool centring;

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            CentreRow();
            FormGeometryChanged();
        }

        private bool       suppressSearch = false;
        private ModSearch? currentSearch  = null;

        private void ImmediateHandler(object? sender, EventArgs? e)
        {
            try
            {
                switch (e)
                {
                    case KeyEventArgs keyEvt:
                        switch (keyEvt.KeyCode)
                        {
                            // Switch focus from filters to mod list on enter, down, or pgdn
                            case Keys.Up:
                            case Keys.Down:
                            case Keys.PageUp:
                            case Keys.PageDown:
                                keyEvt.Handled = true;
                                SurrenderFocus?.Invoke();
                                return;
                        }
                        break;
                }
                if (Main.Instance?.CurrentInstance is GameInstance inst)
                {
                    // Sync the search boxes immediately
                    currentSearch = ModSearch.Parse(ModuleLabelList.ModuleLabels, inst, FilterCombinedTextBox.Text);
                }
                Util.Invoke(this, SearchToEditor);
            }
            catch (Kraken k)
            {
                ShowError?.Invoke(k.Message);
            }
        }

        private bool SkipDelayIf(object? sender, EventArgs? e)
        {
            if (e == null)
            {
                // The tri state search controls don't pass their events to us,
                // and we want immediate handling for them
                return true;
            }
            switch (e) {
                case KeyEventArgs keyEvt:
                    switch (keyEvt.KeyCode)
                    {
                        // Refresh immediately if user presses enter
                        case Keys.Enter:
                            keyEvt.Handled = true;
                            keyEvt.SuppressKeyPress = true;
                            return true;

                        // Let the runtime update the text box first for any other keys
                        default:
                            return false;
                    }
            }
            // Always refresh immediately on clear
            return string.IsNullOrEmpty(FilterCombinedTextBox.Text)
                // Or if the plain text search is long enough to return few enough results to be fast
                || (currentSearch?.Name.Length ?? 0) > 4;
        }

        private bool AbortIf(object? sender, EventArgs? e) => suppressSearch;

        private void DelayedHandler(object? sender, EventArgs? e)
        {
            ApplySearch?.Invoke(this, currentSearch);
        }

        /// <summary>
        /// Allow multiple changes to the filter criteria before automatically
        /// refreshing the display. Refresh may take longer than the time between key strokes,
        /// which makes the UI seem unresponsive or buggy:
        /// http://mono.1490590.n4.nabble.com/Incorrect-missing-and-duplicate-keypress-events-td4658863.html
        /// </summary>
        private readonly EventHandler<EventArgs> handler;

        private void ExpandButton_CheckedChanged(object? sender, EventArgs? e)
        {
            ExpandButton.Text = ExpandButton.Checked ? "▴" : "▾";
            DoLayout(ExpandButton.Checked);
        }

        private void DoLayout(bool expanded)
        {
            FormGeometryChanged();
            SearchDetails.Visible = expanded;
            if (SearchDetails.Visible)
            {
                SearchDetails.SetFocus();
            }
        }

        private void FormGeometryChanged()
        {
            SearchDetails.Location = PointToScreen(new Point(
                FilterCombinedTextBox.Left,
                FilterCombinedTextBox.Top + FilterCombinedTextBox.Height - 1
            ));
            // Fit dropdown from left edge of text box to right edge of button
            SearchDetails.Width = Math.Max(SearchDetails.NeededWidth,
                ExpandButton.Left + ExpandButton.Width
                    - FilterCombinedTextBox.Left);
        }

        private void SearchToEditor()
        {
            suppressSearch = true;
            SearchDetails.PopulateSearch(currentSearch);
            suppressSearch = false;
        }

        private void SearchDetails_ApplySearch(object? sender, EventArgs e)
        {
            if (suppressSearch)
            {
                return;
            }

            currentSearch = SearchDetails.CurrentSearch();
            suppressSearch = true;
                FilterCombinedTextBox.Text = currentSearch?.Combined ?? "";
            suppressSearch = false;
            handler(sender, e);
        }

        private void SearchDetails_SurrenderFocus()
        {
            SurrenderFocus?.Invoke();
        }

        protected override void OnLeave(EventArgs e)
        {
            ExpandButton.Checked = false;
        }

        private void FilterTextBox_Enter(object? sender, EventArgs? e)
        {
            (sender as TextBox)?.SelectAll();
        }
    }
}
