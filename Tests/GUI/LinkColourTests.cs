#if NETFRAMEWORK || WINDOWS

using System.Drawing;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN.GUI;

namespace Tests.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class LinkColourTests
    {
        [Test]
        public void KeepLinkReadable_DarkBackColour_LightLinks()
        {
            using (var panel = new Panel() { BackColor = Color.White })
            {
                var link = new LinkLabel();
                panel.Controls.Add(link);
                link.KeepLinkReadable();
                Assert.AreEqual(Color.White.LinkColorForBackColor(), link.LinkColor);

                var dark = Color.FromArgb(32, 32, 32);
                panel.BackColor = dark;

                Assert.AreEqual(dark.LinkColorForBackColor(), link.LinkColor);
                Assert.AreEqual(link.LinkColor, link.VisitedLinkColor);
                Assert.AreEqual(link.LinkColor, link.ActiveLinkColor);
            }
        }
    }
}

#endif
