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
    public class TilePaletteTests
    {
        private static TilePalette Palette(int control, int controlText, int window = 0xFFFFFF)
            => TilePalette.From(Rgb(control), Rgb(controlText), false, Rgb(window), Color.Black,
                                Color.Blue, Color.White);

        // Light, Windows' dark, and a desktop with dark Control colours and a white Window
        [TestCase(0xF0F0F0, 0x000000, 0xFFFFFF),
         TestCase(0x202020, 0xFFFFFF, 0x202020),
         TestCase(0x31363B, 0xEFF0F1, 0xFFFFFF)]
        public void From_EveryTextReadable(int control, int controlText, int window)
        {
            var p = Palette(control, controlText, window);

            foreach (var (name, text, back) in new (string, Color, Color)[]
            {
                ("text",     p.Text,           p.Card),
                ("dim",      p.Dim,            p.Card),
                ("empty",    p.Dim,            p.Page),
                ("neutral",  p.NeutralText,    p.NeutralBack),
                ("update",   p.UpdateBandText, p.UpdateBandBack),
                ("queued",   p.QueuedBandText, p.QueuedBandBack),
                ("conflict", p.ConflictText,   p.ConflictBack),
                ("install",  p.InstallText,    p.InstallBack),
                ("upd btn",  p.UpdateText,     p.UpdateBack),
                ("plain",    p.PlainText,      p.PlainBack),
                ("hot",      p.PlainText,      p.PlainHot),
                ("pressed",  p.PlainText,      p.PlainPressed),
                ("edition",  p.EditionText,    p.EditionBack),
            })
            {
                Assert.GreaterOrEqual(Contrast(text, back), 4.5, name);
            }
            // The big letters where a picture will be only stand in for the name below
            Assert.GreaterOrEqual(Contrast(p.PlaceholderText, p.Placeholder), 2.5);
        }

        [Test]
        public void From_DarkControlWhiteWindow_NoLightSurface()
        {
            var p = Palette(0x31363B, 0xEFF0F1, 0xFFFFFF);

            foreach (var back in new Color[] { p.Page, p.Card, p.CardBorder, p.Placeholder,
                                               p.NeutralBack, p.UpdateBandBack, p.ConflictBack,
                                               p.PlainBack, p.PlainBorder, p.PlainHot,
                                               p.PlainPressed, p.Thumb, p.ThumbHot })
            {
                Assert.LessOrEqual(back.GetBrightness(), 0.6f, back.ToString());
            }
        }

        [Test]
        public void From_HighContrast_OnlySystemColours()
        {
            var system = new Color[] { Color.Black, Color.White, Color.Navy, Color.Yellow,
                                       Color.Lime, Color.Red };
            var p = TilePalette.From(system[0], system[1], true, system[2], system[3],
                                     system[4], system[5]);

            foreach (var property in typeof(TilePalette).GetProperties())
            {
                if (property.GetValue(p) is Color color)
                {
                    CollectionAssert.Contains(system, color, property.Name);
                }
            }
        }

        private static Color Rgb(int rgb)
            => Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);

        // WCAG
        private static double Contrast(Color a, Color b)
        {
            var la = Luminance(a);
            var lb = Luminance(b);
            return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
        }

        private static double Luminance(Color c)
            => (0.2126 * Channel(c.R)) + (0.7152 * Channel(c.G)) + (0.0722 * Channel(c.B));

        private static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
    }
}

#endif
