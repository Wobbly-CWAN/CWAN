#if NETFRAMEWORK || WINDOWS

using System;
using System.Drawing;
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

        #if !NET10_0_OR_GREATER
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
