using System;
using System.Drawing;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the queue as one line at the bottom, in a window too narrow for the list
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    internal class QueueStrip : UserControl
    {
        public QueueStrip()
        {
            BackColor = Util.DarkColors ? UpdateButtonCell.queuedBack : SystemColors.Info;
            ForeColor = Util.DarkColors ? Color.White : SystemColors.InfoText;

            CountLabel = new Label()
            {
                Dock         = DockStyle.Fill,
                AutoEllipsis = true,
                UseMnemonic  = false,
                Margin       = new Padding(0),
                TextAlign    = ContentAlignment.BottomLeft,
            };
            DetailLabel = new Label()
            {
                Dock         = DockStyle.Fill,
                AutoEllipsis = true,
                UseMnemonic  = false,
                Margin       = new Padding(0),
                TextAlign    = ContentAlignment.TopLeft,
            };
            ShowButton  = MakeButton(Properties.Resources.QueueShow, 0);
            QueuePanel.StylePlainButton(ShowButton);
            ApplyButton = MakeButton(Properties.Resources.QueueStripApply, 1);
            ShowButton.Click  += (sender, e) => ShowQueue?.Invoke();
            ApplyButton.Click += (sender, e) => Apply?.Invoke();

            Table = new TableLayoutPanel()
            {
                Dock        = DockStyle.Fill,
                ColumnCount = 3,
                RowCount    = 2,
            };
            Table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Table.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            Table.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            Table.Controls.Add(CountLabel,  0, 0);
            Table.Controls.Add(DetailLabel, 0, 1);
            Table.Controls.Add(ShowButton,  1, 0);
            Table.Controls.Add(ApplyButton, 2, 0);
            Table.SetRowSpan(ShowButton,  2);
            Table.SetRowSpan(ApplyButton, 2);
            Controls.Add(Table);

            CountLabel.ScaleFontsNoHandle();
            DetailLabel.ScaleFontsNoHandle();
            ShowButton.ScaleFontsNoHandle();
            ApplyButton.ScaleFontsNoHandle();
            CountLabel.Font = new Font(CountLabel.Font, FontStyle.Bold);
            SetApplyEnabled(false);
            ApplyScale(1);
        }

        public event Action? ShowQueue;
        public event Action? Apply;

        public new void Load(QueueModel model)
        {
            CountLabel.Text = model.Own.Count == 1
                                  ? Properties.Resources.QueueStripOne
                                  : string.Format(Properties.Resources.QueueStripMany, model.Own.Count);
            DetailLabel.Text = model.HasConflicts  ? Properties.Resources.QueueStripConflict
                             : model.Along.Count == 0 ? ""
                             : model.Along.Count == 1 ? Properties.Resources.QueueStripAlongOne
                             : string.Format(Properties.Resources.QueueStripAlongMany, model.Along.Count);
            DetailLabel.ForeColor = !model.HasConflicts ? ForeColor
                                  : Util.DarkColors     ? Color.FromArgb(0xFF, 0x8A, 0x8A)
                                                        : Color.FromArgb(0xB0, 0x00, 0x20);
            SetApplyEnabled(model.CanApply);
        }

        public void ApplyScale(float s)
        {
            scale = s;
            int Px(float size) => (int)Math.Round(size * s);

            line    = Math.Max(1, Px(2));
            Padding = new Padding(Px(8), Px(6), Px(8), Px(6));
            Height  = (2 * CountLabel.Font.Height) + Px(16);
            foreach (var button in new Button[] { ShowButton, ApplyButton })
            {
                button.Margin      = new Padding(Px(6), 0, 0, 0);
                button.MinimumSize = new Size(Px(60), DetailLabel.Font.Height + Px(8));
            }
            Invalidate();
        }

        private static Button MakeButton(string text, int tabIndex)
            => new Button()
            {
                AutoSize                = true,
                AutoSizeMode            = AutoSizeMode.GrowAndShrink,
                Anchor                  = AnchorStyles.None,
                Text                    = text,
                AccessibleName          = text,
                TabIndex                = tabIndex,
                UseVisualStyleBackColor = true,
                ForeColor               = SystemColors.ControlText,
            };

        private void SetApplyEnabled(bool enabled)
        {
            ApplyButton.Enabled = enabled;
            QueuePanel.StyleApplyButton(ApplyButton);
            if (!enabled)
            {
                // Not the strip's text colour
                ApplyButton.ForeColor = SystemColors.ControlText;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var brush = new SolidBrush(Color.FromArgb(0x1D, 0x5C, 0xB8)))
            {
                e.Graphics.FillRectangle(brush, 0, 0, Width, line);
            }
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            Invalidate();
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

        internal readonly Label            CountLabel;
        internal readonly Label            DetailLabel;
        internal readonly Button           ShowButton;
        internal readonly Button           ApplyButton;
        private  readonly TableLayoutPanel Table;

        private float scale = 1;
        private int   line  = 2;
    }
}
