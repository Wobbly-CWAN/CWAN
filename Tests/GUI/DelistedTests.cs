#if NETFRAMEWORK || WINDOWS

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using Autofac;
using NUnit.Framework;

using CKAN;
using CKAN.Configuration;
using CKAN.GUI;
using Tests.Core.Configuration;
using Tests.Core.Relationships;
using Tests.Data;

// The WinForms designer namespaces have a CategoryAttribute too
using CategoryAttribute = NUnit.Framework.CategoryAttribute;

namespace Tests.GUI
{
    /// <summary>
    /// CWAN fork (D112): delisted mods in the GUI
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class DelistedTests
    {
        [TestCase(DelistReason.Author,  " (no longer on CWAN)",      false),
         TestCase(DelistReason.Unknown, " (no longer on CWAN)",      false),
         TestCase(DelistReason.Harmful, " (harmful, please remove)", true)]
        [Category("Display")]
        public void ModList_DelistedMod_SuffixAndColor(DelistReason reason, string suffix, bool red)
        {
            WithInstalledMods((inst, registry, repoData, cache) =>
            {
                var mods = ModList.GetGUIMods(registry, repoData, inst, ModuleLabelList.GetDefaultLabels(),
                                              cache, new GUIConfiguration())
                                  .ToArray();
                var gone = mods.Single(m => m.Identifier == "GoneMod");
                gone.Delisted = new DelistedMod("GoneMod", reason, null);
                var list = new ModList(mods, inst, ModuleLabelList.GetDefaultLabels(), new ModuleTagList(),
                                       new GUIConfiguration(), Graphics.FromImage(EmbeddedImages.apply));

                var row   = list.full_list_of_mod_rows["GoneMod"];
                var names = row.Cells.OfType<DataGridViewTextBoxCell>()
                                     .Select(c => c.Value as string);
                CollectionAssert.Contains(names, "Gone Mod" + suffix);
                Assert.AreEqual(red, row.DefaultCellStyle.BackColor == ModList.ConflictBackColor);
                Assert.AreNotEqual(ModList.ConflictBackColor,
                                   list.full_list_of_mod_rows["OtherMod"].DefaultCellStyle.BackColor);
            });
        }

        [Test]
        [Category("Display")]
        public void MarkForRemoval_ModWithDependent_BothRemoved()
        {
            WithInstalledMods((inst, registry, repoData, cache) =>
            {
                var list = ListOf(inst, registry, repoData, cache);
                using (var manageMods = new ManageMods())
                {
                    typeof(ManageMods).GetProperty(nameof(ManageMods.MainModList))!
                                      .SetValue(manageMods, list);
                    manageMods.MarkForRemoval(new string[] { "GoneMod", "NotThereMod" });
                }

                var removed = Changes(inst, registry, list).Where(c => c.ChangeType == GUIModChangeType.Remove)
                                                           .Select(c => c.Mod.identifier);
                CollectionAssert.AreEquivalent(new string[] { "GoneMod", "DependentMod" }, removed);
            });
        }

        [Test]
        public void Changeset_DelistedModInstalled_OthersStillUpdate()
        {
            WithInstalledMods((inst, registry, repoData, cache) =>
            {
                var list = ListOf(inst, registry, repoData, cache);
                var other = list.Modules.Single(m => m.Identifier == "OtherMod");
                Assert.IsTrue(other.HasUpdate);
                other.SelectedMod = other.LatestCompatibleMod;

                var tuple = ModList.ComputeFullChangeSetFromUserChangeSet(
                    registry, list.ComputeUserChangeSet(registry, inst, null, null), Config, inst);

                CollectionAssert.IsEmpty(tuple.Item2);
                CollectionAssert.Contains(tuple.Item1.Select(c => c.Mod.identifier), "OtherMod");
                CollectionAssert.DoesNotContain(tuple.Item1.Select(c => c.Mod.identifier), "GoneMod");
            });
        }

        [Test]
        public void Notice_HarmfulAndCalm_HarmfulFirstThenTheRest()
        {
            WithInstalledMods((inst, registry, repoData, cache) =>
            {
                var installed = new (InstalledModule, DelistedMod)[]
                {
                    (registry.InstalledModule("GoneMod")!,
                     new DelistedMod("GoneMod", DelistReason.Author, "2026-12-23")),
                    (registry.InstalledModule("OtherMod")!,
                     new DelistedMod("OtherMod", DelistReason.Harmful, "2026-12-23")),
                };
                using (var tmp = new TemporaryDirectory())
                {
                    var seen = DelistedSeen.Load(System.IO.Path.Combine(tmp, DelistedSeen.FileName));

                    var first = DelistedNotice.ToTell(installed, seen);
                    Assert.IsTrue(first.harmful);
                    Assert.AreEqual("OtherMod", first.mods.Single().mod.identifier);
                    StringAssert.StartsWith("Please remove this from your game:",
                                            DelistedNotice.Message(first.harmful, first.mods));

                    seen.Told.Add(first.mods.Single().why.Key);
                    var second = DelistedNotice.ToTell(installed, seen);
                    Assert.IsFalse(second.harmful);
                    Assert.AreEqual("GoneMod", second.mods.Single().mod.identifier);
                    StringAssert.StartsWith("Gone Mod is no longer on CWAN. Its author asked",
                                            DelistedNotice.Message(second.harmful, second.mods));

                    seen.Told.Add(second.mods.Single().why.Key);
                    CollectionAssert.IsEmpty(DelistedNotice.ToTell(installed, seen).mods);
                    seen.Save();

                    // Being told doesn't stop the question before playing
                    var list = new DelistedMods(new Uri("https://catalog.example/delisted.json"),
                                                System.IO.Path.Combine(tmp, "delisted.json"),
                                                (url, userAgent) => @"{""spec"": 1, ""mods"": {""OtherMod"":
                                                    {""status"": ""delisted"", ""reason"": ""harmful""}}}");
                    list.Refresh(null);
                    Assert.AreEqual("OtherMod", list.InstalledHarmful(registry).Single().mod.identifier);
                }
            });
        }

        [TestCase(DelistReason.Author, DelistReason.Author,  "because their authors asked us"),
         TestCase(DelistReason.Author, DelistReason.Unknown, "These mods are no longer on CWAN:")]
        public void Notice_TwoCalmMods_OneMessage(DelistReason one, DelistReason two, string expected)
        {
            WithInstalledMods((inst, registry, repoData, cache) =>
            {
                var message = DelistedNotice.Message(false, new (InstalledModule, DelistedMod)[]
                {
                    (registry.InstalledModule("GoneMod")!,  new DelistedMod("GoneMod",  one, null)),
                    (registry.InstalledModule("OtherMod")!, new DelistedMod("OtherMod", two, null)),
                });

                StringAssert.Contains(expected, message);
                StringAssert.Contains("Gone Mod" + Environment.NewLine + "Other Mod", message);
            });
        }

        [Test]
        public void Notice_ModWithDependent_NamesIt()
        {
            WithInstalledMods((inst, registry, repoData, cache) =>
            {
                var gone = new (InstalledModule, DelistedMod)[]
                {
                    (registry.InstalledModule("GoneMod")!, new DelistedMod("GoneMod", DelistReason.Author, null)),
                };
                var other = new (InstalledModule, DelistedMod)[]
                {
                    (registry.InstalledModule("OtherMod")!, new DelistedMod("OtherMod", DelistReason.Harmful, null)),
                };

                CollectionAssert.AreEqual(new string[] { "Dependent Mod" }, DelistedNotice.NeededBy(gone, registry));
                CollectionAssert.IsEmpty(DelistedNotice.NeededBy(other, registry));
                StringAssert.EndsWith("go too: Dependent Mod",
                                      DelistedNotice.Message(false, gone, DelistedNotice.NeededBy(gone, registry)));
                StringAssert.DoesNotContain("go too",
                                            DelistedNotice.Message(true, other, DelistedNotice.NeededBy(other, registry)));
            });
        }

        [Test]
        public void Changed_ListArrivesAfterTheRows_True()
        {
            WithInstalledMods((inst, registry, repoData, cache) =>
            {
                using (var tmp = new TemporaryDirectory())
                {
                    var json     = @"{""spec"": 1, ""mods"": {}}";
                    var delisted = new DelistedMods(new Uri("https://catalog.example/delisted.json"),
                                                    System.IO.Path.Combine(tmp, "delisted.json"),
                                                    (url, userAgent) => json);
                    var rows  = ModList.GetGUIMods(registry, repoData, inst, ModuleLabelList.GetDefaultLabels(),
                                                   cache, new GUIConfiguration())
                                       .ToArray();
                    bool Changed() => DelistedNotice.Changed(rows, delisted, repoData, registry.Repositories.Values);

                    delisted.Refresh(null);
                    Assert.IsFalse(Changed());

                    json = @"{""spec"": 1, ""mods"": {
                                 ""GoneMod"":   {""status"": ""delisted"", ""reason"": ""harmful""},
                                 ""NotOurMod"": {""status"": ""delisted"", ""reason"": ""harmful""}}}";
                    delisted.Refresh(null);
                    Assert.IsTrue(Changed());

                    rows.Single(m => m.Identifier == "GoneMod").Delisted
                        = new DelistedMod("GoneMod", DelistReason.Harmful, null);
                    Assert.IsFalse(Changed());
                }
            });
        }

        // A delisted mod that needs a newer version of an installed one, with or without
        // such a version, is explained by the delisting alone
        [TestCase("New"),
         TestCase("Never")]
        [Category("Display")]
        public void ModInfo_DelistedModNeedsNewerKit_DelistedTextOnly(string identifier)
        {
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
                                              ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""3.0"" } ] }")
                                      .ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                var registry = regMgr.registry;
                registry.RegisterModule(registry.AvailableByIdentifier("Kit").Last(),
                                        Array.Empty<string>(), inst.KSP, false);
                var gmod = ModList.GetGUIMods(registry, repoData.Manager, inst.KSP,
                                              ModuleLabelList.GetDefaultLabels(), cache,
                                              new GUIConfiguration())
                                  .Single(m => m.Identifier == identifier);
                var why = new DelistedMod(identifier, DelistReason.Harmful, null);
                gmod.Delisted = why;

                var notice = typeof(ModInfo).GetMethod("DelistedNoticeFor",
                                                       BindingFlags.NonPublic | BindingFlags.Static)!
                                            .Invoke(null, new object[] { gmod });

                Assert.AreEqual(why.CantInstall(), notice);
            }
        }

        private static IConfiguration Config => ServiceLocator.Container.Resolve<IConfiguration>();

        private static ModList ListOf(GameInstance inst, Registry registry,
                                      RepositoryDataManager repoData, NetModuleCache cache)
            => new ModList(ModList.GetGUIMods(registry, repoData, inst, ModuleLabelList.GetDefaultLabels(),
                                              cache, new GUIConfiguration())
                                  .ToArray(),
                           inst, ModuleLabelList.GetDefaultLabels(), new ModuleTagList(),
                           new GUIConfiguration(), Graphics.FromImage(EmbeddedImages.apply));

        private static HashSet<ModChange> Changes(GameInstance inst, Registry registry, ModList list)
            => ModList.ComputeFullChangeSetFromUserChangeSet(
                          registry, list.ComputeUserChangeSet(registry, inst, null, null), Config, inst)
                      .Item1
                      .ToHashSet();

        /// <summary>
        /// GoneMod and DependentMod (which needs it) and OtherMod 1.0 installed;
        /// the repository has lost GoneMod and offers OtherMod 2.0
        /// </summary>
        private static void WithInstalledMods(Action<GameInstance, Registry,
                                                     RepositoryDataManager, NetModuleCache> test)
        {
            var user      = new NullUser();
            var gone      = Module(@"""identifier"": ""GoneMod"", ""name"": ""Gone Mod""");
            var dependent = Module(@"""identifier"": ""DependentMod"", ""name"": ""Dependent Mod"",
                                     ""depends"": [ { ""name"": ""GoneMod"" } ]");
            var other     = Module(@"""identifier"": ""OtherMod"", ""name"": ""Other Mod""");
            var newer     = Module(@"""identifier"": ""OtherMod"", ""name"": ""Other Mod"", ""version"": ""2.0""");
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repo     = new TemporaryRepository(dependent.ToJson(), other.ToJson(), newer.ToJson()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                regMgr.registry.RegisterModule(gone,      Array.Empty<string>(), inst.KSP, false);
                regMgr.registry.RegisterModule(dependent, Array.Empty<string>(), inst.KSP, false);
                regMgr.registry.RegisterModule(other,     Array.Empty<string>(), inst.KSP, false);
                test(inst.KSP, regMgr.registry, repoData.Manager, cache);
            }
        }

        private static CkanModule Module(string fields)
            => CkanModule.FromJson(RelationshipResolverTests.MergeWithDefaults($"{{{fields}}}"));
    }
}

#endif
