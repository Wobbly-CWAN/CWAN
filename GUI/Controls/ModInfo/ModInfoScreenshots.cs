using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

using CKAN.GUI.Attributes;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork (D47): a strip of screenshot thumbnails between the description and the tabs.
    /// Click one, or tab to it and press Enter, to see it large.
    /// </summary>
    public partial class ModInfo
    {
        /// <summary>
        /// The media index of the current game, or null if it has none
        /// </summary>
        [System.ComponentModel.DesignerSerializationVisibility(
            System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public ModMedia? Media
        {
            get => media;
            set
            {
                media = value;
                MediaChanged();
            }
        }

        /// <summary>
        /// Show the current mod's screenshots again, after the media index changed
        /// </summary>
        public void MediaChanged()
        {
            Util.Invoke(this, () => UpdateScreenshots(selectedModule));
        }

        private void InitScreenshotStrip()
        {
            ScreenshotStrip = new FlowLayoutPanel()
            {
                Name          = "ScreenshotStrip",
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents  = false,
                AutoScroll    = true,
                Dock          = DockStyle.Fill,
                Margin        = new Padding(0),
                Padding       = new Padding(3, 3, 3, 0),
                Visible       = false,
            };
            // A new row before the tabs, which stay last so they keep the leftover height
            ModInfoTable.SuspendLayout();
            ModInfoTable.RowCount = 6;
            ModInfoTable.RowStyles.Insert(4, new RowStyle(SizeType.Absolute, 0));
            ModInfoTable.SetRow(ModInfoTabControl, 5);
            // Exactly the leftover height. An auto-sized row wouldn't get smaller than
            // the tabs' own size, and that ends below the window's edge.
            ModInfoTable.RowStyles[5] = new RowStyle(SizeType.Percent, 100);
            // CWAN fork: Tab goes through the screenshots before the tabs
            ScreenshotStrip.TabIndex = ModInfoTabControl.TabIndex;
            ++ModInfoTabControl.TabIndex;
            ModInfoTable.Controls.Add(ScreenshotStrip, 0, 4);
            ModInfoTable.ResumeLayout();
        }

        private int StripHeight => ThumbSize.Height + ScreenshotStrip.Padding.Vertical
                                   + SystemInformation.HorizontalScrollBarHeight + 8;

        private void UpdateScreenshots(GUIMod? gmod)
        {
            screenshotsCancel?.Cancel();
            screenshotsCancel = null;
            foreach (var old in ScreenshotStrip.Controls.OfType<Control>().ToArray())
            {
                old.Dispose();
            }
            ScreenshotStrip.Controls.Clear();

            var urls = gmod == null ? null : media?.For(gmod.Identifier)?.Screenshots;
            if (gmod == null || urls == null || urls.Count == 0)
            {
                ShowStrip(false);
                return;
            }

            var buttons = urls.Select((url, i) => MakeThumbButton(gmod, urls, i)).ToArray();
            ScreenshotStrip.Controls.AddRange(buttons);
            ShowStrip(true);

            var cancel = new CancellationTokenSource();
            screenshotsCancel = cancel;
            var m = media!;
            int missing = 0;
            // Newest first on the media threads, so queue the last one first
            for (int i = urls.Count - 1; i >= 0; --i)
            {
                var url    = urls[i];
                var button = buttons[i];
                MediaWorker.Enqueue(() =>
                {
                    // Skip it if the player picked another mod meanwhile
                    if (cancel.IsCancellationRequested)
                    {
                        return;
                    }
                    var thumb = ThumbFor(m, url);
                    Util.AsyncInvoke(this, () =>
                    {
                        if (!cancel.IsCancellationRequested && !button.IsDisposed)
                        {
                            if (thumb != null)
                            {
                                button.BackgroundImage = thumb;
                            }
                            else
                            {
                                // Not available, e.g. offline
                                button.Visible = false;
                                if (++missing == buttons.Length)
                                {
                                    ShowStrip(false);
                                }
                            }
                        }
                    });
                });
            }
        }

        private Button MakeThumbButton(GUIMod gmod, IReadOnlyList<Uri> urls, int index)
        {
            var button = new Button()
            {
                Size                  = ThumbSize,
                Margin                = new Padding(0, 0, 6, 0),
                FlatStyle             = FlatStyle.Flat,
                BackgroundImageLayout = ImageLayout.Zoom,
                BackColor             = SystemColors.ControlDark,
                Cursor                = Cursors.Hand,
                TabStop               = true,
                Text                  = "",
                AccessibleName        = string.Format(Properties.Resources.ModInfoScreenshotName,
                                                      index + 1, urls.Count),
                AccessibleRole        = AccessibleRole.PushButton,
            };
            button.FlatAppearance.BorderSize = 1;
            button.Click += (sender, e) =>
            {
                if (media != null)
                {
                    using (var viewer = new ScreenshotViewerDialog(media, gmod.Name, urls, index))
                    {
                        viewer.ShowDialog(FindForm());
                    }
                }
            };
            return button;
        }

        private void ShowStrip(bool visible)
        {
            stripWanted = visible;
            FitDescription();
        }

        [ForbidGUICalls]
        private Image? ThumbFor(ModMedia m, Uri url)
        {
            if (thumbs.TryGetValue(url, out var thumb))
            {
                return thumb;
            }
            thumb = ModMediaImages.FetchFitted(m, url, ThumbSize);
            if (thumb != null)
            {
                if (thumbs.Count >= MaxThumbs)
                {
                    // Not disposed: some may be on screen; the rest go with the garbage collector
                    thumbs.Clear();
                }
                thumbs[url] = thumb;
            }
            return thumb;
        }

        private static readonly Size ThumbSize = new Size(160, 90);

        // About 60 KB each
        private const int MaxThumbs = 100;

        private ModMedia?                media;
        private FlowLayoutPanel          ScreenshotStrip = null!;
        // There are screenshots to show, if there's room
        private bool                     stripWanted = false;
        private CancellationTokenSource? screenshotsCancel;
        private readonly ConcurrentDictionary<Uri, Image> thumbs = new ConcurrentDictionary<Uri, Image>();
    }
}
