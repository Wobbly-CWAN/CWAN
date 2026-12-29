#if NETFRAMEWORK || WINDOWS

using System;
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
            // Windows' text size scales the layout once and the font twice
            AssertLinksAndButtons(factor, factor * factor);
        }

        /// <summary>300% on a screen that is too small for the window</summary>
        [Test]
        public void ThreeTimesOnASmallScreen_LinksAndButtonsWhole()
        {
            AssertLinksAndButtons(3, 3);
        }

        private static void AssertLinksAndButtons(float layout, float font)
        {
            AssertLinksAndButtons(layout, font, false);
            AssertLinksAndButtons(layout, font, true);
        }

        private static void AssertLinksAndButtons(float layout, float font, bool select)
        {
            WithDialog(layout, font, dialog =>
            {
                if (select)
                {
                    // The copy's row, so its status and links show
                    Find<ListView>(dialog, "GameInstancesListView").Items.Cast<ListViewItem>()
                        .Last().Selected = true;
                    Application.DoEvents();
                }
                var list     = Find<ListView>(dialog, "GameInstancesListView");
                var upgrade  = Find<LinkLabel>(dialog, "UpgradeLinkLabel");
                var rollback = Find<LinkLabel>(dialog, "RollbackLinkLabel");

                Assert.GreaterOrEqual(upgrade.Height,  upgrade.Font.Height,  "upgrade link's line");
                Assert.GreaterOrEqual(rollback.Height, rollback.Font.Height, "roll back link's line");
                Assert.GreaterOrEqual(upgrade.Top,  list.Bottom,    "upgrade link under the list");
                Assert.GreaterOrEqual(rollback.Top, upgrade.Bottom, "roll back link under upgrade");
                Assert.GreaterOrEqual(list.Height, 40, "the list keeps some rows");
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
                             ("SelectButton", 140), ("RenameButton",  80),
                             ("ForgetButton", 120),
                         })
                {
                    // "Rename..." needs a little more than the Designer's 80 in Mono's font
                    var button = Find<Button>(dialog, name);
                    var width  = Math.Max((int)(designed * scale),
                                          TextRenderer.MeasureText(button.Text, button.Font).Width + (int)(16 * scale));
                    Assert.AreEqual(new Rectangle(right - width, dialog.ClientSize.Height - margin - height,
                                                  width, height),
                                    Find<Button>(dialog, name).Bounds, name);
                    right -= width + 6;
                }
                AssertCheckbox(dialog);
            });
        }

        // At 560 and 400 only the checkbox moves up
        [TestCase(560, 1),
         TestCase(400, 1),
         TestCase(300, 2)]
        public void NarrowWindow_RowsAboveEachOther(int width, int rows)
        {
            WithDialog(1f, dialog =>
            {
                var scaled = width * Find<ListView>(dialog, "GameInstancesListView").Left / 12;
                dialog.MinimumSize = Size.Empty;
                dialog.ClientSize  = new Size(scaled, dialog.ClientSize.Height);
                Application.DoEvents();

                Assert.AreEqual(scaled, dialog.ClientSize.Width, "the window took the size");
                Assert.AreEqual(rows, BottomButtons(dialog).Select(b => b.Top).Distinct().Count(), "rows");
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
            => WithDialog(factor, factor * factor, assert, beforeShow);

        private static void WithDialog(float layout, float font,
                                       System.Action<ManageGameInstancesDialog> assert,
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
                    if (layout > 1)
                    {
                        dialog.Scale(new SizeF(layout, layout));
                        dialog.Font = new Font(dialog.Font.FontFamily, dialog.Font.Size * font);
                    }
                    beforeShow?.Invoke(dialog);
                    dialog.Show();
                    Application.DoEvents();

                    assert(dialog);
                }
            }
        }

        /// <summary>The header and the two buttons above the list</summary>
        private static void AssertTop(ManageGameInstancesDialog dialog)
        {
            var list   = Find<ListView>(dialog, "GameInstancesListView");
            var header = Find<Label>(dialog, "HeaderLabel");
            foreach (var button in new[] { "CreateButton", "AddNewButton" }.Select(name => Find<Button>(dialog, name)))
            {
                Assert.IsFalse(button.Bounds.IntersectsWith(header.Bounds), button.Name + " covers the header");
                Assert.LessOrEqual(button.Bottom, list.Top, button.Name + " above the list");
            }
            Assert.LessOrEqual(header.Bottom, list.Top, "header above the list");
            var whole = TextRenderer.MeasureText(header.Text, header.Font,
                                                 new Size(header.Width, int.MaxValue),
                                                 TextFormatFlags.WordBreak).Height;
            // Large text on a small screen: the header gives way to the list, and only then
            if (header.Height == 0)
            {
                Assert.Less(list.Height - 40, whole, "no room for the header");
            }
            else
            {
                Assert.GreaterOrEqual(header.Height, whole, "the whole header");
            }
        }

        private static void AssertButtons(ManageGameInstancesDialog dialog)
        {
            AssertTop(dialog);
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
            var under = UnderList(dialog);
            Assert.GreaterOrEqual(checkbox.Top, under, "links above the checkbox");
            foreach (var button in BottomButtons(dialog))
            {
                Assert.IsFalse(button.Bounds.IntersectsWith(checkbox.Bounds), button.Name + " covers the checkbox");
                Assert.GreaterOrEqual(button.Top, under, "links above " + button.Name);
            }
        }

        /// <summary>Where the list, the status under it and the links that show end</summary>
        private static int UnderList(ManageGameInstancesDialog dialog)
            => new string[] { "SelectedStatusLabel", "UpgradeLinkLabel", "RollbackLinkLabel", "RemoveAllLinkLabel" }
                   .Select(name => Find<Control>(dialog, name))
                   .Where(c => c.Visible && c.Height > 0)
                   .Select(c => c.Bottom)
                   .Append(Find<ListView>(dialog, "GameInstancesListView").Bottom)
                   .Max();

        private static Button[] Buttons(ManageGameInstancesDialog dialog)
            => BottomButtons(dialog).Concat(new string[] { "CreateButton", "AddNewButton" }
                                                .Select(name => Find<Button>(dialog, name)))
                                    .ToArray();

        private static Button[] BottomButtons(ManageGameInstancesDialog dialog)
            => new string[] { "ForgetButton", "RenameButton", "SelectButton" }
                   .Select(name => Find<Button>(dialog, name))
                   .ToArray();

        private static T Find<T>(Control parent, string name) where T : Control
            => (T)parent.Controls.Find(name, true).Single();
    }
}

#endif
