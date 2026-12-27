// CWAN fork (cwan.11): the saved window geometry, at whatever scale the display has now

using System;
using System.Drawing;

namespace CKAN.GUI
{
    /// <summary>
    /// Window size, mod list width and maximized state to start with
    /// </summary>
    public static class WindowGeometry
    {
        /// <param name="cfg">What was saved, in raw pixels at cfg.GeometryDpi</param>
        /// <param name="dpi">The DPI the window is drawn at now</param>
        /// <param name="workingArea">The room on the window's screen</param>
        public static (Size window, int listWidth, bool maximized) Restore(GUIConfiguration cfg,
                                                                           int              dpi,
                                                                           Size             workingArea)
        {
            var s         = dpi / 96f;
            var maximized = cfg.IsWindowMaximised;
            float width, height, list;
            if (cfg.GeometryDpi == 0 && cfg.WindowSize == DefaultWindow
                                     && cfg.PanelPosition == DefaultList)
            {
                // Never resized: our own default
                width     = 1024 * s;
                height    = 640  * s;
                list      = 650  * s;
                maximized = maximized || width  > 0.9f * workingArea.Width
                                      || height > 0.9f * workingArea.Height;
            }
            else
            {
                // Saved without a DPI: take them as pixels at this one
                var factor = cfg.GeometryDpi > 0 ? dpi / (float)cfg.GeometryDpi : 1f;
                width  = cfg.WindowSize.Width  * factor;
                height = cfg.WindowSize.Height * factor;
                list   = cfg.PanelPosition     * factor;
            }
            // At least the form's minimum size, at most the screen
            var w = Math.Min(Math.Max(Round(width),  Round(880 * s)), workingArea.Width);
            var h = Math.Min(Math.Max(Round(height), Round(400 * s)), workingArea.Height);
            // The side panel keeps 320, the list gets at least 560 if both fit
            var listWidth = Math.Min(Math.Max(Round(list), Round(560 * s)),
                                     (maximized ? workingArea.Width : w) - Round(320 * s));
            return (new Size(w, h), listWidth, maximized);
        }

        private static int Round(float f)
            => (int)Math.Round(f);

        private static readonly Size DefaultWindow = new Size(1024, 500);
        private const           int  DefaultList   = 650;
    }
}
