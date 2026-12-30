#if NETFRAMEWORK || WINDOWS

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
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    [Category("Display")]
    public class ChooseRecommendedModsTests
    {
        // CWAN fork: short names left the "Related mod" header cut off
        [TestCase("X"),
         TestCase("A mod with a name much longer than the header above it")]
        public void NameColumns_HoldHeaderAndCells(string name)
        {
            using (var form    = new Form() { Width = 1000, Height = 500 })
            using (var control = new ChooseRecommendedMods() { Dock = DockStyle.Fill })
            {
                form.Controls.Add(control);
                form.Show();
                var list = (ListView)control.Controls.Find("RecommendedModsListView", true).Single();
                list.Items.Add(new ListViewItem(new string[] { "HostTools", name, "A description" }));

                control.SizeNameColumns();

                var header = list.Columns[1];
                Assert.GreaterOrEqual(header.Width,
                                      TextRenderer.MeasureText(header.Text, list.Font).Width);
                Assert.GreaterOrEqual(header.Width,
                                      TextRenderer.MeasureText(name, list.Font).Width);
                form.Close();
            }
        }
    }
}

#endif
