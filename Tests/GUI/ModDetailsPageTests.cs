#if NETFRAMEWORK || WINDOWS

using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN;
using CKAN.GUI;
using CKAN.Versioning;
using Tests.Data;

// The WinForms designer namespaces have a CategoryAttribute too
using CategoryAttribute = NUnit.Framework.CategoryAttribute;

namespace Tests.GUI
{
    /// <summary>
    /// CWAN fork: the details page, alone in a form, as the main window can't be built here
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    [Category("Display")]
    public class ModDetailsPageTests
    {
        [Test]
        public void Page_SetModule_TitleAndInfoFollow()
        {
            WithPage((page, mod) =>
            {
                page.SelectedModule = mod;

                Assert.AreEqual(mod.Name, Field<Label>(page, "TitleLabel").Text);
                Assert.AreSame(mod, page.Info.SelectedModule);
                // The header has the name, so the details don't repeat it
                Assert.IsFalse(Descendants(page.Info).First(c => c.Name == "MetadataModuleNameTextBox")
                                                     .Visible);

                page.SelectedModule = null;

                Assert.AreEqual("", Field<Label>(page, "TitleLabel").Text);
                Assert.IsNull(page.Info.SelectedModule);
            });
        }

        [TestCase(Keys.Escape,             "Back"),
         TestCase(Keys.Alt | Keys.Left,    "NavBack"),
         TestCase(Keys.Alt | Keys.Right,   "NavForward")]
        public void Page_Keys_Raise(Keys keys, string expected)
        {
            WithPage((page, mod) =>
            {
                var raised = "";
                page.Back       += () => raised += "Back";
                page.NavBack    += () => raised += "NavBack";
                page.NavForward += () => raised += "NavForward";

                var handled = (bool)typeof(ModDetailsPage)
                                    .GetMethod("ProcessCmdKey", BindingFlags.NonPublic | BindingFlags.Instance)!
                                    .Invoke(page, new object[] { new Message(), keys })!;

                Assert.IsTrue(handled);
                Assert.AreEqual(expected, raised);
            });
        }

        [Test]
        public void Page_BackAndArrows_FocusableAndInsideHeader()
        {
            WithPage((page, mod) =>
            {
                page.SelectedModule = mod;
                page.SetNav(true, false);
                page.FocusBack();
                var back = Field<BarButton>(page, "BackButton");

                Assert.IsTrue(back.Focused);
                Assert.IsTrue(Field<BarButton>(page, "NavBackButton").Enabled);
                Assert.IsFalse(Field<BarButton>(page, "NavForwardButton").Enabled);
                var header = back.Parent!;
                foreach (Control child in header.Controls)
                {
                    Assert.IsTrue(header.ClientRectangle.Contains(child.Bounds),
                                  $"{child.GetType().Name} '{child.Text}' {child.Bounds} in {header.ClientRectangle}");
                }
                Assert.LessOrEqual(header.Bottom, page.Info.Top);
            });
        }

        private static System.Collections.Generic.IEnumerable<Control> Descendants(Control parent)
            => parent.Controls.Cast<Control>()
                              .SelectMany(c => Enumerable.Repeat(c, 1).Concat(Descendants(c)));

        private static T Field<T>(ModDetailsPage page, string name)
            => (T)typeof(ModDetailsPage).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!
                                        .GetValue(page)!;

        private static void WithPage(Action<ModDetailsPage, GUIMod> test)
        {
            using (var inst     = new DisposableKSP())
            using (var repo     = new TemporaryRepository(TestData.DogeCoinFlag_101()))
            using (var repoData = new TemporaryRepositoryData(new NullUser(), repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            using (var form     = new Form() { ClientSize = new Size(700, 500) })
            using (var page     = new ModDetailsPage() { Dock = DockStyle.Fill })
            {
                var mod = new GUIMod(CkanModule.FromJson(TestData.DogeCoinFlag_101()), repoData.Manager,
                                     regMgr.registry, inst.KSP.StabilityToleranceConfig, inst.KSP,
                                     cache, null, false, false);
                form.Controls.Add(page);
                form.Show();
                Application.DoEvents();
                test(page, mod);
                form.Close();
            }
        }
    }
}

#endif
