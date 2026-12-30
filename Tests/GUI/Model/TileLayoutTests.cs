#if NETFRAMEWORK || WINDOWS

using System;
using System.Drawing;

using NUnit.Framework;

using CKAN.GUI;

namespace Tests.GUI
{
    [TestFixture]
    public class TileLayoutTests
    {
        // The viewports of the plan: 9 pt text is 15 px high, the icon 20
        [TestCase(584,  222,  1, 2, 274, 85,  TileLevel.Short),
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

            Assert.AreEqual(279, layout.TileH);
            Assert.AreEqual(6,   layout.Rows);
            Assert.AreEqual((2 * 8) + (6 * 279) + (5 * 8), layout.ContentH);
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

        // Room for the picture and three lines, or for one line; fh is 15, the icon 20
        [TestCase(730, 322, 1, 15, 20, TileLevel.Full,  279),
         TestCase(584, 222, 1, 15, 20, TileLevel.Short, 85 + 121),
         TestCase(864, 40,  1, 15, 20, TileLevel.Text,  121)]
        public void Measure_Height_HasALineForTheAuthor(int w, int h, int s, int fh, int icon,
                                                        TileLevel level, int tileH)
        {
            var layout = TileLayout.Measure(w, h, s, fh, icon, 1);

            Assert.AreEqual(level, layout.Level);
            Assert.AreEqual(tileH, layout.TileH);
        }

        [Test]
        public void Parts_ShortName_TagAfterTheName()
        {
            var layout = TileLayout.Measure(730, 322, 1, 15, 20, 1);
            var tile   = layout.TileBounds(0);
            var plain  = layout.Parts(tile, 40, 50, true, 0, 0, 1);
            var parts  = layout.Parts(tile, 40, 50, true, 76, 60, 1);

            Assert.AreEqual(60, parts.Name.Width);
            Assert.AreEqual(parts.Name.Right + 6, parts.Edition.X);
            Assert.AreEqual(new Size(88, 15), parts.Edition.Size);
            Assert.GreaterOrEqual(parts.Edition.Y, parts.Name.Y);
            Assert.LessOrEqual(parts.Edition.Bottom, parts.Name.Bottom);
            Assert.AreEqual(plain.Author, parts.Author);
            Assert.IsTrue(plain.Edition.IsEmpty);
        }

        [Test]
        public void Parts_LongName_TagOnTheAuthorsLine()
        {
            var layout = TileLayout.Measure(730, 322, 1, 15, 20, 1);
            var tile   = layout.TileBounds(0);
            var plain  = layout.Parts(tile, 40, 50, true, 0, 0, 2);
            var parts  = layout.Parts(tile, 40, 50, true, 76, 150, 2);

            Assert.AreEqual(plain.Name, parts.Name);
            Assert.AreEqual(tile.Right - 8, parts.Edition.Right);
            Assert.AreEqual(parts.Author.Y, parts.Edition.Y);
            Assert.AreEqual(212, parts.Author.Width);
            Assert.AreEqual(212 - 88 - 6, layout.AuthorWidth(tile.Width, 76, 150));
            Assert.AreEqual(212, layout.AuthorWidth(tile.Width, 76, 60));
            Assert.AreEqual(212, layout.AuthorWidth(tile.Width, 0, 150));
            // The first line stops short of the tag
            Assert.Less(parts.Author.X + layout.AuthorWidth(tile.Width, 76, 150), parts.Edition.X);
        }

        [Test]
        public void Parts_LongNameNoAuthor_TheDescriptionMakesWay()
        {
            var layout = TileLayout.Measure(730, 322, 1, 15, 20, 1);
            var tile   = layout.TileBounds(0);
            var parts  = layout.Parts(tile, 40, 50, true, 76, 150, 0);

            Assert.IsTrue(parts.Author.IsEmpty);
            Assert.IsFalse(parts.Edition.IsEmpty);
            Assert.IsFalse(parts.Abstract.IntersectsWith(parts.Edition));
            Assert.LessOrEqual(parts.Abstract.Bottom, parts.Band.Top);
        }

        [Test]
        public void Parts_NoRoomForTheTag_None()
        {
            var layout = TileLayout.Measure(100, 40, 1, 15, 20, 1);
            var tile   = layout.TileBounds(0);
            var parts  = layout.Parts(tile, 40, 50, true, 76, 100, 1);

            Assert.AreEqual(140, layout.TileW);
            Assert.IsTrue(parts.Edition.IsEmpty);
            Assert.AreEqual(124, parts.Author.Width);
            Assert.AreEqual(layout.Parts(tile, 40, 50, true).Name, parts.Name);
        }

        [Test]
        public void Parts_AuthorLines_LeaveTheRestToTheDescription()
        {
            var layout = TileLayout.Measure(730, 322, 1, 15, 20, 1);
            var tile   = layout.TileBounds(0);

            var none = layout.Parts(tile, 40, 50, true);
            Assert.IsTrue(none.Author.IsEmpty);
            Assert.AreEqual(30, none.Abstract.Height);

            var one = layout.Parts(tile, 40, 50, true, 0, 0, 1);
            Assert.AreEqual(15, one.Author.Height);
            Assert.AreEqual(one.Author.Bottom, one.Abstract.Y);
            Assert.AreEqual(30, one.Abstract.Height);

            var two = layout.Parts(tile, 40, 50, true, 0, 0, 2);
            Assert.AreEqual(30, two.Author.Height);
            Assert.AreEqual(15, two.Abstract.Height);
        }

        [TestCase(584, 222),
         TestCase(864, 40)]
        public void Parts_ShortOrText_OneAuthorLineNoDescription(int w, int h)
        {
            var layout = TileLayout.Measure(w, h, 1, 15, 20, 1);
            var parts  = layout.Parts(layout.TileBounds(0), 40, 50, true, 0, 0, 2);

            Assert.AreEqual(15, parts.Author.Height);
            Assert.IsTrue(parts.Abstract.IsEmpty);
        }

        [Test]
        public void Parts_NothingOverlaps([Values(1f, 1.5f, 2f, 3f)] float s,
                                          [Values(0, 60, 500)]       int   nameW,
                                          [Values(0, 1, 2)]          int   authorLines,
                                          [Values(40, 110, 322)]     int   viewH)
        {
            var fh     = (int)Math.Round(15 * s);
            var layout = TileLayout.Measure((int)(730 * s), (int)(viewH * s), s, fh,
                                            (int)Math.Round(20 * s), 1);
            var tile   = layout.TileBounds(0);
            var p      = layout.Parts(tile, 40, 50, true, (int)(76 * s), (int)(nameW * s), authorLines);
            var parts  = new Rectangle[] { p.Picture, p.Icon, p.Name, p.Author, p.Abstract,
                                           p.Band, p.Left, p.Right, p.Edition };

            for (int i = 0; i < parts.Length; ++i)
            {
                if (parts[i].IsEmpty)
                {
                    continue;
                }
                Assert.IsTrue(tile.Contains(parts[i]), $"{i} {parts[i]}");
                for (int j = i + 1; j < parts.Length; ++j)
                {
                    // The tag sits in the author's part, after the end of its first line
                    if (parts[i] == p.Author && parts[j] == p.Edition && p.Edition.Y >= p.Author.Y)
                    {
                        Assert.Less(p.Author.X + layout.AuthorWidth(tile.Width, (int)(76 * s),
                                                                   (int)(nameW * s)),
                                    p.Edition.X);
                        continue;
                    }
                    Assert.IsFalse(!parts[j].IsEmpty && parts[i].IntersectsWith(parts[j]),
                                   $"{i} {parts[i]} and {j} {parts[j]}");
                }
            }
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
