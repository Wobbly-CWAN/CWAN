#if NETFRAMEWORK || WINDOWS

using System.Collections.Generic;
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
    public class EditModSearchTests
    {
        // CWAN fork: a screen reader took the hidden "Or:" for the box's name, and the buttons had only a sign
        [Test]
        public void Names_FirstAndSecondRow()
        {
            using (var searches = new EditModSearches())
            {
                searches.SetSearches(new List<ModSearch>());
                var add = searches.Controls.Find("AddSearchButton", true).Single();
                Assert.AreEqual("Add another search", add.AccessibleName);
                typeof(EditModSearches).GetMethod("AddSearch",
                                                  System.Reflection.BindingFlags.NonPublic
                                                  | System.Reflection.BindingFlags.Instance)!
                                       .Invoke(searches, null);

                var rows = searches.Controls.OfType<EditModSearch>()
                                            .OrderBy(row => row.TabIndex)
                                            .ToArray();
                Assert.AreEqual(2, rows.Length);
                CollectionAssert.AreEqual(new string[] { "Search mods", "Or search mods" },
                                          rows.Select(row => Find(row, "FilterCombinedTextBox").AccessibleName));
                CollectionAssert.AreEqual(new string[] { "More search fields", "More search fields" },
                                          rows.Select(row => Find(row, "ExpandButton").AccessibleName));
            }
        }

        private static Control Find(Control parent, string name)
            => parent.Controls.Find(name, true).Single();
    }
}

#endif
