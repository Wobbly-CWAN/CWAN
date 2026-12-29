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
