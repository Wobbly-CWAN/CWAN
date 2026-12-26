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
                AssertButtons(dialog);
                AssertCheckbox(dialog);
                var area = Screen.FromControl(dialog).WorkingArea;
                Assert.IsTrue(area.Contains(dialog.Bounds), $"window {dialog.Bounds} inside the screen {area}");
            });
        }

        [Test]
        public void NormalText_OneRowInTheUsualPlaces()
        {
            WithDialog(1f, dialog =>
            {
                // The Designer's sizes, larger if the screen is scaled
                var margin = Find<ListView>(dialog, "GameInstancesListView").Left;
                var scale  = margin / 12f;
                // A little more than the Designer's 23: LayoutButtons leaves room for the whole "g"
                var height = Find<Button>(dialog, "SelectButton").Height;
                var right  = dialog.ClientSize.Width - margin;
                foreach (var (name, designed) in new (string, int)[]
                         {
                             ("SelectButton", 140), ("AddNewButton", 160),
                             ("RenameButton",  80), ("ForgetButton",  80),
                         })
                {
                    var width = (int)(designed * scale);
                    Assert.AreEqual(new Rectangle(right - width, dialog.ClientSize.Height - margin - height,
                                                  width, height),
                                    Find<Button>(dialog, name).Bounds, name);
                    right -= width + 6;
                }
                AssertCheckbox(dialog);
            });
        }

        // At 560 only the checkbox moves up
        [TestCase(560, 1),
         TestCase(400, 2),
         TestCase(300, 3)]
        public void NarrowWindow_RowsAboveEachOther(int width, int rows)
        {
            WithDialog(1f, dialog =>
            {
                var scaled = width * Find<ListView>(dialog, "GameInstancesListView").Left / 12;
                dialog.MinimumSize = Size.Empty;
                dialog.ClientSize  = new Size(scaled, dialog.ClientSize.Height);
                Application.DoEvents();

                Assert.AreEqual(scaled, dialog.ClientSize.Width, "the window took the size");
                Assert.AreEqual(rows, Buttons(dialog).Select(b => b.Top).Distinct().Count(), "rows");
                AssertButtons(dialog);
                AssertCheckbox(dialog);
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

        [Test]
        public void OpenedNearTheBottomRight_MovedOntoTheScreen()
        {
            WithDialog(1f,
                       dialog =>
                       {
                           var area = Screen.FromControl(dialog).WorkingArea;
                           Assert.IsTrue(area.Contains(dialog.Bounds),
                                         $"window {dialog.Bounds} inside the screen {area}");
                       },
                       dialog =>
                       {
                           var area = Screen.PrimaryScreen!.WorkingArea;
                           dialog.StartPosition = FormStartPosition.Manual;
                           dialog.Location      = new Point(area.Right - 100, area.Bottom - 100);
                       });
        }

        private static void WithDialog(float factor, System.Action<ManageGameInstancesDialog> assert,
                                       System.Action<ManageGameInstancesDialog>? beforeShow = null)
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
                    beforeShow?.Invoke(dialog);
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

        private static void AssertCheckbox(ManageGameInstancesDialog dialog)
        {
            var checkbox = Find<CheckBox>(dialog, "SetAsDefaultCheckbox");
            Assert.IsTrue(dialog.ClientRectangle.Contains(checkbox.Bounds), "checkbox inside the window");
            Assert.GreaterOrEqual(checkbox.Top, Find<LinkLabel>(dialog, "RollbackLinkLabel").Bottom,
                                  "links above the checkbox");
            foreach (var button in Buttons(dialog))
            {
                Assert.IsFalse(button.Bounds.IntersectsWith(checkbox.Bounds), button.Name + " covers the checkbox");
                Assert.GreaterOrEqual(button.Top, Find<LinkLabel>(dialog, "RollbackLinkLabel").Bottom,
                                      "links above " + button.Name);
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
