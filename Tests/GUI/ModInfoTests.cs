#if NETFRAMEWORK || WINDOWS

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
    /// CWAN fork (D112): the tabs stay in the panel however long the texts above them are
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    [Category("Display")]
    public class ModInfoTests
    {
        // About the panel of the default 1024x500 window and of the smallest one, 880x400,
        // at 100% and with a font 1.5 times as large in the same number of pixels
        [Test]
        public void Layout_AnyTexts_TabsAndTextReachable(
            [Values(400, 300)]     int  height,
            [Values(9f, 13.5f)]    float fontSize,
            [Values(0, 1, 12, 60)] int  sentences,
            [Values(null, DelistReason.Author, DelistReason.Harmful)] DelistReason? delisted,
            [Values(false, true)]  bool screenshots)
        {
            WithPanel(height, fontSize, sentences, delisted, (form, info, box, tabs, strip) =>
            {
                ShowStrip(info, screenshots);
                AssertReachable(info, box, tabs);
            });
        }

        [Test]
        public void Layout_LongDescription_TabsKeepRoomAndTextScrolls()
        {
            WithPanel(400, 9f, 60, null, (form, info, box, tabs, strip) =>
            {
                // How much is left for both depends on the system's font. If it's too little,
                // the description keeps its first four lines and the tabs get the rest.
                Assert.AreEqual(ScrollBars.Vertical, box.ScrollBars);
                Assert.IsTrue(tabs.Height >= 14 * box.Font.Height
                              || box.Height <= 5 * box.Font.Height,
                              $"The description takes {box.Height} and leaves the tabs {tabs.Height}");
                AssertReachable(info, box, tabs);

                // Room for both with any font
                form.ClientSize = new Size(form.ClientSize.Width, 500);

                Assert.AreEqual(ScrollBars.Vertical, box.ScrollBars);
                Assert.GreaterOrEqual(tabs.Height, 14 * box.Font.Height);
                AssertReachable(info, box, tabs);
            });
        }

        [Test]
        public void Layout_LongDescriptionInTallWindow_AllShownWithoutScrolling()
        {
            WithPanel(400, 9f, 12, DelistReason.Author, (form, info, box, tabs, strip) =>
            {
                form.ClientSize = new Size(form.ClientSize.Width, 1000);

                Assert.AreEqual(ScrollBars.None, box.ScrollBars);
                Assert.GreaterOrEqual(box.Height, Lines(box, box.TextLength) * box.Font.Height);

                form.ClientSize = new Size(form.ClientSize.Width, 300);

                Assert.AreEqual(ScrollBars.Vertical, box.ScrollBars);
                AssertReachable(info, box, tabs);
            });
        }

        [TestCase(DelistReason.Author),
         TestCase(DelistReason.Harmful)]
        public void Layout_DelistedModInDefaultWindow_WholeNoticeShown(DelistReason reason)
        {
            WithPanel(400, 9f, 60, reason, (form, info, box, tabs, strip) =>
            {
                ShowStrip(info, true);

                var end = box.Text.IndexOf("Sentence 1 ");
                Assert.Greater(end, 0);
                Assert.GreaterOrEqual(box.Height, (Lines(box, end) - 2) * box.Font.Height);
                AssertReachable(info, box, tabs);
            });
        }

        [Test]
        public void Layout_TooLittleRoom_ScreenshotsComeBackWithTheRoom()
        {
            WithPanel(300, 9f, 60, DelistReason.Harmful, (form, info, box, tabs, strip) =>
            {
                ShowStrip(info, true);
                Assert.IsFalse(strip.Visible);

                form.ClientSize = new Size(form.ClientSize.Width, 700);
                Assert.IsTrue(strip.Visible);
                AssertReachable(info, box, tabs);
            });
        }

        private static void AssertReachable(ModInfo info, TextBox box, TabControl tabs)
        {
            // The tabs' headers and a few lines of the open tab
            Assert.LessOrEqual(tabs.Top + tabs.GetTabRect(0).Bottom + (2 * box.Font.Height),
                               info.ClientSize.Height,
                               "Tabs are below the bottom edge");
            Assert.LessOrEqual(tabs.Bottom, info.ClientSize.Height);
            Assert.LessOrEqual(box.Bottom, tabs.Top);
            if (box.TextLength > 0)
            {
                Assert.GreaterOrEqual(box.Height, box.Font.Height);
                Assert.IsTrue(box.ScrollBars == ScrollBars.Vertical
                              || box.Height >= Lines(box, box.TextLength) * box.Font.Height,
                              "Text is cut off and doesn't scroll");
            }
        }

        private static int Lines(TextBox box, int index)
            => box.GetLineFromCharIndex(index) + 1;

        private static void ShowStrip(ModInfo info, bool visible)
        {
            typeof(ModInfo).GetMethod("ShowStrip", BindingFlags.NonPublic | BindingFlags.Instance)!
                           .Invoke(info, new object[] { visible });
        }

        private delegate void PanelTest(Form form, ModInfo info, TextBox box, TabControl tabs, Control strip);

        private static void WithPanel(int height, float fontSize, int sentences, DelistReason? delisted,
                                      PanelTest test)
        {
            var description = string.Join(" ", Enumerable.Range(1, sentences)
                                                         .Select(n => $"Sentence {n} of a long description that should wrap and stay readable."));
            var module = CkanModule.FromJson(
                $@"{{
                    ""spec_version"": ""v1.4"",
                    ""identifier"":   ""LongMod"",
                    ""name"":         ""Long Mod"",
                    ""abstract"":     ""An abstract about as long as the longest ones in the catalog, which means it needs two or three lines in a panel this narrow. It says what the mod does, and then a bit more."",
                    ""description"":  ""{description}"",
                    ""version"":      ""1.0.0"",
                    ""kind"":         ""metapackage""
                }}");
            var user = new NullUser();
            using (var ksp      = new DisposableKSP())
            using (var repo     = new TemporaryRepository(module.ToJson()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            using (var form     = new Form() { ShowInTaskbar = false })
            using (var info     = new ModInfo() { Dock = DockStyle.Fill })
            {
                var gmod = new GUIMod(module, repoData.Manager, new Registry(repoData.Manager, repo.repo),
                                      ksp.KSP.StabilityToleranceConfig, ksp.KSP, cache,
                                      null, false, false);
                if (delisted is DelistReason reason)
                {
                    gmod.Delisted = new DelistedMod("LongMod", reason, null);
                    // The longer notice is for installed mods
                    typeof(GUIMod).GetProperty(nameof(GUIMod.IsInstalled))!.SetValue(gmod, true);
                }
                var box = (TextBox)info.Controls.Find("MetadataModuleDescriptionLabel", true).Single();
                box.Font = new Font(box.Font.FontFamily, fontSize);
                form.ClientSize = new Size(360, height);
                form.Controls.Add(info);
                form.Show();

                // The way SelectedModule does it, which needs a main window
                typeof(ModInfo).GetMethod("UpdateHeaderInfo", BindingFlags.NonPublic | BindingFlags.Instance)!
                               .Invoke(info, new object[] { gmod, new GameVersionCriteria(null) });
                test(form, info, box,
                     (TabControl)info.Controls.Find("ModInfoTabControl", true).Single(),
                     info.Controls.Find("ScreenshotStrip", true).Single());
            }
        }
    }
}

#endif
