#if NETFRAMEWORK || WINDOWS

using System;
using System.Drawing;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN.GUI;

namespace Tests.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class FontScaleTests
    {
        [TestCase(110), TestCase(120), TestCase(144), TestCase(168),
         TestCase(192), TestCase(240), TestCase(288)]
        public void Scale_PointFont_WholePixelsNotScaledTwice(int dpi)
        {
            using (var f = new Font(SystemFonts.DefaultFont.FontFamily, 8.25f, FontStyle.Bold))
            using (var s = f.Scale(dpi))
            {
                var pixels = s.SizeInPoints * dpi / 72;

                Assert.AreEqual(Math.Round(pixels), pixels, 0.01);
                Assert.AreEqual(8.25f, s.SizeInPoints, 36f / dpi + 0.01f);
                Assert.IsTrue(s.Bold);
                using (var twice = s.Scale(dpi))
                {
                    Assert.AreEqual(s.SizeInPoints, twice.SizeInPoints, 0.01);
                }
            }
        }
    }
}

#endif
