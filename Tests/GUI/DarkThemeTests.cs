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

        #if !NET10_0_OR_GREATER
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
