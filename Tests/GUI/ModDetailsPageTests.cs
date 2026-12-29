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

        [Test]
        public void Page_ShortWindow_ScrollsAndTabsKeepRoom()
        {
            WithPage((page, mod) =>
            {
                Resize(page, new Size(700, 260));
                page.SelectedModule = mod;
                Application.DoEvents();
                var font = Descendants(page.Info).First(c => c.Name == "MetadataModuleDescriptionLabel").Font;

                Assert.Greater(page.Info.AutoScrollMinSize.Height, page.Info.ClientSize.Height);
                Assert.GreaterOrEqual(Descendants(page.Info).First(c => c.Name == "ModInfoTabControl").Height,
                                      14 * font.Height);
            });
        }

        [Test]
        public void Page_ShortWindow_MetadataShowsEveryRow()
        {
            WithPage((page, mod) =>
            {
                Resize(page, new Size(700, 260));
                page.SelectedModule = mod;
                page.Info.SwitchTab("MetadataTabPage");
                Application.DoEvents();
                var metadata = (Metadata)Descendants(page.Info).First(c => c is Metadata);
                var table    = (TableLayoutPanel)Descendants(metadata).First(c => c.Name == "MetadataTable");

                Assert.GreaterOrEqual(metadata.ClientSize.Height,
                                      table.GetRowHeights().Sum() + table.Padding.Vertical);
            });
        }

        [Test]
        public void Page_ShortWindow_VersionsKeepsItsList()
        {
            WithPage((page, mod) =>
            {
                Resize(page, new Size(700, 260));
                page.SelectedModule = mod;
                page.Info.SwitchTab("VersionsTabPage");
                Application.DoEvents();
                var list = Descendants(page.Info).First(c => c.Name == "VersionsListView");

                Assert.GreaterOrEqual(list.Height, 5 * list.Font.Height);
            });
        }

        [Test]
        public void Page_TallWindow_NoScroll()
        {
            WithPage((page, mod) =>
            {
                Resize(page, new Size(700, 900));
                page.SelectedModule = mod;
                Application.DoEvents();

                Assert.AreEqual(Size.Empty, page.Info.AutoScrollMinSize);
            });
        }

        [Test]
        public void SidePanel_ShortWindow_NeverScrolls()
        {
            using (var form = new Form() { ClientSize = new Size(400, 260) })
            using (var info = new ModInfo() { Dock = DockStyle.Fill })
            {
                form.Controls.Add(info);
                form.Show();
                Application.DoEvents();

                Assert.IsFalse(info.AutoScroll);
                Assert.AreEqual(Size.Empty, info.AutoScrollMinSize);
                form.Close();
            }
        }

        [Test]
        public void Metadata_LabelColumn_FitsLongLabel()
        {
            WithMetadata((metadata, mod) =>
            {
                var label = Descendants(metadata).First(c => c.Name == "VersionLabel");
                label.Text = "Modpack-Version:";
                label.Font = new Font(label.Font.FontFamily, label.Font.Size * 3);
                metadata.UpdateModInfo(mod);
                Application.DoEvents();
                var width = Column0(metadata);

                Assert.GreaterOrEqual(width, TextRenderer.MeasureText(label.Text, label.Font).Width);
                Assert.LessOrEqual(width, 0.4 * metadata.Width);
            });
        }

        [Test]
        public void Metadata_LabelColumn_EnglishUnchanged()
        {
            WithMetadata((metadata, mod) =>
            {
                using (var g = metadata.CreateGraphics())
                {
                    Assume.That(g.DpiX, Is.EqualTo(96f));
                }
                metadata.UpdateModInfo(mod);
                Application.DoEvents();
                var table  = (TableLayoutPanel)Descendants(metadata).First(c => c.Name == "MetadataTable");
                var labels = Enumerable.Range(0, table.RowCount)
                                       .Select(r => table.GetControlFromPosition(0, r))
                                       .OfType<Label>().ToArray();
                var widest = labels.Max(l => TextRenderer.MeasureText(l.Text, l.Font).Width
                                             + l.Margin.Horizontal);

                // 100 unless a label needs more (Mono's "Max game ver.:" does), and no label cut
                Assert.AreEqual(Math.Max(100, widest), Column0(metadata));
                Assert.IsTrue(labels.All(l => l.Right <= Column0(metadata)));
            });
        }

        private static int Column0(Metadata metadata)
            => ((TableLayoutPanel)Descendants(metadata).First(c => c.Name == "MetadataTable"))
                                                       .GetColumnWidths()[0];

        private static void Resize(ModDetailsPage page, Size size)
        {
            page.FindForm()!.ClientSize = size;
            Application.DoEvents();
        }

        private static void WithMetadata(Action<Metadata, GUIMod> test)
        {
            WithPage((page, mod) =>
            {
                using (var form     = new Form() { ClientSize = new Size(800, 600) })
                using (var metadata = new Metadata() { Dock = DockStyle.Fill })
                {
                    form.Controls.Add(metadata);
                    form.Show();
                    Application.DoEvents();
                    test(metadata, mod);
                    form.Close();
                }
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
            // Links enough that the Metadata tab needs more than 15 lines
            var json = TestData.DogeCoinFlag_101().Replace(@"""resources"": {",
                @"""resources"": { ""repository"": ""https://example.com/repo"", ""bugtracker"": ""https://example.com/bugs"",");
            using (var inst     = new DisposableKSP())
            using (var repo     = new TemporaryRepository(json))
            using (var repoData = new TemporaryRepositoryData(new NullUser(), repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            using (var form     = new Form() { ClientSize = new Size(700, 500) })
            using (var page     = new ModDetailsPage() { Dock = DockStyle.Fill })
            {
                var mod = new GUIMod(CkanModule.FromJson(json), repoData.Manager,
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
