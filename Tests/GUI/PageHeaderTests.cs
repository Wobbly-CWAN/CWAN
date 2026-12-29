#if NETFRAMEWORK || WINDOWS

using System;
using System.Drawing;
using System.Linq;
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
    /// <summary>
    /// CWAN fork: the line that names the page
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    [Category("Display")]
    public class PageHeaderTests
    {
        [Test]
        public void SetPage_Null_Hidden()
        {
            WithHeader((form, header) =>
            {
                header.SetPage("Play Time", null);
                header.SetPage(null, null);
                Assert.IsFalse(header.Visible);
            });
        }

        [Test]
        public void SetPage_NoWayBack_TitleWithoutArrow()
        {
            WithHeader((form, header) =>
            {
                header.SetPage("Play Time", null);
                Application.DoEvents();

                Assert.IsTrue(header.Visible);
                Assert.AreEqual("Play Time", Title(header).Text);
                Assert.IsFalse(Arrow(header).Visible);
            });
        }

        [Test]
        public void SetPage_WayBack_ArrowRunsItOnce()
        {
            WithHeader((form, header) =>
            {
                var backs = 0;
                header.SetPage("Play Time", () => ++backs);
                Application.DoEvents();

                Assert.IsTrue(Arrow(header).Visible);
                Arrow(header).PerformClick();
                Assert.AreEqual(1, backs);
            });
        }

        [TestCase(300),
         TestCase(900)]
        public void SetPage_ArrowAndTitleInside(int width)
        {
            WithHeader((form, header) =>
            {
                form.ClientSize = new Size(width, 300);
                header.SetPage("Play Time", () => { });
                Application.DoEvents();

                foreach (Control child in header.Controls)
                {
                    Assert.IsTrue(header.ClientRectangle.Contains(child.Bounds),
                                  $"{child.GetType().Name} {child.Bounds} in {header.ClientRectangle}");
                }
            });
        }

        [Test]
        public void SetPage_LongTitle_OneRow()
        {
            WithHeader((form, header) =>
            {
                form.ClientSize = new Size(900, 300);
                header.SetPage(new string('m', 60), () => { });
                Application.DoEvents();

                Assert.Greater(Title(header).Left, Arrow(header).Right);
                Assert.Less(Title(header).Top, Arrow(header).Bottom);
            });
        }

        private static BarButton Arrow(PageHeader header)
            => header.Controls.OfType<BarButton>().Single();

        private static Label Title(PageHeader header)
            => header.Controls.OfType<Label>().Single();

        private static void WithHeader(Action<Form, PageHeader> test)
        {
            using (var form   = new Form() { ClientSize = new Size(700, 300) })
            using (var header = new PageHeader())
            {
                form.Controls.Add(header);
                form.Show();
                Application.DoEvents();
                test(form, header);
                form.Close();
            }
        }
    }
}

#endif
