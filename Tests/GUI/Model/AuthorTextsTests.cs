#if NETFRAMEWORK || WINDOWS

using NUnit.Framework;

using CKAN.GUI;

namespace Tests.GUI
{
    [TestFixture]
    public class AuthorTextsTests
    {
        [TestCase(null,                                  ""),
         TestCase(new string[0],                         ""),
         TestCase(new string[] { " Ann " },              "by Ann"),
         TestCase(new string[] { "Ann", "Bo" },          "by Ann and Bo"),
         TestCase(new string[] { "Ann", "Bo", "Cy" },    "by Ann, Bo and Cy"),
         TestCase(new string[] { "Ann", " ", "", "Bo" }, "by Ann and Bo")]
        public void ByLine_Authors_ReadAsOnTheSite(string[]? authors, string expected)
        {
            Assert.AreEqual(expected, AuthorTexts.ByLine(authors));
        }
    }
}

#endif
