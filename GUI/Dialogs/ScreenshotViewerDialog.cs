using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork (D47): a mod's screenshots, large. Left and right arrow keys or the buttons
    /// move between them, Esc closes.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public class ScreenshotViewerDialog : Form
    {
        public ScreenshotViewerDialog(ModMedia media, string modName, IReadOnlyList<Uri> urls, int index)
        {
            this.media   = media;
            this.modName = modName;
            this.urls    = urls;
            this.index   = Math.Max(0, Math.Min(index, urls.Count - 1));

            Icon          = EmbeddedImages.AppIcon;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox   = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor     = Color.Black;

            picture = new PictureBox()
            {
                Dock      = DockStyle.Fill,
                SizeMode  = PictureBoxSizeMode.Zoom,
                BackColor = Color.Black,
            };
            previous = MakeButton(Properties.Resources.ScreenshotViewerPrevious, () => ShowShot(this.index - 1));
            next     = MakeButton(Properties.Resources.ScreenshotViewerNext,     () => ShowShot(this.index + 1));
            var close = MakeButton(Properties.Resources.ScreenshotViewerClose, Close);
            var buttons = new FlowLayoutPanel()
            {
                Dock          = DockStyle.Bottom,
                AutoSize      = true,
                FlowDirection = FlowDirection.LeftToRight,
                Padding       = new Padding(6),
                BackColor     = SystemColors.Control,
            };
            buttons.Controls.AddRange(new Control[] { previous, next, close });
            Controls.Add(picture);
            Controls.Add(buttons);
            CancelButton = close;

            // Fit 1280×720 (the largest screenshot) into most of the screen, keeping 16:9
            var area   = Screen.FromPoint(Cursor.Position).WorkingArea;
            var width  = Math.Min(1280, area.Width * 9 / 10);
            var height = Math.Min(width * 9 / 16, area.Height * 8 / 10);
            width      = Math.Min(width, height * 16 / 9);
            ClientSize = new Size(width, height + 48);

            Shown += (sender, e) => ShowShot(this.index);
        }

        /// <summary>
        /// Left and right arrows move between screenshots. They're handled here, because
        /// with a button focused they'd otherwise only move the focus between buttons.
        /// </summary>
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Left:
                    ShowShot(index - 1);
                    return true;
                case Keys.Right:
                    ShowShot(index + 1);
                    return true;
                default:
                    return base.ProcessCmdKey(ref msg, keyData);
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            closed = true;
            base.OnFormClosed(e);
        }

        private Button MakeButton(string text, Action onClick)
        {
            var button = new Button()
            {
                Text      = text,
                AutoSize  = true,
                FlatStyle = FlatStyle.Flat,
                BackColor = SystemColors.Control,
                Margin    = new Padding(0, 0, 6, 0),
            };
            button.Click += (sender, e) => onClick();
            return button;
        }

        private void ShowShot(int newIndex)
        {
            if (newIndex < 0 || newIndex >= urls.Count)
            {
                return;
            }
            index            = newIndex;
            Text             = string.Format(Properties.Resources.ScreenshotViewerTitle,
                                             modName, index + 1, urls.Count);
            previous.Enabled = index > 0;
            next.Enabled     = index < urls.Count - 1;
            var url = urls[index];
            var shownIndex = index;
            MediaWorker.Enqueue(() =>
            {
                if (closed || shownIndex != index)
                {
                    return;
                }
                var image = ModMediaImages.Fetch(media, url);
                Util.AsyncInvoke(this, () =>
                {
                    // Closing destroys the window first, and then this would run on the media thread
                    if (closed || IsDisposed || !IsHandleCreated || shownIndex != index)
                    {
                        image?.Dispose();
                        return;
                    }
                    var old = picture.Image;
                    picture.Image = image;
                    old?.Dispose();
                });
            });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                picture.Image?.Dispose();
            }
            base.Dispose(disposing);
        }

        private readonly ModMedia          media;
        private readonly string            modName;
        private readonly IReadOnlyList<Uri> urls;
        private readonly PictureBox        picture;
        private readonly Button            previous;
        private readonly Button            next;
        private volatile int               index;
        private volatile bool              closed;
    }
}
