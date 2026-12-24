#if NETFRAMEWORK || WINDOWS

using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN;
using CKAN.GUI;

using Tests.Data;

namespace Tests.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture, Apartment(ApartmentState.STA)]
    public class GamesWindowLayoutTests
    {
        [TestCase(1f),
         TestCase(1.25f),
         TestCase(1.5f),
         TestCase(2f)]
        public void TextSize_LinksAndButtonsWhole(float factor)
        {
            WithDialog(factor, dialog =>
            {
                var list     = Find<ListView>(dialog, "GameInstancesListView");
                var upgrade  = Find<LinkLabel>(dialog, "UpgradeLinkLabel");
                var rollback = Find<LinkLabel>(dialog, "RollbackLinkLabel");

                Assert.GreaterOrEqual(upgrade.Height,  upgrade.Font.Height,  "upgrade link's line");
                Assert.GreaterOrEqual(rollback.Height, rollback.Font.Height, "roll back link's line");
                Assert.GreaterOrEqual(upgrade.Top,  list.Bottom,    "upgrade link under the list");
                Assert.GreaterOrEqual(rollback.Top, upgrade.Bottom, "roll back link under upgrade");
                foreach (var button in Buttons(dialog))
                {
                    Assert.LessOrEqual(rollback.Bottom, button.Top, "links above " + button.Name);
                }
                AssertButtons(dialog);
                // On a screen too narrow to widen, the checkbox is covered first
                if (dialog.Width < Screen.FromControl(dialog).WorkingArea.Width)
                {
                    Assert.GreaterOrEqual(Find<Button>(dialog, "ForgetButton").Left,
                                          Find<CheckBox>(dialog, "SetAsDefaultCheckbox").Right,
                                          "buttons right of the checkbox");
                }
            });
        }

        [Test]
        public void Buttons_LongTexts_NoneCoversAnother()
        {
            WithDialog(1f, dialog =>
            {
                Find<Button>(dialog, "SelectButton").Text = "A very long text on this button";
                dialog.PerformLayout();

                AssertButtons(dialog);
            });
        }

        private static void WithDialog(float factor, System.Action<ManageGameInstancesDialog> assert)
        {
            using (var steam  = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                             Path.Combine(target, "copy"), null,
                                             CancellationToken.None);
                using (var dialog = new ManageGameInstancesDialog(steam.Manager, false, new NullUser()))
                {
                    if (factor > 1)
                    {
                        // Windows' text size scales the layout once and the font twice
                        dialog.Scale(new SizeF(factor, factor));
                        dialog.Font = new Font(dialog.Font.FontFamily, dialog.Font.Size * factor * factor);
                    }
                    dialog.Show();
                    Application.DoEvents();

                    assert(dialog);
                }
            }
        }

        private static void AssertButtons(ManageGameInstancesDialog dialog)
        {
            var buttons = Buttons(dialog);
            foreach (var button in buttons)
            {
                Assert.GreaterOrEqual(button.Width, TextRenderer.MeasureText(button.Text, button.Font).Width,
                                      button.Name + " shows its text");
                Assert.IsTrue(dialog.ClientRectangle.Contains(button.Bounds), button.Name + " inside the window");
                foreach (var other in buttons.Where(b => b != button))
                {
                    Assert.IsFalse(button.Bounds.IntersectsWith(other.Bounds),
                                   $"{button.Name} covers {other.Name}");
                }
            }
        }

        private static Button[] Buttons(ManageGameInstancesDialog dialog)
            => new string[] { "ForgetButton", "RenameButton", "AddNewButton", "SelectButton" }
                   .Select(name => Find<Button>(dialog, name))
                   .ToArray();

        private static T Find<T>(Control parent, string name) where T : Control
            => (T)parent.Controls.Find(name, true).Single();
    }
}

#endif
