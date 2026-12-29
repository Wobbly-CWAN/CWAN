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

            BackButton.Text   = Properties.Resources.ModDetailsBack;
            BackButton.Click += (sender, e) => Back?.Invoke();
            foreach (var (button, glyph, key, click) in new (BarButton, Image, string, Action)[]
            {
                (NavBackButton,    EmbeddedImages.backward,
                 "NavBackwardToolButton.ToolTipText", () => NavBack?.Invoke()),
                (NavForwardButton, EmbeddedImages.forward,
                 "NavForwardToolButton.ToolTipText",  () => NavForward?.Invoke()),
            })
            {
                button.Glyph          = glyph;
                button.AccessibleName = ManageMods.OldText(key);
                button.Enabled        = false;
                button.Click         += (sender, e) => click();
                toolTip.SetToolTip(button, ManageMods.OldText(key));
            }
            TitleLabel.AutoSize     = false;
            TitleLabel.AutoEllipsis = true;
            TitleLabel.UseMnemonic  = false;
            TitleLabel.TextAlign    = ContentAlignment.MiddleLeft;
            TitleLabel.ForeColor    = SystemColors.ControlText;
            // Bigger before scaling, or Mono measures it short
            TitleLabel.Font = new Font(TitleLabel.Font.FontFamily, TitleLabel.Font.Size * 1.3f,
                                       FontStyle.Bold);
            TitleLabel.ScaleFontsNoHandle();
            toolTip.ScaleFonts();

            var headerItems = new Control[] { BackButton, NavBackButton, NavForwardButton, TitleLabel };
            for (int i = 0; i < headerItems.Length; ++i)
            {
                headerItems[i].TabIndex = i;
            }
            Header.Controls.AddRange(headerItems);
            Header.Stretch    = TitleLabel;
            Header.MinStretch = 200;

            // Docked controls are laid out last to first, so the header is on top
            Controls.Add(Info);
            Controls.Add(Header);
            ResumeLayout(false);
        }

        public event Action? Back;
        public event Action? NavBack;
        public event Action? NavForward;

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
                TitleLabel.Text    = value?.Name ?? "";
                Info.SelectedModule = value;
            }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public ModMedia? Media
        {
            get => Info.Media;
            set => Info.Media = value;
        }

        public void MediaChanged() => Info.MediaChanged();

        /// <summary>Whether the arrows have somewhere to go</summary>
        public void SetNav(bool back, bool forward)
        {
            NavBackButton.Enabled    = back;
            NavForwardButton.Enabled = forward;
        }

        public void FocusBack() => BackButton.Focus();

        internal void ApplyScale(float s)
        {
            TitleLabel.Height = TitleLabel.Font.Height + (int)(8 * s);
            Header.ApplyScale(s);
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
                    Back?.Invoke();
                    return true;

                case Keys.Alt | Keys.Left:
                    NavBack?.Invoke();
                    return true;

                case Keys.Alt | Keys.Right:
                    NavForward?.Invoke();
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
        private readonly BarButton NavBackButton    = new BarButton();
        private readonly BarButton NavForwardButton = new BarButton();
        private readonly Label     TitleLabel       = new Label();
        private readonly ToolTip   toolTip          = new ToolTip();
    }
}
