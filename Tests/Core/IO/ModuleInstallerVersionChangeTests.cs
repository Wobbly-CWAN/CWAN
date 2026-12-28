using System;
using System.Collections.Generic;
using System.Linq;
using System.Transactions;

using NUnit.Framework;

using CKAN;
using CKAN.IO;

using Tests.Core.Configuration;
using Tests.Data;

namespace Tests.Core.IO
{
    // Regression tests for ModuleInstaller.MoveVersionChangesToUpgrades (GUI upgrade-all + install bug)
    [TestFixture]
    public class ModuleInstallerVersionChangeTests
    {
        private static string Mod(string ident, string ver, string? mtMin)
            => $@"{{
                ""spec_version"": 1,
                ""identifier"": ""{ident}"",
                ""author"": ""x"",
                ""version"": ""{ver}"",
                ""download"": ""https://github.com/"",
                ""install"": [ {{ ""find"": ""DogeCoinFlag"", ""install_to"": ""GameData/{ident}"" }} ]
                {(mtMin == null ? "" : $@", ""depends"": [ {{ ""name"": ""MT"", ""min_version"": ""{mtMin}"" }} ]")}
            }}";

        private static readonly string MT045 = Mod("MT", "0.4.5", null);
        private static readonly string MT048 = Mod("MT", "0.4.8", null);
        private static readonly string CM040 = Mod("CM", "0.4.0", "0.4.4");
        private static readonly string CM050 = Mod("CM", "0.5.0", "0.4.5");
        private static readonly string CM051 = Mod("CM", "0.5.1", "0.4.7");
        private static readonly string MH101 = Mod("MH", "1.0.1", "0.4.0");
        private static readonly string MH102 = Mod("MH", "1.0.2", "0.4.5");
        private static readonly string EB    = Mod("EB", "1.0.2", "0.4.2");
        private static readonly string HD    = Mod("HD", "1.0.0", "0.4.5");

        private readonly IUser nullUser = new NullUser();

        private void WithSetup(Action<GameInstance, ModuleInstaller, RegistryManager, NetAsyncModulesDownloader> act)
        {
            var all = new[] { MT045, MT048, CM040, CM050, CM051, MH101, MH102, EB, HD };
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var manager  = new GameInstanceManager(nullUser, config))
            using (var repo     = new TemporaryRepository(all))
            using (var repoData = new TemporaryRepositoryData(nullUser, repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            {
                manager.SetCurrentInstance(inst.KSP);
                var installer  = new ModuleInstaller(inst.KSP, manager.Cache!, config, nullUser);
                var downloader = new NetAsyncModulesDownloader(nullUser, manager.Cache!);
                manager.Cache!.Store(CkanModule.FromJson(MT045), TestData.DogeCoinFlagZip(), null);
                foreach (var m in new[] { MT045, CM040, MH101 })
                {
                    regMgr.registry.RegisterModule(CkanModule.FromJson(m), new List<string>(), inst.KSP, false);
                }
                act(inst.KSP, installer, regMgr, downloader);
            }
        }

        private static CkanModule M(string json) => CkanModule.FromJson(json);

        private static string[] Names(IEnumerable<CkanModule> mods)
            => mods.Select(m => $"{m.identifier} {m.version}").OrderBy(s => s).ToArray();

        [Test]
        public void MoveVersionChangesToUpgrades_DifferentVersionPair_MovedToUpgrade()
        {
            WithSetup((inst, installer, regMgr, downloader) =>
            {
                var toInstall   = new List<CkanModule> { M(CM051), M(EB), M(HD) };
                var toUninstall = new HashSet<CkanModule> { M(CM040) };
                var toUpgrade   = new HashSet<CkanModule> { M(MT048), M(MH102) };
                var moved = ModuleInstaller.MoveVersionChangesToUpgrades(regMgr.registry, toInstall, toUninstall, toUpgrade);
                CollectionAssert.AreEqual(new[] { "EB 1.0.2", "HD 1.0.0" }, Names(toInstall));
                Assert.IsEmpty(toUninstall);
                CollectionAssert.AreEqual(new[] { "CM 0.5.1", "MH 1.0.2", "MT 0.4.8" }, Names(toUpgrade));
                CollectionAssert.AreEqual(new[] { "CM 0.5.1" }, Names(moved));
            });
        }

        [Test]
        public void MoveVersionChangesToUpgrades_SameVersionPair_Untouched()
        {
            WithSetup((inst, installer, regMgr, downloader) =>
            {
                var toInstall   = new List<CkanModule> { M(CM040) };
                var toUninstall = new HashSet<CkanModule> { M(CM040) };
                var toUpgrade   = new HashSet<CkanModule>();
                var moved = ModuleInstaller.MoveVersionChangesToUpgrades(regMgr.registry, toInstall, toUninstall, toUpgrade);
                Assert.IsEmpty(moved);
                Assert.AreEqual(1, toInstall.Count);
                Assert.AreEqual(1, toUninstall.Count);
                Assert.IsEmpty(toUpgrade);
            });
        }

        [Test]
        public void MoveVersionChangesToUpgrades_RemoveWithoutInstall_Untouched()
        {
            WithSetup((inst, installer, regMgr, downloader) =>
            {
                var toInstall   = new List<CkanModule> { M(EB) };
                var toUninstall = new HashSet<CkanModule> { M(MH101) };
                var toUpgrade   = new HashSet<CkanModule>();
                var moved = ModuleInstaller.MoveVersionChangesToUpgrades(regMgr.registry, toInstall, toUninstall, toUpgrade);
                Assert.IsEmpty(moved);
                Assert.AreEqual(1, toInstall.Count);
                Assert.AreEqual(1, toUninstall.Count);
                Assert.IsEmpty(toUpgrade);
            });
        }

        [Test]
        public void MoveVersionChangesToUpgrades_NotInstalled_Untouched()
        {
            WithSetup((inst, installer, regMgr, downloader) =>
            {
                var toInstall   = new List<CkanModule> { M(EB) };
                var toUninstall = new HashSet<CkanModule>();
                var toUpgrade   = new HashSet<CkanModule>();
                var moved = ModuleInstaller.MoveVersionChangesToUpgrades(regMgr.registry, toInstall, toUninstall, toUpgrade);
                Assert.IsEmpty(moved);
                Assert.AreEqual(1, toInstall.Count);
                Assert.IsEmpty(toUninstall);
                Assert.IsEmpty(toUpgrade);
            });
        }

        // CWAN fork: what the recommendations page and the failed downloads box check
        [Test]
        public void ReplacedBy_NewModConflictsWithOldVersion_OnlyWithoutIt()
        {
            WithSetup((inst, installer, regMgr, downloader) =>
            {
                var registry = regMgr.registry;
                var newMod   = M(@"{
                    ""spec_version"": 1,
                    ""identifier"": ""NW"",
                    ""author"": ""x"",
                    ""version"": ""1.0"",
                    ""download"": ""https://github.com/"",
                    ""conflicts"": [ { ""name"": ""MT"", ""max_version"": ""0.4.5"" } ]
                }");
                var changes  = new[] { newMod, M(MT048) };

                var replaced = ModuleInstaller.ReplacedBy(registry, changes);

                CollectionAssert.AreEqual(new[] { "MT 0.4.5" }, Names(replaced));
                RelationshipResolver Resolve(CkanModule[] remove)
                    => new RelationshipResolver(changes, remove,
                                                RelationshipResolverOptions.DependsOnlyOpts(inst.StabilityToleranceConfig),
                                                registry, inst.Game, inst.VersionCriteria());
                Assert.Throws<InconsistentKraken>(() => Resolve(Array.Empty<CkanModule>()));
                Assert.DoesNotThrow(() => Resolve(replaced));
            });
        }

        // CWAN fork: a replaced mod can bring another version of a mod that is updated too
        [Test]
        public void AndUpgrades_OtherVersionUpdated_OnlyTheUpdate()
        {
            WithSetup((inst, installer, regMgr, downloader) =>
            {
                var registry  = regMgr.registry;
                var toInstall = new[] { M(MT048), M(EB) };
                var toUpgrade = new[] { M(Mod("MT", "0.5.0", null)) };
                RelationshipResolver Resolve(IEnumerable<CkanModule> install)
                    => new RelationshipResolver(install, ModuleInstaller.ReplacedBy(registry, toUpgrade),
                                                RelationshipResolverOptions.ConflictsOpts(inst.StabilityToleranceConfig),
                                                registry, inst.Game, inst.VersionCriteria());

                var together = ModuleInstaller.AndUpgrades(toInstall, toUpgrade);

                CollectionAssert.AreEqual(new[] { "EB 1.0.2", "MT 0.5.0" }, Names(together));
                Assert.Throws<ArgumentException>(() => Resolve(toInstall.Concat(toUpgrade)));
                Assert.DoesNotThrow(() => Resolve(together));
            });
        }

        // CWAN fork: new mods and updates in one Upgrade
        [Test]
        public void WithUpgrades_InstalledMods_OnlyOtherVersionsReplaced()
        {
            WithSetup((inst, installer, regMgr, downloader) =>
            {
                CollectionAssert.AreEqual(
                    // MH 1.0.1 is there already, MT is updated anyway
                    new[] { "CM 0.5.1", "EB 1.0.2", "MT 0.4.8" },
                    Names(ModuleInstaller.WithUpgrades(regMgr.registry,
                                                       new[] { M(EB), M(MH101), M(CM051), M(MT048) },
                                                       new[] { M(MT048) })));
            });
        }

        [Test]
        public void GuiChangeset_UpgradeAllPlusInstall_DependencyUpgradedTogether()
        {
            WithSetup((inst, installer, regMgr, downloader) =>
            {
                var registry    = regMgr.registry;
                var toInstall   = new List<CkanModule> { M(CM051), M(EB), M(HD) };
                var toUninstall = new HashSet<CkanModule> { M(CM040) };
                var toUpgrade   = new HashSet<CkanModule> { M(MT048), M(MH102) };
                ModuleInstaller.MoveVersionChangesToUpgrades(registry, toInstall, toUninstall, toUpgrade);
                HashSet<string>? dirs = null;
                var opts = RelationshipResolverOptions.DependsOnlyOpts(inst.StabilityToleranceConfig);
                Assert.DoesNotThrow(() =>
                {
                    using (var tx = CkanTransaction.CreateTransactionScope())
                    {
                        if (toUninstall.Count > 0)
                        {
                            installer.UninstallList(toUninstall.Select(m => m.identifier), ref dirs, regMgr, false, toInstall);
                        }
                        installer.InstallList(toInstall, opts, regMgr, ref dirs, null, null, downloader, null, false);
                        installer.Upgrade(toUpgrade, downloader, ref dirs, regMgr, null, null, null, true, false);
                        tx.Complete();
                    }
                });
                CollectionAssert.AreEquivalent(new[] { "MT 0.4.8", "CM 0.5.1", "MH 1.0.2", "EB 1.0.2", "HD 1.0.0" },
                                               registry.InstalledModules.Select(im => $"{im.identifier} {im.Module.version}"));
            });
        }
    }
}
