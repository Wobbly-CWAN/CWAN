#if NETFRAMEWORK || WINDOWS

using System;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN.GUI;

namespace Tests.GUI
{
    /// <summary>
    /// CWAN fork: the strip that says a new CWAN is out
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class VersionNoticeBarTests
    {
        [TestCase("Close CWAN and open the new file.",
                  "Close CWAN and open the new file.")]
        [TestCase(@"Delete C:\Users\Ann\Downloads\cwan-windows.exe now",
                  @"Delete C:\Users\|Ann\|Downloads\|cwan-windows|.exe now")]
        [TestCase("/home/ann/cwan-mono.exe",
                  "/home/ann/|cwan-mono.ex|e")]
        [TestCase("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                  "aaaaaaaaaaaa|aaaaaaaaaaaa|aaaaaa")]
        [TestCase("", "")]
        public void BreakLongWords_TwelveCharactersFit_NothingIsWiderOrLost(string text, string expected)
        {
            var result = VersionNoticeBar.BreakLongWords(text, word => word.Length <= 12);

            Assert.AreEqual(expected, result.Replace(Environment.NewLine, "|"));
            Assert.AreEqual(text, result.Replace(Environment.NewLine, ""));
        }

        [Test]
        public void BreakLongWords_NothingFits_Ends()
        {
            Assert.AreEqual(3, VersionNoticeBar.BreakLongWords("abc", word => false)
                                               .Split(new string[] { Environment.NewLine },
                                                      StringSplitOptions.None)
                                               .Length);
        }
    }
}

#endif
