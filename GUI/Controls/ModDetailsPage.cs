using System;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: a mod's details on a page of their own, with the way back over them
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public class ModDetailsPage : UserControl
    {
        public ModDetailsPage()
        {
            SuspendLayout();
            Info = new ModInfo()
            {
                Dock     = DockStyle.Fill,
                Wide     = true,
                TabIndex = 1,
            };
            Header = new WrapBar() { TabIndex = 0 };

            PageHeader.StyleBack(BackButton, toolTip);
            BackButton.Click += (sender, e) => Back?.Invoke();
            PageHeader.StyleTitle(TitleLabel);
            toolTip.ScaleFonts();

            // No tooltips and nothing that needs a window here (Mono)
            InstallButton.Text       = Properties.Resources.ModDetailsInstall;
            InstallButton.Accent     = QueuePanel.ApplyBack;
            InstallButton.AccentFore = Color.White;
            UpdateButton.Accent      = UpdateButtonCell.updateBack;
            RemoveButton.Text        = Properties.Resources.ModDetailsRemove;
            UndoButton.Text          = Properties.Resources.QueueUndo;
            InstallButton.Click     += (sender, e) => Press(() => InstallClicked?.Invoke());
            UpdateButton.Click      += (sender, e) => Press(() => UpdateClicked?.Invoke());
            RemoveButton.Click      += (sender, e) => Press(() => RemoveClicked?.Invoke());
            UndoButton.Click        += (sender, e) => Press(() =>
            {
                if (actions?.Undo is ModChange ch)
                {
                    UndoClicked?.Invoke(ch);
                }
            });
            ManualButton.Text        = Properties.Resources.ModDetailsManual;
            ManualButton.Visible     = false;
            ManualButton.Click      += (sender, e) =>
            {
                if (manual != null)
                {
                    OpenUrl(manual.ToString());
                }
            };
            StatusLabel.AutoSize     = false;
            StatusLabel.AutoEllipsis = true;
            StatusLabel.UseMnemonic  = false;
            StatusLabel.TextAlign    = ContentAlignment.MiddleLeft;
            StatusLabel.ForeColor    = SystemColors.ControlText;
            StatusLabel.ScaleFontsNoHandle();

            var headerItems = new Control[]
            {
                BackButton, TitleLabel, StatusLabel, InstallButton, UpdateButton, RemoveButton, UndoButton,
                ManualButton,
            };
            for (int i = 0; i < headerItems.Length; ++i)
            {
                headerItems[i].TabIndex = i;
            }
            Header.Controls.AddRange(headerItems);
            Header.Stretch    = TitleLabel;
            Header.MinStretch = 200;

            ByLabel.AutoSize     = false;
            ByLabel.AutoEllipsis = true;
            ByLabel.UseMnemonic  = false;
            ByLabel.Dock         = DockStyle.Top;
            ByLabel.TextAlign    = ContentAlignment.MiddleLeft;
            ByLabel.ForeColor    = SystemColors.ControlText;
            ByLabel.Visible      = false;
            ByLabel.ScaleFontsNoHandle();
            // It stays under the title, wherever the header puts that
            Header.Layout       += (sender, e) => IndentByLine();

            // Docked controls are laid out last to first, so the header is on top
            Controls.Add(Info);
            Controls.Add(ByLabel);
            Controls.Add(Header);
            ResumeLayout(false);
        }

        public event Action? Back;
        public event Action? InstallClicked;
        public event Action? UpdateClicked;
        public event Action? RemoveClicked;
        public event Action<ModChange>? UndoClicked;

        /// <summary>Milliseconds, for telling a double click on a button</summary>
        internal Func<long> Clock = () => DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond;

        /// <summary>Opens the manual; tests replace it</summary>
        internal Action<string> OpenUrl = url => Utilities.ProcessStartURL(url);

        public event Action<GUIMod>? OnDownloadClick
        {
            add    => Info.OnDownloadClick += value;
            remove => Info.OnDownloadClick -= value;
        }

        public event Action<SavedSearch, bool>? OnChangeFilter
        {
            add    => Info.OnChangeFilter += value;
            remove => Info.OnChangeFilter -= value;
        }

        public event Action<CkanModule>? ModuleDoubleClicked
        {
            add    => Info.ModuleDoubleClicked += value;
            remove => Info.ModuleDoubleClicked -= value;
        }

        public event Action<ModuleTag>? ShowHideTag
        {
            add    => Info.ShowHideTag += value;
            remove => Info.ShowHideTag -= value;
        }

        public event Action<ModuleLabel>? AddRemoveModuleLabel
        {
            add    => Info.AddRemoveModuleLabel += value;
            remove => Info.AddRemoveModuleLabel -= value;
        }

        public ModInfo Info { get; }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public GUIMod? SelectedModule
        {
            get => Info.SelectedModule;
            set
            {
                TitleLabel.Text    = value == null ? ""
                                                   : EditionTexts.WithName(value.Name, value.Edition);
                Info.SelectedModule = value;
                ByLabel.Text        = AuthorTexts.ByLine(value?.Authors);
                // Read here, as the colour mode is set by now
                ByLabel.ForeColor   = DarkTheme.Tiles.Dim;
                // Not ByLabel.Visible: it reads false under a hidden page
                ByLabel.Visible     = ByLabel.Text.Length > 0;
                toolTip.SetToolTip(ByLabel, ByLabel.Text);

                var address = value?.Module.resources?.manual;
                manual = address is { IsAbsoluteUri: true }
                         && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp)
                             ? address
                             : null;
                toolTip.SetToolTip(ManualButton, manual?.ToString() ?? "");
                if (actions is DetailsActions a)
                {
                    SetActions(a);
                }
                else
                {
                    ManualButton.Visible = manual != null;
                }
            }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public ModMedia? Media
        {
            get => Info.Media;
            set => Info.Media = value;
        }

        public void MediaChanged() => Info.MediaChanged();

        public void FocusBack() => BackButton.Focus();

        public void FocusActions()
            => (ActionButtons.FirstOrDefault(b => b.Visible) ?? BackButton).Focus();

        /// <summary>Show the buttons for the mod's state. A press leaves the focus on the page.</summary>
        internal void SetActions(DetailsActions a)
        {
            var hadFocus = IsHandleCreated && ActionButtons.Any(b => b.Focused);

            actions               = a;
            UpdateButton.Text     = a.UpdateText;
            StatusLabel.Text      = a.Status;
            StatusLabel.ForeColor = a.Conflict ? QueuePanel.ConflictColor : SystemColors.ControlText;

            var wanted = new (Control control, bool show)[]
            {
                (StatusLabel,   a.Status.Length > 0),
                (InstallButton, a.Kind == DetailsActionKind.Install),
                (UpdateButton,  a.Kind == DetailsActionKind.UpdateAndRemove),
                (RemoveButton,  a.Kind is DetailsActionKind.Remove or DetailsActionKind.UpdateAndRemove),
                (UndoButton,    a.Kind == DetailsActionKind.Queued && a.Undo != null),
                (ManualButton,  manual != null),
            };

            Header.SuspendLayout();
            // Assigned even if unchanged: under a hidden page, Visible reads false whatever was set
            foreach (var (control, show) in wanted)
            {
                if (show)
                {
                    control.Visible = true;
                }
            }
            if (hadFocus)
            {
                // Before the focused button is hidden, or WinForms moves the focus by itself
                (wanted.Where(w => w.show && ActionButtons.Contains(w.control))
                       .Select(w => w.control)
                       .FirstOrDefault() ?? BackButton).Focus();
            }
            foreach (var (control, show) in wanted)
            {
                if (!show)
                {
                    control.Visible = false;
                }
            }
            Header.RightFrom = wanted.Where(w => w.show)
                                     .Select(w => w.control)
                                     .FirstOrDefault();
            SizeStatus();
            Header.ResumeLayout();
            Header.PerformLayout();
        }

        private BarButton[] ActionButtons
            => new BarButton[] { InstallButton, UpdateButton, RemoveButton, UndoButton };

        private void Press(Action action)
        {
            var now = Clock();
            // Mono sends a click for both halves of a double click, and Undo appears where Install was
            if (now - lastActionClick >= SystemInformation.DoubleClickTime)
            {
                lastActionClick = now;
                action();
            }
        }

        private void IndentByLine()
        {
            var padding = new Padding(TitleLabel.Left, 0, 0, 0);
            if (ByLabel.Padding != padding)
            {
                ByLabel.Padding = padding;
            }
        }

        private void SizeStatus()
        {
            var width = TextRenderer.MeasureText(StatusLabel.Text, StatusLabel.Font, Size.Empty,
                                                 TextFormatFlags.NoPrefix).Width
                        + (int)(8 * scale);
            var size  = new Size(Math.Min(width, Math.Max(0, Header.ClientSize.Width - (int)(8 * scale))),
                                 StatusLabel.Font.Height + (int)(8 * scale));
            if (StatusLabel.Size != size)
            {
                StatusLabel.Size = size;
            }
        }

        internal void ApplyScale(float s)
        {
            scale = s;
            TitleLabel.Height = TitleLabel.Font.Height + (int)(8 * s);
            ByLabel.Height    = ByLabel.Font.Height + (int)(6 * s);
            IndentByLine();
            SizeStatus();
            Header.ApplyScale(s);
        }

        protected override void OnSystemColorsChanged(EventArgs e)
        {
            base.OnSystemColorsChanged(e);
            ByLabel.ForeColor = DarkTheme.Tiles.Dim;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // Resized while being constructed
            if (Header != null)
            {
                SizeStatus();
            }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible)
            {
                // Before the page is shown, the bar counts hidden buttons too
                Header.PerformLayout();
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyScale(Util.ScaleOf(this) * Util.TextScaleFactor);
        }

        #if NET5_0_OR_GREATER
        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            ApplyScale(Util.ScaleOf(this) * Util.TextScaleFactor);
        }
        #endif

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            // CWAN fork: Mono sends the wheel to the focused control, and the header isn't inside Info.
            // With the focus inside Info, Info has scrolled already.
            if (!Info.ContainsFocus && !(e is HandledMouseEventArgs { Handled: true }))
            {
                Info.ScrollPage(e.Delta);
                if (e is HandledMouseEventArgs handled)
                {
                    handled.Handled = true;
                }
            }
            base.OnMouseWheel(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Escape:
                case Keys.Alt | Keys.Left:
                    Back?.Invoke();
                    return true;

                default:
                    return base.ProcessCmdKey(ref msg, keyData);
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

        private readonly WrapBar   Header;
        private readonly BarButton BackButton       = new BarButton();
        private readonly Label     TitleLabel       = new Label();
        private readonly Label     ByLabel          = new Label();
        private readonly ToolTip   toolTip          = new ToolTip();
        private readonly Label     StatusLabel      = new Label();
        private readonly BarButton InstallButton    = new BarButton();
        private readonly BarButton UpdateButton     = new BarButton();
        private readonly BarButton RemoveButton     = new BarButton();
        private readonly BarButton UndoButton       = new BarButton();
        private readonly BarButton ManualButton     = new BarButton();
        private Uri? manual;

        private DetailsActions? actions;
        private float           scale           = 1;
        private long            lastActionClick = long.MinValue / 2;
    }
}
