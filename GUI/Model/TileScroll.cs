using System;
using System.Drawing;

namespace CKAN.GUI
{
    /// <summary>CWAN fork: the scroll position of the tiles and the thumb that shows it</summary>
    public sealed class TileScroll
    {
        public int Value    { get; private set; }
        public int ContentH { get; private set; }
        public int ViewH    { get; private set; }
        /// <summary>The smallest thumb</summary>
        public int MinThumb { get; set; } = 24;

        public int Max => Math.Max(0, ContentH - ViewH);

        public void SetSizes(int contentH, int viewH)
        {
            ContentH = contentH;
            ViewH    = viewH;
            SetValue(Value);
        }

        /// <returns>true if the position changed</returns>
        public bool SetValue(int value)
        {
            var old = Value;
            Value = Math.Max(0, Math.Min(Max, value));
            return Value != old;
        }

        private int ThumbHeight
            => Math.Min(ViewH, Math.Max(MinThumb, (int)((long)ViewH * ViewH / Math.Max(1, ContentH))));

        /// <summary>The thumb in the strip at the right edge of a view, empty if nothing scrolls</summary>
        public Rectangle Thumb(Size view, int stripW)
        {
            if (Max <= 0 || ViewH <= 0)
            {
                return Rectangle.Empty;
            }
            var height = ThumbHeight;
            var y      = (int)((long)(ViewH - height) * Value / Max);
            return new Rectangle(view.Width - stripW, y, stripW, height);
        }

        /// <summary>The position that puts the thumb's top there</summary>
        public int ValueForThumbTop(int y)
        {
            var track = ViewH - ThumbHeight;
            return track <= 0 ? 0
                              : Math.Max(0, Math.Min(Max, (int)Math.Round((double)y * Max / track)));
        }
    }
}
