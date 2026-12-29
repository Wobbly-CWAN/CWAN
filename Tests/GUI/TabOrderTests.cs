#if NETFRAMEWORK || WINDOWS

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
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    [Category("Display")]
    public class TabOrderTests
    {
        [Test]
        public void Neighbour_NestedContainers_BothDirectionsWrap()
        {
            using (var form   = new Form() { ClientSize = new Size(400, 300) })
            using (var first  = new Button() { Name = "first",  TabIndex = 0 })
            using (var nested = new UserControl() { TabIndex = 1, Top = 40 })
            using (var inner  = new Button() { Name = "inner",  TabIndex = 0 })
            using (var other  = new Button() { Name = "other",  TabIndex = 1, Left = 80 })
            using (var last   = new Button() { Name = "last",   TabIndex = 2, Top = 200 })
            using (var hidden = new Button() { Name = "hidden", TabIndex = 3, Visible = false })
            {
                nested.Controls.AddRange(new Control[] { inner, other });
                form.Controls.AddRange(new Control[] { last, nested, first, hidden });
                form.Show();

                CollectionAssert.AreEqual(new string[] { "first", "inner", "other", "last" },
                                          TabOrder.Stops(form).Select(c => c.Name));

                last.Select();
                Assert.AreSame(other, TabOrder.Neighbour(form, false));
                Assert.AreSame(first, TabOrder.Neighbour(form, true));
                first.Select();
                Assert.AreSame(last, TabOrder.Neighbour(form, false));
                form.Close();
            }
        }
    }
}

#endif
