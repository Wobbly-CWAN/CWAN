#if NETFRAMEWORK || WINDOWS

using System.Drawing;
using System.Reflection;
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
    /// CWAN fork: a tab control without its row of tabs
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    [Category("Display")]
    public class ThemedTabControlTests
    {
        [Test]
        public void HideHeaders_PageFillsControl()
        {
            WithTabs(true, (form, tabs) =>
            {
                Assert.AreEqual(tabs.ClientRectangle, tabs.SelectedTab!.Bounds);

                var second = new TabPage("Second");
                tabs.TabPages.Insert(1, second);
                tabs.SelectedTab = second;
                Application.DoEvents();
                Assert.AreEqual(tabs.ClientRectangle, second.Bounds);

                form.ClientSize = new Size(500, 420);
                Application.DoEvents();
                Assert.AreEqual(tabs.ClientRectangle, second.Bounds);
            });
        }

        [Test]
        public void HideHeaders_Off_RowStays()
        {
            WithTabs(false, (form, tabs) => Assert.Greater(tabs.SelectedTab!.Top, 0));
        }

        [TestCase(true,  Keys.Control | Keys.Tab),
         TestCase(true,  Keys.Control | Keys.PageDown),
         TestCase(false, Keys.Control | Keys.Tab),
         TestCase(false, Keys.Control | Keys.PageDown)]
        public void HideHeaders_CtrlKeys_OnlyWithARow(bool hide, Keys keys)
        {
            WithTabs(hide, (form, tabs) =>
            {
                tabs.TabPages.Add(new TabPage("Second"));
                tabs.SelectedIndex = 0;
                Application.DoEvents();

                typeof(ThemedTabControl)
                    .GetMethod("OnKeyDown", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(tabs, new object[] { new KeyEventArgs(keys) });

                Assert.AreEqual(hide ? 0 : 1, tabs.SelectedIndex);
            });
        }

        [Test]
        public void HideHeaders_PaintToBitmap_DoesNotThrow()
        {
            WithTabs(true, (form, tabs) =>
            {
                using (var bmp = new Bitmap(tabs.Width, tabs.Height))
                {
                    Assert.DoesNotThrow(() => tabs.DrawToBitmap(bmp, tabs.ClientRectangle));
                }
            });
        }

        private static void WithTabs(bool hide, System.Action<Form, ThemedTabControl> test)
        {
            using (var form = new Form() { ClientSize = new Size(400, 300) })
            using (var tabs = new ThemedTabControl() { Dock = DockStyle.Fill, HideHeaders = hide })
            {
                tabs.TabPages.Add(new TabPage("First"));
                form.Controls.Add(tabs);
                form.Show();
                Application.DoEvents();
                test(form, tabs);
                form.Close();
            }
        }
    }
}

#endif
