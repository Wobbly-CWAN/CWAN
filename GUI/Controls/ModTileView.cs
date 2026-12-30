using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>CWAN fork: the parts of a tile that can be hit</summary>
    internal enum TilePart { None, Tile, Picture, Icon, Name, Abstract, Band, Left, Right, Edition, Author }

    /// <summary>CWAN fork: what is at a place of the view: a tile and its part, or index -1</summary>
    internal struct TileHit
    {
        public TileHit(int index, TilePart part)
        {
            Index = index;
            Part  = part;
        }

        public int      Index { get; }
        public TilePart Part  { get; }
    }

    /// <summary>
    /// CWAN fork: the mod list as tiles. One control that paints everything, with no child controls,
    /// not even a scroll bar: hundreds of real controls take seconds on Mono.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    internal partial class ModTileView : Control
    {
        public ModTileView()
        {
            SetStyle(ControlStyles.UserPaint
                     | ControlStyles.AllPaintingInWmPaint
                     | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.ResizeRedraw
                     | ControlStyles.Selectable,
                     true);
            TabStop        = true;
            AccessibleRole = AccessibleRole.List;
            AccessibleName = Properties.Resources.ModTilesName;
            this.ScaleFontsNoHandle();
            // Scaling may already have made one through OnFontChanged
            MakeFonts();
            layout   = TileLayout.Measure(0, 0, scale, Font.Height, iconSize, 0);
        }

        /// <summary>The player moved to another tile. Not raised when Current is set from outside.</summary>
        public event Action<int>? CurrentChanged;

        /// <summary>A click on one of a tile's buttons; Details also for the rest of the tile</summary>
        public event Action<GUIMod, TileButton>? ButtonClicked;

        /// <summary>
        /// A right click or the menu keys on the current tile. The place is where to open the menu
        /// on screen, null for the mouse pointer.
        /// </summary>
        public event Action<GUIMod, Point?>? ContextRequested;

        /// <summary>Shows the whole state or name of the tile under the pointer</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public ToolTip? Tips { get; set; }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Func<GUIMod, TileInfo>? InfoSource { get; set; }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Func<string, Image?>? IconSource { get; set; }

        /// <summary>The media index the pictures are listed in, or null</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Func<ModMedia?>? MediaSource { get; set; }

        /// <summary>Loads and keeps the pictures; disposed with the view</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public ModTileImages? Images
        {
            get => images;
            set
            {
                images = value;
                Relayout();
            }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int IconSize
        {
            get => iconSize;
            set
            {
                iconSize = value;
                Relayout();
            }
        }

        /// <summary>Milliseconds; tests replace it</summary>
        internal Func<long> Clock = () => DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond;
        private string? lastPressId;
        private TilePart lastPressPart;
        private long    lastPressAt = long.MinValue / 2;

        /// <summary>
        /// The second half of a double click, or a key held down: the buttons have changed under the
        /// pointer by then, so it would do something the player didn't ask for
        /// </summary>
        private bool Repeated(GUIMod mod, TilePart part)
        {
            var now   = Clock();
            var again = lastPressId == mod.Identifier
                        && lastPressPart == part
                        && now - lastPressAt < SystemInformation.DoubleClickTime;
            lastPressId   = mod.Identifier;
            lastPressPart = part;
            lastPressAt   = now;
            return again;
        }

        public void SetItems(IReadOnlyList<GUIMod> mods)
        {
            var same = items.Count == mods.Count
                       && items.Zip(mods, (a, b) => a.Identifier == b.Identifier).All(x => x);
            items = mods;
            if (!same)
            {
                hot     = -1;
                hotPart = TilePart.None;
                pressed = new TileHit(-1, TilePart.None);
                SetTip("");
                tileAccess = new TileAccess?[0];
            }
            if (current >= items.Count)
            {
                current = -1;
            }
            Relayout();
            if (!same)
            {
                Say(AccessibleEvents.Reorder, -1);
            }
        }

        public int ItemCount => items.Count;

        /// <summary>CWAN fork: what the list says when no mod is in it</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal string EmptyText
        {
            get => emptyText;
            set
            {
                if (value != emptyText)
                {
                    emptyText = value;
                    Invalidate();
                }
            }
        }

        /// <summary>The current tile, or -1</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int Current
        {
            get => current;
            set
            {
                var index = value >= 0 && value < items.Count ? value : -1;
                if (index != current)
                {
                    InvalidateTile(current);
                    current = index;
                    InvalidateTile(current);
                    SayCurrent();
                }
            }
        }

        public GUIMod? CurrentMod => current >= 0 && current < items.Count ? items[current] : null;

        public int IndexOf(string identifier)
        {
            for (int i = 0; i < items.Count; ++i)
            {
                if (items[i].Identifier == identifier)
                {
                    return i;
                }
            }
            return -1;
        }

        internal TileLayout Measured    => layout;
        internal int        ScrollValue => scroll.Value;

        /// <summary>Set the sizes for a display scale</summary>
        internal void ApplyScale(float s)
        {
            scale = s;
            Relayout();
        }

        public void EnsureVisible(int index)
        {
            if (index < 0 || index >= items.Count)
            {
                return;
            }
            var bounds = layout.TileBounds(index);
            var top    = bounds.Y - layout.Margin;
            var value  = scroll.Value;
            if (top < value)
            {
                value = top;
            }
            else if (bounds.Bottom + layout.Margin > value + ClientSize.Height)
            {
                // A tile that's taller than the view shows its top
                value = Math.Min(bounds.Bottom + layout.Margin - ClientSize.Height, top);
            }
            ScrollTo(value);
        }

        public void ScrollToTop() => ScrollTo(0);

        /// <summary>Where a part of a tile is, in client coordinates</summary>
        internal Rectangle PartBounds(int index, TilePart part)
        {
            if (index < 0 || index >= items.Count)
            {
                return Rectangle.Empty;
            }
            var tile = Scrolled(layout.TileBounds(index));
            if (part == TilePart.Tile)
            {
                return tile;
            }
            var parts = PartsOf(tile, InfoSource?.Invoke(items[index]));
            return part switch
            {
                TilePart.Picture  => parts.Picture,
                TilePart.Icon     => parts.Icon,
                TilePart.Name     => parts.Name,
                TilePart.Abstract => parts.Abstract,
                TilePart.Band     => parts.Band,
                TilePart.Left     => parts.Left,
                TilePart.Right    => parts.Right,
                TilePart.Edition  => parts.Edition,
                TilePart.Author   => parts.Author,
                _                 => Rectangle.Empty,
            };
        }

        internal TileHit HitTest(Point client)
        {
            var none = new TileHit(-1, TilePart.None);
            if (client.X < 0 || client.Y < 0
                || client.X >= ClientSize.Width - layout.Strip || client.Y >= ClientSize.Height)
            {
                return none;
            }
            var index = layout.IndexAt(new Point(client.X, client.Y + scroll.Value));
            if (index < 0 || index >= items.Count)
            {
                return none;
            }
            foreach (var part in hitParts)
            {
                if (PartBounds(index, part).Contains(client))
                {
                    return new TileHit(index, part);
                }
            }
            return new TileHit(index, TilePart.Tile);
        }

        private static readonly TilePart[] hitParts =
        {
            TilePart.Left, TilePart.Right, TilePart.Edition, TilePart.Author, TilePart.Picture,
            TilePart.Icon,
            TilePart.Name, TilePart.Abstract, TilePart.Band,
        };

        private Rectangle Scrolled(Rectangle content)
        {
            content.Offset(0, -scroll.Value);
            return content;
        }

        private static string ButtonText(TileButton button)
            => button switch
            {
                TileButton.Install => Properties.Resources.ModDetailsInstall,
                TileButton.Update  => Properties.Resources.ManageModsUpdateButton,
                TileButton.Remove  => Properties.Resources.ModDetailsRemove,
                TileButton.Undo    => Properties.Resources.QueueUndo,
                TileButton.Details => Properties.Resources.ManageModsDetailsButton,
                _                  => "",
            };

        /// <summary>The name's font and the author's, which is smaller</summary>
        private void MakeFonts()
        {
            boldFont?.Dispose();
            boldFont  = new Font(Font, FontStyle.Bold);
            smallFont?.Dispose();
            smallFont = new Font(Font.FontFamily, Math.Max(7f, Font.SizeInPoints * 0.88f),
                                 FontStyle.Regular, GraphicsUnit.Point);
        }

        /// <summary>The author's size in points, for the tests</summary>
        internal float AuthorFontSize => smallFont.SizeInPoints;

        private int SmallWidth(string text)
            => TextRenderer.MeasureText(text, smallFont, Size.Empty, textSize).Width;

        private int TextWidth(string text)
            => TextRenderer.MeasureText(text, Font, Size.Empty, textSize).Width;

        /// <summary>The name with our own "…" if it's too long, as Mono draws none for bold text</summary>
        private string CutName(string name, int width)
            => TileText.OneLine(name, BoldWidth, width);

        private int BoldWidth(string text)
            => TextRenderer.MeasureText(text, boldFont, Size.Empty, textSize).Width;

        /// <summary>The places of a tile's parts; for Update, the short text decides the room</summary>
        private TileParts PartsOf(Rectangle tile, TileInfo? info)
        {
            var hasRight = info != null && info.Right != TileButton.None;
            var (edition, name) = TagWidths(info);
            return layout.Parts(tile,
                                info == null ? 0 : TextWidth(ButtonText(info.Left)),
                                hasRight ? TextWidth(ButtonText(info!.Right)) : 0,
                                hasRight, edition, name,
                                info == null || info.By.Length == 0 ? 0
                                    : layout.Level != TileLevel.Full
                                      || AuthorLines(info.By,
                                                     layout.AuthorWidth(tile.Width, edition, name),
                                                     tile.Width - (2 * layout.Padding))
                                             .Second.Length == 0 ? 1 : 2);
        }

        /// <summary>The widths of the tag's text and the name's, which place the tag</summary>
        private (int Edition, int Name) TagWidths(TileInfo? info)
        {
            var edition = info != null && info.Edition.Length > 0 ? TextWidth(info.Edition) : 0;
            return (edition, info != null && edition > 0 ? BoldWidth(info.Name) : 0);
        }

        private (string First, string Second) AuthorLines(string by, int firstWidth, int fullWidth)
            => TileText.TwoLines(by, SmallWidth, firstWidth, fullWidth);

        /// <summary>Is any of the by-line left out of its part?</summary>
        private bool AuthorCut(TileInfo info, Rectangle bounds)
        {
            var (edition, name) = TagWidths(info);
            var first = layout.AuthorWidth(layout.TileW, edition, name);
            return layout.Level == TileLevel.Full
                       ? AuthorLines(info.By, first, bounds.Width)
                             .Second.EndsWith("\u2026", StringComparison.Ordinal)
                       : TileText.OneLine(info.By, SmallWidth, first) != info.By;
        }

        private void Relayout()
        {
            layout = TileLayout.Measure(ClientSize.Width, ClientSize.Height, scale,
                                        Font.Height, iconSize, items.Count);
            scroll.MinThumb = (int)Math.Round(24 * scale);
            scroll.SetSizes(layout.ContentH, ClientSize.Height);
            if (images != null)
            {
                images.Bucket = TileLayout.Bucket(layout.TileW);
            }
            Invalidate();
        }

        private void ScrollTo(int value)
        {
            if (scroll.SetValue(value))
            {
                Invalidate();
            }
        }

        private void InvalidateTile(int index)
        {
            if (index >= 0 && index < items.Count)
            {
                Invalidate(Scrolled(layout.TileBounds(index)));
            }
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            Relayout();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            Relayout();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            MakeFonts();
            if (layout != null)
            {
                Relayout();
            }
        }

        // The paint fills everything, so no erase and no flash
        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            images?.BeginPaint();
            var g       = e.Graphics;
            var palette = DarkTheme.Tiles;
            using (var brush = new SolidBrush(palette.Page))
            {
                g.FillRectangle(brush, e.ClipRectangle);
            }
            if (ClientSize.Width <= layout.Strip + (2 * layout.Margin) || ClientSize.Height <= 0)
            {
                return;
            }
            if (items.Count == 0)
            {
                // Wrapped and centred by hand: textFlags would cut it to one line
                var width  = Math.Max(1, ClientSize.Width - (2 * layout.Margin));
                var height = TextRenderer.MeasureText(g, EmptyText, Font,
                                                      new Size(width, int.MaxValue), emptyFlags)
                                         .Height;
                TextRenderer.DrawText(g, EmptyText, Font,
                                      new Rectangle(layout.Margin,
                                                    Math.Max(0, (ClientSize.Height - height) / 2),
                                                    width, height),
                                      palette.Dim, emptyFlags);
                return;
            }
            var first = Math.Max(0, (scroll.Value - layout.Margin) / Math.Max(1, layout.TileH + layout.Gap))
                        * layout.Columns;
            for (int i = first; i < items.Count; ++i)
            {
                var tile = Scrolled(layout.TileBounds(i));
                if (tile.Top >= ClientSize.Height)
                {
                    break;
                }
                if (tile.IntersectsWith(e.ClipRectangle))
                {
                    PaintTile(g, palette, i, tile);
                }
            }
            PaintThumb(g, palette);
        }

        private void PaintTile(Graphics g, TilePalette palette, int index, Rectangle tile)
        {
            var mod   = items[index];
            var info  = InfoSource?.Invoke(mod);
            var parts = PartsOf(tile, info);
            var pad   = (int)Math.Round(6 * scale);

            Fill(g, palette.Card, tile);
            if (layout.PicH > 0)
            {
                Fill(g, palette.Placeholder, parts.Picture);
                if (!PaintPicture(g, mod, parts.Picture))
                {
                    // No picture, or not loaded yet: the mod's abbreviation
                    using (var font = new Font(Font.FontFamily, Math.Max(1f, layout.PicH / 3f),
                                               FontStyle.Bold, GraphicsUnit.Pixel))
                    {
                        TextRenderer.DrawText(g, mod.Abbrevation, font, parts.Picture,
                                              palette.PlaceholderText,
                                              textFlags | TextFormatFlags.HorizontalCenter);
                    }
                }
            }
            if (IconSource?.Invoke(mod.Identifier) is Image icon)
            {
                g.DrawImage(icon, parts.Icon);
            }
            TextRenderer.DrawText(g, CutName(info?.Name ?? mod.Name, parts.Name.Width), boldFont,
                                  parts.Name, palette.Text,
                                  textFlags | TextFormatFlags.NoPadding);
            if (info != null)
            {
                // Top aligned with spare height, so that Mono keeps the descenders
                var spare = (int)Math.Round(4 * scale);
                var flags = (textFlags & ~TextFormatFlags.VerticalCenter) | TextFormatFlags.NoPadding;
                if (parts.Author.Height > 0)
                {
                    var lineH = Font.Height;
                    var (editionW, nameW) = TagWidths(info);
                    var first = layout.AuthorWidth(tile.Width, editionW, nameW);
                    // The smaller text in the middle of its line
                    var line  = new Rectangle(parts.Author.X,
                                              parts.Author.Y + ((lineH - smallFont.Height) / 2),
                                              first, lineH + spare);
                    if (parts.Author.Height > lineH)
                    {
                        var by = AuthorLines(info.By, first, parts.Author.Width);
                        TextRenderer.DrawText(g, by.First, smallFont, line, palette.Dim, flags);
                        line.Y    += lineH;
                        line.Width = parts.Author.Width;
                        TextRenderer.DrawText(g, by.Second, smallFont, line, palette.Dim, flags);
                    }
                    else
                    {
                        TextRenderer.DrawText(g, TileText.OneLine(info.By, SmallWidth, first),
                                              smallFont, line, palette.Dim, flags);
                    }
                }
                if (parts.Abstract.Height > 0)
                {
                    var lineH = Font.Height;
                    var line  = new Rectangle(parts.Abstract.X, parts.Abstract.Y, parts.Abstract.Width,
                                              lineH + spare);
                    if (parts.Abstract.Height > lineH)
                    {
                        var lines = TileText.TwoLines(info.Abstract, TextWidth, line.Width);
                        TextRenderer.DrawText(g, lines.First, Font, line, palette.Dim, flags);
                        line.Y += lineH;
                        TextRenderer.DrawText(g, lines.Second, Font, line, palette.Dim, flags);
                    }
                    else
                    {
                        TextRenderer.DrawText(g, TileText.OneLine(info.Abstract, TextWidth, line.Width),
                                              Font, line, palette.Dim, flags);
                    }
                }
                if (parts.Edition.Width > 0)
                {
                    PaintEdition(g, palette, info, parts.Edition, pad);
                }
                PaintBand(g, palette, info, parts.Band, pad);
                PaintButton(g, palette, info, info.Left,  index, TilePart.Left,  parts.Left);
                PaintButton(g, palette, info, info.Right, index, TilePart.Right, parts.Right);
                if (info.Tint is Color tint)
                {
                    Fill(g, tint, new Rectangle(tile.X, tile.Y, (int)Math.Round(4 * scale), tile.Height));
                }
            }
            PaintBorder(g, palette, index, tile);
        }

        /// <summary>
        /// The mod's first screenshot, else its icon enlarged. Starts loading what's missing.
        /// </summary>
        /// <returns>false if there's nothing to draw (yet)</returns>
        private bool PaintPicture(Graphics g, GUIMod mod, Rectangle bounds)
        {
            if (images == null
                || MediaSource?.Invoke() is not ModMedia media
                || media.For(mod.Identifier) is not ModMediaEntry entry)
            {
                return false;
            }
            var bucket = TileLayout.Bucket(layout.TileW);
            var size   = new Size(bucket, bucket * 9 / 16);
            // A screenshot that failed to load leaves the box to the icon
            if (entry.Screenshots.FirstOrDefault() is Uri shot && !images.Failed(shot, size, true))
            {
                if (images.Get(media, shot, size, true) is not Image picture)
                {
                    return false;
                }
                var state = g.Save();
                g.InterpolationMode = Platform.IsMono ? InterpolationMode.Bilinear
                                                      : InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode   = PixelOffsetMode.HighQuality;
                g.DrawImage(picture, bounds, ModMediaImages.CoverSource(picture.Size, bounds.Size),
                            GraphicsUnit.Pixel);
                g.Restore(state);
                return true;
            }
            if (entry.Icon is Uri url && layout.PicH >= (int)Math.Round(48 * scale))
            {
                // In steps, or resizing would load the icon again at every pixel
                var side = Math.Max(16, Math.Min(layout.PicH * 6 / 10, (int)Math.Round(72 * scale)) / 8 * 8);
                if (images.Get(media, url, new Size(side, side), false) is not Image big)
                {
                    return false;
                }
                g.DrawImage(big, new Rectangle(bounds.X + ((bounds.Width  - big.Width)  / 2),
                                               bounds.Y + ((bounds.Height - big.Height) / 2),
                                               big.Width, big.Height));
                return true;
            }
            return false;
        }

        private void PaintEdition(Graphics g, TilePalette palette, TileInfo info, Rectangle tag, int pad)
        {
            Fill(g, palette.EditionBack, tag);
            Outline(g, palette.BandBorder ?? palette.CardBorder, tag);
            TextRenderer.DrawText(g, TileText.OneLine(info.Edition, TextWidth, tag.Width - pad), Font, tag,
                                  palette.EditionText,
                                  textFlags | TextFormatFlags.HorizontalCenter);
        }

        private void PaintBand(Graphics g, TilePalette palette, TileInfo info, Rectangle band, int pad)
        {
            var (back, fore) = info.Band switch
            {
                TileBand.Update   => (palette.UpdateBandBack, palette.UpdateBandText),
                TileBand.Queued   => (palette.QueuedBandBack, palette.QueuedBandText),
                TileBand.Conflict => (palette.ConflictBack,   palette.ConflictText),
                _                 => (palette.NeutralBack,    palette.NeutralText),
            };
            Fill(g, back, band);
            if (palette.BandBorder is Color border)
            {
                Outline(g, border, band);
            }
            var text = band;
            text.Inflate(-pad, 0);
            TextRenderer.DrawText(g, TileText.OneLine(info.Status, TextWidth, text.Width), Font, text, fore,
                                  textFlags | TextFormatFlags.NoPadding);
        }

        private void PaintButton(Graphics g, TilePalette palette, TileInfo info,
                                 TileButton button, int index, TilePart part, Rectangle bounds)
        {
            if (button == TileButton.None || bounds.Width <= 0)
            {
                return;
            }
            var (back, border, fore) = button switch
            {
                TileButton.Install => (palette.InstallBack, palette.InstallBack,  palette.InstallText),
                TileButton.Update  => (palette.UpdateBack,  palette.UpdateBorder, palette.UpdateText),
                _                  => (palette.PlainBack,   palette.PlainBorder,  palette.PlainText),
            };
            var over = index == hot && part == hotPart;
            var down = over && pressed.Index == index && pressed.Part == part;
            if (over)
            {
                back = button is TileButton.Install or TileButton.Update
                    ? down ? ControlPaint.Dark(back, 0.05f) : ControlPaint.Light(back, 0.3f)
                    : down ? palette.PlainPressed           : palette.PlainHot;
            }
            Fill(g, back, bounds);
            Outline(g, border, bounds);
            var text = ButtonText(button);
            if (button == TileButton.Update
                && TextWidth(info.UpdateLong) + (int)Math.Round(16 * scale) <= bounds.Width)
            {
                text = info.UpdateLong;
            }
            TextRenderer.DrawText(g, TileText.OneLine(text, TextWidth,
                                                      bounds.Width - (int)Math.Round(8 * scale)),
                                  Font, bounds, fore,
                                  textFlags | TextFormatFlags.HorizontalCenter);
        }

        private void PaintBorder(Graphics g, TilePalette palette, int index, Rectangle tile)
        {
            if (index == current)
            {
                var width = Math.Max(2, (int)Math.Round(2 * scale));
                Fill(g, palette.Current, new Rectangle(tile.X, tile.Y, tile.Width, width));
                Fill(g, palette.Current, new Rectangle(tile.X, tile.Bottom - width, tile.Width, width));
                Fill(g, palette.Current, new Rectangle(tile.X, tile.Y, width, tile.Height));
                Fill(g, palette.Current, new Rectangle(tile.Right - width, tile.Y, width, tile.Height));
                if (Focused)
                {
                    var inset = (int)Math.Round(3 * scale);
                    ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(tile, -inset, -inset),
                                                    palette.Text, palette.Card);
                }
            }
            else
            {
                Outline(g, index == hot ? palette.Current : palette.CardBorder, tile);
            }
        }

        private void PaintThumb(Graphics g, TilePalette palette)
        {
            var thumb = scroll.Thumb(ClientSize, layout.Strip);
            if (!thumb.IsEmpty)
            {
                var inset = (int)Math.Round(2 * scale);
                thumb.Inflate(-inset, 0);
                Fill(g, dragFrom != null ? palette.Current
                        : overThumb      ? palette.ThumbHot
                                         : palette.Thumb,
                     thumb);
            }
        }

        private static void Fill(Graphics g, Color color, Rectangle bounds)
        {
            using (var brush = new SolidBrush(color))
            {
                g.FillRectangle(brush, bounds);
            }
        }

        private static void Outline(Graphics g, Color color, Rectangle bounds)
        {
            using (var pen = new Pen(color))
            {
                g.DrawRectangle(pen, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            // Mono's wheel message has the position relative to another window, not e.Location
            Wheel(e.Delta, PointToClient(MousePosition));
        }

        private void Wheel(int delta, Point client)
        {
            var step = Math.Max((int)Math.Round(48 * scale), layout.TileH / 3);
            ScrollTo(scroll.Value - (int)Math.Round(delta / 120.0 * step));
            SetHot(HitTest(client));
        }

        /// <summary>A wheel turn that was sent to another control while the pointer is over the tiles</summary>
        internal bool WheelFromElsewhere(IntPtr target, Point screen, int delta)
        {
            if (!IsHandleCreated || !Visible || !Enabled || target == Handle)
            {
                return false;
            }
            var at = PointToClient(screen);
            if (!ClientRectangle.Contains(at))
            {
                return false;
            }
            Wheel(delta, at);
            return true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragFrom is int offset)
            {
                ScrollTo(scroll.ValueForThumbTop(e.Y - offset));
                return;
            }
            var over = scroll.Thumb(ClientSize, layout.Strip).Contains(e.Location);
            if (over != overThumb)
            {
                overThumb = over;
                Invalidate();
            }
            var hit = HitTest(e.Location);
            SetHot(hit);
            Cursor = hit.Index >= 0 ? Cursors.Hand : Cursors.Default;
        }

        private void SetHot(TileHit hit)
        {
            if (hit.Index != hot || hit.Part != hotPart)
            {
                InvalidateTile(hot);
                hot     = hit.Index;
                hotPart = hit.Part;
                InvalidateTile(hot);
                SetTip(TipFor(hit));
            }
        }

        /// <summary>The whole state line, or a name that's cut off, else nothing</summary>
        internal string TipFor(TileHit hit)
        {
            if (hit.Index < 0 || hit.Index >= items.Count
                || InfoSource?.Invoke(items[hit.Index]) is not TileInfo info)
            {
                return "";
            }
            switch (hit.Part)
            {
                case TilePart.Band:
                    return info.StatusTip;

                case TilePart.Name:
                    return CutName(info.Name, PartBounds(hit.Index, TilePart.Name).Width) != info.Name
                               ? info.Name : "";

                case TilePart.Edition:
                    return info.EditionTip;

                case TilePart.Author:
                    return AuthorCut(info, PartBounds(hit.Index, TilePart.Author)) ? info.By : "";

                default:
                    return "";
            }
        }

        private void SetTip(string text)
        {
            if (text != tip)
            {
                tip = text;
                Tips?.SetToolTip(this, text);
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            SetHot(new TileHit(-1, TilePart.None));
            if (overThumb)
            {
                overThumb = false;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && e.X >= ClientSize.Width - layout.Strip)
            {
                ClickStrip(e.Y);
                return;
            }
            var hit = HitTest(e.Location);
            pressed = e.Button == MouseButtons.Left ? hit : new TileHit(-1, TilePart.None);
            if (hit.Index >= 0 && (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right))
            {
                SetHot(hit);
                InvalidateTile(hit.Index);
                Focus();
                MoveTo(hit.Index, false);
                if (e.Button == MouseButtons.Right && hit.Index < items.Count)
                {
                    ContextRequested?.Invoke(items[hit.Index], null);
                }
            }
        }

        private void ClickStrip(int y)
        {
            var thumb = scroll.Thumb(ClientSize, layout.Strip);
            if (thumb.IsEmpty)
            {
                return;
            }
            if (y >= thumb.Top && y < thumb.Bottom)
            {
                dragFrom = y - thumb.Top;
                Invalidate();
            }
            else
            {
                var page = Math.Max(1, ClientSize.Height - (layout.TileH / 4));
                ScrollTo(scroll.Value + (y < thumb.Top ? -page : page));
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            // A drag that lost the mouse (Alt+Tab) must not go on
            if (dragFrom != null && !Capture)
            {
                dragFrom = null;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragFrom != null)
            {
                dragFrom = null;
                Invalidate();
                return;
            }
            var was = pressed;
            pressed = new TileHit(-1, TilePart.None);
            InvalidateTile(was.Index);
            if (e.Button != MouseButtons.Left || was.Index < 0 || was.Index >= items.Count)
            {
                return;
            }
            var hit = HitTest(e.Location);
            if (hit.Index != was.Index || hit.Part != was.Part)
            {
                return;
            }
            var mod    = items[hit.Index];
            var info   = InfoSource?.Invoke(mod);
            var button = hit.Part switch
            {
                TilePart.Left  => info?.Left  ?? TileButton.Details,
                TilePart.Right => info?.Right ?? TileButton.Details,
                _              => TileButton.Details,
            };
            if (hit.Part is TilePart.Left or TilePart.Right && Repeated(mod, hit.Part))
            {
                return;
            }
            ButtonClicked?.Invoke(mod, button);
        }

        /// <summary>The player moves to a tile</summary>
        private void MoveTo(int index, bool show)
        {
            var changed = index != current;
            Current = index;
            if (show)
            {
                EnsureVisible(current);
            }
            // A click says it again: the list may have this tile current but not selected
            if (changed || !show)
            {
                CurrentChanged?.Invoke(current);
            }
        }

        protected override bool IsInputKey(Keys keyData)
            => (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down
               && (keyData & (Keys.Control | Keys.Alt)) == 0
               || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyData == Keys.Apps || e.KeyData == (Keys.Shift | Keys.F10))
            {
                if (CurrentMod is GUIMod menuMod)
                {
                    EnsureVisible(current);
                    ContextRequested?.Invoke(menuMod,
                                             PointToScreen(PartBounds(current, TilePart.Name).Location));
                }
                e.Handled          = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (e.Modifiers != Keys.None || items.Count == 0)
            {
                return;
            }
            if (e.KeyCode is Keys.Space or Keys.Delete)
            {
                PressButton(e.KeyCode);
                e.Handled          = true;
                e.SuppressKeyPress = true;
                return;
            }
            var page = Math.Max(1, ClientSize.Height / Math.Max(1, layout.TileH + layout.Gap))
                       * layout.Columns;
            int? move = e.KeyCode switch
            {
                Keys.Left     => -1,
                Keys.Right    => 1,
                Keys.Up       => -layout.Columns,
                Keys.Down     => layout.Columns,
                Keys.PageUp   => -page,
                Keys.PageDown => page,
                Keys.Home     => -items.Count,
                Keys.End      => items.Count,
                _             => null,
            };
            if (move is int by)
            {
                var index = current < 0 ? 0 : current + by;
                if (index < 0 || index >= items.Count)
                {
                    // A step off the end stays put, a page or Home / End goes to the last one
                    index = e.KeyCode is Keys.Left or Keys.Right or Keys.Up or Keys.Down
                                ? current
                                : Math.Max(0, Math.Min(items.Count - 1, index));
                }
                MoveTo(index, true);
                e.Handled = true;
            }
        }

        /// <summary>
        /// Space does the tile's main action, but never removes; Delete removes.
        /// </summary>
        private void PressButton(Keys key)
        {
            if (CurrentMod is GUIMod mod && InfoSource?.Invoke(mod) is TileInfo info)
            {
                var button = key == Keys.Space
                             && info.Left is TileButton.Install or TileButton.Update or TileButton.Undo
                                 ? info.Left
                           : key == Keys.Delete
                             && (info.Left == TileButton.Remove || info.Right == TileButton.Remove)
                                 ? TileButton.Remove
                                 : TileButton.None;
                if (button != TileButton.None
                    && !Repeated(mod, key == Keys.Space ? TilePart.Left : TilePart.Right))
                {
                    ButtonClicked?.Invoke(mod, button);
                }
            }
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            InvalidateTile(current);
            // Windows has just announced the control itself, so the tile comes second
            SayCurrent();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            InvalidateTile(current);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                boldFont?.Dispose();
                smallFont?.Dispose();
                images?.Dispose();
            }
            base.Dispose(disposing);
        }

        private const TextFormatFlags textFlags = TextFormatFlags.NoPrefix
                                                  | TextFormatFlags.SingleLine
                                                  | TextFormatFlags.EndEllipsis
                                                  | TextFormatFlags.VerticalCenter;
        private const TextFormatFlags textSize  = TextFormatFlags.NoPrefix
                                                  | TextFormatFlags.SingleLine
                                                  | TextFormatFlags.NoPadding;
        private const TextFormatFlags emptyFlags = TextFormatFlags.NoPrefix
                                                   | TextFormatFlags.WordBreak
                                                   | TextFormatFlags.HorizontalCenter;

        private string emptyText = Properties.Resources.ModTilesEmpty;

        private IReadOnlyList<GUIMod> items = Array.Empty<GUIMod>();
        private int        current = -1;
        private int        hot     = -1;
        private TilePart   hotPart = TilePart.None;
        private string     tip     = "";
        private TileHit    pressed = new TileHit(-1, TilePart.None);
        private bool       overThumb;
        private int?       dragFrom;
        private int        iconSize = 20;
        private ModTileImages? images;
        private float      scale    = 1;
        private Font       boldFont  = null!;
        private Font       smallFont = null!;
        private TileLayout layout;

        private readonly TileScroll scroll = new TileScroll();
    }
}
