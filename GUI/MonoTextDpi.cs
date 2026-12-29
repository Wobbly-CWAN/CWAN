using System;
using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using log4net;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: a libgdiplus that draws text through pango ignores Xft.dpi, so the layout grows
    /// and the text doesn't. A fontconfig rule that scales the pixel size, set before libgdiplus
    /// loads its fonts, makes the text follow.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    internal static class MonoTextDpi
    {
        private static readonly ILog log = LogManager.GetLogger(typeof(MonoTextDpi));

        private const string Variable = "FONTCONFIG_FILE";

        private static string? tempFile;
        private static string? oldValue;
        private static float   screenDpi;

        /// <summary>CWAN fork: a fontconfig file that includes the usual one and scales every font</summary>
        internal static string FontConfigXml(string include, float scale)
            => "<?xml version=\"1.0\"?>\n"
             + "<!DOCTYPE fontconfig SYSTEM \"fonts.dtd\">\n"
             + "<fontconfig>\n"
             + $"<include ignore_missing=\"yes\">{SecurityElement.Escape(include)}</include>\n"
             + "<match target=\"font\"><edit name=\"pixelsize\" mode=\"assign\">"
             + "<times><name>pixelsize</name><double>"
             + scale.ToString(CultureInfo.InvariantCulture)
             + "</double></times></edit></match>\n"
             + "</fontconfig>\n";

        /// <summary>CWAN fork: Xft.dpi as a number, 96 when there is none that makes sense</summary>
        internal static float ParseDpi(string? s)
            => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float dpi)
               && dpi >= 48 && dpi <= 960
                   ? dpi
                   : 96;

        /// <summary>
        /// CWAN fork: set the rule if it is needed. Call before anything uses System.Drawing,
        /// and Restore right after.
        /// </summary>
        [ExcludeFromCodeCoverage]
        public static void Apply()
        {
            if (!Platform.IsMono || !Platform.IsUnix || Platform.IsMac)
            {
                return;
            }
            try
            {
                if (Maps().Contains("libgdiplus"))
                {
                    log.Warn("text scale: libgdiplus was loaded early, the text may stay small");
                }
                // RTLD_LAZY; this only maps the library, so its text backend shows
                dlopen("libgdiplus.so.0", 1);
                if (!Maps().Contains("libpangocairo"))
                {
                    return;
                }
                screenDpi = XftDpi();
                if (screenDpi == 96)
                {
                    return;
                }
                oldValue = Environment.GetEnvironmentVariable(Variable);
                var path = Environment.GetEnvironmentVariable("FONTCONFIG_PATH");
                var include = oldValue
                              ?? (path != null ? Path.Combine(path, "fonts.conf")
                                               : "/etc/fonts/fonts.conf");
                tempFile = Path.GetTempFileName();
                File.WriteAllText(tempFile, FontConfigXml(include, screenDpi / 96f));
                Environment.SetEnvironmentVariable(Variable, tempFile);
            }
            catch (DllNotFoundException exc)
            {
                // No libgdiplus or libX11, nothing to do
                log.Debug("text scale: skipped", exc);
            }
            catch (Exception exc)
            {
                log.Warn("text scale: could not set it up", exc);
            }
        }

        /// <summary>CWAN fork: let libgdiplus read the rule, then put the environment back</summary>
        [ExcludeFromCodeCoverage]
        public static void Restore()
        {
            if (tempFile == null)
            {
                return;
            }
            float? k = null;
            try
            {
                using (var g = Graphics.FromHwnd(IntPtr.Zero))
                using (var font = new Font(SystemFonts.DefaultFont.FontFamily, 9f))
                {
                    g.MeasureString("Hg", font);
                    k = TextScale(g);
                }
            }
            catch (Exception exc)
            {
                log.Warn("text scale: could not load the fonts", exc);
            }
            finally
            {
                // Before any child process can inherit it
                Environment.SetEnvironmentVariable(Variable, oldValue);
                try
                {
                    File.Delete(tempFile);
                }
                catch (Exception exc)
                {
                    log.Warn("text scale: could not delete the temporary file", exc);
                }
                tempFile = null;
            }
            if (k is float check)
            {
                var message = string.Format(CultureInfo.InvariantCulture,
                                            "text scale: pango backend, Xft.dpi {0}, check {1:0.00}",
                                            screenDpi, check);
                if (check < (1 + 96 / screenDpi) / 2 || check > 1.2f)
                {
                    log.Warn(message);
                }
                else
                {
                    log.Info(message);
                }
            }
        }

        /// <summary>CWAN fork: about 1 when a font in pixels is drawn at that size</summary>
        [ExcludeFromCodeCoverage]
        private static float TextScale(Graphics g)
        {
            using (var font = new Font(SystemFonts.DefaultFont.FontFamily, 100f, GraphicsUnit.Pixel))
            {
                var ratio = (float)font.FontFamily.GetLineSpacing(font.Style)
                            / font.FontFamily.GetEmHeight(font.Style);
                return g.MeasureString("Hg", font).Height / (100f * ratio);
            }
        }

        [ExcludeFromCodeCoverage]
        private static string Maps()
            => File.Exists("/proc/self/maps") ? File.ReadAllText("/proc/self/maps") : "";

        [ExcludeFromCodeCoverage]
        private static float XftDpi()
        {
            var display = XOpenDisplay(IntPtr.Zero);
            if (display == IntPtr.Zero)
            {
                return 96;
            }
            try
            {
                return ParseDpi(Marshal.PtrToStringAnsi(XGetDefault(display, "Xft", "dpi")));
            }
            finally
            {
                XCloseDisplay(display);
            }
        }

        [DllImport("libdl.so.2")]
        private static extern IntPtr dlopen(string filename, int flags);

        [DllImport("libX11.so.6")]
        private static extern IntPtr XOpenDisplay(IntPtr name);

        [DllImport("libX11.so.6")]
        private static extern IntPtr XGetDefault(IntPtr display, string program, string option);

        [DllImport("libX11.so.6")]
        private static extern int XCloseDisplay(IntPtr display);
    }
}
