#if NETFRAMEWORK || WINDOWS

using System.Drawing;
using System.Linq;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN.GUI;

namespace Tests.GUI
{
    // CWAN fork: the bars over the mod list
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class BarLayoutTests
    {
        private static (Rectangle[] bounds, int height) Arrange(int width, int stretch, int minStretch,
                                                               int rightFrom, params Size[] items)
            => BarLayout.Arrange(width, items, stretch, minStretch, rightFrom, 6, 4);

        private static readonly Size item  = new Size(100, 30);
        private static readonly Size arrow = new Size(22, 30);

        private static Rectangle[] Joined(int width, int stretch, int rightFrom, int joined, params Size[] items)
            => BarLayout.Arrange(width, items, stretch, 0, rightFrom, 6, 4, joined).bounds;

        [Test]
        public void Arrange_Joined_TouchesThePreviousItem()
        {
            var bounds = Joined(400, -1, -1, 1, item, arrow, item);

            CollectionAssert.AreEqual(new int[] { 4, 103, 131 }, bounds.Select(b => b.X));
            Assert.AreEqual(1, bounds.Select(b => b.Y).Distinct().Count());
        }

        [Test]
        public void Arrange_Joined_WrapsWithItsPartner()
        {
            var bounds = Joined(220, -1, -1, 2, item, item, arrow);

            Assert.AreEqual(new Point(4, 40), bounds[1].Location);
            Assert.AreEqual(new Point(103, 40), bounds[2].Location);
        }

        [TestCase(-1, -1, 0),
         TestCase( 2, -1, 2),
         TestCase( 1, -1, 2),
         TestCase(-1,  1, 2)]
        public void Arrange_JoinedInvalid_SameAsNone(int stretch, int rightFrom, int joined)
        {
            CollectionAssert.AreEqual(Joined(600, stretch, rightFrom, -1,     item, item, item),
                                      Joined(600, stretch, rightFrom, joined, item, item, item));
        }

        [Test]
        public void Arrange_AllFit_OneRow()
        {
            var (bounds, height) = Arrange(400, -1, 0, -1, item, item, item);

            CollectionAssert.AreEqual(new int[] { 4, 110, 216 }, bounds.Select(b => b.X));
            Assert.AreEqual(38, height);
        }

        [Test]
        public void Arrange_TooNarrow_WrapsToSecondRow()
        {
            var (bounds, height) = Arrange(220, -1, 0, -1, item, item, item);

            Assert.AreEqual(new Point(4, 40), bounds[2].Location);
            Assert.AreEqual(74, height);
        }

        [Test]
        public void Arrange_StretchTakesRest()
        {
            var (bounds, _) = Arrange(600, 2, 260, -1, item, item, new Size(50, 30));

            Assert.AreEqual(216, bounds[2].X);
            Assert.AreEqual(596, bounds[2].Right);
        }

        [Test]
        public void Arrange_StretchBelowMinimum_OwnRowFullWidth()
        {
            var (bounds, _) = Arrange(400, 2, 260, -1, item, item, new Size(50, 30));

            Assert.AreEqual(new Rectangle(4, 40, 392, 30), bounds[2]);
        }

        [Test]
        public void Arrange_RightGroupFits_RightAlignedSameRow()
        {
            var (bounds, height) = Arrange(600, -1, 0, 1, item, item, item);

            Assert.AreEqual(new Point(390, 4), bounds[1].Location);
            Assert.AreEqual(596, bounds[2].Right);
            Assert.AreEqual(38, height);
        }

        [Test]
        public void Arrange_RightGroupDoesNotFit_OwnRowRightAligned()
        {
            var (bounds, _) = Arrange(300, -1, 0, 1, item, item, item);

            Assert.AreEqual(new Point(90, 40), bounds[1].Location);
            Assert.AreEqual(new Point(196, 40), bounds[2].Location);
        }

        [Test]
        public void Arrange_StretchAndRightGroup_ShareRow()
        {
            var (bounds, height) = Arrange(600, 1, 200, 2, item, item,
                                           new Size(80, 30), new Size(60, 30));

            Assert.AreEqual(4,         bounds[2].Y);
            Assert.AreEqual(bounds[2].X - 6, bounds[1].Right);
            Assert.AreEqual(596,       bounds[3].Right);
            Assert.AreEqual(38,        height);
        }

        [Test]
        public void Arrange_StretchWouldGoUnderMinimum_GroupOnOwnRow()
        {
            var (bounds, height) = Arrange(330, 1, 200, 2, item, item,
                                           new Size(80, 30), new Size(60, 30));

            Assert.AreEqual(326,                    bounds[1].Right);
            Assert.AreEqual(new Point(180, 40),     bounds[2].Location);
            Assert.AreEqual(326,                    bounds[3].Right);
            Assert.AreEqual(74,                     height);
        }

        [Test]
        public void Arrange_SingleItemWiderThanBar_NotWrappedForever()
        {
            var (bounds, height) = Arrange(300, -1, 0, -1, new Size(500, 30));

            Assert.AreEqual(new Rectangle(4, 4, 500, 30), bounds[0]);
            Assert.AreEqual(38, height);
        }

        [Test]
        public void Arrange_RowHeightIsTallestItem_OthersCentred()
        {
            var (bounds, height) = Arrange(400, -1, 0, -1, item, new Size(100, 50));

            Assert.AreEqual(14, bounds[0].Y);
            Assert.AreEqual(4, bounds[1].Y);
            Assert.AreEqual(58, height);
        }
    }
}

#endif
