#if NETFRAMEWORK || WINDOWS

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using System.Drawing;
using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

using CKAN.GUI;

namespace Tests.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class YesNoDialogTests
    {
        // Text that fits the guess keeps the guessed size
        [TestCase(150,  20,  60, 150, false)]
        [TestCase(150,  90,  60, 150, false)]
        // It wraps to more lines than guessed: grow
        [TestCase(150, 200,  60, 260, false)]
        // Too tall for the dialog: scroll
        [TestCase(150, 541,  60, 600, true)]
        [TestCase(150, 540,  60, 600, false)]
        // The guess is over the maximum
        [TestCase(900,  20,  60, 600, true)]
        public void FitHeight_NeverHidesTextWithoutAScrollbar(int  estimate, int textHeight, int chrome,
                                                              int  height,   bool scroll)
        {
            Assert.AreEqual((height, scroll),
                            YesNoDialog.FitHeight(estimate, textHeight, chrome, 600));
        }

        // Where saying yes removes something, Enter says no
        [Test, Apartment(ApartmentState.STA)]
        public void ShowYesNoDialog_DefaultNo_NoButtonIsActive()
        {
            using (var parent = new Form())
            using (var dialog = new YesNoDialog())
            {
                string? active = null;
                dialog.Shown += (sender, e) =>
                {
                    active = dialog.ActiveControl?.Name;
                    dialog.DialogResult = DialogResult.No;
                };

                dialog.ShowYesNoDialog(parent, "Remove all mods?", defaultNo: true);

                Assert.AreEqual("NoButton", active);
            }
        }

        // The real label of the incompatible mods question, at 100% and 150% text size
        [Test]
        public void CheckboxHeight_GrowsForLargerText()
        {
            var label = string.Format(CKAN.GUI.Properties.Resources.MainLaunchDontShow,
                                      "WobblyLife", "1.2.0");
            using (var small = new Font(SystemFonts.DefaultFont.FontFamily, 9f))
            using (var large = new Font(SystemFonts.DefaultFont.FontFamily, 18.56f))
            {
                var height = YesNoDialog.CheckboxHeight(label, large, 313);
                // Mono measures narrower than Windows, where the label takes three lines
                Assert.GreaterOrEqual(height, (CKAN.Platform.IsMono ? 2 : 3) * large.Height);
                // More than the designer's box holds
                Assert.Greater(height, 50);
                Assert.Greater(height, YesNoDialog.CheckboxHeight(label, small, 313));
            }
        }
    }
}

#endif
