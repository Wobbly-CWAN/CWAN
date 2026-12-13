using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using log4net;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork (D47): turns cached mod images into bitmaps for the GUI.
    /// Images are read into memory, so the files stay free to prune or replace.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public static class ModMediaImages
    {
        /// <summary>
        /// Download (or take from the cache) an image of the media index, scaled to fit a box.
        /// A cached file that can't be read is discarded, so it's downloaded again next time.
        /// </summary>
        /// <returns>The image, or null if it's not available</returns>
        public static Bitmap? FetchFitted(ModMedia media, Uri url, Size box)
            => media.Fetch(url) is string path
                   ? LoadFitted(path, box) ?? Discard(media, url)
                   : null;

        /// <summary>
        /// Download (or take from the cache) an image of the media index at its own size
        /// </summary>
        /// <returns>The image, or null if it's not available</returns>
        public static Bitmap? Fetch(ModMedia media, Uri url)
            => media.Fetch(url) is string path
                   ? Load(path) ?? Discard(media, url)
                   : null;

        private static Bitmap? Discard(ModMedia media, Uri url)
        {
            media.Discard(url);
            return null;
        }

        /// <summary>
        /// Load an image file, scaled to fit a box while keeping its shape, or null if it can't be read
        /// </summary>
        public static Bitmap? LoadFitted(string path, Size box)
        {
            try
            {
                using (var stream = new MemoryStream(File.ReadAllBytes(path)))
                using (var src    = Image.FromStream(stream))
                {
                    var scale = Math.Min((double)box.Width  / src.Width,
                                         (double)box.Height / src.Height);
                    var size  = new Size(Math.Max(1, (int)Math.Round(src.Width  * scale)),
                                         Math.Max(1, (int)Math.Round(src.Height * scale)));
                    var bmp = new Bitmap(size.Width, size.Height);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode   = PixelOffsetMode.HighQuality;
                        g.SmoothingMode     = SmoothingMode.HighQuality;
                        g.DrawImage(src, new Rectangle(Point.Empty, size));
                    }
                    return bmp;
                }
            }
            catch (Exception exc)
            {
                log.WarnFormat("Can't load image {0}: {1}", path, exc.Message);
                return null;
            }
        }

        /// <summary>
        /// Load an image file at its own size, or null if it can't be read
        /// </summary>
        public static Bitmap? Load(string path)
        {
            try
            {
                using (var stream = new MemoryStream(File.ReadAllBytes(path)))
                using (var src    = Image.FromStream(stream))
                {
                    return new Bitmap(src);
                }
            }
            catch (Exception exc)
            {
                log.WarnFormat("Can't load image {0}: {1}", path, exc.Message);
                return null;
            }
        }

        /// <summary>A transparent placeholder of a given size, shared</summary>
        public static Bitmap Blank(int width, int height)
            => blanks.GetOrAdd((width, height), wh => new Bitmap(wh.Item1, wh.Item2));

        private static readonly ConcurrentDictionary<(int, int), Bitmap> blanks
            = new ConcurrentDictionary<(int, int), Bitmap>();

        private static readonly ILog log = LogManager.GetLogger(typeof(ModMediaImages));
    }
}
