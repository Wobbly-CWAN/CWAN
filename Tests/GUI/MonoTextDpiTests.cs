#if NETFRAMEWORK || WINDOWS

using System.Globalization;
using System.Threading;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN.GUI;

namespace Tests.GUI
{
    /// <summary>
    /// CWAN fork: the parts of the Linux text scale fix that need no display
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class MonoTextDpiTests
    {
        [Test]
        public void FontConfigXml_CommaDecimalCulture_WritesDot()
        {
            var old = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var xml = MonoTextDpi.FontConfigXml("/etc/fonts/fonts.conf", 1.25f);
                StringAssert.Contains(
                    "<include ignore_missing=\"yes\">/etc/fonts/fonts.conf</include>", xml);
                StringAssert.Contains("<double>1.25</double>", xml);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = old;
            }
        }

        [TestCase("120",   120),
         TestCase("192.0", 192),
         TestCase(null,    96),
         TestCase("abc",   96),
         TestCase("5",     96),
         TestCase("5000",  96)]
        public void ParseDpi_OnlySensibleValues(string? text, float expected)
        {
            Assert.AreEqual(expected, MonoTextDpi.ParseDpi(text));
        }
    }
}

#endif
