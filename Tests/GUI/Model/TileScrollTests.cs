#if NETFRAMEWORK || WINDOWS

using System.Drawing;

using NUnit.Framework;

using CKAN.GUI;

namespace Tests.GUI
{
    [TestFixture]
    public class TileScrollTests
    {
        private static TileScroll Scroll(int content, int view)
        {
            var scroll = new TileScroll() { MinThumb = 24 };
            scroll.SetSizes(content, view);
            return scroll;
        }

        [Test]
        public void SetValue_Clamps()
        {
            var scroll = Scroll(1000, 200);

            scroll.SetValue(5000);
            Assert.AreEqual(800, scroll.Value);
            scroll.SetValue(-3);
            Assert.AreEqual(0, scroll.Value);
            scroll.SetValue(700);
            scroll.SetSizes(300, 200);
            Assert.AreEqual(100, scroll.Value);
        }

        [Test]
        public void Thumb_AtEnds_SizeAndPlace()
        {
            var scroll = Scroll(1000, 200);
            var view   = new Size(300, 200);

            Assert.AreEqual(new Rectangle(288, 0, 12, 40), scroll.Thumb(view, 12));
            scroll.SetValue(scroll.Max);
            Assert.AreEqual(200, scroll.Thumb(view, 12).Bottom);
        }

        [Test]
        public void Thumb_HugeContent_Smallest_NoScroll_Empty()
        {
            Assert.AreEqual(24, Scroll(100000, 200).Thumb(new Size(300, 200), 12).Height);
            Assert.IsTrue(Scroll(150, 200).Thumb(new Size(300, 200), 12).IsEmpty);
        }

        [Test]
        public void ValueForThumbTop_RoundTrip()
        {
            var scroll = Scroll(1000, 200);
            scroll.SetValue(400);

            var top = scroll.Thumb(new Size(300, 200), 12).Y;

            Assert.AreEqual(400, scroll.ValueForThumbTop(top));
            Assert.AreEqual(0,   scroll.ValueForThumbTop(-10));
            Assert.AreEqual(800, scroll.ValueForThumbTop(500));
        }
    }
}

#endif
