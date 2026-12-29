#if NETFRAMEWORK || WINDOWS

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN;
using CKAN.GUI;
using Tests.Core.Configuration;
using Tests.Core.Relationships;
using Tests.Data;

namespace Tests.GUI
{
    // CWAN fork: what the tabs over the mod list show
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class ModTabTests
    {
        [TestCase(ModTab.All,        3),
         TestCase(ModTab.Available,  1),
         TestCase(ModTab.Installed,  3),
         TestCase(ModTab.Updates,    1),
         TestCase(ModTab.Everything, 5)]
        public void Tab_ShowsItsMods(ModTab tab, int count)
        {
            With((list, labels, inst, registry, guiConfig) =>
            {
                list.SetTab(ModTabs.SearchFor(tab, labels, inst));

                Assert.AreEqual(count, Visible(list, inst, registry).Length);
            });
        }

        [Test]
        public void Tab_WithTypedName_SearchesInsideTab()
        {
            With((list, labels, inst, registry, guiConfig) =>
            {
                list.SetSearches(new List<ModSearch> { ModSearch.Parse(labels, inst, "match")! });
                Assert.AreEqual(2, Visible(list, inst, registry).Length);

                list.SetTab(ModTabs.SearchFor(ModTab.Installed, labels, inst));

                CollectionAssert.AreEqual(new string[] { "MatchInstalled" },
                                          Visible(list, inst, registry));
            });
        }

        [Test]
        public void Tab_TypedFlagContradictsTab_TypedWins()
        {
            With((list, labels, inst, registry, guiConfig) =>
            {
                list.SetTab(ModTabs.SearchFor(ModTab.All, labels, inst));
                var incompatible = new ModSearch(labels, inst, GUIModFilter.Incompatible, null, null);

                list.SetSearches(new List<ModSearch> { incompatible });

                CollectionAssert.AreEquivalent(new string[] { "OldInstalled", "OldNew" },
                                               Visible(list, inst, registry));
            });
        }

        [Test]
        public void ModTabs_MergedWithTypedName_KeepsName()
        {
            With((list, labels, inst, registry, guiConfig) =>
            {
                var merged = ModSearch.Parse(labels, inst, "match")!
                                      .MergedWith(labels, ModTabs.SearchFor(ModTab.Installed,
                                                                            labels, inst)!);

                Assert.AreEqual("match", merged.Name);
                Assert.AreEqual(true, merged.Installed);
            });
        }

        [Test]
        public void SetTab_DoesNotChangeSavedSearches()
        {
            With((list, labels, inst, registry, guiConfig) =>
            {
                list.SetSearches(new List<ModSearch> { ModSearch.Parse(labels, inst, "match")! });
                var before = guiConfig.DefaultSearches!.ToArray();

                foreach (ModTab tab in Enum.GetValues(typeof(ModTab)))
                {
                    list.SetTab(ModTabs.SearchFor(tab, labels, inst));

                    CollectionAssert.AreEqual(before, guiConfig.DefaultSearches, $"{tab}");
                }
            });
        }

        private static string[] Visible(ModList list, GameInstance inst, CKAN.Registry registry)
            => list.Modules.Where(mod => list.IsVisible(mod, inst, registry))
                           .Select(mod => mod.Identifier)
                           .ToArray();

        /// <summary>
        /// One mod of each kind: installed, installed with an update, to be had,
        /// and for another game version both installed and not
        /// </summary>
        private static void With(Action<ModList, ModuleLabelList, GameInstance,
                                        CKAN.Registry, GUIConfiguration> test)
        {
            var user = new NullUser();
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repo     = new TemporaryRepository(
                                      RelationshipResolverTests.MergeWithDefaults(
                                          @"{ ""identifier"": ""MatchInstalled"", ""version"": ""1.0"" }",
                                          @"{ ""identifier"": ""Updated"", ""version"": ""1.0"" }",
                                          @"{ ""identifier"": ""Updated"", ""version"": ""2.0"" }",
                                          @"{ ""identifier"": ""MatchNew"", ""version"": ""1.0"" }",
                                          @"{ ""identifier"": ""OldNew"", ""version"": ""1.0"",
                                              ""ksp_version"": ""0.1"" }",
                                          @"{ ""identifier"": ""OldInstalled"", ""version"": ""1.0"",
                                              ""ksp_version"": ""0.1"" }")
                                      .ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            using (var graphics = Graphics.FromImage(EmbeddedImages.apply))
            {
                var registry = regMgr.registry;
                foreach (var ident in new string[] { "MatchInstalled", "Updated", "OldInstalled" })
                {
                    registry.RegisterModule(registry.AvailableByIdentifier(ident)
                                                    .Single(m => m.version.ToString() == "1.0"),
                                            Array.Empty<string>(), inst.KSP, false);
                }
                var labels    = ModuleLabelList.GetDefaultLabels();
                var guiConfig = new GUIConfiguration();
                var list      = new ModList(ModList.GetGUIMods(registry, repoData.Manager, inst.KSP,
                                                               labels, cache, guiConfig)
                                                   .ToArray(),
                                            inst.KSP, labels, new ModuleTagList(),
                                            guiConfig, graphics);
                test(list, labels, inst.KSP, registry, guiConfig);
            }
        }
    }
}

#endif
