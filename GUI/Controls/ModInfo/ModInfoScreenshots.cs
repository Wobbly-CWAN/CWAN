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
            Util.Invoke(this, () =>
            {
                UpdateScreenshots(selectedModule);
                UpdateWhatsNew(selectedModule);
            });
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

        private Size thumbSize = new Size(160, 90);

        /// <summary>CWAN fork: the side panel's pictures stay as they were; the page's follow its height and scale</summary>
        internal static Size ThumbSizeFor(bool wide, float s, int visibleHeight)
        {
            if (wide)
            {
                var big    = (int)Math.Round(180 * s);
                var medium = (int)Math.Round(135 * s);
                var small  = (int)Math.Round(90  * s);
                var h = big * 5 <= visibleHeight * 2 ? big       // up to 40% of what is visible
                      : medium * 2 <= visibleHeight  ? medium    // up to half
                      :                                small;
                return new Size(h * 16 / 9, h);
            }
            return new Size(160, 90);
        }

        private Size WantedThumbSize()
            => ThumbSizeFor(wide, wide && IsHandleCreated ? Util.ScaleOf(this) * Util.TextScaleFactor : 1,
                            ClientSize.Height);

        private bool refitting;

        // The window got taller or shorter: the pictures may change size
        private void RefitThumbs()
        {
            if (!wide || refitting || ScreenshotStrip == null || WantedThumbSize() == thumbSize)
            {
                return;
            }
            refitting = true;
            try
            {
                var hadFocus = ScreenshotStrip.ContainsFocus;
                if (ScreenshotStrip.Controls.Count > 0)
                {
                    UpdateScreenshots(selectedModule);
                    if (hadFocus && ScreenshotStrip.Controls.Count > 0)
                    {
                        ScreenshotStrip.Controls[0].Focus();
                    }
                }
                else
                {
                    thumbSize = WantedThumbSize();
                }
            }
            finally
            {
                refitting = false;
            }
        }

        private int StripHeight => thumbSize.Height + ScreenshotStrip.Padding.Vertical
                                   + SystemInformation.HorizontalScrollBarHeight + 8;

        private void UpdateScreenshots(GUIMod? gmod)
        {
            thumbSize = WantedThumbSize();
            var size = thumbSize;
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

            var buttons = urls.Select((url, i) => MakeThumbButton(gmod, urls, i, size)).ToArray();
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
                    var thumb = ThumbFor(m, url, size);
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

        private Button MakeThumbButton(GUIMod gmod, IReadOnlyList<Uri> urls, int index, Size size)
        {
            var button = new Button()
            {
                Size                  = size,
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
        private Image? ThumbFor(ModMedia m, Uri url, Size size)
        {
            if (thumbs.TryGetValue((url, size), out var thumb))
            {
                return thumb;
            }
            thumb = ModMediaImages.FetchFitted(m, url, size);
            if (thumb != null)
            {
                // CWAN fork: fewer of the large ones, about 24 MB of pictures
                if (thumbs.Count >= Math.Max(10, Math.Min(MaxThumbs, 24_000_000 / (size.Width * size.Height * 4))))
                {
                    // Not disposed: some may be on screen; the rest go with the garbage collector
                    thumbs.Clear();
                }
                thumbs[(url, size)] = thumb;
            }
            return thumb;
        }

        // About 60 KB each at 160x90
        private const int MaxThumbs = 100;

        private ModMedia?                media;
        private FlowLayoutPanel          ScreenshotStrip = null!;
        // There are screenshots to show, if there's room
        private bool                     stripWanted = false;
        private CancellationTokenSource? screenshotsCancel;
        private readonly ConcurrentDictionary<(Uri, Size), Image> thumbs = new ConcurrentDictionary<(Uri, Size), Image>();
    }
}
