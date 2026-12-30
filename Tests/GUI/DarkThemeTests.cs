#if NETFRAMEWORK || WINDOWS

using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN.GUI;

// The WinForms designer namespaces have a CategoryAttribute too
using CategoryAttribute = NUnit.Framework.CategoryAttribute;

namespace Tests.GUI
{
    /// <summary>
    /// CWAN fork: what darkens the parts that stay light in dark mode
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    [Category("Display")]
    public class DarkThemeTests
    {
        [TestCase(0x202326, 0xFFFFFF, true),
         TestCase(0xECE9D8, 0xFFFFFF, false),
         TestCase(0x202326, 0x141618, false),
         TestCase(0xFFFFFF, 0x141618, false)]
        public void NeedsMonoPalette_OnlyDarkControlWithLightWindow(int control, int window, bool expected)
        {
            Assert.AreEqual(expected, DarkTheme.NeedsMonoPalette(Rgb(control), Rgb(window)));
        }

        // White text lies on these under the mouse, and on an open menu's heading
        [TestCase(true), TestCase(false)]
        public void MenuColours_UnderTheMouse(bool dark)
        {
            var usual = new ProfessionalColorTable();
            var ours  = new FlatToolStripColors();
            var rows  = new Func<ProfessionalColorTable, Color>[]
            {
                t => t.MenuItemSelectedGradientBegin, t => t.MenuItemSelectedGradientEnd,
                t => t.ButtonSelectedGradientBegin,   t => t.ButtonSelectedGradientEnd,
            };
            CKAN.GUI.Util.DarkColorsForTests = dark;
            try
            {
                foreach (var colour in rows)
                {
                    if (dark && CKAN.Platform.IsMono)
                    {
                        Assert.GreaterOrEqual(Contrast(Color.White, colour(ours)), 4.5);
                        // And the row can be told from the menu around it
                        Assert.GreaterOrEqual(Contrast(colour(ours), Rgb(0x202326)), 1.5);
                    }
                    else
                    {
                        Assert.AreEqual(colour(usual), colour(ours));
                    }
                }
                if (dark && CKAN.Platform.IsMono)
                {
                    // The window's own, which is dark when the menus are
                    Assert.AreEqual(SystemColors.Control, ours.ToolStripGradientBegin);
                    Assert.AreEqual(SystemColors.Control, ours.ToolStripGradientEnd);
                }
            }
            finally
            {
                CKAN.GUI.Util.DarkColorsForTests = null;
            }
        }

        [Test]
        public void MonoPalette_BreezeDark_GivesReadableColours()
        {
            var control = Rgb(0x202326);
            var palette = DarkTheme.MonoPalette(control, Rgb(0xFCFCFC));

            CollectionAssert.AreEquivalent(
                new string[]
                {
                    "Window", "AppWorkspace", "WindowText", "InfoText", "WindowFrame", "GrayText",
                    "ScrollBar", "Info", "HotTrack", "ControlDark", "ControlDarkDark",
                    "ControlLight", "ControlLightLight",
                },
                palette.Keys);
            Assert.AreEqual(Color.FromArgb(20, 22, 24), palette["Window"]);
            Assert.AreEqual(Color.FromArgb(142, 143, 145), palette["GrayText"]);
            Assert.AreEqual(Color.FromArgb(120, 121, 123), palette["ControlDark"]);
            Assert.GreaterOrEqual(Contrast(palette["WindowText"], palette["Window"]), 7);
            Assert.GreaterOrEqual(Contrast(palette["InfoText"], palette["Info"]), 7);
            Assert.GreaterOrEqual(Contrast(palette["GrayText"], control), 4.5);
        }

        // CWAN fork: Mono's dark buttons, hovered and pressed, and their border
        [Test]
        public void MonoPalette_BreezeDark_ButtonsReadable()
        {
            var control = Rgb(0x202326);
            var text    = Rgb(0xFCFCFC);
            var palette = DarkTheme.MonoPalette(control, text);

            Assert.GreaterOrEqual(Contrast(text, DarkTheme.Blend(control, Color.White, 85)), 4.5);
            Assert.GreaterOrEqual(Contrast(text, DarkTheme.Blend(control, Color.White, 75)), 4.5);
            Assert.GreaterOrEqual(Contrast(palette["ControlDark"], control), 3);
        }

        // CWAN fork: a switched off button looks it
        [Test]
        public void GreyWhenOff_GreyUntilOnAgain()
        {
            using (var button = new Button() { UseVisualStyleBackColor = true })
            {
                DarkTheme.GreyWhenOff(button);
                button.Enabled = false;

                Assert.AreEqual(SystemColors.GrayText, button.ForeColor);
                Assert.AreEqual(SystemColors.Control,  button.BackColor);

                var backChanges = 0;
                button.BackColorChanged += (s, e) => backChanges++;
                button.Enabled = true;

                Assert.AreEqual(SystemColors.ControlText, button.ForeColor);
                Assert.IsTrue(button.UseVisualStyleBackColor);
                // The dark renderer keeps its own fills only once it has seen the colour change
                Assert.GreaterOrEqual(backChanges, 2);
            }
        }

        [Test]
        public void GreyWhenOff_OwnColourLeftAlone()
        {
            using (var button = new Button() { ForeColor = Color.Red, Enabled = false })
            {
                DarkTheme.GreyWhenOff(button);
                Assert.AreEqual(Color.Red, button.ForeColor);
                button.Enabled = true;
                Assert.AreEqual(Color.Red, button.ForeColor);
            }
        }

        [Test]
        public void GreyWhenOff_ColourSetWhileOffStays()
        {
            using (var button = new Button() { Enabled = false })
            {
                DarkTheme.GreyWhenOff(button);
                Assert.AreEqual(SystemColors.GrayText, button.ForeColor);

                button.BackColor = Color.Blue;
                button.ForeColor = Color.White;
                button.Enabled   = true;

                Assert.AreEqual(Color.Blue,  button.BackColor);
                Assert.AreEqual(Color.White, button.ForeColor);
            }
        }

        [Test]
        public void Blend_TakesTheShareOfTheFirst()
        {
            Assert.AreEqual(Color.FromArgb(165, 165, 165),
                            DarkTheme.Blend(Color.White, Color.Black, 65));
        }

        private static Color Rgb(int rgb) => Color.FromArgb(unchecked((int)0xFF000000) | rgb);

        private static double Contrast(Color a, Color b)
        {
            var light = Math.Max(Luminance(a), Luminance(b));
            var dark  = Math.Min(Luminance(a), Luminance(b));
            return (light + 0.05) / (dark + 0.05);
        }

        private static double Luminance(Color c)
        {
            double Channel(byte value)
            {
                var v = value / 255.0;
                return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        }

        [TestCase(FlatStyle.Standard, true,  true),
         TestCase(FlatStyle.System,   true,  true),
         TestCase(FlatStyle.Flat,     true,  false),
         TestCase(FlatStyle.Popup,    true,  false),
         TestCase(FlatStyle.Standard, false, false)]
        public void WantsFlat_OnlyPlainThemedButtons(FlatStyle style, bool plain, bool expected)
        {
            Assert.AreEqual(expected, DarkTheme.WantsFlat(style, plain));
        }

        [TestCase(FlatStyle.Standard, true),
         TestCase(FlatStyle.System,   true),
         TestCase(FlatStyle.Flat,     false),
         TestCase(FlatStyle.Popup,    false)]
        public void WantsFlatBox_OnlyThemedBoxes(FlatStyle style, bool expected)
        {
            Assert.AreEqual(expected, DarkTheme.WantsFlatBox(style));
        }

        [Test]
        public void NeedsSolidBack_OnlySeeThroughOverControl()
        {
            Assert.IsTrue(DarkTheme.NeedsSolidBack(Color.Transparent, SystemColors.Control));
            Assert.IsFalse(DarkTheme.NeedsSolidBack(Color.Transparent, SystemColors.Window));
            Assert.IsFalse(DarkTheme.NeedsSolidBack(Color.Transparent, null));
            Assert.IsFalse(DarkTheme.NeedsSolidBack(SystemColors.Control, SystemColors.Control));
            // Not the named colour, so .NET would not take it for Control
            Assert.IsFalse(DarkTheme.NeedsSolidBack(Color.Transparent, Color.FromArgb(32, 32, 32)));
        }

        [Test]
        public void Flatten_ThemedButton_FlatInSystemColours()
        {
            using (var button = new Button() { UseVisualStyleBackColor = true })
            {
                DarkTheme.Flatten(button);
                Assert.AreEqual(FlatStyle.Flat,          button.FlatStyle);
                Assert.AreEqual(SystemColors.Control,     button.BackColor);
                Assert.AreEqual(SystemColors.ControlText, button.ForeColor);
                Assert.AreEqual(SystemColors.ControlDark, button.FlatAppearance.BorderColor);
            }
        }

        [Test]
        public void Flatten_ButtonWithItsOwnColour_KeepsIt()
        {
            using (var button = new Button() { BackColor = Color.Red })
            {
                // Windows does this when the colour is set, Mono doesn't
                button.UseVisualStyleBackColor = false;
                DarkTheme.Flatten(button);
                Assert.AreEqual(FlatStyle.Flat, button.FlatStyle);
                Assert.AreEqual(Color.Red,      button.BackColor);
            }
        }

        [TestCase("dark",  true),
         TestCase("light", false),
         TestCase(null,    null),
         TestCase("x",     null)]
        public void ForcedColorMode_FollowsTheVariable(string? value, bool? expected)
        {
            var before = Environment.GetEnvironmentVariable("CWAN_COLOR_MODE");
            try
            {
                Environment.SetEnvironmentVariable("CWAN_COLOR_MODE", value);
                Assert.AreEqual(expected, CKAN.GUI.Util.ForcedColorMode);
            }
            finally
            {
                Environment.SetEnvironmentVariable("CWAN_COLOR_MODE", before);
            }
        }

        [Test]
        public void Mix_SixtyForty()
        {
            var mixed = DarkTheme.Mix(Color.White, Color.Black);
            Assert.AreEqual(Color.FromArgb(153, 153, 153), mixed);
        }

        [TestCase(typeof(DataGridViewCheckBoxCell), true),
         TestCase(typeof(UpdateButtonCell),         false),
         TestCase(typeof(DataGridViewTextBoxCell),  false)]
        public void IsPlainCheckCell_OnlyTheCheckBoxCellItself(Type type, bool expected)
        {
            Assert.AreEqual(expected, DarkTheme.IsPlainCheckCell(type));
        }

        [Test]
        public void DrawTick_DrawsSomething()
        {
            using (var bitmap = new Bitmap(16, 16))
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.Black);
                DarkTheme.DrawTick(g, new Rectangle(0, 0, 16, 16), Color.White);
                Assert.IsTrue(Enumerable.Range(0, 16 * 16)
                                        .Any(i => bitmap.GetPixel(i % 16, i / 16).R > 0));
            }
        }

        [TestCase(96,  16),
         TestCase(288, 48)]
        public void CheckImages_TwoScaledByDpi(int dpi, int size)
        {
            using (var images = DarkTheme.CheckImages(dpi))
            {
                Assert.AreEqual(2,                    images.Images.Count);
                Assert.AreEqual(new Size(size, size), images.ImageSize);
            }
        }

        [TestCase(1.0f, 13),
         TestCase(1.25f, 16),
         TestCase(2.0f, 26)]
        public void MonoBoxSide_Scales(float scale, int side)
        {
            Assert.AreEqual(side, DarkTheme.MonoBoxSide(scale));
        }

        #if !NET10_0_OR_GREATER
        [TestCase(1.0f,  false),
         TestCase(1.25f, true)]
        public void MonoWalk_LightDesktop_OnlyWhenScaled(float scale, bool walk)
        {
            var was = DarkTheme.MonoScale;
            DarkTheme.MonoScale = () => scale;
            try
            {
                // Only Mono's controls are drawn on; .NET Framework on Windows scales its own
                Assert.AreEqual(walk && CKAN.Platform.IsMono, DarkTheme.MonoWalk);
            }
            finally
            {
                DarkTheme.MonoScale = was;
            }
        }

        [Test]
        public void SetCheckBoxes_NotActive_OnlyCheckBoxes()
        {
            using (var list = new ThemedListView())
            {
                list.SetCheckBoxes(true);
                Assert.IsTrue(list.CheckBoxes);
                Assert.IsNull(list.StateImageList);
            }
        }

        [Test]
        public void Active_Net481_Never()
        {
            Assert.IsFalse(DarkTheme.Active);
        }
        #endif

        [Test]
        public void Apply_NotActive_ChangesNothing()
        {
            Assume.That(DarkTheme.Active, Is.False);
            using (var panel  = new Panel())
            using (var button = new Button() { UseVisualStyleBackColor = true })
            {
                panel.Controls.Add(button);
                DarkTheme.Apply(panel);
                Assert.AreEqual(FlatStyle.Standard, button.FlatStyle);
                Assert.IsTrue(button.UseVisualStyleBackColor);
            }
        }
    }
}

#endif
