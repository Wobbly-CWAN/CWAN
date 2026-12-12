using System;
using System.Drawing;
using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork (D32): shows the QR code DepotDownloader got from Steam, to scan with the
    /// Steam app. CWAN never asks for or sees the Steam password.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public class SteamQrLoginDialog : Form
    {
        public SteamQrLoginDialog(Action onCancel)
        {
            Text            = Properties.Resources.SteamQrLoginDialogTitle;
            Icon            = EmbeddedImages.AppIcon;
            StartPosition   = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox     = false;
            MaximizeBox     = false;
            ShowInTaskbar   = false;
            AutoScaleMode   = AutoScaleMode.Dpi;
            AutoSize        = true;
            AutoSizeMode    = AutoSizeMode.GrowAndShrink;
            Padding         = new Padding(12);

            var layout = new TableLayoutPanel()
            {
                ColumnCount = 1,
                AutoSize    = true,
                Dock        = DockStyle.Fill,
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 360));
            layout.Controls.Add(new Label()
            {
                Text        = Properties.Resources.SteamQrLoginDialogText,
                AutoSize    = true,
                MaximumSize = new Size(356, 0),
                Margin      = new Padding(0, 0, 0, 12),
            }, 0, 0);
            qrBox = new PictureBox()
            {
                Size      = new Size(QrPixels, QrPixels),
                Anchor    = AnchorStyles.None,
                BackColor = Color.White,
            };
            qrBox.Paint += QrBox_Paint;
            layout.Controls.Add(qrBox, 0, 1);
            var cancelButton = new Button()
            {
                Text      = Properties.Resources.MakeCopyDialogCancel,
                AutoSize  = true,
                FlatStyle = FlatStyle.Flat,
                Anchor    = AnchorStyles.Right,
                Margin    = new Padding(0, 12, 0, 0),
            };
            cancelButton.Click += (s, e) =>
            {
                onCancel();
                Close();
            };
            layout.Controls.Add(cancelButton, 0, 2);
            Controls.Add(layout);
            CancelButton = cancelButton;
        }

        /// <summary>Show a new code; Steam replaces it every so often</summary>
        public void ShowCode(bool[,] modules)
        {
            this.modules = modules;
            qrBox.Invalidate();
        }

        private void QrBox_Paint(object? sender, PaintEventArgs e)
        {
            if (modules == null)
            {
                return;
            }
            var count = modules.GetLength(0);
            // Whole pixels per module, so the code stays sharp enough to scan
            var px = Math.Max(1, QrPixels / count);
            var offset = (QrPixels - (px * count)) / 2;
            e.Graphics.Clear(Color.White);
            for (int y = 0; y < count; ++y)
            {
                for (int x = 0; x < modules.GetLength(1); ++x)
                {
                    if (modules[y, x])
                    {
                        e.Graphics.FillRectangle(Brushes.Black, offset + (x * px), offset + (y * px), px, px);
                    }
                }
            }
        }

        private const int QrPixels = 300;

        private readonly PictureBox qrBox;
        private bool[,]?            modules;
    }
}
