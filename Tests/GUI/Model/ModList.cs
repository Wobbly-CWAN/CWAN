#if NETFRAMEWORK || WINDOWS

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using System.Globalization;
using System.Threading;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using Autofac;
using NUnit.Framework;
using CategoryAttribute = NUnit.Framework.CategoryAttribute;

using CKAN;
using CKAN.IO;
using CKAN.GUI;
using Tests.Core.Configuration;
using Tests.Core.Relationships;
using Tests.Data;

namespace Tests.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class ModListTests
    {
        public ModListTests()
        {
            graphics = Graphics.FromImage(EmbeddedImages.apply);
        }

        [Test]
        public void IsVisible_WithAllAndNoNameFilter_ReturnsTrueForCompatible()
        {
            var user = new NullUser();
            using (var repo     = new TemporaryRepository(TestData.FireSpitterModule().ToJson()))
            using (var tidy     = new DisposableKSP())
            using (var config   = new FakeConfiguration(tidy.KSP, tidy.KSP.Name))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                var registry = new Registry(repoData.Manager, repo.repo);
                var ckan_mod = registry.GetModuleByVersion("Firespitter", "6.3.5");
                Assert.IsNotNull(ckan_mod);

                var item = new ModList(Array.Empty<GUIMod>(), tidy.KSP,
                                       ModuleLabelList.GetDefaultLabels(), new ModuleTagList(),
                                       new GUIConfiguration(), graphics);
                Assert.That(item.IsVisible(
                    new GUIMod(ckan_mod!, repoData.Manager, registry,
                               tidy.KSP.StabilityToleranceConfig, tidy.KSP, cache,
                               null, false, false),
                    tidy.KSP, registry));
            }
        }

        [TestCase(true),
         TestCase(false)]
        public void IsVisible_WithHiddenTag_FalseIfHidden(bool hide)
        {
            // Arrange
            var user = new NullUser();
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repo     = new TemporaryRepository(
                                      RelationshipResolverTests.MergeWithDefaults(
                                          @"{
                                              ""identifier"": ""HiddenMod"",
                                              ""tags"":       [ ""library"" ]
                                          }")))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                var registry  = regMgr.registry;
                var guiConfig = new GUIConfiguration();
                var labels    = ModuleLabelList.GetDefaultLabels();
                var modules   = ModList.GetGUIMods(registry, repoData.Manager,
                                                   inst.KSP, labels, cache, guiConfig)
                                       .ToArray();
                var tags      = new ModuleTagList();
                if (hide)
                {
                    tags.HiddenTags.Add("library");
                }
                var modlist   = new ModList(modules, inst.KSP,
                                            labels, tags,
                                            guiConfig, graphics);

                // Act / Assert
                Assert.AreEqual(!hide, modlist.IsVisible(modules.First(), inst.KSP, registry));
            }
        }

        private static Array GetFilters()
            => Enum.GetValues(typeof(GUIModFilter));

        [TestCaseSource(nameof(GetFilters))]
        public void CountModsByFilter_EmptyModList_ReturnsZero(GUIModFilter filter)
        {
            using (var tidy = new DisposableKSP())
            using (var config = new FakeConfiguration(tidy.KSP, tidy.KSP.Name))
            {
                var item = new ModList(Array.Empty<GUIMod>(), tidy.KSP,
                                       ModuleLabelList.GetDefaultLabels(), new ModuleTagList(),
                                       new GUIConfiguration(), graphics);
                Assert.That(item.CountModsByFilter(tidy.KSP, filter), Is.EqualTo(0));
            }
        }

        [Test]
        [Category("Display")]
        public void Constructor_NumberOfRows_IsEqualToNumberOfMods()
        {
            var user = new NullUser();
            using (var repo = new TemporaryRepository(TestData.FireSpitterModule().ToJson(),
                                                      TestData.kOS_014()))
            using (var tidy     = new DisposableKSP())
            using (var config   = new FakeConfiguration(tidy.KSP, tidy.KSP.Name))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                var registry = new Registry(repoData.Manager, repo.repo);
                var main_mod_list = new ModList(
                    new List<GUIMod>
                    {
                        new GUIMod(TestData.FireSpitterModule(), repoData.Manager, registry,
                                   tidy.KSP.StabilityToleranceConfig, tidy.KSP, cache,
                                   null, false, false),
                        new GUIMod(TestData.kOS_014_module(), repoData.Manager, registry,
                                   tidy.KSP.StabilityToleranceConfig, tidy.KSP, cache,
                                   null, false, false)
                    },
                    tidy.KSP,
                    ModuleLabelList.GetDefaultLabels(), new ModuleTagList(),
                    new GUIConfiguration(), graphics);
                Assert.That(main_mod_list.full_list_of_mod_rows.Values, Has.Count.EqualTo(2));
            }
        }

        // CWAN fork: only the other edition's entry says its edition in the table
        [Test]
        [Category("Display")]
        public void MakeRow_OtherEdition_NameHasEdition()
        {
            EditionMods.With("WobblyLife-Mono", (registry, inst, repoData) =>
            {
                using (var config   = new FakeConfiguration(inst, inst.Name))
                using (var cacheDir = new TemporaryDirectory())
                using (var cache    = new NetModuleCache(cacheDir))
                {
                    var list = new ModList(
                        new string[] { "MapOverlay", "MapOverlay-IL2CPP" }
                            .Select(id => new GUIMod(EditionMods.Module(id), repoData, registry,
                                                     inst.StabilityToleranceConfig, inst, cache,
                                                     null, false, false))
                            .ToList(),
                        inst, ModuleLabelList.GetDefaultLabels(), new ModuleTagList(),
                        new GUIConfiguration(), graphics);
                    var names = list.full_list_of_mod_rows.Values
                                    .Select(row => row.Cells.Cast<DataGridViewCell>()
                                                            .Select(c => c.Value as string)
                                                            .First(v => v?.StartsWith("Map Overlay") ?? false))
                                    .ToArray();

                    CollectionAssert.AreEquivalent(
                        new string[] { "Map Overlay", "Map Overlay (PC Game Pass)" }, names);
                }
            });
        }

        [Test]
        public void SetSearches_WithSearches_ModFiltersUpdatedInvoked()
        {
            // Arrange
            using (var inst   = new DisposableKSP())
            using (var config = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            {
                var guiConfig = new GUIConfiguration();
                var modlist   = new ModList(Array.Empty<GUIMod>(), inst.KSP,
                                            ModuleLabelList.GetDefaultLabels(), new ModuleTagList(),
                                            guiConfig, graphics);
                bool called   = false;
                modlist.ModFiltersUpdated += () => { called = true; };
                var nonEmptySearches = new List<ModSearch>
                                       {
                                           ModSearch.Parse(ModuleLabelList.GetDefaultLabels(), inst.KSP,
                                                           "apollo")!
                                       };

                // Act
                modlist.SetSearches(new List<ModSearch>());

                // Assert
                Assert.IsFalse(called);
                Assert.IsNull(guiConfig.DefaultSearches);

                // Act
                modlist.SetSearches(nonEmptySearches);

                // Assert
                Assert.IsTrue(called);
                CollectionAssert.AreEquivalent(new string[] { "apollo" }, guiConfig.DefaultSearches);
            }
        }

        [TestCase(GUIModFilter.All,                      "Filter (All)"),
         TestCase(GUIModFilter.Cached,                   "Filter (Cached)"),
         TestCase(GUIModFilter.Compatible,               "Filter (Compatible)"),
         TestCase(GUIModFilter.CustomLabel,              "Label (TestLabel)"),
         TestCase(GUIModFilter.Incompatible,             "Filter (Incompatible)"),
         TestCase(GUIModFilter.Installed,                "Filter (Installed)"),
         TestCase(GUIModFilter.InstalledUpdateAvailable, "Filter (Upgradeable)"),
         TestCase(GUIModFilter.NewInRepository,          "Filter (New)"),
         TestCase(GUIModFilter.NotInstalled,             "Filter (Not installed)"),
         TestCase(GUIModFilter.Replaceable,              "Filter (Replaceable)"),
         TestCase(GUIModFilter.Tag,                      "Tag (Untagged)"),
         TestCase(GUIModFilter.Uncached,                 "Filter (Uncached)"),
        ]
        public void FilterToSavedSearch_WithEachFilter_NameCorrect(GUIModFilter filter, string name)
        {
            // Arrange
            using (var inst = new DisposableKSP())
            {
                // Act
                var search = ModList.FilterToSavedSearch(inst.KSP, filter, ModuleLabelList.GetDefaultLabels(), null,
                                                         new ModuleLabel("TestLabel"));

                // Assert
                Assert.AreEqual(name, string.Format(search.Name, "TestLabel"));
            }
        }

        [Test]
        public void ReapplyLabels_AddModToFavorites_Works()
        {
            // Ensure the default locale is used
            CultureInfo.DefaultThreadCurrentUICulture =
                Thread.CurrentThread.CurrentUICulture =
                    new CultureInfo("en-GB");

            // Arrange
            var user = new NullUser();
            var repo = new Repository("test", "https://github.com/");
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repoData = new TemporaryRepositoryData(
                                      user,
                                      new Dictionary<Repository, RepositoryData>
                                      {
                                          {
                                              repo,
                                              RepositoryData.FromJson(TestData.TestRepository(), null)!
                                          },
                                      }))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                var registry = regMgr.registry;
                var labels   = ModuleLabelList.GetDefaultLabels();
                var favLbl   = labels.Labels.First(l => l.Name == "Favourites");
                var mods     = ModList.GetGUIMods(registry, repoData.Manager,
                                                  inst.KSP, labels, cache, new GUIConfiguration())
                                      .ToArray();
                var modlist  = new ModList(mods, inst.KSP,
                                           labels, new ModuleTagList(),
                                           new GUIConfiguration(), graphics);
                var mod      = mods.First();

                // Act
                favLbl.Add(inst.KSP.Game, mod.Identifier);
                var row = modlist.ReapplyLabels(mod, false, inst.KSP, registry);

                // Assert
                Assert.AreEqual(favLbl.Color, row?.DefaultCellStyle.BackColor);
            }
        }

        [Test]
        public void ResetHasUpdate_NoUpgrades_False()
        {
            // Arrange
            var user = new NullUser();
            var repo = new Repository("test", "https://github.com/");
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repoData = new TemporaryRepositoryData(
                                      user,
                                      new Dictionary<Repository, RepositoryData>
                                      {
                                          {
                                              repo,
                                              RepositoryData.FromJson(TestData.TestRepository(), null)!
                                          },
                                      }))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                var registry = regMgr.registry;
                var labels   = ModuleLabelList.GetDefaultLabels();
                var mods     = ModList.GetGUIMods(registry, repoData.Manager,
                                                  inst.KSP, labels, cache, new GUIConfiguration())
                                      .ToArray();
                var modlist = new ModList(mods, inst.KSP,
                                          labels, new ModuleTagList(),
                                          new GUIConfiguration(), graphics);
                var grid = new DataGridView();
                grid.Columns.AddRange(StandardColumns);
                grid.Rows.AddRange(modlist.full_list_of_mod_rows.Values.ToArray());

                // Act
                var result = modlist.ResetHasUpdate(inst.KSP, registry, null, grid.Rows);

                // Assert
                Assert.IsFalse(result);
            }
        }

        // CWAN fork: a new mod that needs a newer version of an installed one can be ticked
        [TestCase("New",   false, false, false, new string[] { "Install New 1.0", "Update Kit 1.0 -> 2.0, needed for New 1.0" },
                  TestName = "ComputeUserChangeSet_InstallNeedsNewerKit_BringsItAlong"),
         TestCase("New",   true,  false, false, new string[] { "Install New 1.0" },
                  TestName = "ComputeUserChangeSet_InstallKitHeld_KitStays"),
         TestCase("New",   true,  true,  false, new string[] { "Install New 1.0", "Update Kit 1.0 -> 2.0, needed for New 1.0" },
                  TestName = "ComputeUserChangeSet_InstallKitHeldAndPlayerAgreed_BringsItAlong"),
         TestCase("Never", false, false, true,  new string[] { },
                  TestName = "ComputeUserChangeSet_NoKitIsNewEnough_StaysIncompatible"),
         TestCase("GP",    false, false, true,  new string[] { },
                  TestName = "ComputeUserChangeSet_GamePassEntry_StaysIncompatible")]
        public void ComputeUserChangeSet_InstallWithNeededUpdates_Works(string   ident,
                                                                        bool     held,
                                                                        bool     agreed,
                                                                        bool     incompatible,
                                                                        string[] expected)
        {
            // Arrange
            var user = new NullUser();
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repo     = new TemporaryRepository(
                                      RelationshipResolverTests.MergeWithDefaults(
                                          @"{ ""identifier"": ""Kit"", ""version"": ""1.0"" }",
                                          @"{ ""identifier"": ""Kit"", ""version"": ""2.0"" }",
                                          @"{ ""identifier"": ""New"", ""version"": ""1.0"",
                                              ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""2.0"" } ] }",
                                          @"{ ""identifier"": ""Never"", ""version"": ""1.0"",
                                              ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""3.0"" } ] }",
                                          @"{ ""identifier"": ""GP"", ""version"": ""1.0"",
                                              ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""2.0"" },
                                                             { ""name"": ""WobblyLife-IL2CPP"" } ] }")
                                      .ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                var guiConfig = new GUIConfiguration();
                var labels    = ModuleLabelList.GetDefaultLabels();
                var registry  = regMgr.registry;
                registry.RegisterModule(registry.AvailableByIdentifier("Kit").Last(),
                                        Array.Empty<string>(), inst.KSP, false);
                if (held)
                {
                    labels.LabelsFor(inst.KSP.Name).First(l => l.HoldVersion).Add(inst.KSP.Game, "Kit");
                }
                var modules = ModList.GetGUIMods(registry, repoData.Manager,
                                                 inst.KSP, labels, cache, guiConfig)
                                     .ToArray();
                var modlist = new ModList(modules, inst.KSP, labels, new ModuleTagList(),
                                          guiConfig, graphics);
                var grid    = new DataGridView();
                grid.Columns.AddRange(StandardColumns);
                grid.Rows.AddRange(modlist.full_list_of_mod_rows.Values.ToArray());

                // Act
                var gmod = modules.First(m => m.Identifier == ident);
                Assert.AreEqual(incompatible, gmod.IsIncompatible);
                Assert.AreEqual(held, gmod.HeldInstall);
                gmod.UpdateHeldToo = agreed;
                gmod.SelectedMod   = gmod.LatestCompatibleMod;
                var changeset = modlist.ComputeUserChangeSet(registry, inst.KSP,
                                                             grid.Columns[1], grid.Columns[2]);

                // Assert
                CollectionAssert.AreEquivalent(
                    expected,
                    changeset.Select(ch => ch is ModUpgrade upg
                                               ? $"Update {ch.Mod} -> {upg.targetMod.version}, needed for "
                                                 + string.Join(", ", ch.Reasons.OfType<SelectionReason.Depends>()
                                                                               .Select(r => r.Parent))
                                               : $"{ch.ChangeType} {ch.Mod}"));
            }
        }

        // CWAN fork (cwan.11): the TV PC. An old Kit is installed, the new mod gets ticked
        // and the Kit's update too. One round has to give both their newest version.
        [TestCase(true,  TestName = "ComputeUserChangeSet_ModThenKitUpdate_NewestInOneRound"),
         TestCase(false, TestName = "ComputeUserChangeSet_KitUpdateThenMod_NewestInOneRound")]
        public void ComputeUserChangeSet_ModAndKitUpdate_NewestInOneRound(bool modFirst)
        {
            WithKit(MultiVersions, (inst, registry, repoData, labels, cache) =>
            {
                var modlist = MakeModList(registry, repoData, inst, labels, cache, out var grid);
                var multi   = modlist.Modules.Single(m => m.Identifier == "Multi");
                var kit     = modlist.Modules.Single(m => m.Identifier == "Kit");
                void Tick(GUIMod gmod)
                {
                    gmod.SelectedMod = gmod.IsInstalled ? gmod.ChosenUpdate
                                                        : gmod.LatestCompatibleMod;
                    Compute(modlist, registry, inst, grid);
                }

                Tick(modFirst ? multi : kit);
                Tick(modFirst ? kit : multi);
                var changeset = Compute(modlist, registry, inst, grid);

                CollectionAssert.AreEquivalent(
                    new string[] { "Install Multi 2.0", "Update Kit 2.0" },
                    changeset.Select(Describe));
            });
        }

        private static readonly string[] MultiVersions = new string[]
        {
            @"{ ""identifier"": ""Multi"", ""version"": ""1.0"", ""depends"": [ { ""name"": ""Kit"" } ] }",
            @"{ ""identifier"": ""Multi"", ""version"": ""2.0"",
                ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""2.0"" } ] }",
        };

        private static string Describe(ModChange ch)
            => ch is ModUpgrade upg ? $"Update {ch.Mod.identifier} {upg.targetMod.version}"
                                    : $"{ch.ChangeType} {ch.Mod.identifier} {ch.Mod.version}";

        private ModList MakeModList(CKAN.Registry         registry,
                                    RepositoryDataManager repoData,
                                    CKAN.GameInstance     inst,
                                    ModuleLabelList       labels,
                                    NetModuleCache        cache,
                                    out DataGridView      grid)
        {
            var guiConfig = new GUIConfiguration();
            var modlist   = new ModList(ModList.GetGUIMods(registry, repoData, inst, labels, cache, guiConfig)
                                               .ToArray(),
                                        inst, labels, new ModuleTagList(), guiConfig, graphics);
            grid = new DataGridView();
            grid.Columns.AddRange(StandardColumns);
            grid.Rows.AddRange(modlist.full_list_of_mod_rows.Values.ToArray());
            return modlist;
        }

        private static HashSet<ModChange> Compute(ModList           modlist,
                                                  CKAN.Registry     registry,
                                                  CKAN.GameInstance inst,
                                                  DataGridView      grid)
            => modlist.ComputeUserChangeSet(registry, inst, grid.Columns[1], grid.Columns[2]);

        // CWAN fork: the newest version is offered, also if an older one needs no update
        [Test]
        public void GetGUIMods_OlderVersionFits_OffersNewest()
        {
            WithKit(MultiVersions, (inst, registry, repoData, labels, cache) =>
            {
                var multi = ModList.GetGUIMods(registry, repoData, inst, labels, cache, new GUIConfiguration())
                                   .Single(m => m.Identifier == "Multi");

                Assert.IsFalse(multi.IsIncompatible);
                Assert.AreEqual("2.0", multi.LatestCompatibleMod?.version.ToString());
                Assert.IsNull(multi.NotNewest);
                Assert.AreEqual("2.0", multi.LatestVersionText);
            });
        }

        // CWAN fork: a version from an earlier pick, the TV case's cause
        [Test]
        public void ComputeUserChangeSet_StaleOlderSelection_PickedAgain()
        {
            WithKit(MultiVersions, (inst, registry, repoData, labels, cache) =>
            {
                var modlist = MakeModList(registry, repoData, inst, labels, cache, out var grid);
                var multi   = modlist.Modules.Single(m => m.Identifier == "Multi");
                multi.SelectedMod  = Version(registry, "Multi", "1.0");
                multi.PickedByHand = false;

                CollectionAssert.AreEquivalent(
                    new string[] { "Install Multi 2.0", "Update Kit 2.0" },
                    Compute(modlist, registry, inst, grid).Select(Describe));
            });
        }

        [Test]
        public void ComputeUserChangeSet_PickedByHand_Stays()
        {
            WithKit(MultiVersions, (inst, registry, repoData, labels, cache) =>
            {
                var modlist = MakeModList(registry, repoData, inst, labels, cache, out var grid);
                var multi   = modlist.Modules.Single(m => m.Identifier == "Multi");
                var kit     = modlist.Modules.Single(m => m.Identifier == "Kit");
                multi.PickedByHand = true;
                multi.SelectedMod  = Version(registry, "Multi", "1.0");
                kit.SelectedMod    = kit.ChosenUpdate;

                var changeset = Compute(modlist, registry, inst, grid);

                CollectionAssert.AreEquivalent(
                    new string[] { "Install Multi 1.0", "Update Kit 2.0" },
                    changeset.Select(Describe));
                Assert.IsNull(changeset.Single(ch => ch.Mod.identifier == "Multi").Note);
                // Unticking makes it automatic again
                multi.SelectedMod = null;
                Assert.IsFalse(multi.PickedByHand);
            });
        }

        [Test]
        public void ComputeUserChangeSet_KitHeld_OlderWithNote()
        {
            WithKit(MultiVersions, (inst, registry, repoData, labels, cache) =>
            {
                labels.LabelsFor(inst.Name).First(l => l.HoldVersion).Add(inst.Game, "Kit");
                var modlist = MakeModList(registry, repoData, inst, labels, cache, out var grid);
                var multi   = modlist.Modules.Single(m => m.Identifier == "Multi");
                Assert.IsTrue(multi.HeldInstall);
                Assert.AreEqual("1.0", multi.LatestCompatibleMod?.version.ToString());
                StringAssert.Contains("(newest: 2.0)", multi.LatestVersionText);
                multi.SelectedMod = multi.InstallChoice;

                var changeset = Compute(modlist, registry, inst, grid);

                var change = changeset.Single();
                Assert.AreEqual("Install Multi 1.0", Describe(change));
                StringAssert.Contains("you chose to stay on 1.0", change.Note);
                StringAssert.Contains("you chose to stay on 1.0", change.Description);
            });
        }

        // The version of a new mod has to go with what the player does to the Kit
        [TestCase("1.5", false, "Multi 1.5", TestName = "ComputeUserChangeSet_KitPickedByHand_MultiFollows"),
         TestCase("2.0", true,  "Multi 2.0", TestName = "ComputeUserChangeSet_HeldKitUpdatedByHand_MultiFollows"),
         TestCase("2.0", false, "Old 1.0",   TestName = "ComputeUserChangeSet_KitUpdateRulesOutNewest_OlderFits")]
        public void ComputeUserChangeSet_KitChanged_NewModFollows(string kitVersion, bool held, string expected)
        {
            WithKit(MultiVersions.Concat(new string[]
            {
                @"{ ""identifier"": ""Kit"", ""version"": ""1.5"" }",
                @"{ ""identifier"": ""Multi"", ""version"": ""1.5"",
                    ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""1.5"" } ] }",
                @"{ ""identifier"": ""Old"", ""version"": ""1.0"" }",
                @"{ ""identifier"": ""Old"", ""version"": ""2.0"",
                    ""depends"": [ { ""name"": ""Kit"", ""max_version"": ""1.0"" } ] }",
            }).ToArray(), (inst, registry, repoData, labels, cache) =>
            {
                if (held)
                {
                    labels.LabelsFor(inst.Name).First(l => l.HoldVersion).Add(inst.Game, "Kit");
                }
                var modlist = MakeModList(registry, repoData, inst, labels, cache, out var grid);
                var gmod    = modlist.Modules.Single(m => m.Identifier == expected.Split(' ')[0]);
                gmod.SelectedMod = gmod.LatestCompatibleMod;
                modlist.Modules.Single(m => m.Identifier == "Kit")
                       .SelectedMod = Version(registry, "Kit", kitVersion);

                CollectionAssert.Contains(Compute(modlist, registry, inst, grid).Select(Describe),
                                          $"Install {expected}");
            });
        }

        [Test]
        public void ComputeFullChangeSet_Note_Survives()
        {
            WithKit(MultiVersions, (inst, registry, repoData, labels, cache) =>
            {
                var config = ServiceLocator.Container.Resolve<CKAN.Configuration.IConfiguration>();
                var change = new ModChange(Version(registry, "Multi", "1.0"),
                                           GUIModChangeType.Install, config)
                             {
                                 Note = "Something to say",
                             };

                var full = ModList.ComputeFullChangeSetFromUserChangeSet(
                               registry, new HashSet<ModChange>() { change }, config, inst)
                                  .Item1;

                Assert.AreEqual("Something to say",
                                full.Single(ch => ch.Mod.identifier == "Multi").Note);
            });
        }

        private static CkanModule Version(CKAN.Registry registry, string identifier, string version)
            => registry.AvailableByIdentifier(identifier)
                       .Single(m => m.version.ToString() == version);

        // CWAN fork: the hold label decides whether installing a new mod asks first
        [Test]
        public void ResetHasUpdate_HoldToggled_HeldInstallFollows()
        {
            WithKit(new string[]
            {
                @"{ ""identifier"": ""New"", ""version"": ""1.0"",
                    ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""2.0"" } ] }",
            }, (inst, registry, repoData, labels, cache) =>
            {
                var mods    = ModList.GetGUIMods(registry, repoData, inst, labels, cache, new GUIConfiguration())
                                     .ToArray();
                var modlist = new ModList(mods, inst, labels, new ModuleTagList(),
                                          new GUIConfiguration(), graphics);
                var grid    = new DataGridView();
                grid.Columns.AddRange(StandardColumns);
                grid.Rows.AddRange(modlist.full_list_of_mod_rows.Values.ToArray());
                var gmod    = mods.Single(m => m.Identifier == "New");
                var hold    = labels.LabelsFor(inst.Name).First(l => l.HoldVersion);
                Assert.IsFalse(gmod.HeldInstall);

                hold.Add(inst.Game, "Kit");
                modlist.ResetHasUpdate(inst, registry, null, grid.Rows);
                Assert.IsTrue(gmod.HeldInstall);
                Assert.IsFalse(gmod.IsIncompatible);

                hold.Remove(inst.Game, "Kit");
                modlist.ResetHasUpdate(inst, registry, null, grid.Rows);
                Assert.IsFalse(gmod.HeldInstall);
                Assert.IsFalse(gmod.IsIncompatible);
            });
        }

        /// <summary>Kit 1.0 installed, Kit 2.0 and the given mods in the repository</summary>
        private static void WithKit(string[] available,
                                    Action<CKAN.GameInstance, CKAN.Registry, RepositoryDataManager,
                                           ModuleLabelList, NetModuleCache> test)
        {
            var user = new NullUser();
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repo     = new TemporaryRepository(
                                      RelationshipResolverTests.MergeWithDefaults(
                                          available.Concat(new string[]
                                          {
                                              @"{ ""identifier"": ""Kit"", ""version"": ""1.0"" }",
                                              @"{ ""identifier"": ""Kit"", ""version"": ""2.0"" }",
                                          }).ToArray())
                                      .ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                var registry = regMgr.registry;
                registry.RegisterModule(registry.AvailableByIdentifier("Kit")
                                                .Single(m => m.version.ToString() == "1.0"),
                                        Array.Empty<string>(), inst.KSP, false);
                test(inst.KSP, registry, repoData.Manager, ModuleLabelList.GetDefaultLabels(), cache);
            }
        }

        // CWAN fork: ticking a mod's update brings along the updates that it needs
        [TestCase(new string[] { "Mod" },        false, false,
                  new string[] { "Mod 1.0 -> 2.0, chosen", "Kit 1.0 -> 2.0, needed for Mod 2.0" },
                  TestName = "ComputeUserChangeSet_UpdateNeedsNewerKit_BringsItAlong"),
         TestCase(new string[] { "Mod", "Kit" }, false, false,
                  new string[] { "Mod 1.0 -> 2.0, chosen", "Kit 1.0 -> 2.0, chosen" },
                  TestName = "ComputeUserChangeSet_UpdateAll_OneRound"),
         TestCase(new string[] { "Mod" },        true,  false,
                  new string[] { },
                  TestName = "ComputeUserChangeSet_KitHeld_KitStays"),
         TestCase(new string[] { "Mod" },        true,  true,
                  new string[] { "Mod 1.0 -> 2.0, chosen", "Kit 1.0 -> 2.0, needed for Mod 2.0" },
                  TestName = "ComputeUserChangeSet_KitHeldAndPlayerAgreed_BringsItAlong")]
        public void ComputeUserChangeSet_WithNeededUpdates_Works(string[] ticked,
                                                                 bool     held,
                                                                 bool     agreed,
                                                                 string[] expected)
        {
            // Arrange
            var user = new NullUser();
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repo     = new TemporaryRepository(
                                      RelationshipResolverTests.MergeWithDefaults(
                                          @"{ ""identifier"": ""Kit"", ""version"": ""1.0"" }",
                                          @"{ ""identifier"": ""Kit"", ""version"": ""2.0"" }",
                                          @"{ ""identifier"": ""Mod"", ""version"": ""1.0"",
                                              ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""1.0"" } ] }",
                                          @"{ ""identifier"": ""Mod"", ""version"": ""2.0"",
                                              ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""2.0"" } ] }")
                                      .ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                var guiConfig = new GUIConfiguration();
                var labels    = ModuleLabelList.GetDefaultLabels();
                var registry  = regMgr.registry;
                foreach (var module in repoData.Manager
                                               .GetAllAvailableModules(Enumerable.Repeat(repo.repo, 1))
                                               .Select(am => am.module_version.Values.First()))
                {
                    registry.RegisterModule(module, Array.Empty<string>(), inst.KSP, false);
                }
                if (held)
                {
                    labels.LabelsFor(inst.KSP.Name).First(l => l.HoldVersion).Add(inst.KSP.Game, "Kit");
                }
                var modules = ModList.GetGUIMods(registry, repoData.Manager,
                                                 inst.KSP, labels, cache, guiConfig)
                                     .ToArray();
                var modlist = new ModList(modules, inst.KSP, labels, new ModuleTagList(),
                                          guiConfig, graphics);
                var grid    = new DataGridView();
                grid.Columns.AddRange(StandardColumns);
                grid.Rows.AddRange(modlist.full_list_of_mod_rows.Values.ToArray());

                // Act
                foreach (var ident in ticked)
                {
                    var gmod = modules.First(m => m.Identifier == ident);
                    gmod.UpdateHeldToo = agreed;
                    gmod.SelectedMod   = gmod.ChosenUpdate;
                }
                var changeset = modlist.ComputeUserChangeSet(registry, inst.KSP,
                                                             grid.Columns[1], grid.Columns[2]);

                // Assert
                var mod = modules.First(m => m.Identifier == "Mod");
                Assert.AreEqual("2.0", mod.LatestVersion);
                Assert.AreEqual(!held, mod.HasUpdate);
                Assert.AreEqual(held ? "2.0" : null, mod.HeldUpdate?.version.ToString());
                CollectionAssert.AreEquivalent(
                    expected,
                    changeset.OfType<ModUpgrade>()
                             .Select(ch => $"{ch.Mod} -> {ch.targetMod.version}, "
                                           + (ch.IsUserRequested
                                                  ? "chosen"
                                                  : "needed for " + string.Join(", ", ch.Reasons
                                                                                        .OfType<SelectionReason.Depends>()
                                                                                        .Select(r => r.Parent)))));
                Assert.AreEqual(expected.Length, changeset.Count, "Nothing but updates");
            }
        }

        // CWAN fork: a needed mod that the player removes in the same change isn't brought along
        [Test]
        public void ComputeUserChangeSet_NeededModTickedForRemoval_NotBroughtAlong()
        {
            WithModAndKit(new string[] { }, (inst, registry, modlist, grid, modules) =>
            {
                var mod = modules.First(m => m.Identifier == "Mod");
                var kit = modules.First(m => m.Identifier == "Kit");
                mod.SelectedMod = mod.ChosenUpdate;
                kit.SelectedMod = null;

                var changeset = modlist.ComputeUserChangeSet(registry, inst,
                                                             grid.Columns[1], grid.Columns[2]);

                Assert.AreEqual(GUIModChangeType.Remove,
                                changeset.Single(ch => ch.Mod.identifier == "Kit").ChangeType);
                CollectionAssert.DoesNotContain(changeset.OfType<ModUpgrade>()
                                                         .Select(ch => ch.Mod.identifier),
                                                "Kit");
            });
        }

        // CWAN fork: files that really are missing are still called that
        [Test]
        public void ComputeUserChangeSet_FilesMissing_SaysReinstall()
        {
            WithModAndKit(new string[] { "Gone" }, (inst, registry, modlist, grid, modules) =>
            {
                var gone = modules.First(m => m.Identifier == "Gone");
                Assert.IsTrue(gone.HasUpdate);
                gone.SelectedMod = gone.ChosenUpdate;
                // What a tick in the Update column does when the version stays the same
                var upgradeCol = grid.Columns[1];
                upgradeCol.Visible = true;
                var row = modlist.full_list_of_mod_rows["Gone"];
                ((DataGridViewCheckBoxCell)row.Cells[upgradeCol.Index]).Value = true;

                var change = modlist.ComputeUserChangeSet(registry, inst, upgradeCol, grid.Columns[2])
                                    .Single();

                Assert.AreEqual("Gone", change.Mod.identifier);
                Assert.AreEqual(CKAN.GUI.Properties.Resources.MainChangesetReinstallMissing,
                                change.Description);
            });
        }

        /// <summary>
        /// Kit 1.0 and Mod 1.0 installed, Mod 2.0 needs Kit 2.0. Mods named in missing are
        /// installed too, with a file that isn't there.
        /// </summary>
        private void WithModAndKit(string[] missing,
                                   Action<CKAN.GameInstance, CKAN.Registry, ModList,
                                          DataGridView, GUIMod[]> test)
        {
            var user = new NullUser();
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repo     = new TemporaryRepository(
                                      RelationshipResolverTests.MergeWithDefaults(
                                          @"{ ""identifier"": ""Kit"", ""version"": ""1.0"" }",
                                          @"{ ""identifier"": ""Kit"", ""version"": ""2.0"" }",
                                          @"{ ""identifier"": ""Gone"", ""version"": ""1.0"" }",
                                          @"{ ""identifier"": ""Mod"", ""version"": ""1.0"",
                                              ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""1.0"" } ] }",
                                          @"{ ""identifier"": ""Mod"", ""version"": ""2.0"",
                                              ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""2.0"" } ] }")
                                      .ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                var guiConfig = new GUIConfiguration();
                var labels    = ModuleLabelList.GetDefaultLabels();
                var registry  = regMgr.registry;
                var available = repoData.Manager
                                        .GetAllAvailableModules(Enumerable.Repeat(repo.repo, 1))
                                        .Select(am => am.module_version.Values.First())
                                        .ToArray();
                foreach (var module in available.Where(m => m.identifier != "Gone"))
                {
                    registry.RegisterModule(module, Array.Empty<string>(), inst.KSP, false);
                }
                foreach (var ident in missing)
                {
                    var file = inst.KSP.ToAbsoluteGameDir("GameData/missing.txt");
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    File.WriteAllText(file, ident);
                    registry.RegisterModule(available.First(m => m.identifier == ident),
                                            new string[] { file }, inst.KSP, false);
                    File.Delete(file);
                }
                var modules = ModList.GetGUIMods(registry, repoData.Manager,
                                                 inst.KSP, labels, cache, guiConfig)
                                     .ToArray();
                var modlist = new ModList(modules, inst.KSP, labels, new ModuleTagList(),
                                          guiConfig, graphics);
                var grid    = new DataGridView();
                grid.Columns.AddRange(StandardColumns);
                grid.Rows.AddRange(modlist.full_list_of_mod_rows.Values.ToArray());

                test(inst.KSP, registry, modlist, grid, modules);
            }
        }

        [Test]
        public void ResetHasUpdateAndComputeUserChangeset_WithUpgrades_True()
        {
            // Arrange
            var user = new NullUser();
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repo     = new TemporaryRepository(
                                      RelationshipResolverTests.MergeWithDefaults(
                                          @"{
                                              ""identifier"": ""AnchorMod"",
                                              ""depends"": [
                                                  { ""name"": ""AnchoredMod"", ""version"": ""1.0"" },
                                                  { ""name"": ""FreeMod"" },
                                                  { ""name"": ""ConflictMod"" }
                                              ]
                                          }",
                                          @"{ ""identifier"": ""AnchoredMod"", ""version"": ""1.0"" }",
                                          @"{ ""identifier"": ""AnchoredMod"", ""version"": ""2.0"" }",
                                          @"{ ""identifier"": ""FreeMod"",     ""version"": ""1.0"" }",
                                          @"{ ""identifier"": ""FreeMod"",     ""version"": ""2.0"" }",
                                          @"{ ""identifier"": ""ConflictMod"", ""version"": ""1.0"" }",
                                          @"{
                                              ""identifier"": ""ConflictMod"",
                                              ""version"":    ""2.0"",
                                              ""conflicts"": [ { ""name"": ""AnchorMod"" } ]
                                          }").ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                var guiConfig = new GUIConfiguration();
                var labels    = ModuleLabelList.GetDefaultLabels();
                var tags      = new ModuleTagList();
                var registry  = regMgr.registry;
                foreach (var module in repoData.Manager
                                               .GetAllAvailableModules(Enumerable.Repeat(repo.repo, 1))
                                               .Select(am => am.module_version.Values.First()))
                {
                    registry.RegisterModule(module, Array.Empty<string>(), inst.KSP, false);
                }

                var modules   = ModList.GetGUIMods(registry, repoData.Manager,
                                                   inst.KSP, labels, cache, guiConfig)
                                       .ToArray();
                var modlist   = new ModList(modules, inst.KSP,
                                            labels, tags,
                                            guiConfig, graphics);
                var grid      = new DataGridView();
                grid.Columns.AddRange(StandardColumns);
                grid.Rows.AddRange(modlist.full_list_of_mod_rows.Values.ToArray());
                var instCol    = grid.Columns[0];
                var upgradeCol = grid.Columns[1];
                var replaceCol = grid.Columns[2];

                // Act
                var result = modlist.ResetHasUpdate(inst.KSP, registry, null, grid.Rows);

                // Assert
                Assert.IsTrue(result);
                CollectionAssert.AreEquivalent(new string[] { "FreeMod" },
                                               modules.Where(gm => gm.HasUpdate)
                                                      .Select(gm => gm.Identifier));

                // Act
                modlist.full_list_of_mod_rows["FreeMod"].Cells[upgradeCol.Index].Value = true;
                var gmod = modules.First(m => m.Identifier == "FreeMod");
                gmod.SelectedMod = gmod.LatestCompatibleMod;
                var changeset = modlist.ComputeUserChangeSet(registry, inst.KSP, upgradeCol, replaceCol);

                // Assert
                CollectionAssert.AreEqual(new string[] { "FreeMod" },
                                          changeset.Select(ch => ch.Mod.identifier));
            }
        }

        [Test]
        public void GetGUIMods_WithLiveRegistry_Works()
        {
            // Arrange
            var user = new NullUser();
            var repo = new Repository("test", "https://github.com/");
            using (var repoData = new TemporaryRepositoryData(
                                      user,
                                      new Dictionary<Repository, RepositoryData>
                                      {
                                          {
                                              repo,
                                              RepositoryData.FromJson(TestData.TestRepository(), null)!
                                          },
                                      }))
            using (var instance = new DisposableKSP())
            using (var regMgr   = RegistryManager.Instance(instance.KSP, repoData.Manager,
                                                           new Repository[] { repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                var registry = regMgr.registry;

                // Act
                var mods = ModList.GetGUIMods(registry, repoData.Manager,
                                              instance.KSP, ModuleLabelList.GetDefaultLabels(),
                                              cache, new GUIConfiguration());

                // Assert
                CollectionAssert.AreEquivalent(new string[]
                                               {
                                                   "AdjustableLandingGear",
                                                   "AdvancedFlyByWire",
                                                   "AdvancedFlyByWire-Linux",
                                                   "AerojetKerbodyne",
                                                   "AGExt",
                                                   "AJE",
                                                   "AlternateResourcePanel",
                                                   "AMEG",
                                                   "AntennaRange",
                                                   "AutoAsparagus",
                                                   "B9",
                                                   "BackgroundProcessing",
                                                   "BahamutoDynamicsPartsPack",
                                                   "BargainRocketParts",
                                                   "BDAnimationModules",
                                                   "BDArmory",
                                                   "BiggerLaunchpads",
                                                   "CameraTools",
                                                   "Chatterer",
                                                   "CIT-Util",
                                                   "CoherentContracts",
                                                   "CommunityResourcePack",
                                                   "CommunityTechTree",
                                                   "ConnectedLivingSpace",
                                                   "CrewFiles",
                                                   "CrossFeedEnabler",
                                                   "CustomAsteroids",
                                                   "CustomAsteroids-Pops-Stock-Inner",
                                                   "CustomAsteroids-Pops-Stock-Outer",
                                                   "CustomBiomes",
                                                   "CustomBiomes-Data-RSS",
                                                   "CustomBiomes-Data-Stock",
                                                   "DDSLoader",
                                                   "DeadlyReentry",
                                                   "DevHelper",
                                                   "DistantObject",
                                                   "DistantObject-default",
                                                   "DMagicOrbitalScience",
                                                   "DockingPortAlignmentIndicator",
                                                   "DogeCoinFlag",
                                                   "EditorExtensions",
                                                   "EngineIgnitor-Unofficial-Repack",
                                                   "ExtraPlanetaryLaunchpads",
                                                   "ExtraPlanetaryLaunchpads-KarboniteAdaptation",
                                                   "ExtraPlanetaryLaunchpads-KarboniteAdaptationAltWorkshop",
                                                   "FASA",
                                                   "FerramAerospaceResearch",
                                                   "FinalFrontier",
                                                   "FinePrint",
                                                   "FinePrint-Config-Stock",
                                                   "Firespitter",
                                                   "FirespitterCore",
                                                   "FMRS",
                                                   "FShangarExtender",
                                                   "HangarExtender",
                                                   "HaystackContinued",
                                                   "HooliganLabsAirships",
                                                   "HotRockets",
                                                   "HyperEdit",
                                                   "ImpossibleInnovations",
                                                   "InfernalRobotics",
                                                   "Karbonite",
                                                   "KarbonitePlus",
                                                   "KAS",
                                                   "KDEX",
                                                   "KerbalAlarmClock",
                                                   "KerbalConstructionTime",
                                                   "KerbalFlightData",
                                                   "KerbalFlightIndicators",
                                                   "KerbalJointReinforcement",
                                                   "KerbalKonstructs",
                                                   "KerbalStats",
                                                   "KerbinSide",
                                                   "Kethane",
                                                   "KineTechAnimation",
                                                   "KlockheedMartian-Gimbal",
                                                   "kOS",
                                                   "KronalVesselViewer",
                                                   "KWRocketry",
                                                   "LandingHeight",
                                                   "LargeStructuralComponents",
                                                   "LazTekSpaceXExploration",
                                                   "LazTekSpaceXExploration-HD",
                                                   "LazTekSpaceXExploration-LD",
                                                   "LazTekSpaceXHistoric",
                                                   "LazTekSpaceXHistoric-HD",
                                                   "LazTekSpaceXHistoric-LD",
                                                   "LazTekSpaceXLaunch",
                                                   "LazTekSpaceXLaunch-HD",
                                                   "LazTekSpaceXLaunch-LD",
                                                   "MechJeb2",
                                                   "ModernChineseFlagPack",
                                                   "ModuleFixer",
                                                   "ModuleManager",
                                                   "ModuleRCSFX",
                                                   "NavballDockingIndicator",
                                                   "NavBallTextureExport",
                                                   "NavHud",
                                                   "NBody",
                                                   "NEAR",
                                                   "NearFutureConstruction",
                                                   "NearFutureElectrical",
                                                   "NearFutureExampleCraft",
                                                   "NearFutureProps",
                                                   "NearFuturePropulsion",
                                                   "NearFutureSolar",
                                                   "NearFutureSpacecraft",
                                                   "NebulaEVAHandrails",
                                                   "notes",
                                                   "NovaPunch",
                                                   "ORSX",
                                                   "PartCatalog",
                                                   "PlanetShine",
                                                   "PorkjetHabitats",
                                                   "PreciseNode",
                                                   "ProceduralDynamics",
                                                   "ProceduralFairings",
                                                   "ProceduralParts",
                                                   "QuickRevert",
                                                   "RandSCapsuledyne",
                                                   "RasterPropMonitor",
                                                   "RasterPropMonitor-Core",
                                                   "RCSLandAid",
                                                   "RealChute",
                                                   "RealFuels",
                                                   "RealismOverhaul",
                                                   "RealRoster",
                                                   "RealSolarSystem",
                                                   "RemoteTech",
                                                   "RemoteTech-Config-RSS",
                                                   "ResGen",
                                                   "ResourceOverview",
                                                   "RetroFuture",
                                                   "RFStockalike",
                                                   "RLA-Stockalike",
                                                   "RocketdyneF-1",
                                                   "RoversNOthers-Set1",
                                                   "RoversNOthers-Set2",
                                                   "RoversNOthers-Set3",
                                                   "RSSTextures2048",
                                                   "RSSTextures4096",
                                                   "RSSTextures8192",
                                                   "SCANsat",
                                                   "SelectRoot",
                                                   "Service-Compartments-6S",
                                                   "ShipManifest",
                                                   "SRL",
                                                   "StageRecovery",
                                                   "StationPartsExpansion",
                                                   "SXT",
                                                   "TacFuelBalancer",
                                                   "TACLS",
                                                   "TACLS-Config-RealismOverhaul",
                                                   "TACLS-Config-Stock",
                                                   "Tantares",
                                                   "TechManager",
                                                   "TextureReplacer",
                                                   "TimeControl",
                                                   "Toolbar",
                                                   "Trajectories",
                                                   "TweakableEverything",
                                                   "TweakScale",
                                                   "TWR1",
                                                   "UKS",
                                                   "UniversalStorage",
                                                   "UniversalStorage-ECLSS",
                                                   "UniversalStorage-IFI",
                                                   "UniversalStorage-KAS",
                                                   "UniversalStorage-SNACKS",
                                                   "UniversalStorage-TAC",
                                                   "USI-ART",
                                                   "USI-EXP",
                                                   "USI-FTT",
                                                   "USI-SRV",
                                                   "USITools",
                                                   "VerticalPropulsionEmporium",
                                                   "VesselView",
                                                   "VesselView-UI-RasterPropMonitor",
                                                   "VesselView-UI-Toolbar",
                                                   "VirginKalactic-NodeToggle",
                                               },
                                               mods.Select(m => m.Identifier).Order());
            }
        }

        [Test]
        public void ComputeUserChangeSet_FiveModsSelected_Works()
        {
            // Arrange
            var user = new NullUser();
            var repo = new Repository("test", "https://github.com/");
            using (var instance = new DisposableKSP())
            using (var config   = new FakeConfiguration(instance.KSP, instance.KSP.Name))
            using (var repoData = new TemporaryRepositoryData(
                                      user,
                                      new Dictionary<Repository, RepositoryData>
                                      {
                                          {
                                              repo,
                                              RepositoryData.FromJson(TestData.TestRepository(), null)!
                                          },
                                      }))
            using (var regMgr   = RegistryManager.Instance(instance.KSP, repoData.Manager,
                                                           new Repository[] { repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                var registry = regMgr.registry;
                var mods     = ModList.GetGUIMods(registry, repoData.Manager,
                                                  instance.KSP, ModuleLabelList.GetDefaultLabels(),
                                                  cache, new GUIConfiguration())
                                      .ToArray();
                var modlist  = new ModList(mods, instance.KSP,
                                           ModuleLabelList.GetDefaultLabels(), new ModuleTagList(),
                                           new GUIConfiguration(), graphics);

                // Act
                foreach (var mod in mods.OrderBy(m => m.Identifier).Take(5))
                {
                    mod.SelectedMod = mod.LatestCompatibleMod;
                }
                var changeset = modlist.ComputeUserChangeSet(registry, instance.KSP, null, null);

                // Assert
                CollectionAssert.AreEquivalent(new string[]
                                               {
                                                   "AdjustableLandingGear",
                                                   "AdvancedFlyByWire",
                                                   "AdvancedFlyByWire-Linux",
                                                   "AerojetKerbodyne",
                                                   "AGExt",
                                               },
                                               changeset.Select(ch => ch.Mod.identifier));
            }
        }

        [Test]
        public void ComputeUserChangeSet_WithEmptyList_HasEmptyChangeSet()
        {
            var user = new NullUser();
            using (var repoData = new TemporaryRepositoryData(user))
            using (var tidy = new DisposableKSP())
            using (var config = new FakeConfiguration(tidy.KSP, tidy.KSP.Name))
            {
                var item = new ModList(Array.Empty<GUIMod>(), tidy.KSP,
                                       ModuleLabelList.GetDefaultLabels(), new ModuleTagList(),
                                       new GUIConfiguration(), graphics);
                Assert.That(item.ComputeUserChangeSet(Registry.Empty(repoData.Manager), tidy.KSP, null, null), Is.Empty);
            }
        }

        [Test]
        public void ComputeFullChangeSetFromUserChangeSet_B9_GetsAllDependencies()
        {
            // Arrange
            var user      = new NullUser();
            var repo      = new Repository("test", "https://github.com/");
            var guiConfig = new GUIConfiguration();
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repoData = new TemporaryRepositoryData(
                                      user,
                                      new Dictionary<Repository, RepositoryData>
                                      {
                                          {
                                              repo,
                                              RepositoryData.FromJson(TestData.TestRepository(), null)!
                                          },
                                      }))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                var registry  = regMgr.registry;
                var labels    = ModuleLabelList.GetDefaultLabels();
                var mods      = ModList.GetGUIMods(registry, repoData.Manager, inst.KSP, labels, cache, guiConfig)
                                       .ToArray();
                var modlist   = new ModList(mods, inst.KSP,
                                            labels, new ModuleTagList(),
                                            guiConfig, graphics);

                // Act
                var b9         = mods.First(m => m.Identifier == "B9");
                b9.SelectedMod = b9.LatestCompatibleMod;
                var changes    = modlist.ComputeUserChangeSet(registry, inst.KSP, null, null);
                var full       = ModList.ComputeFullChangeSetFromUserChangeSet(registry, changes,
                                                                               config, inst.KSP);

                // Assert
                CollectionAssert.AreEquivalent(new string[]
                                               {
                                                   "B9",
                                                   "CrossFeedEnabler",
                                                   "FirespitterCore",
                                                   "KineTechAnimation",
                                                   "KlockheedMartian-Gimbal",
                                                   "ModuleManager",
                                                   "RasterPropMonitor-Core",
                                                   "ResGen",
                                                   "VirginKalactic-NodeToggle",
                                               },
                                               full.Item1.Select(ch => ch.Mod.identifier).Order());
            }
        }

        // CWAN fork: the list of changes shows which edition comes along with a pack
        [TestCase(false), TestCase(true)]
        public void ComputeFullChangeSetFromUserChangeSet_EditionPair_BringsTheOwnEdition(bool gamePass)
        {
            var user = new NullUser();
            using (var gameDir  = new TemporaryDirectory())
            using (var repo     = new TemporaryRepository(EditionCatalog.Mods.Append(
                                      EditionCatalog.Mod("Pack", "1.0",
                                                         EditionCatalog.Pair(EditionCatalog.Script)))
                                  .ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                EditionCatalog.MakeInstall(gameDir, gamePass);
                var inst = new CKAN.GameInstance(new CKAN.Games.WobblyLife.WobblyLife(), gameDir, "editions");
                try
                {
                    using (var config = new FakeConfiguration(inst, inst.Name))
                    using (var regMgr = RegistryManager.Instance(inst, repoData.Manager,
                                                                 new Repository[] { repo.repo }))
                    {
                        regMgr.ScanDlc();
                        var guiConfig = new GUIConfiguration();
                        var labels    = ModuleLabelList.GetDefaultLabels();
                        var registry  = regMgr.registry;
                        var mods      = ModList.GetGUIMods(registry, repoData.Manager, inst,
                                                           labels, cache, guiConfig)
                                               .ToArray();
                        var modlist   = new ModList(mods, inst, labels, new ModuleTagList(),
                                                    guiConfig, graphics);

                        var pack = mods.First(m => m.Identifier == "Pack");
                        pack.SelectedMod = pack.LatestCompatibleMod;
                        var changes = modlist.ComputeUserChangeSet(registry, inst, null, null);
                        var full    = ModList.ComputeFullChangeSetFromUserChangeSet(registry, changes,
                                                                                    config, inst);

                        CollectionAssert.AreEquivalent(
                            new string[] { "Pack", "BepInEx", "ModdingToolkit", "WobblyScript" }
                                .Select(m => m == "Pack" ? m : EditionCatalog.For(gamePass, m)),
                            full.Item1.Select(ch => ch.Mod.identifier));
                        CollectionAssert.IsEmpty(full.Item2);
                    }
                }
                finally
                {
                    RegistryManager.DisposeInstance(inst);
                }
            }
        }

        // CWAN fork: a modpack that asks for the version an installed mod is updated to for it
        [Test]
        public void ComputeFullChangeSetFromUserChangeSet_InstallAndUpdateSameMod_UpdatedOnce()
        {
            // Arrange
            static string Mod(string version)
                => $@"{{ ""spec_version"": 1, ""identifier"": ""Kit"", ""version"": ""{version}"",
                         ""download"": ""https://github.com/"" }}";
            var user = new NullUser();
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repo     = new TemporaryRepository(Mod("1.0"), Mod("2.0")))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            {
                var registry = regMgr.registry;
                var old      = CkanModule.FromJson(Mod("1.0"));
                var updated  = CkanModule.FromJson(Mod("2.0"));
                registry.RegisterModule(old, new List<string>(), inst.KSP, false);

                // Act
                var full = ModList.ComputeFullChangeSetFromUserChangeSet(
                               registry,
                               new HashSet<ModChange>
                               {
                                   new ModChange(updated, GUIModChangeType.Install, config),
                                   new ModUpgrade(old, updated, config),
                               },
                               config, inst.KSP);

                // Assert
                Assert.AreEqual(GUIModChangeType.Update, full.Item1.Single().ChangeType);
            }
        }

        [Test]
        public void ComputeFullChangeSetFromUserChangeSet_WithAutoRemovable_Removes()
        {
            // Arrange
            var installed = new string[]
            {
                @"{
                    ""identifier"": ""Mod1""
                }",
                @"{
                    ""identifier"": ""Mod2"",
                    ""depends"":    [ { ""name"": ""Mod1"" } ]
                }",
                @"{
                    ""identifier"": ""Mod3"",
                    ""depends"":    [ { ""name"": ""Mod2"" } ]
                }",
            };
            var user      = new NullUser();
            var repo      = new Repository("test", "https://github.com/");
            var guiConfig = new GUIConfiguration();
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repoData = new TemporaryRepositoryData(user))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                var registry = new CKAN.Registry(repoData.Manager, repo);
                foreach (var m in installed.Select(RelationshipResolverTests.MergeWithDefaults)
                                           .Select(CkanModule.FromJson))
                {
                    registry.RegisterModule(m, Array.Empty<string>(), inst.KSP, true);
                }
                var labels  = ModuleLabelList.GetDefaultLabels();
                var mods    = ModList.GetGUIMods(registry, repoData.Manager, inst.KSP, labels, cache, guiConfig)
                                     .ToArray();
                var modlist = new ModList(mods, inst.KSP,
                                          labels, new ModuleTagList(),
                                          guiConfig, graphics);

                // Act
                var changes = modlist.ComputeUserChangeSet(registry, inst.KSP, null, null);
                var full    = ModList.ComputeFullChangeSetFromUserChangeSet(registry, changes,
                                                                            config, inst.KSP);

                // Assert
                CollectionAssert.AreEquivalent(new string[]
                                               {
                                                   "Mod1",
                                                   "Mod2",
                                                   "Mod3",
                                               },
                                               full.Item1.Where(ch => ch.ChangeType == GUIModChangeType.Remove)
                                                         .Select(ch => ch.Mod.identifier)
                                                         .Order());
            }
        }

        // CWAN fork: the old version of a mod that is updated too doesn't count as a conflict

        private static readonly string[] MapAndBuild = new string[]
        {
            @"{ ""identifier"": ""Map"",   ""version"": ""1.0"" }",
            @"{ ""identifier"": ""Map"",   ""version"": ""2.0"",
                ""conflicts"": [ { ""name"": ""Build"", ""max_version"": ""1.0"" } ] }",
            @"{ ""identifier"": ""Build"", ""version"": ""1.0"" }",
            @"{ ""identifier"": ""Build"", ""version"": ""2.0"",
                ""depends"": [ { ""name"": ""Map"", ""min_version"": ""2.0"" } ] }",
        };

        [TestCase("Map",          TestName = "FullChangeSet_TickModThatConflictsWithOldVersion_BothUpdated"),
         TestCase("Build",        TestName = "FullChangeSet_TickModWhoseOldVersionConflicts_BothUpdated"),
         TestCase("Map", "Build", TestName = "FullChangeSet_UpdateAllWithOldConflict_BothUpdated")]
        public void FullChangeSet_OldVersionConflicts_BothUpdated(params string[] ticked)
        {
            WithKit(MapAndBuild, (inst, registry, repoData, labels, cache) =>
            {
                Register(registry, inst, "Map", "Build");
                var modlist = MakeModList(registry, repoData, inst, labels, cache, out var grid);
                foreach (var ident in ticked)
                {
                    var gmod = modlist.Modules.Single(m => m.Identifier == ident);
                    gmod.SelectedMod = gmod.ChosenUpdate;
                }

                var (changes, conflicts) = Full(registry, inst, Compute(modlist, registry, inst, grid));

                CollectionAssert.AreEqual(new string[] { "Update Build 2.0", "Update Map 2.0" }, changes);
                Assert.IsEmpty(conflicts);
            });
        }

        // The changes are given as "mod version". Map, Build, Kit and User are installed as 1.0.
        [TestCase(new string[] { "Map 2.0", "Build 2.0" },
                  new string[] { },
                  TestName = "FullChangeSet_BothUpdated_NoConflictAndDependentStays"),
         TestCase(new string[] { "Kit 2.0", "Build 2.0" },
                  new string[] { },
                  TestName = "FullChangeSet_OldVersionDeclaresTheConflict_NoConflict"),
         TestCase(new string[] { "New 1.0", "Build 2.0" },
                  new string[] { },
                  TestName = "FullChangeSet_NewModConflictsWithOldVersion_NoConflict"),
         TestCase(new string[] { "Map 2.0" },
                  new string[] { "Build 1.0 conflicts with Map 2.0" },
                  TestName = "FullChangeSet_OldVersionStays_StillAConflict"),
         TestCase(new string[] { "New 1.0" },
                  new string[] { "Build 1.0 conflicts with New 1.0" },
                  TestName = "FullChangeSet_NewModAndOldVersionStays_StillAConflict"),
         TestCase(new string[] { "Map 2.0", "Build 3.0" },
                  new string[] { "Build 3.0 conflicts with Map 2.0" },
                  TestName = "FullChangeSet_NewVersionsConflict_StillAConflict")]
        public void FullChangeSet_ConflictWithOldVersion_OnlyIfItStays(string[] changing,
                                                                       string[] expected)
        {
            WithKit(new string[]
            {
                @"{ ""identifier"": ""Map"",   ""version"": ""1.0"" }",
                @"{ ""identifier"": ""Map"",   ""version"": ""2.0"",
                    ""conflicts"": [ { ""name"": ""Build"", ""version"": ""1.0"" },
                                     { ""name"": ""Build"", ""version"": ""3.0"" } ] }",
                @"{ ""identifier"": ""Build"", ""version"": ""1.0"",
                    ""conflicts"": [ { ""name"": ""Kit"", ""min_version"": ""2.0"" } ] }",
                @"{ ""identifier"": ""Build"", ""version"": ""2.0"" }",
                @"{ ""identifier"": ""Build"", ""version"": ""3.0"" }",
                @"{ ""identifier"": ""User"",  ""version"": ""1.0"",
                    ""depends"": [ { ""name"": ""Build"" } ] }",
                @"{ ""identifier"": ""New"",   ""version"": ""1.0"",
                    ""conflicts"": [ { ""name"": ""Build"", ""max_version"": ""1.0"" } ] }",
            }, (inst, registry, repoData, labels, cache) =>
            {
                Register(registry, inst, "Map", "Build", "User");
                var config = ServiceLocator.Container.Resolve<CKAN.Configuration.IConfiguration>();
                var user   = changing.Select(ch => ch.Split(' '))
                                     .Select(ch => Version(registry, ch[0], ch[1]))
                                     .Select(m => registry.InstalledModule(m.identifier)?.Module is CkanModule old
                                                      ? new ModUpgrade(old, m, config)
                                                      : new ModChange(m, GUIModChangeType.Install, config))
                                     .ToHashSet();

                var (changes, conflicts) = Full(registry, inst, user);

                CollectionAssert.AreEquivalent(changing, changes.Select(ch => ch.Substring(ch.IndexOf(' ') + 1)));
                // Some conflicts are listed in both directions
                CollectionAssert.IsSubsetOf(expected, conflicts);
                Assert.AreEqual(expected.Length > 0, conflicts.Length > 0);
            });
        }

        private static void Register(CKAN.Registry registry, CKAN.GameInstance inst,
                                     params string[] identifiers)
        {
            foreach (var ident in identifiers)
            {
                registry.RegisterModule(Version(registry, ident, "1.0"),
                                        Array.Empty<string>(), inst, false);
            }
        }

        private static (string[] changes, string[] conflicts) Full(CKAN.Registry      registry,
                                                                   CKAN.GameInstance  inst,
                                                                   HashSet<ModChange> user)
        {
            var full = ModList.ComputeFullChangeSetFromUserChangeSet(
                           registry, user,
                           ServiceLocator.Container.Resolve<CKAN.Configuration.IConfiguration>(), inst);
            // The rows are colored by one and Apply goes by it, the status bar shows the other
            Assert.AreEqual(full.Item2.Count > 0, full.Item3.Count > 0);
            return (full.Item1.Select(ch => $"{ch.ChangeType} {((ch as ModUpgrade)?.targetMod ?? ch.Mod)}")
                              .ToArray(),
                    full.Item3.ToArray());
        }

        /// <summary>
        /// Sort the GUI table by Max KSP Version
        /// and then perform a repo operation.
        /// Attempts to reproduce:
        /// https://github.com/KSP-CKAN/CKAN/issues/1803
        /// https://github.com/KSP-CKAN/CKAN/issues/1875
        /// https://github.com/KSP-CKAN/CKAN/pull/1866
        /// https://github.com/KSP-CKAN/CKAN/pull/1882
        /// </summary>
        [Test]
        [Category("Display")]
        public void InstallAndSortByCompat_WithAnyCompat_NoCrash()
        {
            /*
            // An exception would be thrown at the bottom of this.
            var main = new Main(null, new GUIUser(), false);
            main.Manager = _manager;
            // First sort by name
            main.configuration.SortByColumnIndex = 2;
            // Now sort by version
            main.configuration.SortByColumnIndex = 6;
            main.MarkModForInstall("kOS");

            // Make sure we have one requested change
            var changeList = main.mainModList.ComputeUserChangeSet()
                .Select((change) => change.Mod.ToCkanModule()).ToList();

            // Do the install
            new ModuleInstaller(_instance.KSP, main.currentUser).InstallList(
                changeList,
                new RelationshipResolverOptions(),
                new NetAsyncModulesDownloader(main.currentUser)
            );
            */

            // Arrange
            var user = new NullUser();
            using (var repo = new TemporaryRepository(TestData.DogeCoinFlag_101(),
                                                      // This module is not for "any" version,
                                                      // to provide another to sort against
                                                      TestData.kOS_014()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var instance = new DisposableKSP())
            using (var config   = new FakeConfiguration(instance.KSP, instance.KSP.Name))
            using (var manager  = new GameInstanceManager(user, config))
            using (var regMgr   = RegistryManager.Instance(instance.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                manager.SetCurrentInstance(instance.KSP);
                var registry = regMgr.registry;
                // A module with a ksp_version of "any" to repro our issue
                var anyVersionModule = registry.GetModuleByVersion("DogeCoinFlag", "1.01")!;
                Assert.IsNotNull(anyVersionModule, "DogeCoinFlag 1.01 should exist");
                var listGui = new DataGridView();
                var installer = new ModuleInstaller(instance.KSP, manager.Cache!, config, manager.User);
                var downloader = new NetAsyncModulesDownloader(user, manager.Cache!);

                // Act

                // Install module and set it as pre-installed
                manager.Cache?.Store(TestData.DogeCoinFlag_101_module(), TestData.DogeCoinFlagZip(), new Progress<long>(bytes => {}));
                registry.RegisterModule(anyVersionModule, new List<string>(), instance.KSP, false);

                HashSet<string>? possibleConfigOnlyDirs = null;
                installer.InstallList(
                    new CkanModule[] { anyVersionModule },
                    new RelationshipResolverOptions(instance.KSP.StabilityToleranceConfig),
                    regMgr,
                    ref possibleConfigOnlyDirs,
                    null, null,
                    downloader);

                // TODO: Refactor the column header code to allow mocking of the GUI without creating columns
                listGui.Columns.AddRange(StandardColumns);

                // Assert (and Act a bit more)

                Assert.IsNotNull(instance.KSP);
                Assert.IsNotNull(manager);

                var modules = repoData.Manager.GetAllAvailableModules(Enumerable.Repeat(repo.repo, 1))
                    .Select(mod => new GUIMod(mod.Latest(instance.KSP.StabilityToleranceConfig)!, repoData.Manager, registry,
                                              instance.KSP.StabilityToleranceConfig, instance.KSP, cache,
                                              null, false, false))
                    .ToList();

                var modList = new ModList(modules, instance.KSP,
                                          ModuleLabelList.GetDefaultLabels(), new ModuleTagList(),
                                          new GUIConfiguration(), graphics);
                Assert.IsFalse(modList.HasVisibleInstalled());

                listGui.Rows.AddRange(modList.full_list_of_mod_rows.Values.ToArray());
                // The header row adds one to the count
                Assert.AreEqual(modules.Count + 1, listGui.Rows.Count);

                // Sort by game compatibility, this is the fuse-lighting
                // (CWAN fork: column 9, after the icon column, D47)
                listGui.Sort(listGui.Columns[9], ListSortDirection.Descending);

                // Mark the mod for install, after completion we will get an exception
                var otherModule = modules.First(mod => mod.Identifier.Contains("kOS"));
                otherModule.SelectedMod = otherModule.LatestAvailableMod;

                Assert.IsTrue(otherModule.SelectedMod == otherModule.LatestAvailableMod);
                Assert.IsFalse(otherModule.IsInstalled);

                using (var inst2 = new DisposableKSP())
                {
                    Assert.DoesNotThrow(() =>
                    {
                        // Install the "other" module
                        installer.InstallList(
                            modList.ComputeUserChangeSet(Registry.Empty(repoData.Manager), inst2.KSP, null, null)
                                   .Select(change => change.Mod)
                                   .ToArray(),
                            new RelationshipResolverOptions(inst2.KSP.StabilityToleranceConfig),
                            regMgr,
                            ref possibleConfigOnlyDirs,
                            null, null,
                            downloader);

                        // Now we need to sort
                        // Make sure refreshing the GUI state does not throw a NullReferenceException
                        listGui.Refresh();
                    });
                }
            }
        }

        private const int numCheckboxCols = 4;

        // CWAN fork: one more for the Details button after the name
        private const int numTextCols     = 12;

        private readonly Graphics graphics;

        private static DataGridViewColumn[] StandardColumns
            => Enumerable.Range(1, numCheckboxCols)
                         .Select(i => (DataGridViewColumn)new DataGridViewCheckBoxColumn())
                         // CWAN fork (D47): the icon column comes before the name
                         .Append(new DataGridViewImageColumn())
                         .Concat(Enumerable.Range(1, numTextCols)
                                           .Select(i => new DataGridViewTextBoxColumn()))
                         .ToArray();

    }
}

#endif
