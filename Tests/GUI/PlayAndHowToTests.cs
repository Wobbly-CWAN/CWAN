#if NETFRAMEWORK || WINDOWS

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif
using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

using CKAN;
using CKAN.Games.WobblyLife;
using CKAN.GUI;
using CKAN.IO;
using CKAN.Instances;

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
                                    url => { opened.Add(url); return true; },
                                    url => opened.Add(url))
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
                Assert.IsFalse(items.Any(i => i.Name == "RemoveModsFirst"), "a Steam instance");
                Assert.IsTrue(((ToolStripMenuItem)items[0]).Checked);
                Assert.IsFalse(((ToolStripMenuItem)items[1]).Checked);
                items[3].PerformClick();
                CollectionAssert.AreEqual(new string[] { "steam://rungameid/1211020" }, opened);
                Assert.AreEqual("Starts Wobbly Life with mods (Crossplay)", ManageMods.PlayTip(copy, Lines));
                Assert.AreEqual("", ManageMods.PlayTip(copy, new string[] { "launch.sh" }));
                // Added by hand: it may have no mods
                Assert.AreEqual("", ManageMods.PlayTip(new GameInstance(new WobblyLife(), steam.GameDir, "base"),
                                                       Lines));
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

                var opened = new List<string>();

                var items = Items(inst, new string[] { "xbox" }, opened);

                Assert.AreEqual(3, items.Length);
                Assert.IsInstanceOf<ToolStripSeparator>(items[1]);
                Assert.IsFalse(items.Any(i => i.Name == "PlayWithoutMods"));
                var last = (ToolStripMenuItem)items[2];
                Assert.AreEqual("To play without mods, remove them first", last.Text);
                Assert.AreEqual("Opens the steps on the CWAN website.", last.ToolTipText);
                Assert.AreEqual("RemoveModsFirst", last.Name);
                Assert.IsTrue(last.Enabled);
                Assert.IsNull(last.Tag, "not a command line");
                last.PerformClick();
                CollectionAssert.AreEqual(
                    new string[] { "https://wobbly-cwan.github.io/install/#remove-everything" }, opened);
                RegistryManager.DisposeAll();
            }
        }

        [TestCase(false), TestCase(true)]
        public void PlayWithoutMods_SteamDoesntOpen_SaysSo(bool opens)
        {
            using (var manageMods = new ManageMods())
            {
                var said = new List<string>();
                manageMods.RaiseError += said.Add;
                manageMods.OpenSteam   = url => opens;

                typeof(ManageMods).GetMethod("OpenSteamOrSay",
                                             BindingFlags.Instance | BindingFlags.NonPublic)!
                                  .Invoke(manageMods, new object[] { "steam://rungameid/1211020" });

                CollectionAssert.AreEqual(
                    opens ? Array.Empty<string>()
                          : new string[] { "Steam didn't open. Start Wobbly Life from Steam to play without mods." },
                    said);
            }
        }

        private static readonly string LongText = string.Concat(Enumerable.Repeat("word ", 3000));

        // What another author's entry can hold instead of texts, and what's left of it
        private static IEnumerable<TestCaseData> WrongValues()
        {
            TestCaseData Case(string name, string value, params string[] left)
                => new TestCaseData(value, left).SetName("{m}(" + name + ")");

            yield return Case("Object",           @"{""en"": ""Press F6""}");
            yield return Case("Number",           "5");
            yield return Case("Null",             "null");
            yield return Case("NullInList",       @"[null, ""flood""]", "flood");
            yield return Case("NestedList",       @"[[""flood""]]");
            yield return Case("ObjectInList",     @"[{""Press F6"": ""type x""}]");
            yield return Case("Empty",            @"""""");
            yield return Case("EmptyInList",      @"[""""]");
            yield return Case("LineBreaks",       @"[""one\ntwo\u202ethree""]", "one two three");
            yield return Case("VeryLong",         @"""" + LongText + @"""",
                              LongText.Substring(0, 300).TrimEnd() + "...");
            yield return Case("TooMany",          "[" + string.Join(",", Enumerable.Repeat(@"""a""", 40)) + "]",
                              Enumerable.Repeat("a", 15).ToArray());
        }

        [TestCaseSource(nameof(WrongValues))]
        public void Catalog_WrongValues_RefreshListAndDetailsWork(string value, string[] left)
        {
            using (var inst     = new DisposableKSP())
            using (var repo     = new TemporaryRepository(
                                      Json("Bad", $@", ""x_cwan_howto"": {value}, ""x_cwan_keywords"": {value}"),
                                      Json("Good", Words + Steps)))
            // The refresh reads the whole catalog here
            using (var repoData = new TemporaryRepositoryData(new NullUser(), repo.repo))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            using (var graphics = Graphics.FromHwnd(IntPtr.Zero))
            using (var form     = new Form() { ClientSize = new Size(700, 600) })
            using (var page     = new ModDetailsPage() { Dock = DockStyle.Fill })
            {
                var registry = new Registry(repoData.Manager, repo.repo);
                var labels   = ModuleLabelList.GetDefaultLabels();
                var config   = new GUIConfiguration();
                var list     = new ModList(ModList.GetGUIMods(registry, repoData.Manager, inst.KSP,
                                                              labels, cache, config)
                                                  .ToArray(),
                                           inst.KSP, labels, new ModuleTagList(), config, graphics);

                CollectionAssert.AreEquivalent(new string[] { "Bad", "Good" },
                                               list.Modules.Select(m => m.Identifier));
                var bad = list.Modules.Single(m => m.Identifier == "Bad");
                CollectionAssert.AreEqual(left, bad.Module.howto    ?? new List<string>());
                CollectionAssert.AreEqual(left, bad.Module.keywords ?? new List<string>());

                form.Controls.Add(page);
                form.Show();
                page.SelectedModule = bad;
                Application.DoEvents();
                Assert.AreEqual(left.Length > 0, page.Controls.Find("HowTo", true).Single().Visible);
                form.Close();
            }
        }

        [TestCase("https://example.org/a/very/long/web/address/that/has/no/spaces/in/it/at/all/and/more/of/the/same"),
         TestCase("`aVeryLongCommandWithoutAnySpacesThatIsWiderThanTheWholeListIsAtThisWidthForSure`.")]
        public void HowTo_AWordWiderThanTheList_IsSplit(string word)
        {
            using (var form  = new Form())
            using (var howTo = new HowToList() { Width = 200 })
            {
                form.Controls.Add(howTo);
                howTo.Show("How to use it", new string[] { "Open " + word });

                var pieces = howTo.Arrange(200).pieces;

                foreach (var piece in pieces)
                {
                    Assert.LessOrEqual(piece.At.X + TextRenderer.MeasureText(piece.Text, piece.Font, Size.Empty,
                                                                             TextFormatFlags.NoPadding
                                                                             | TextFormatFlags.NoPrefix
                                                                             | TextFormatFlags.SingleLine).Width,
                                       200, piece.Text);
                }
                StringAssert.EndsWith(word.Replace("`", ""), string.Concat(pieces.Select(p => p.Text)));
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
                // Available alone doesn't put it on the screen with Mono
                Assert.IsTrue(link.Visible);
                Assert.Greater(link.Bounds.Left, 0);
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
        public void DoneLink_Mono_TabToItEnterAndOn()
        {
            if (!Platform.IsMono)
            {
                Assert.Ignore("Windows' strips walk the keys themselves");
            }
            using (var form   = new Form())
            using (var button = new Button() { TabIndex = 0 })
            using (var strip  = new StatusStrip() { TabIndex = 1 })
            {
                var line = new ToolStripStatusLabel() { Spring = true };
                strip.Items.Add(line);
                var link = new DoneLink(strip, line);
                form.Controls.Add(button);
                form.Controls.Add(strip);
                form.Show();
                button.Focus();
                var opened = 0;
                line.Text = "Your mods are installed.";
                link.Put(() => ++opened);
                Application.DoEvents();
                Assert.IsFalse(link.MonoKey(form, Keys.Return), "Enter is the button's while it's there");

                Assert.IsTrue(link.MonoKey(form, Keys.Tab));
                Assert.IsTrue(strip.Focused);
                Assert.IsTrue(link.Selected);
                Assert.IsTrue(link.MonoKey(form, Keys.Return));
                Assert.AreEqual(1, opened);
                Assert.IsTrue(link.MonoKey(form, Keys.Tab));
                Assert.IsTrue(button.Focused, "Tab goes on");
                Assert.IsFalse(link.Selected);
                Assert.IsTrue(link.MonoKey(form, Keys.Tab | Keys.Shift), "and back");
                Assert.IsTrue(strip.Focused);

                line.Text = "";

                Assert.IsTrue(button.Focused, "a gone link keeps no focus");
                form.Close();
            }
        }

#if NET10_0_OR_GREATER
        [Test]
        public void DoneLink_DarkWindow_Readable()
        {
            // As in a dark window: the colour choice, and the renderer .NET gives its strips
            var renderer = (ToolStripRenderer)Activator.CreateInstance(
                typeof(ToolStrip).Assembly.GetType("System.Windows.Forms.ToolStripSystemDarkModeRenderer", true)!,
                true)!;
            CKAN.GUI.Util.DarkColorsForTests = true;
            try
            {
                using (var form  = new Form() { ClientSize = new Size(600, 100) })
                using (var strip = new StatusStrip() { BackColor = SystemColors.Control })
                {
                    strip.Renderer = renderer;
                    var line = new ToolStripStatusLabel() { Spring = true };
                    strip.Items.Add(line);
                    var link = new DoneLink(strip, line);
                    form.Controls.Add(strip);
                    form.Show();
                    line.Text = "Your mods are installed.";
                    link.Put(() => { });
                    Application.DoEvents();

                    Assert.GreaterOrEqual(DrawnContrast(strip, link), 4.5, "as first shown");
                    link.LinkVisited = true;
                    Assert.GreaterOrEqual(DrawnContrast(strip, link), 4.5, "visited");
                    typeof(ToolStripItem).GetMethod("Push", BindingFlags.Instance | BindingFlags.NonPublic)!
                                         .Invoke(link, new object[] { true });
                    Assert.IsTrue(link.Pressed);
                    Assert.GreaterOrEqual(DrawnContrast(strip, link), 4.5, "pressed");
                    typeof(ToolStripItem).GetMethod("Push", BindingFlags.Instance | BindingFlags.NonPublic)!
                                         .Invoke(link, new object[] { false });
                    link.Select();
                    Assert.IsTrue(link.Selected);
                    Assert.GreaterOrEqual(DrawnContrast(strip, link), 4.5, "selected");
                    Assert.IsFalse(DrawsWhite(strip, link),
                                   "the same colour under the mouse and the keyboard");
                    form.Close();
                }
            }
            finally
            {
                CKAN.GUI.Util.DarkColorsForTests = null;
            }
        }

        private static bool DrawsWhite(ToolStrip strip, ToolStripItem item)
        {
            using (var bitmap = new Bitmap(strip.Width, strip.Height))
            {
                strip.DrawToBitmap(bitmap, new Rectangle(Point.Empty, strip.Size));
                var at = item.Bounds;
                return Enumerable.Range(at.Left, at.Width)
                                 .SelectMany(x => Enumerable.Range(at.Top, at.Height)
                                                            .Select(y => bitmap.GetPixel(x, y)))
                                 .Any(c => c.R > 200 && c.G > 200 && c.B > 200);
            }
        }

        // The strongest pixel of the item against its background, as drawn
        private static double DrawnContrast(ToolStrip strip, ToolStripItem item)
        {
            using (var bitmap = new Bitmap(strip.Width, strip.Height))
            {
                strip.DrawToBitmap(bitmap, new Rectangle(Point.Empty, strip.Size));
                var at   = item.Bounds;
                // Inside the frame a selected link has
                var back = bitmap.GetPixel(at.Left + 1, at.Top + 1).GetLuminance();
                return Enumerable.Range(at.Left, at.Width)
                                 .SelectMany(x => Enumerable.Range(at.Top, at.Height)
                                                            .Select(y => bitmap.GetPixel(x, y).GetLuminance()))
                                 .Max(l => (Math.Max(l, back) + 0.05) / (Math.Min(l, back) + 0.05));
            }
        }
#endif

        [Test]
        public void PlayMenu_XboxApp_OwnLineNamedForTheApp()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Enable();
                var own  = inst.Game.DefaultCommandLines(null!,
                                                         new DirectoryInfo(inst.GameDir))
                                    .Single();

                var items = Items(inst, new string[] { own, own + " -windowed" }, new List<string>());

                Assert.AreEqual("Xbox app", items[0].Text);
                Assert.AreEqual(own, ((ToolStripMenuItem)items[0]).Tag, "Play still runs the command");
                Assert.AreEqual("", ((ToolStripMenuItem)items[0]).ToolTipText, "no command to read");
                Assert.AreEqual(own + " -windowed", ((ToolStripMenuItem)items[1]).ToolTipText);
                Assert.AreEqual($"Xbox: {own} -windowed", items[1].Text, "a changed one stays as it is");
                RegistryManager.DisposeAll();
            }
        }

        private static readonly string[] OldLines = new string[]
        {
            "Wobbly Life.exe", "steam://rungameid/1211020",
        };

        [Test]
        public void PlayMenu_XboxApp_OldSavedLinesShownAsTheApp()
        {
            using (var f = new InPlaceFixture())
            {
                var inst  = f.Enable();
                var own   = inst.Game.DefaultCommandLines(null!,
                                                          new DirectoryInfo(inst.GameDir))
                                     .Single();
                var saved = OldLines.ToArray();

                var items = Items(inst, saved, new List<string>());

                Assert.AreEqual(3, items.Length, "both start the same game");
                var item = (ToolStripMenuItem)items[0];
                Assert.AreEqual("Xbox app", item.Text);
                Assert.IsTrue(item.Checked);
                Assert.AreEqual("", item.ToolTipText);
                Assert.AreEqual("", item.ShortcutKeyDisplayString);
                Assert.AreEqual(own, item.Tag, "what is started");
                CollectionAssert.AreEqual(OldLines, saved, "the saved lines stay");
                RegistryManager.DisposeAll();
            }
        }

        [Test]
        public void PlayTip_XboxApp_OldSavedLineSaysXbox()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Modded();

                foreach (var line in OldLines)
                {
                    Assert.AreEqual("Starts Wobbly Life with mods (Xbox)",
                                    ManageMods.PlayTip(inst, new string[] { line }), line);
                }
                RegistryManager.DisposeAll();
            }
        }

        [Test]
        public void PlayTip_XboxApp_NoMods_SaysNothing()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Modded();
                HashSet<string>? dirs = null;
                new ModuleInstaller(inst, f.Manager.Cache!, f.Config, f.User)
                    .UninstallList(new string[] { GamePassCatalog.TestMod, GamePassCatalog.Toolkit,
                                                  GamePassCatalog.Loader },
                                   ref dirs, f.Registry(inst), false);
                Assert.AreEqual(LoaderState.NoMods, LoaderSwitch.State(inst));

                Assert.AreEqual("", ManageMods.PlayTip(inst, OldLines));
                RegistryManager.DisposeAll();
            }
        }

        /// <summary>With no mods left there is nothing to remove first</summary>
        [Test]
        public void PlayMenu_XboxApp_NoMods_NoRemoveLine()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Modded();
                HashSet<string>? dirs = null;
                new ModuleInstaller(inst, f.Manager.Cache!, f.Config, f.User)
                    .UninstallList(new string[] { GamePassCatalog.TestMod, GamePassCatalog.Toolkit,
                                                  GamePassCatalog.Loader },
                                   ref dirs, f.Registry(inst), false);
                Assert.AreEqual(LoaderState.NoMods, LoaderSwitch.State(inst));

                var items = Items(inst, new string[] { "xbox" }, new List<string>());

                Assert.AreEqual(1, items.Length);
                RegistryManager.DisposeAll();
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
                             var table = (TableLayoutPanel)howTo.Parent!;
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
