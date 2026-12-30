#if NETFRAMEWORK || WINDOWS

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif
using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

using CKAN;
using CKAN.Games.WobblyLife;
using CKAN.GUI;

using Tests.Core.Configuration;
using Tests.Data;

namespace Tests.GUI
{
    /// <summary>
    /// CWAN fork: the Play menu, "How to use it" and the search words
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture, Apartment(ApartmentState.STA)]
    public class PlayAndHowToTests
    {
        private static string Json(string identifier, string more = "")
            => $@"{{""spec_version"": 1, ""identifier"": ""{identifier}"", ""name"": ""{identifier}"",
                    ""abstract"": ""Adds things"", ""author"": ""x"", ""license"": ""MIT"", ""version"": ""1"",
                    ""download"": ""https://example.org/{identifier}.zip""{more}}}";

        private const string Words = @", ""x_cwan_keywords"": [""console"", ""command"", ""server"",
                                        ""multiplayer"", ""friends""]";

        private const string Steps = @", ""x_cwan_howto"": [""Load a world."",
                                        ""Press F6 and type `tsunami city`, `tornado super` or `flood`.""]";

        private static void WithMods(string[] jsons, Action<GUIMod[], DisposableKSP, Registry> test)
        {
            using (var inst     = new DisposableKSP())
            using (var repo     = new TemporaryRepository(jsons))
            using (var repoData = new TemporaryRepositoryData(new NullUser(), repo.repo))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                var registry = new Registry(repoData.Manager, repo.repo);
                test(jsons.Select(j => new GUIMod(CkanModule.FromJson(j), repoData.Manager, registry,
                                                  inst.KSP.StabilityToleranceConfig, inst.KSP, cache,
                                                  null, false, false))
                          .ToArray(),
                     inst, registry);
            }
        }

        private static ModSearch Search(DisposableKSP inst, string text)
            => ModSearch.Parse(ModuleLabelList.GetDefaultLabels(), inst.KSP, text)!;

        [TestCase("console",     true),
         TestCase("command",     true),
         TestCase("server",      true),
         TestCase("multiplayer", true),
         TestCase("friends",     true),
         TestCase("Friend",      true),
         TestCase("things",      false),
         TestCase("tsunami",     false)]
        public void Search_KeywordsAndTexts(string word, bool byKeyword)
        {
            WithMods(new[] { Json("Host", Words), Json("Plain", @", ""description"": ""More things"""), },
                     (mods, inst, registry) =>
                     {
                         var search = Search(inst, word);
                         Assert.AreEqual(byKeyword || word == "things", search.Matches(mods[0]));
                         // An entry without the fields loads, and is found by its own texts
                         Assert.IsNull(mods[1].Module.howto);
                         Assert.IsNull(mods[1].Module.keywords);
                         Assert.AreEqual(word == "things", search.Matches(mods[1]));
                         Assert.AreEqual(!search.Matches(mods[0]), Search(inst, "-" + word).Matches(mods[0]));
                     });
        }

        [Test]
        public void Search_NameMatchesFirst()
        {
            WithMods(new[] { Json("Zebra", @", ""description"": ""Better tornado"""), Json("Tornado") },
                     (mods, inst, registry) =>
                     {
                         var list = new ModList(mods, inst.KSP, ModuleLabelList.GetDefaultLabels(),
                                                new ModuleTagList(), new GUIConfiguration(),
                                                Graphics.FromHwnd(IntPtr.Zero));
                         Assert.AreEqual(0, list.NameRank(mods[0]), "nothing searched for");

                         list.SetSearches(new List<ModSearch> { Search(inst, "tornado") });

                         Assert.IsTrue(list.IsVisible(mods[0], inst.KSP, registry));
                         Assert.AreEqual(1, list.NameRank(mods[0]));
                         Assert.AreEqual(0, list.NameRank(mods[1]));
                     });
        }

        [Test]
        public void Fields_KeptThroughJson()
        {
            var module = CkanModule.FromJson(Json("Host", Words + Steps));
            var again  = CkanModule.FromJson(module.ToJson());

            CollectionAssert.AreEqual(module.howto!,    again.howto!);
            CollectionAssert.AreEqual(module.keywords!, again.keywords!);
            Assert.AreEqual(2, again.howto!.Count);
        }

        private static ToolStripItem[] Items(GameInstance inst, IReadOnlyList<string> lines,
                                             List<string> opened)
            => ManageMods.PlayItems(inst, lines, true, (s, e) => { },
                                    url => { opened.Add(url); return true; })
                         .ToArray();

        private static readonly string[] Lines = new string[] { "Wobbly Life_EOS.exe", "Wobbly Life.exe" };

        [Test]
        public void PlayMenu_SteamCopy_SaysWhoCanJoinAndPlaysWithoutMods()
        {
            using (var steam = new SteamFixture())
            {
                var copy = steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "copy",
                                                        Path.Combine(steam.UserData, "copy"), null,
                                                        CancellationToken.None);
                var opened = new List<string>();

                var items = Items(copy, Lines, opened);

                CollectionAssert.AreEqual(
                    new string[]
                    {
                        "Crossplay: also for friends who aren't on Steam",
                        "Steam Workshop: only for friends on Steam who choose it too",
                        "",
                        "Play without mods (opens your normal game in Steam)",
                    },
                    items.Select(i => i is ToolStripSeparator ? "" : i.Text));
                Assert.IsTrue(((ToolStripMenuItem)items[0]).Checked);
                Assert.IsFalse(((ToolStripMenuItem)items[1]).Checked);
                items[3].PerformClick();
                CollectionAssert.AreEqual(new string[] { "steam://rungameid/1211020" }, opened);
                Assert.AreEqual("Starts Wobbly Life with mods (Crossplay)", ManageMods.PlayTip(copy, Lines));
                Assert.AreEqual("", ManageMods.PlayTip(copy, new string[] { "launch.sh" }));
            }
        }

        [Test]
        public void PlayMenu_SteamLineBesideAnExe_PlayTimeInTooltips()
        {
            using (var steam = new SteamFixture())
            {
                var game = new GameInstance(new WobblyLife(), steam.GameDir, "base");

                var items = Items(game, new string[] { "Wobbly Life.exe", "steam://rungameid/1211020" },
                                  new List<string>())
                            .Cast<ToolStripMenuItem>()
                            .ToArray();

                Assert.AreEqual(2, items.Length, "no Play without mods for the base game");
                Assert.AreEqual("", items[0].ShortcutKeyDisplayString);
                StringAssert.EndsWith("Steam doesn't count your play time when you start it this way.",
                                      items[0].ToolTipText);
                Assert.AreEqual("(will count play time in Steam)", items[1].ShortcutKeyDisplayString);
            }
        }

        [Test]
        public void PlayMenu_XboxApp_NoPlayWithoutMods()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Enable();

                var items = Items(inst, new string[] { "xbox" }, new List<string>());

                Assert.AreEqual(1, items.Length);
                RegistryManager.DisposeAll();
            }
        }

        [Test]
        public void HowToTarget_TheFirstModInstalledThatHasIt()
        {
            using (var inst   = new DisposableKSP())
            using (var config = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            {
                ModChange Change(string id, GUIModChangeType type, string more = "")
                    => new ModChange(CkanModule.FromJson(Json(id, more)), type, config);

                Assert.AreEqual("B", Main.HowToTarget(new[]
                {
                    Change("Lib",  GUIModChangeType.Install, Steps + @", ""tags"": [""library""]"),
                    Change("Old",  GUIModChangeType.Remove,  Steps),
                    Change("A",    GUIModChangeType.Install),
                    Change("B",    GUIModChangeType.Install, Steps),
                    Change("C",    GUIModChangeType.Install, Steps),
                }));
                Assert.IsNull(Main.HowToTarget(new[] { Change("A", GUIModChangeType.Install) }));
            }
        }

        [Test]
        public void DoneLink_GoesWithItsLine()
        {
            using (var form  = new Form())
            using (var strip = new StatusStrip())
            {
                var line = new ToolStripStatusLabel() { Spring = true };
                strip.Items.Add(line);
                var link = new DoneLink(strip, line);
                form.Controls.Add(strip);
                form.Show();
                var opened = 0;
                line.Text = "Your mods are installed.";

                link.Put(() => ++opened);

                Assert.IsTrue(link.Available);
                Assert.AreEqual("How to use them", link.Text);
                Assert.IsTrue(link.CanSelect, "the keyboard has to reach it");
                Assert.IsTrue(strip.TabStop);
                Assert.IsFalse(line.Spring);
                link.PerformClick();
                Assert.AreEqual(1, opened);

                line.Text = "";

                Assert.IsFalse(link.Available);
                Assert.IsFalse(strip.TabStop);
                Assert.IsTrue(line.Spring);
                form.Close();
            }
        }

        [Test]
        public void UserGuide_TheSitesInstallPage()
            => Assert.AreEqual("https://wobbly-cwan.github.io/install/", HelpURLs.UserGuide);

        [TestCase(true), TestCase(false)]
        public void DetailsPage_HowToAboveTheDescription(bool has)
        {
            WithMods(new[] { Json("Waves", @", ""description"": ""Big waves""" + (has ? Steps : "")) },
                     (mods, inst, registry) =>
                     {
                         using (var form = new Form() { ClientSize = new Size(700, 600) })
                         using (var page = new ModDetailsPage() { Dock = DockStyle.Fill })
                         {
                             form.Controls.Add(page);
                             form.Show();
                             page.SelectedModule = mods[0];
                             Application.DoEvents();

                             var howTo = (HowToList)page.Controls.Find("HowTo", true).Single();
                             var table = (TableLayoutPanel)howTo.Parent;
                             var below = table.Controls.Find("MetadataModuleDescriptionLabel", false).Single();
                             Assert.AreEqual(has, howTo.Visible);
                             Assert.AreEqual(table.GetRow(below) - 1, table.GetRow(howTo));
                             if (has)
                             {
                                 Assert.Greater(howTo.Height, 2 * howTo.Font.Height);
                                 Assert.LessOrEqual(howTo.Bottom, below.Top);
                                 StringAssert.Contains("2. Press F6 and type tsunami city, tornado super or flood.",
                                                       howTo.AccessibleName);
                                 var pieces = howTo.Arrange(howTo.Width).pieces;
                                 var typed  = pieces.First(p => p.Text == "tsunami");
                                 var plain  = pieces.First(p => p.Text == "Press");
                                 Assert.AreEqual(FontFamily.GenericMonospace, typed.Font.FontFamily);
                                 Assert.AreNotEqual(FontFamily.GenericMonospace, plain.Font.FontFamily);
                                 // Narrower takes more lines
                                 Assert.Greater(howTo.Arrange(150).height, howTo.Height);
                             }
                             else
                             {
                                 Assert.AreEqual("", howTo.AccessibleName);
                             }
                             form.Close();
                         }
                     });
        }
    }
}

#endif
