#if NETFRAMEWORK || WINDOWS

using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN.GUI;

namespace Tests.GUI
{
    /// <summary>
    /// CWAN fork: the text of a RichTextBox has the box's colour, not the control's own black
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    [Category("Display")]
    public class RichTextColourTests
    {
        // Text and background of the box: dark and light, in the Windows build and on Mono
        [TestCase(0xFFFFFF, 0x2E2E2E),
         TestCase(0xFCFCFC, 0x202326),
         TestCase(0x000000, 0xF5F5F5),
         TestCase(0x000000, 0xDCDAD5),
         Apartment(ApartmentState.STA)]
        public void ErrorDialog_Text_Readable(int fore, int back)
        {
            using (var dialog = new ErrorDialog())
            {
                var box = Box(dialog, "ErrorMessage");
                box.ForeColor = Rgb(fore);
                box.BackColor = Rgb(back);

                // Twice, as the dialog is used again
                foreach (var time in new string[] { "first", "second" })
                {
                    box.Text = "Error: the game folder is missing.";
                    dialog.Show();
                    Application.DoEvents();
                    AssertReadable(box, $"{time} time, as first shown");

                    box.Text += Environment.NewLine + Environment.NewLine
                                + "More: https://github.com/Wobbly-CWAN";
                    Application.DoEvents();
                    AssertReadable(box, $"{time} time, after more text");

                    dialog.Hide();
                    // Closing a dialog shown with ShowDialog destroys its window
                    typeof(Control).GetMethod("DestroyHandle", BindingFlags.Instance | BindingFlags.NonPublic)!
                                   .Invoke(dialog, null);
                }
            }
        }

        [TestCase(0xFFFFFF, 0x2E2E2E),
         TestCase(0x000000, 0xF5F5F5),
         Apartment(ApartmentState.STA)]
        public void NewUpdateDialog_Notes_Readable(int fore, int back)
        {
            using (var dialog = new NewUpdateDialog("v1.0", "Made up notes"))
            {
                var box = Box(dialog, "ReleaseNotesTextbox");
                box.ForeColor = Rgb(fore);
                box.BackColor = Rgb(back);
                dialog.Show();
                Application.DoEvents();

                AssertReadable(box, "as first shown");
                dialog.Close();
            }
        }

        // A detected link is dark blue, whatever the box's colour is
        [TestCase(true,  false),
         TestCase(false, true),
         Apartment(ApartmentState.STA)]
        public void LinksDetected_OnlyOnLight(bool dark, bool detected)
        {
            CKAN.GUI.Util.DarkColorsForTests = dark;
            try
            {
                using (var error  = new ErrorDialog())
                using (var update = new NewUpdateDialog("v1.0", "https://example.invalid"))
                {
                    Assert.AreEqual(detected, Box(error,  "ErrorMessage").DetectUrls);
                    Assert.AreEqual(detected, Box(update, "ReleaseNotesTextbox").DetectUrls);
                }
            }
            finally
            {
                CKAN.GUI.Util.DarkColorsForTests = null;
            }
        }

        private static RichTextBox Box(Form form, string name)
            => (RichTextBox)form.Controls.Find(name, true).Single();

        // The colour the control has for the text itself, which may not be the box's
        private static void AssertReadable(RichTextBox box, string when)
        {
            box.SelectAll();
            var text = box.SelectionColor;
            box.Select(0, 0);
            Assert.GreaterOrEqual(Contrast(text, box.BackColor), 4.5, $"{when}: {text} on {box.BackColor}");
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
    }
}

#endif
