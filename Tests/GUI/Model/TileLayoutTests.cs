#if NETFRAMEWORK || WINDOWS

using System.Drawing;

using NUnit.Framework;

using CKAN.GUI;

namespace Tests.GUI
{
    [TestFixture]
    public class TileLayoutTests
    {
        // The viewports of the plan: 9 pt text is 15 px high, the icon 20
        [TestCase(584,  222,  1, 2, 274, 104, TileLevel.Short),
         TestCase(730,  322,  1, 3, 228, 128, TileLevel.Full),
         TestCase(1304, 722,  1, 6, 206, 115, TileLevel.Full),
         TestCase(2980, 1600, 3, 4, 706, 397, TileLevel.Full),
         TestCase(1008, 110,  2, 2, 468, 0,   TileLevel.Text),
         TestCase(864,  40,   3, 1, 780, 0,   TileLevel.Text)]
        public void Measure_Viewports_ColumnsSizeLevel(int w, int h, int s, int columns, int tileW,
                                                       int picH, TileLevel level)
        {
            var layout = TileLayout.Measure(w, h, s, 15 * s, 20 * s, 16);

            Assert.AreEqual(columns, layout.Columns);
            Assert.AreEqual(tileW,   layout.TileW);
            Assert.AreEqual(picH,    layout.PicH);
            Assert.AreEqual(level,   layout.Level);
        }

        [Test]
        public void Measure_Sizes_RowsAndContent()
        {
            var layout = TileLayout.Measure(730, 322, 1, 15, 20, 16);

            Assert.AreEqual(264, layout.TileH);
            Assert.AreEqual(6,   layout.Rows);
            Assert.AreEqual((2 * 8) + (6 * 264) + (5 * 8), layout.ContentH);
        }

        [Test]
        public void Measure_NoItems_OnlyMargins()
        {
            var layout = TileLayout.Measure(730, 322, 1, 15, 20, 0);

            Assert.AreEqual(0,  layout.Rows);
            Assert.AreEqual(16, layout.ContentH);
            Assert.AreEqual(-1, layout.IndexAt(new Point(20, 20)));
        }

        [TestCase(0, 0),
         TestCase(-100, -5),
         TestCase(10, 10)]
        public void Measure_TinyViewport_OneColumn(int w, int h)
        {
            var layout = TileLayout.Measure(w, h, 1, 15, 20, 3);

            Assert.AreEqual(1,              layout.Columns);
            Assert.AreEqual(TileLevel.Text, layout.Level);
            Assert.Greater(layout.TileW, 0);
        }

        [Test]
        public void IndexAt_TileAndGap()
        {
            var layout = TileLayout.Measure(730, 322, 1, 15, 20, 5);

            for (int i = 0; i < 5; ++i)
            {
                var b = layout.TileBounds(i);
                Assert.AreEqual(i, layout.IndexAt(b.Location));
                Assert.AreEqual(i, layout.IndexAt(new Point(b.Right - 1, b.Bottom - 1)));
            }
            var first = layout.TileBounds(0);
            Assert.AreEqual(-1, layout.IndexAt(new Point(first.Right, first.Y)));
            Assert.AreEqual(-1, layout.IndexAt(new Point(first.X, first.Bottom)));
            Assert.AreEqual(-1, layout.IndexAt(new Point(0, 0)));
            // Past the last tile of the second row
            var last = layout.TileBounds(5);
            Assert.AreEqual(-1, layout.IndexAt(last.Location));
        }

        [Test]
        public void Parts_WithAndWithoutRight_AndHalves()
        {
            var layout = TileLayout.Measure(730, 322, 1, 15, 20, 1);
            var tile   = layout.TileBounds(0);

            var both = layout.Parts(tile, 40, 50, true);
            Assert.AreEqual(66, both.Right.Width);
            Assert.AreEqual(tile.Right - 8, both.Right.Right);
            Assert.AreEqual(228 - 16 - 66 - 6, both.Left.Width);
            Assert.AreEqual(tile.Bottom - 8, both.Left.Bottom);
            Assert.AreEqual(128, both.Picture.Height);

            var one = layout.Parts(tile, 40, 0, false);
            Assert.AreEqual(228 - 16, one.Left.Width);
            Assert.IsTrue(one.Right.IsEmpty);

            var halves = layout.Parts(tile, 150, 120, true);
            Assert.AreEqual((228 - 16 - 6) / 2, halves.Left.Width);
            Assert.AreEqual(halves.Left.Width, halves.Right.Width);
        }

        [Test]
        public void Parts_Edition_InThePicturesCorner()
        {
            var layout = TileLayout.Measure(730, 322, 1, 15, 20, 1);
            var tile   = layout.TileBounds(0);
            var parts  = layout.Parts(tile, 40, 50, true, 76);

            Assert.AreEqual(new Rectangle(tile.X + 8, tile.Y + 6, 88, 19), parts.Edition);
            Assert.IsTrue(parts.Picture.Contains(parts.Edition));
            Assert.AreEqual(layout.Parts(tile, 40, 50, true).Name, parts.Name);
            Assert.IsTrue(layout.Parts(tile, 40, 50, true).Edition.IsEmpty);
        }

        [Test]
        public void Parts_Edition_TextTileEndOfNameRow()
        {
            var layout = TileLayout.Measure(1008, 110, 2, 30, 40, 1);
            var tile   = layout.TileBounds(0);
            var plain  = layout.Parts(tile, 40, 50, true);
            var parts  = layout.Parts(tile, 40, 50, true, 76);

            Assert.AreEqual(TileLevel.Text, layout.Level);
            Assert.Greater(parts.Edition.Width, 0);
            Assert.AreEqual(plain.Name.Right, parts.Edition.Right);
            Assert.Less(parts.Name.Width, plain.Name.Width);
            Assert.IsFalse(parts.Name.IntersectsWith(parts.Edition));
        }

        [Test]
        public void Parts_Edition_NarrowTextTile_None()
        {
            var layout = TileLayout.Measure(100, 40, 1, 15, 20, 1);
            var tile   = layout.TileBounds(0);
            var parts  = layout.Parts(tile, 40, 50, true, 76);

            Assert.AreEqual(140, layout.TileW);
            Assert.IsTrue(parts.Edition.IsEmpty);
            Assert.AreEqual(layout.Parts(tile, 40, 50, true).Name, parts.Name);
        }

        [TestCase(228, 256),
         TestCase(256, 256),
         TestCase(257, 288)]
        public void Bucket_Steps(int tileW, int expected)
        {
            Assert.AreEqual(expected, TileLayout.Bucket(tileW));
        }
    }
}

#endif
