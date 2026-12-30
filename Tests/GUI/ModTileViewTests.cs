#if NETFRAMEWORK || WINDOWS

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN.GUI;
using CKAN.Games.WobblyLife;

// The WinForms designer namespaces have a CategoryAttribute too
using CategoryAttribute = NUnit.Framework.CategoryAttribute;

namespace Tests.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class ModTileViewTests
    {
        [TestCase(0),
         TestCase(1),
         TestCase(300)]
        [Category("Display")]
        public void Paint_ManyOrNone_DoesNotThrow(int count)
        {
            WithView(count, (view, form) =>
            {
                using (var bmp = new Bitmap(view.Width, view.Height))
                {
                    Assert.DoesNotThrow(() => view.DrawToBitmap(bmp, view.ClientRectangle));
                }
            });
        }

        [Test]
        [Category("Display")]
        public void Paint_ThreeHundred_Fast()
        {
            WithView(300, (view, form) =>
            {
                using (var bmp = new Bitmap(view.Width, view.Height))
                {
                    view.DrawToBitmap(bmp, view.ClientRectangle);
                    var watch = Stopwatch.StartNew();
                    for (int i = 0; i < 5; ++i)
                    {
                        view.DrawToBitmap(bmp, view.ClientRectangle);
                    }
                    Assert.Less(watch.ElapsedMilliseconds / 5, 50);
                }
            });
        }

        [Test]
        [Category("Display")]
        public void PartBounds_FirstTile_InsideView()
        {
            WithView(5, (view, form) =>
            {
                foreach (var part in new TilePart[] { TilePart.Tile, TilePart.Picture, TilePart.Icon,
                                                      TilePart.Name, TilePart.Band, TilePart.Left,
                                                      TilePart.Right })
                {
                    var bounds = view.PartBounds(0, part);
                    Assert.IsFalse(bounds.IsEmpty, part.ToString());
                    Assert.IsTrue(view.ClientRectangle.Contains(bounds), $"{part} {bounds}");
                }
            });
        }

        [Test]
        [Category("Display")]
        public void HitTest_PartsAndGaps()
        {
            WithView(5, (view, form) =>
            {
                foreach (var part in new TilePart[] { TilePart.Left, TilePart.Right, TilePart.Band })
                {
                    var bounds = view.PartBounds(1, part);
                    var hit    = view.HitTest(new Point(bounds.X + 2, bounds.Y + 2));
                    Assert.AreEqual(1,    hit.Index);
                    Assert.AreEqual(part, hit.Part);
                }
                Assert.AreEqual(-1, view.HitTest(new Point(1, 1)).Index);
                Assert.AreEqual(-1, view.HitTest(new Point(view.ClientSize.Width - 2, 40)).Index);
            });
        }

        [Test]
        [Category("Display")]
        public void Keys_MoveCurrentAndRaise()
        {
            WithView(20, (view, form) =>
            {
                var moves   = new List<int>();
                view.CurrentChanged += moves.Add;
                var columns = view.Measured.Columns;
                Assert.Greater(columns, 1);

                Press(view, Keys.Right);
                Press(view, Keys.Right);
                Press(view, Keys.Down);
                Press(view, Keys.Left);
                Press(view, Keys.Up);
                Press(view, Keys.End);
                Assert.Greater(view.ScrollValue, 0);
                Press(view, Keys.Right);
                Press(view, Keys.Home);

                CollectionAssert.AreEqual(new int[] { 0, 1, 1 + columns, columns, 0, 19, 0 }, moves);
                Assert.AreEqual(0, view.ScrollValue);
            });
        }

        [Test]
        [Category("Display")]
        public void CurrentSetFromOutside_NoEvent()
        {
            WithView(3, (view, form) =>
            {
                var moves = new List<int>();
                view.CurrentChanged += moves.Add;

                view.Current = 2;
                Assert.AreEqual(2, view.Current);
                view.Current = 7;
                Assert.AreEqual(-1, view.Current);

                Assert.IsEmpty(moves);
            });
        }

        [Test]
        [Category("Display")]
        public void Click_OnPartsOfATile_RaisesThatButton()
        {
            WithView(5, (view, form) =>
            {
                var clicks = new List<TileButton>();
                view.ButtonClicked += (mod, button) => clicks.Add(button);
                var now = 0L;
                view.Clock = () => now += 10000;

                foreach (var part in new TilePart[] { TilePart.Name, TilePart.Left, TilePart.Right })
                {
                    Click(view, Middle(view.PartBounds(0, part)));
                }

                CollectionAssert.AreEqual(new TileButton[] { TileButton.Details, TileButton.Install,
                                                             TileButton.Details },
                                          clicks);
                Assert.AreEqual(0, view.Current);
            });
        }

        [Test]
        [Category("Display")]
        public void MouseWheel_Scrolls()
        {
            WithView(30, (view, form) =>
            {
                Call(view, "OnMouseWheel", new MouseEventArgs(MouseButtons.None, 0, 20, 20, -120));

                Assert.Greater(view.ScrollValue, 0);
            });
        }

        // CWAN fork: every button of every state
        [TestCase(false, false, TileButton.Install, TileButton.Details, TestName = "Click_NotInstalled"),
         TestCase(true,  true,  TileButton.Update,  TileButton.Remove,  TestName = "Click_UpdateWaiting"),
         TestCase(true,  false, TileButton.Details, TileButton.Remove,  TestName = "Click_Installed")]
        [Category("Display")]
        public void Click_EachButtonPart_RaisesItsButton(bool installed, bool update,
                                                         TileButton left, TileButton right)
        {
            WithView(3, (view, form) =>
            {
                Offer(view, installed, update);
                var clicks = new List<TileButton>();
                view.ButtonClicked += (mod, button) => clicks.Add(button);

                // Far apart, else the second is a double click's
                var now = 0L;
                view.Clock = () => now += 10000;

                Click(view, Middle(view.PartBounds(0, TilePart.Left)));
                Click(view, Middle(view.PartBounds(0, TilePart.Right)));

                CollectionAssert.AreEqual(new TileButton[] { left, right }, clicks);
            });
        }

        [Test]
        [Category("Display")]
        public void Press_ThatLeavesTheButton_RaisesNothing()
        {
            WithView(3, (view, form) =>
            {
                var clicks = new List<TileButton>();
                view.ButtonClicked += (mod, button) => clicks.Add(button);
                var from = Middle(view.PartBounds(0, TilePart.Left));
                var to   = Middle(view.PartBounds(0, TilePart.Right));

                Call(view, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, from.X, from.Y, 0));
                Call(view, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 0, to.X, to.Y, 0));
                Call(view, "OnMouseUp",   new MouseEventArgs(MouseButtons.Left, 1, to.X, to.Y, 0));

                Assert.IsEmpty(clicks);
            });
        }

        // Space does the main action but never removes, Delete removes
        [TestCase(false, false, Keys.Space,  new TileButton[] { TileButton.Install }, TestName = "Key_Space_Installs"),
         TestCase(true,  true,  Keys.Space,  new TileButton[] { TileButton.Update },  TestName = "Key_Space_Updates"),
         TestCase(true,  false, Keys.Space,  new TileButton[] { },                    TestName = "Key_Space_NeverRemoves"),
         TestCase(true,  false, Keys.Delete, new TileButton[] { TileButton.Remove },  TestName = "Key_Delete_Removes"),
         TestCase(true,  true,  Keys.Delete, new TileButton[] { TileButton.Remove },  TestName = "Key_Delete_RemovesWithUpdate"),
         TestCase(false, false, Keys.Delete, new TileButton[] { },                    TestName = "Key_Delete_NothingToRemove")]
        [Category("Display")]
        public void ActionKeys(bool installed, bool update, Keys key, TileButton[] expected)
        {
            WithView(3, (view, form) =>
            {
                Offer(view, installed, update);
                var clicks = new List<TileButton>();
                view.ButtonClicked += (mod, button) => clicks.Add(button);
                view.Current = 0;

                Press(view, key);

                CollectionAssert.AreEqual(expected, clicks);
            });
        }

        [Test]
        [Category("Display")]
        public void ContextRequested_MouseAndKeys()
        {
            WithView(5, (view, form) =>
            {
                var requests = new List<Point?>();
                view.ContextRequested += (mod, at) => requests.Add(at);
                var name = view.PartBounds(1, TilePart.Name);
                var mid  = Middle(name);

                Call(view, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, mid.X, mid.Y, 0));
                Assert.AreEqual(1, view.Current);
                Press(view, Keys.Apps);
                Press(view, Keys.Shift | Keys.F10);

                var at = view.PointToScreen(name.Location);
                CollectionAssert.AreEqual(new Point?[] { null, at, at }, requests);
            });
        }

        [Test]
        [Category("Display")]
        public void TipFor_StateAndCutName()
        {
            WithView(2, (view, form) =>
            {
                view.InfoSource = m => TileInfo.For("A name far too long for one line of any tile at all",
                                                    "", null, "1.0", false, false,
                                                    DetailsActions.For(false, true, false, "1.0", null),
                                                    null, null);

                Assert.AreEqual(string.Format(CKAN.GUI.Properties.Resources.ModTileNotInstalled, "1.0"),
                                view.TipFor(new TileHit(0, TilePart.Band)));
                StringAssert.StartsWith("A name far", view.TipFor(new TileHit(0, TilePart.Name)));
                Assert.AreEqual("", view.TipFor(new TileHit(0, TilePart.Left)));
                Assert.AreEqual("", view.TipFor(new TileHit(-1, TilePart.None)));
            });
        }

        [TestCase(0),
         TestCase(1),
         TestCase(300)]
        [Category("Display")]
        public void Edition_TagTipClickAndPaint(int count)
        {
            WithView(count, (view, form) =>
            {
                view.InfoSource = m => TileInfo.For(m.Name, m.Abstract, null, "1.0", false, false,
                                                    DetailsActions.For(false, true, false, "1.0", null),
                                                    null, null, ModEdition.GamePass, true);
                using (var bitmap = new Bitmap(view.Width, view.Height))
                {
                    view.DrawToBitmap(bitmap, view.ClientRectangle);
                }
                if (count > 0)
                {
                    var at      = Middle(view.PartBounds(0, TilePart.Edition));
                    var pressed = new List<TileButton>();
                    view.ButtonClicked += (mod, button) => pressed.Add(button);
                    Assert.AreEqual(TilePart.Edition, view.HitTest(at).Part);
                    Assert.AreEqual("For the PC Game Pass version of the game",
                                    view.TipFor(new TileHit(0, TilePart.Edition)));
                    Click(view, at);
                    CollectionAssert.AreEqual(new TileButton[] { TileButton.Details }, pressed);
                }
            });
        }

        // Long names put the tag at the three places; authors of one and two lines
        [Test]
        [Category("Display")]
        public void Paint_AuthorAndTag_DoesNotThrow([Values(0, 1, 300)] int count,
                                                    [Values(0, 1, 200)] int authorLength,
                                                    [Values("A", "A name far too long for the row it is in")]
                                                        string name,
                                                    [Values(140, 700)] int width)
        {
            WithView(count, (view, form) =>
            {
                var authors = authorLength == 0 ? new string[0]
                                                : new string[] { new string('a', authorLength) };
                view.InfoSource = m => TileInfo.For(name, m.Abstract, null, "1.0", false, false,
                                                    DetailsActions.For(false, true, false, "1.0", null),
                                                    null, null, ModEdition.GamePass, false, authors);
                form.ClientSize = new Size(width, 500);
                using (var bitmap = new Bitmap(view.Width, view.Height))
                {
                    Assert.DoesNotThrow(() => view.DrawToBitmap(bitmap, view.ClientRectangle));
                }
            });
        }

        [Test]
        [Category("Display")]
        public void Author_SmallerThanTheName()
        {
            WithView(1, (view, form) =>
            {
                Assert.AreEqual(view.Font.SizeInPoints * 0.88f, view.AuthorFontSize, 0.01f);
                Assert.Less(view.AuthorFontSize, view.Font.SizeInPoints);
            });
        }

        [Test]
        [Category("Display")]
        public void Author_NarrowTile_TipWhenCutOnly()
        {
            WithView(1, (view, form) =>
            {
                var authors = new string[] { "Alexandria Featherstonehaugh", "Bartholomew Quillington",
                                             "Cassandra Vandermolen" };
                view.InfoSource = m => TileInfo.For(m.Name, m.Abstract, null, "1.0", false, false,
                                                    DetailsActions.For(false, true, false, "1.0", null),
                                                    null, null, null, false, authors);
                // One column, 180 wide at 96 DPI
                form.ClientSize = new Size(208, 500);
                Application.DoEvents();

                Assert.AreEqual(AuthorTexts.ByLine(authors),
                                view.TipFor(new TileHit(0, TilePart.Author)));

                authors = new string[] { "Mira" };
                Assert.AreEqual("", view.TipFor(new TileHit(0, TilePart.Author)));
            });
        }

        [Test]
        [Category("Display")]
        public void Paint_Authors_DoesNotThrow([Values(0, 1, 3)] int count,
                                               [Values(1f, 2f)]  float scale)
        {
            WithView(1, (view, form) =>
            {
                var authors = Enumerable.Range(0, count).Select(i => $"Author number {i}").ToArray();
                view.InfoSource = m => TileInfo.For(m.Name, m.Abstract, null, "1.0", false, false,
                                                    DetailsActions.For(false, true, false, "1.0", null),
                                                    null, null, ModEdition.GamePass, false, authors);
                view.ApplyScale(scale);
                using (var bitmap = new Bitmap(view.Width, view.Height))
                {
                    Assert.DoesNotThrow(() => view.DrawToBitmap(bitmap, view.ClientRectangle));
                }
            });
        }

        [Test]
        [Category("Display")]
        public void Author_HitTipAndClick()
        {
            WithView(1, (view, form) =>
            {
                var authors = new string[] { "Ann" };
                view.InfoSource = m => TileInfo.For(m.Name, m.Abstract, null, "1.0", false, false,
                                                    DetailsActions.For(false, true, false, "1.0", null),
                                                    null, null, null, false, authors);
                var clicks = new List<TileButton>();
                view.ButtonClicked += (mod, button) => clicks.Add(button);
                var at = Middle(view.PartBounds(0, TilePart.Author));

                Assert.AreEqual(TilePart.Author, view.HitTest(at).Part);
                Assert.AreEqual("", view.TipFor(new TileHit(0, TilePart.Author)));
                Click(view, at);
                CollectionAssert.AreEqual(new TileButton[] { TileButton.Details }, clicks);

                authors = new string[] { new string('a', 200) };
                Assert.AreEqual("by " + authors[0], view.TipFor(new TileHit(0, TilePart.Author)));
            });
        }

        [Test]
        [Category("Display")]
        public void Tile_OtherButtonRightAfter_Counts()
        {
            WithButtons(1, false, (view, clicks) =>
            {
                view.Clock = () => 0L;

                Click(view, Middle(view.PartBounds(0, TilePart.Left)));
                Click(view, Middle(view.PartBounds(0, TilePart.Right)));

                CollectionAssert.AreEqual(new TileButton[] { TileButton.Install, TileButton.Details },
                                          clicks);
            });
        }

        // CWAN fork: the second half of a double click and a held key do nothing
        [Test]
        [Category("Display")]
        public void Tile_DoubleClickOnButton_ActsOnce()
        {
            WithButtons(2, false, (view, clicks) =>
            {
                var now = 0L;
                view.Clock = () => now;
                var at = Middle(view.PartBounds(0, TilePart.Left));

                Click(view, at);
                Click(view, at);
                Assert.AreEqual(1, clicks.Count);

                now += SystemInformation.DoubleClickTime;
                Click(view, at);
                Assert.AreEqual(2, clicks.Count);
            });
        }

        [Test]
        [Category("Display")]
        public void Tile_QuickClickOnAnotherTile_Counts()
        {
            WithButtons(2, false, (view, clicks) =>
            {
                view.Clock = () => 0;

                Click(view, Middle(view.PartBounds(0, TilePart.Left)));
                Click(view, Middle(view.PartBounds(1, TilePart.Left)));

                Assert.AreEqual(2, clicks.Count);
            });
        }

        [Test]
        [Category("Display")]
        public void Tile_BodyClickRightAfterButton_OpensDetails()
        {
            WithButtons(1, false, (view, clicks) =>
            {
                view.Clock = () => 0;

                Click(view, Middle(view.PartBounds(0, TilePart.Left)));
                Click(view, Middle(view.PartBounds(0, TilePart.Picture)));

                CollectionAssert.AreEqual(new TileButton[] { TileButton.Install, TileButton.Details }, clicks);
            });
        }

        [TestCase(false, Keys.Space),
         TestCase(true,  Keys.Delete)]
        [Category("Display")]
        public void Tile_KeyHeld_ActsOnce(bool installed, Keys key)
        {
            WithButtons(1, installed, (view, clicks) =>
            {
                var now = 0L;
                view.Clock   = () => now;
                view.Current = 0;

                for (var i = 0; i < 5; ++i, now += 30)
                {
                    Press(view, key);
                }
                Assert.AreEqual(1, clicks.Count);

                now += SystemInformation.DoubleClickTime + 100;
                Press(view, key);
                Assert.AreEqual(2, clicks.Count);
            });
        }

        // CWAN fork: the wheel sent to another control while the pointer is over the tiles
        [Test]
        [Category("Display")]
        public void WheelFromElsewhere_OnlyOverTheTiles()
        {
            WithView(30, (view, form) =>
            {
                var inside  = view.PointToScreen(new Point(20, 20));
                var outside = view.PointToScreen(new Point(-20, 20));

                Assert.IsFalse(view.WheelFromElsewhere(view.Handle, inside, -120));
                Assert.IsFalse(view.WheelFromElsewhere(IntPtr.Zero, outside, -120));
                Assert.AreEqual(0, view.ScrollValue);
                Assert.IsTrue(view.WheelFromElsewhere(IntPtr.Zero, inside, -120));
                Assert.Greater(view.ScrollValue, 0);

                view.ScrollToTop();
                Assert.AreEqual(0, view.ScrollValue);
                view.Enabled = false;
                Assert.IsFalse(view.WheelFromElsewhere(IntPtr.Zero, inside, -120));
                view.Enabled = true;
                view.Visible = false;
                Assert.IsFalse(view.WheelFromElsewhere(IntPtr.Zero, inside, -120));
            });
        }

        // CWAN fork: the tiles for a screen reader
        [Test]
        [Category("Display")]
        public void Access_ChildPerTile()
        {
            WithView(5, (view, form) =>
            {
                var list = view.AccessibilityObject;
                Assert.AreEqual(5, list.GetChildCount());
                for (var i = 0; i < 5; ++i)
                {
                    var tile = list.GetChild(i)!;
                    var mod  = view.InfoSource!(ModAt(view, i));
                    Assert.AreEqual(AccessibleRole.ListItem, tile.Role);
                    Assert.AreEqual(mod.AccessibleName, tile.Name);
                }
                Assert.IsNull(list.GetChild(5));
                Assert.IsNull(list.GetChild(-1));
            });
        }

        [Test]
        [Category("Display")]
        public void Access_Bounds_MatchTheTile()
        {
            WithView(60, (view, form) =>
            {
                var list = view.AccessibilityObject;
                Assert.AreEqual(view.RectangleToScreen(view.PartBounds(1, TilePart.Tile)),
                                list.GetChild(1)!.Bounds);
                var last = list.GetChild(59)!;
                Assert.IsTrue(last.State.HasFlag(AccessibleStates.Offscreen));
                view.EnsureVisible(59);
                Assert.IsFalse(last.State.HasFlag(AccessibleStates.Offscreen));
                Assert.AreEqual(view.RectangleToScreen(view.PartBounds(59, TilePart.Tile)), last.Bounds);
            });
        }

        [Test]
        [Category("Display")]
        public void Access_StateFollowsCurrent()
        {
            WithView(5, (view, form) =>
            {
                var list = view.AccessibilityObject;
                Assert.IsNull(list.GetSelected());
                foreach (var current in new int[] { 2, 3 })
                {
                    view.Current = current;
                    for (var i = 0; i < 5; ++i)
                    {
                        Assert.AreEqual(i == current,
                                        list.GetChild(i)!.State.HasFlag(AccessibleStates.Selected));
                    }
                    Assert.AreSame(list.GetChild(current), list.GetSelected());
                }
            });
        }

        [Test]
        [Category("Display")]
        public void Access_DefaultAction_NeverRemoves()
        {
            WithView(3, (view, form) =>
            {
                var clicks = new List<TileButton>();
                view.ButtonClicked += (mod, button) => clicks.Add(button);
                var now = 0L;
                view.Clock = () => now += 10000;

                foreach (var installed in new bool[] { false, true })
                {
                    Offer(view, installed, false);
                    var tile = view.AccessibilityObject.GetChild(0)!;
                    Assert.AreEqual(installed ? CKAN.GUI.Properties.Resources.ManageModsDetailsButton
                                              : CKAN.GUI.Properties.Resources.ModDetailsInstall,
                                    tile.DefaultAction);
                    tile.DoDefaultAction();
                    Application.DoEvents();
                }

                CollectionAssert.AreEqual(new TileButton[] { TileButton.Install, TileButton.Details },
                                          clicks);
                Assert.AreEqual(0, view.Current);
            });
        }

        [Test]
        [Category("Display")]
        public void Access_DefaultAction_NotWhileHidden()
        {
            WithButtons(3, false, (view, clicks) =>
            {
                var tile = view.AccessibilityObject.GetChild(0)!;
                view.Visible = false;

                tile.DoDefaultAction();
                Application.DoEvents();

                Assert.IsEmpty(clicks);
            });
        }

        [Test]
        [Category("Display")]
        public void Access_HitTest()
        {
            WithView(5, (view, form) =>
            {
                var list  = view.AccessibilityObject;
                var tile  = view.PointToScreen(Middle(view.PartBounds(2, TilePart.Tile)));
                var strip = view.PointToScreen(new Point(view.ClientSize.Width - 2, 40));
                Assert.AreSame(list.GetChild(2), list.HitTest(tile.X, tile.Y));
                Assert.AreSame(list, list.HitTest(strip.X, strip.Y));
            });
        }

        [Test]
        [Category("Display")]
        public void Access_OldObject_AfterNewList()
        {
            WithView(5, (view, form) =>
            {
                var clicks = new List<TileButton>();
                view.ButtonClicked += (mod, button) => clicks.Add(button);
                var old = view.AccessibilityObject.GetChild(4)!;

                view.SetItems(new GUIMod[] { ModAt(view, 0) });

                Assert.IsNull(old.Name);
                Assert.DoesNotThrow(() => old.DoDefaultAction());
                Application.DoEvents();
                Assert.IsEmpty(clicks);
            });
        }

        [Test]
        [Category("Display")]
        public void Access_SameList_KeepsObjects()
        {
            WithView(5, (view, form) =>
            {
                var tile = view.AccessibilityObject.GetChild(1);
                Assert.IsNotNull(tile);

                view.SetItems(Enumerable.Range(0, 5).Select(i => ModAt(view, i)).ToArray());

                Assert.AreSame(tile, view.AccessibilityObject.GetChild(1));
            });
        }

        private static GUIMod ModAt(ModTileView view, int index)
        {
            view.Current = index;
            var mod = view.CurrentMod!;
            view.Current = -1;
            return mod;
        }

        private static void WithButtons(int count, bool installed,
                                        Action<ModTileView, List<TileButton>> test)
        {
            WithView(count, (view, form) =>
            {
                Offer(view, installed, false);
                var clicks = new List<TileButton>();
                view.ButtonClicked += (mod, button) => clicks.Add(button);
                test(view, clicks);
            });
        }

        private static void Offer(ModTileView view, bool installed, bool update)
            => view.InfoSource = m => TileInfo.For(m.Name, m.Abstract, installed ? "1.0" : null, "2.0",
                                                   false, false,
                                                   DetailsActions.For(installed, true, update, "2.0", null),
                                                   null, null);

        private static Point Middle(Rectangle r)
            => new Point(r.X + (r.Width / 2), r.Y + (r.Height / 2));

        private static void Click(ModTileView view, Point at)
        {
            var args = new MouseEventArgs(MouseButtons.Left, 1, at.X, at.Y, 0);
            Call(view, "OnMouseDown", args);
            Call(view, "OnMouseUp",   args);
        }

        private static void Press(ModTileView view, Keys key)
            => Call(view, "OnKeyDown", new KeyEventArgs(key));

        private static void Call(Control control, string method, EventArgs args)
            => typeof(Control).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!
                              .Invoke(control, new object[] { args });

        /// <summary>A shown view with that many tiles of not installed mods</summary>
        private static void WithView(int count, Action<ModTileView, Form> test)
        {
            ManageModsTests.WithWindow((manageMods, list, registry) =>
            {
                var mods = list.Modules.ToArray();
                using (var form = new Form() { ClientSize = new Size(700, 500) })
                using (var view = new ModTileView() { Dock = DockStyle.Fill })
                {
                    view.InfoSource = m => TileInfo.For(m.Name, m.Abstract, null, m.LatestVersion,
                                                        false, false,
                                                        DetailsActions.For(false, true, false,
                                                                           m.LatestVersion, null),
                                                        null, null);
                    form.Controls.Add(view);
                    view.SetItems(Enumerable.Range(0, count).Select(i => mods[i % mods.Length]).ToArray());
                    form.Show();
                    Application.DoEvents();
                    test(view, form);
                    form.Close();
                }
            });
        }
    }
}

#endif
