#if NETFRAMEWORK || WINDOWS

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
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class ManageModsTests
    {
        [Test]
        [Category("Display")]
        public void Constructor_HidesInstallAllCheckbox()
        {
            using (var manageMods = new ManageMods())
            {
                // The designer doesn't name this control, so Controls.Find can't
                var box = (CheckBox)typeof(ManageMods).GetField("InstallAllCheckbox",
                                                                BindingFlags.NonPublic | BindingFlags.Instance)!
                                                      .GetValue(manageMods)!;

                Assert.IsFalse(box.Visible);
                // Visible also reads false under a hidden parent, so make sure it can read true here
                box.Visible = true;
                Assert.IsTrue(box.Visible);
            }
        }
    }
}

#endif
