using System;
using System.Drawing;

namespace CKAN.GUI
{
    /// <summary>CWAN fork: how much of a tile fits in the window</summary>
    public enum TileLevel
    {
        /// <summary>Picture, name, description, state and buttons</summary>
        Full,
        /// <summary>No description, a shorter picture</summary>
        Short,
        /// <summary>No description, no picture</summary>
        Text,
    }

    /// <summary>CWAN fork: the parts of one tile, in the coordinates of its bounds</summary>
    public struct TileParts
    {
        public Rectangle Picture, Icon, Name, Abstract, Band, Left, Right, Edition;
    }

    /// <summary>CWAN fork: sizes and places of the mod tiles</summary>
    public sealed class TileLayout
    {
        private TileLayout()
        {
        }

        public int       Count    { get; private set; }
        public int       Columns  { get; private set; }
        public int       Rows     { get; private set; }
        public int       TileW    { get; private set; }
        public int       TileH    { get; private set; }
        public int       PicH     { get; private set; }
        public TileLevel Level    { get; private set; }
        public int       ContentH { get; private set; }

        /// <summary>Around the tiles</summary>
        public int Margin  { get; private set; }
        /// <summary>Between tiles</summary>
        public int Gap     { get; private set; }
        /// <summary>Inside a tile</summary>
        public int Padding { get; private set; }
        /// <summary>Width of the scroll strip at the right edge</summary>
        public int Strip   { get; private set; }

        private int nameH, abstractH, bandH, buttonH, pillH, g4, g6, icon;
        private float scale;

        /// <param name="viewW">Width of the view in pixels</param>
        /// <param name="viewH">Height of the view in pixels</param>
        /// <param name="s">Display scale times text scale</param>
        /// <param name="fh">Height of a line of text</param>
        /// <param name="icon">Size of the small icon</param>
        /// <param name="count">How many tiles</param>
        public static TileLayout Measure(int viewW, int viewH, float s, int fh, int icon, int count)
        {
            int Sc(int v) => (int)Math.Round(v * s);
            var t = new TileLayout()
            {
                Count   = count,
                Margin  = Sc(8),
                Gap     = Sc(8),
                Padding = Sc(8),
                Strip   = Sc(12),
                scale   = s,
                icon    = icon,
                g4      = Sc(4),
                g6      = Sc(6),
                nameH   = icon + Sc(4),
                abstractH = 2 * fh,
                bandH   = fh + Sc(8),
                buttonH = fh + Sc(12),
                pillH   = Math.Min(icon + Sc(4), fh + Sc(4)),
            };
            var avail = viewW - t.Strip - (2 * t.Margin);
            t.Columns = Math.Max(1, (avail + t.Gap) / Math.Max(1, Sc(200) + t.Gap));
            t.TileW   = Math.Max(Sc(140), (avail - ((t.Columns - 1) * t.Gap)) / t.Columns);

            var picFull    = t.TileW * 9 / 16;
            var room       = viewH - (2 * t.Margin);
            var blockFull  = t.Padding + t.nameH + t.g4 + t.abstractH + t.g6 + t.bandH + t.g6
                             + t.buttonH + t.Padding;
            var blockShort = blockFull - t.g4 - t.abstractH;
            if (room >= picFull + blockFull)
            {
                t.Level = TileLevel.Full;
                t.PicH  = picFull;
                t.TileH = t.PicH + blockFull;
            }
            else if (room >= Sc(64) + blockShort)
            {
                t.Level = TileLevel.Short;
                t.PicH  = Math.Min(picFull, room - blockShort);
                t.TileH = t.PicH + blockShort;
            }
            else
            {
                t.Level = TileLevel.Text;
                t.PicH  = 0;
                t.TileH = blockShort;
            }
            t.Rows     = (count + t.Columns - 1) / t.Columns;
            t.ContentH = (2 * t.Margin) + (t.Rows * t.TileH) + (Math.Max(0, t.Rows - 1) * t.Gap);
            return t;
        }

        /// <summary>A tile's place in the content, before scrolling</summary>
        public Rectangle TileBounds(int index)
            => new Rectangle(Margin + ((index % Columns) * (TileW + Gap)),
                             Margin + ((index / Columns) * (TileH + Gap)),
                             TileW, TileH);

        /// <summary>The tile at a place of the content, or -1</summary>
        public int IndexAt(Point content)
        {
            var x = content.X - Margin;
            var y = content.Y - Margin;
            if (x < 0 || y < 0)
            {
                return -1;
            }
            var col = x / (TileW + Gap);
            var row = y / (TileH + Gap);
            if (col >= Columns || x % (TileW + Gap) >= TileW || y % (TileH + Gap) >= TileH)
            {
                return -1;
            }
            var index = (row * Columns) + col;
            return index < Count ? index : -1;
        }

        /// <summary>
        /// Where the parts of a tile are. The right button is as wide as its text, the left one
        /// takes the rest; if that's too little for its text, they share the row equally.
        /// </summary>
        public TileParts Parts(Rectangle tile, int leftTextW, int rightTextW, bool hasRight,
                               int editionTextW = 0)
        {
            var parts = new TileParts()
            {
                Picture = new Rectangle(tile.X, tile.Y, tile.Width, PicH),
            };
            var x = tile.X + Padding;
            var w = tile.Width - (2 * Padding);
            var y = tile.Y + PicH + Padding;
            parts.Icon = new Rectangle(x, y + ((nameH - icon) / 2), icon, icon);
            parts.Name = new Rectangle(x + icon + g6, y, w - icon - g6, nameH);
            if (editionTextW > 0)
            {
                var pillW = Math.Min(editionTextW + (2 * g6), w);
                if (PicH >= pillH + (2 * g6))
                {
                    // In the top left corner of the picture
                    parts.Edition = new Rectangle(x, tile.Y + g6, pillW, pillH);
                }
                else if (parts.Name.Width - pillW - g6 >= (int)Math.Round(56 * scale))
                {
                    // No picture: at the right end of the name row, if the name keeps some room
                    parts.Edition = new Rectangle(x + w - pillW, y + ((nameH - pillH) / 2), pillW, pillH);
                    parts.Name.Width -= pillW + g6;
                }
            }
            y += nameH;
            if (Level == TileLevel.Full)
            {
                y += g4;
                parts.Abstract = new Rectangle(x, y, w, abstractH);
                y += abstractH;
            }
            y += g6;
            parts.Band = new Rectangle(x, y, w, bandH);
            y += bandH + g6;

            if (!hasRight)
            {
                parts.Left = new Rectangle(x, y, w, buttonH);
                return parts;
            }
            var inner  = (int)Math.Round(16 * scale);
            var rightW = rightTextW + inner;
            var leftW  = w - rightW - g6;
            if (leftW < leftTextW + inner)
            {
                leftW  = (w - g6) / 2;
                rightW = w - g6 - leftW;
            }
            parts.Left  = new Rectangle(x, y, leftW, buttonH);
            parts.Right = new Rectangle(x + leftW + g6, y, rightW, buttonH);
            return parts;
        }

        /// <summary>Thumbnail widths come in steps, so that resizing doesn't load them all again</summary>
        public static int Bucket(int tileW) => (tileW + 31) / 32 * 32;
    }
}
