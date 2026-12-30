#if NETFRAMEWORK || WINDOWS

using NUnit.Framework;

using CKAN.GUI;

namespace Tests.GUI
{
    [TestFixture]
    public class TileTextTests
    {
        // Every character is one wide
        private static (string, string) Wrap(string text, int width)
            => TileText.TwoLines(text, s => s.Length, width);

        [TestCase("abcde",      5, "abcde"),
         TestCase("abcdefgh",   5, "abcd…"),
         TestCase("abc defgh",  5, "abc…"),
         TestCase("",           5, ""),
         TestCase("abc",        0, "…")]
        public void OneLine_FitsOrCut(string text, int width, string expected)
            => Assert.AreEqual(expected, TileText.OneLine(text, s => s.Length, width));

        [Test]
        public void TwoLines_Short_OneLine()
            => Assert.AreEqual(("abc def", ""), Wrap("abc def", 10));

        [Test]
        public void TwoLines_ExactFit_NoEllipsis()
            => Assert.AreEqual(("abcde", "fghij"), Wrap("abcde fghij", 5));

        [Test]
        public void TwoLines_TooLong_SecondEndsWithEllipsis()
            => Assert.AreEqual(("abcde", "fgh…"), Wrap("abcde fgh ij klm", 6));

        [Test]
        public void TwoLines_OneLongWord_Broken()
            => Assert.AreEqual(("abcde", "fghi…"), Wrap("abcdefghijklmnop", 5));

        // The first line is the one beside the tag
        [Test]
        public void TwoLines_WiderSecondLine_TakesMoreWords()
        {
            Assert.AreEqual(("abc", "def ghi"),
                            TileText.TwoLines("abc def ghi", s => s.Length, 5, 10));
            Assert.AreEqual(Wrap("abc def ghi", 5),
                            TileText.TwoLines("abc def ghi", s => s.Length, 5, 5));
        }

        [TestCase(""),
         TestCase("   ")]
        public void TwoLines_Empty(string text)
            => Assert.AreEqual(("", ""), Wrap(text, 5));
    }
}

#endif
