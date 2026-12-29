using System;
using System.IO;
using System.Transactions;
using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

using Tests.Data;

using CKAN;
using CKAN.Configuration;
using CKAN.Versioning;
using Tests.Core.Relationships;

namespace Tests.Core.Registry
{
    [TestFixture]
    public class RegistryTests
    {
        private readonly StabilityToleranceConfig stabilityTolerance = new StabilityToleranceConfig("");

        private static readonly GameVersionCriteria v0_24_2 = new GameVersionCriteria(GameVersion.Parse("0.24.2"));
        private static readonly GameVersionCriteria v0_25_0 = new GameVersionCriteria(GameVersion.Parse("0.25.0"));

        [Test]
        public void Empty()
        {
            var user = new NullUser();
            using (var repoData = new TemporaryRepositoryData(user))
            {
                CKAN.Registry registry = CKAN.Registry.Empty(repoData.Manager);
                Assert.IsInstanceOf<CKAN.Registry>(registry);
            }
        }

        [Test]
        public void LatestAvailable()
        {
            var user = new NullUser();
            using (var repo = new TemporaryRepository(TestData.kOS_014()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                var registry = new CKAN.Registry(repoData.Manager, repo.repo);

                var identifier = "kOS";
                var module = registry.GetModuleByVersion(identifier, "0.14");

                // Make sure it's there for 0.24.2
                Assert.AreEqual(module?.ToString(), registry.LatestAvailable(identifier, stabilityTolerance, v0_24_2)?.ToString());

                // But not for 0.25.0
                Assert.IsNull(registry.LatestAvailable(identifier, stabilityTolerance, v0_25_0));

                // And that we fail if we ask for something we don't know.
                Assert.Throws<ModuleNotFoundKraken>(delegate
                {
                    registry.LatestAvailable("ToTheMun", stabilityTolerance, v0_24_2);
                });
            }
        }

        [Test]
        public void LatestAvailableWithProvides_SameIdentifierInMultipleRepos_SinglePerIdentifier()
        {
            // Arrange
            var user = new NullUser();
            using (var repo1 = new TemporaryRepository(TestData.kOS_014()))
            using (var repo2 = new TemporaryRepository(TestData.kOS_014_epoch()))
            using (var repoData = new TemporaryRepositoryData(user, repo1.repo, repo2.repo))
            {
                repo2.repo.name = "temp2";
                var registry = new CKAN.Registry(repoData.Manager, repo1.repo, repo2.repo);

                // Act
                var found = registry.LatestAvailableWithProvides("kOS", stabilityTolerance, null);

                // Assert
                CollectionAssert.AreEquivalent(new CkanModule[] { TestData.kOS_014_epoch_module() },
                                               found);
            }
        }

        [Test]
        public void CompatibleModules_NoDLCInstalled_ExcludesModulesDependingOnMH()
        {
            // Arrange
            var user = new NullUser();
            using (var repo = new TemporaryRepository(@"{
                ""spec_version"": 1,
                ""identifier"":   ""DLC-Depender"",
                ""author"":       ""Modder"",
                ""version"":      ""1.0.0"",
                ""download"":     ""https://kerbalstuff.com/mod/269/Dogecoin%20Flag/download/1.01"",
                ""depends"": [
                    { ""name"": ""MakingHistory-DLC"" }
                ]
            }"))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                var registry = new CKAN.Registry(repoData.Manager, repo.repo);
                var DLCDepender = registry.GetModuleByVersion("DLC-Depender", "1.0.0");

                // Act
                var avail = registry.CompatibleModules(stabilityTolerance, v0_24_2).OfType<CkanModule?>().ToList();

                // Assert
                Assert.IsFalse(avail.Contains(DLCDepender));
            }
        }

        [Test]
        public void CompatibleModules_MHInstalled_IncludesModulesDependingOnMH()
        {
            // Arrange
            var user = new NullUser();
            using (var repo = new TemporaryRepository(@"{
                ""spec_version"": 1,
                ""identifier"":   ""DLC-Depender"",
                ""author"":       ""Modder"",
                ""version"":      ""1.0.0"",
                ""download"":     ""https://kerbalstuff.com/mod/269/Dogecoin%20Flag/download/1.01"",
                ""depends"": [
                    { ""name"": ""MakingHistory-DLC"" }
                ]
            }"))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                var registry = new CKAN.Registry(repoData.Manager, repo.repo);
                registry.SetDlcs(new Dictionary<string, UnmanagedModuleVersion>()
                {
                    { "MakingHistory-DLC", new UnmanagedModuleVersion("1.1.0") }
                });
                var DLCDepender = registry.GetModuleByVersion("DLC-Depender", "1.0.0");

                // Act
                var avail = registry.CompatibleModules(stabilityTolerance, v0_24_2).OfType<CkanModule?>().ToList();

                // Assert
                Assert.IsTrue(avail.Contains(DLCDepender));
            }
        }

        [Test]
        public void CompatibleModules_MH110Installed_IncludesModulesDependingOnMH110()
        {
            // Arrange
            var user = new NullUser();
            using (var repo = new TemporaryRepository(@"{
                ""spec_version"": 1,
                ""identifier"":   ""DLC-Depender"",
                ""author"":       ""Modder"",
                ""version"":      ""1.0.0"",
                ""download"":     ""https://kerbalstuff.com/mod/269/Dogecoin%20Flag/download/1.01"",
                ""depends"": [ {
                    ""name"": ""MakingHistory-DLC"",
                    ""version"": ""1.1.0""
                } ]
            }"))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                var registry = new CKAN.Registry(repoData.Manager, repo.repo);
                registry.SetDlcs(new Dictionary<string, UnmanagedModuleVersion>()
                {
                    { "MakingHistory-DLC", new UnmanagedModuleVersion("1.1.0") }
                });
                var DLCDepender = registry.GetModuleByVersion("DLC-Depender", "1.0.0");

                // Act
                var avail = registry.CompatibleModules(stabilityTolerance, v0_24_2).OfType<CkanModule?>().ToList();

                // Assert
                Assert.IsTrue(avail.Contains(DLCDepender));
            }
        }

        [Test]
        public void CompatibleModules_MH100Installed_ExcludesModulesDependingOnMH110()
        {
            // Arrange
            var user = new NullUser();
            using (var repo = new TemporaryRepository(@"{
                ""spec_version"": 1,
                ""identifier"":   ""DLC-Depender"",
                ""author"":       ""Modder"",
                ""version"":      ""1.0.0"",
                ""download"":     ""https://kerbalstuff.com/mod/269/Dogecoin%20Flag/download/1.01"",
                ""depends"": [ {
                    ""name"": ""MakingHistory-DLC"",
                    ""version"": ""1.1.0""
                } ]
            }"))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                var registry = new CKAN.Registry(repoData.Manager, repo.repo);
                registry.SetDlcs(new Dictionary<string, UnmanagedModuleVersion>()
                {
                    { "MakingHistory-DLC", new UnmanagedModuleVersion("1.0.0") }
                });
                var DLCDepender = registry.GetModuleByVersion("DLC-Depender", "1.0.0");

                // Act
                var avail = registry.CompatibleModules(stabilityTolerance, v0_24_2).OfType<CkanModule?>().ToList();

                // Assert
                Assert.IsFalse(avail.Contains(DLCDepender));
            }
        }

        [Test]
        public void InstalledDlc_BothDLCsSerializedDeserialized_StillThere()
        {
            // Arrange
            using (var instance = new DisposableKSP())
            using (var repo     = new TemporaryRepository())
            using (var repoData = new TemporaryRepositoryData(new NullUser(), repo.repo))
            {
                using (var manager = RegistryManager.Instance(instance.KSP, repoData.Manager,
                                                              new Repository[] { repo.repo }))
                {
                    // Act
                    manager.registry.SetDlcs(new Dictionary<string, UnmanagedModuleVersion>()
                    {
                        { "MakingHistory-DLC",  new UnmanagedModuleVersion("1.1.0") },
                        { "BreakingGround-DLC", new UnmanagedModuleVersion("1.1.0") },
                    });
                    manager.Save();
                }
                using (var manager = RegistryManager.Instance(instance.KSP, repoData.Manager,
                                                              new Repository[] { repo.repo }))
                {
                    // Assert
                    CollectionAssert.IsSupersetOf(manager.registry.InstalledDlc.Keys,
                                                  new string[]
                                                  {
                                                      "MakingHistory-DLC",
                                                      "BreakingGround-DLC",
                                                  });
                }
            }
        }

        [Test]
        public void CompatibleModules_PastAndFutureCompatibility_ReturnsCurrentOnly()
        {
            // Arrange
            var user = new NullUser();
            using (var repo = new TemporaryRepository(@"{
                ""spec_version"": 1,
                ""identifier"":   ""TypicalMod"",
                ""author"":       ""Modder"",
                ""version"":      ""0.9.0"",
                ""download"":     ""https://kerbalstuff.com/mod/269/Dogecoin%20Flag/download/1.01"",
                ""ksp_version"":  ""1.6.1""
            }",
            @"{
                ""spec_version"": 1,
                ""identifier"":   ""TypicalMod"",
                ""author"":       ""Modder"",
                ""version"":      ""1.0.0"",
                ""download"":     ""https://kerbalstuff.com/mod/269/Dogecoin%20Flag/download/1.01"",
                ""ksp_version"":  ""1.7.3""
            }",
            @"{
                ""spec_version"": 1,
                ""identifier"":   ""TypicalMod"",
                ""author"":       ""Modder"",
                ""version"":      ""1.1.0"",
                ""download"":     ""https://kerbalstuff.com/mod/269/Dogecoin%20Flag/download/1.01"",
                ""ksp_version"":  ""1.8.1""
            }"))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                var registry = new CKAN.Registry(repoData.Manager, repo.repo);
                var modFor161 = registry.GetModuleByVersion("TypicalMod", "0.9.0");
                var modFor173 = registry.GetModuleByVersion("TypicalMod", "1.0.0");
                var modFor181 = registry.GetModuleByVersion("TypicalMod", "1.1.0");

                // Act
                GameVersionCriteria v173 = new GameVersionCriteria(GameVersion.Parse("1.7.3"));
                var compat = registry.CompatibleModules(stabilityTolerance, v173).OfType<CkanModule?>().ToList();

                // Assert
                Assert.IsFalse(compat.Contains(modFor161));
                Assert.IsTrue(compat.Contains(modFor173));
                Assert.IsFalse(compat.Contains(modFor181));
            }
        }

        [Test]
        public void ReregisterModule_WithInstalledModule_Works()
        {
            // Arrange
            var repo = new Repository("test", "https://github.com/");
            using (var inst   = new DisposableKSP(TestData.TestRegistry()))
            using (var regMgr = RegistryManager.Instance(inst.KSP, new RepositoryDataManager(),
                                                         new Repository[] { repo }))
            {
                var registry = regMgr.registry;
                Assert.IsNull(registry.InstalledModule("DogeCoinFlag")?.Module.install?[0].find);

                // Act
                registry.ReregisterModule(inst.KSP, TestData.DogeCoinFlag_101_module_find());

                // Assert
                Assert.AreEqual("DogeCoinFlag", registry.InstalledModule("DogeCoinFlag")?.Module.install?[0].find);
            }
        }

        [Test]
        public void HasUpdate_WithUpgradeableManuallyInstalledMod_ReturnsTrue()
        {
            // Arrange
            var user = new NullUser();
            using (var repo = new TemporaryRepository(@"{
                    ""spec_version"": ""v1.4"",
                    ""identifier"":   ""AutoDetectedMod"",
                    ""version"":      ""1.0"",
                    ""ksp_version"":  ""1.11.1"",
                    ""download"":     ""https://mymods/AD/1.0""
                }"))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var gameInstWrapper = new DisposableKSP())
            {
                var registry = new CKAN.Registry(repoData.Manager, repo.repo);
                var mod = registry.GetModuleByVersion("AutoDetectedMod", "1.0");

                GameInstance gameInst = gameInstWrapper.KSP;
                gameInst.SetCompatibleVersions(new List<GameVersion> { mod?.ksp_version! });
                registry.SetDlls(new Dictionary<string, string>()
                {
                    {
                        mod!.identifier,
                        gameInst.ToRelativeGameDir(Path.Combine(gameInst.GameDir,
                                                                "GameData", $"{mod!.identifier}.dll"))
                    }
                });

                // Act
                bool has = registry.HasUpdate(mod.identifier, stabilityTolerance, gameInst, new HashSet<string>(), false, out _);

                // Assert
                Assert.IsTrue(has, "Can't upgrade manually installed DLL");
            }
        }

        [Test]
        public void HasUpdate_OtherModDependsOnCurrent_ReturnsFalse()
        {
            // Arrange
            var user = new NullUser();
            using (var gameInstWrapper = new DisposableKSP())
            using (var repo = new TemporaryRepository(@"{
                    ""spec_version"": ""v1.4"",
                    ""identifier"":   ""DependencyMod"",
                    ""author"":       ""Modder"",
                    ""version"":      ""1.0"",
                    ""ksp_version"":  ""1.11.1"",
                    ""download"":     ""https://mymods/DM/1.0""
                }",
                @"{
                    ""spec_version"": ""v1.4"",
                    ""identifier"":   ""DependencyMod"",
                    ""author"":       ""Modder"",
                    ""version"":      ""2.0"",
                    ""ksp_version"":  ""1.11.1"",
                    ""download"":     ""https://mymods/DM/2.0""
                }",
                @"{
                    ""spec_version"": ""v1.4"",
                    ""identifier"":   ""DependingMod"",
                    ""author"":       ""Modder"",
                    ""version"":      ""1.0"",
                    ""ksp_version"":  ""1.11.1"",
                    ""download"":     ""https://mymods/DM/2.0"",
                    ""depends"": [
                        {
                            ""name"":    ""DependencyMod"",
                            ""version"": ""1.0""
                        }
                    ]
                }"))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                var registry = new CKAN.Registry(repoData.Manager, repo.repo);
                var olderDepMod = registry.GetModuleByVersion("DependencyMod", "1.0");
                var newerDepMod = registry.GetModuleByVersion("DependencyMod", "2.0");
                var dependingMod = registry.GetModuleByVersion("DependingMod", "1.0");

                GameInstance gameInst = gameInstWrapper.KSP;
                registry.RegisterModule(olderDepMod!,  new List<string>(), gameInst, false);
                registry.RegisterModule(dependingMod!, new List<string>(), gameInst, false);
                GameVersionCriteria crit = new GameVersionCriteria(olderDepMod?.ksp_version);

                // Act
                bool has = registry.HasUpdate(olderDepMod?.identifier!, stabilityTolerance, gameInst, new HashSet<string>(), false,
                                              out _,
                                              registry.InstalledModules
                                                      .Select(im => im.Module)
                                                      .ToList());

                // Assert
                Assert.IsFalse(has, "Upgrade allowed that would break another mod's dependency");
            }
        }

        // CWAN fork: a new mod brings along the updates that it needs
        [TestCase("NewMod 1.0",  new string[] { },      new string[] { "Kit 2.0 <- NewMod 1.0" },
                  TestName = "UpgradeableModulesWithNeeded_NewModNeedsNewerKit_BringsItAlong"),
         TestCase("OldMod 1.0",  new string[] { },      new string[] { },
                  TestName = "UpgradeableModulesWithNeeded_NewModFits_Nothing"),
         TestCase("NewMod 1.0",  new string[] { "Kit" }, new string[] { },
                  TestName = "UpgradeableModulesWithNeeded_NewModKitHeld_Nothing"),
         TestCase("Through 1.0", new string[] { },      new string[] { "Kit 2.0 <- NewMod 1.0" },
                  TestName = "UpgradeableModulesWithNeeded_NewModsDependencyNeedsNewerKit_BringsItAlong"),
         TestCase("TooNew 1.0",  new string[] { },      new string[] { },
                  TestName = "UpgradeableModulesWithNeeded_NoKitIsNewEnough_Nothing")]
        public void UpgradeableModulesWithNeeded_Installing_Works(string installing, string[] held, string[] expected)
        {
            WithNewMods((registry, inst) =>
            {
                var module = registry.AvailableByIdentifier(installing.Split(' ')[0]).First();
                Assert.AreEqual(installing, module.ToString());
                CollectionAssert.AreEquivalent(
                    expected,
                    registry.UpgradeableModulesWithNeeded(inst, Array.Empty<string>(), held.ToHashSet(),
                                                          registry.Installed(false).Keys.ToHashSet(),
                                                          new CkanModule[] { module })
                            .Select(tuple => $"{tuple.module} <- {string.Join(", ", tuple.neededBy.Select(m => m.ToString()))}"));
            });
        }

        [TestCase("NotThere",    null),
         TestCase("OtherGame",   "for your game"),
         TestCase("GamePass",    "Game Pass"),
         TestCase("TooNew",      "it needs Nice Kit 9.0 or later, and there's no version of that"),
         TestCase("Stuck",       "it needs Nice Lib 2.0 or later. You have Nice Lib 1.0, and there's no update that fits"),
         TestCase("Clash",       "together with Holder 1.0")]
        public void WhyNotInstallable_Works(string identifier, string? expected)
        {
            WithNewMods((registry, inst) =>
            {
                var why = registry.WhyNotInstallable(inst, identifier);
                if (expected == null)
                {
                    Assert.IsNull(why);
                }
                else
                {
                    StringAssert.Contains(expected, why);
                }
            });
        }

        // CWAN fork: an entry for the other edition of the game says which it is
        [TestCase("WobblyLife-Mono",   "MapOverlay-IL2CPP",
                  "Map Overlay can't be installed: it's made for the PC Game Pass version of the game, and yours is the Steam version."),
         TestCase("WobblyLife-IL2CPP", "MapOverlay",
                  "Map Overlay can't be installed: it's made for the Steam version of the game, and yours is the PC Game Pass version."),
         TestCase("WobblyLife-Mono",   "MapOverlay", null)]
        public void WhyNotInstallable_OtherEdition_SaysSo(string flavour, string identifier, string? expected)
        {
            EditionMods.With(flavour, (registry, inst, repoData) =>
                Assert.AreEqual(expected, registry.WhyNotInstallable(inst, identifier)));
        }

        private static void WithNewMods(Action<CKAN.Registry, GameInstance> test)
        {
            var installed = new string[]
            {
                @"{ ""identifier"": ""Kit"",    ""name"": ""Nice Kit"", ""version"": ""1.0"" }",
                @"{ ""identifier"": ""Lib"",    ""name"": ""Nice Lib"", ""version"": ""1.0"" }",
                @"{ ""identifier"": ""Holder"", ""name"": ""Holder"",   ""version"": ""1.0"", ""depends"": [ { ""name"": ""Lib"", ""max_version"": ""1.0"" } ] }",
            };
            var available = installed.Concat(new string[]
            {
                @"{ ""identifier"": ""Kit"",       ""name"": ""Nice Kit"", ""version"": ""2.0"" }",
                @"{ ""identifier"": ""Lib"",       ""name"": ""Nice Lib"", ""version"": ""2.0"" }",
                @"{ ""identifier"": ""NewMod"",    ""version"": ""1.0"", ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""2.0"" } ] }",
                @"{ ""identifier"": ""OldMod"",    ""version"": ""1.0"", ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""1.0"" } ] }",
                @"{ ""identifier"": ""Through"",   ""version"": ""1.0"", ""depends"": [ { ""name"": ""NewMod"" } ] }",
                @"{ ""identifier"": ""TooNew"",    ""version"": ""1.0"", ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""9.0"" } ] }",
                @"{ ""identifier"": ""Stuck"",     ""version"": ""1.0"", ""depends"": [ { ""name"": ""Lib"", ""min_version"": ""2.0"" } ] }",
                @"{ ""identifier"": ""Clash"",     ""version"": ""1.0"", ""conflicts"": [ { ""name"": ""Holder"" } ] }",
                @"{ ""identifier"": ""GamePass"",  ""version"": ""1.0"", ""depends"": [ { ""name"": ""WobblyLife-IL2CPP"" } ] }",
                @"{ ""identifier"": ""OtherGame"", ""version"": ""1.0"", ""ksp_version"": ""0.1"" }",
            }).ToArray();
            var user = new NullUser();
            using (var gameInstWrapper = new DisposableKSP())
            using (var repo = new TemporaryRepository(RelationshipResolverTests.MergeWithDefaults(available)
                                                                               .ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                var registry = new CKAN.Registry(repoData.Manager, repo.repo);
                foreach (var m in RelationshipResolverTests.MergeWithDefaults(installed)
                                                           .Select(CkanModule.FromJson))
                {
                    registry.RegisterModule(m, Array.Empty<string>(), gameInstWrapper.KSP, false);
                }
                test(registry, gameInstWrapper.KSP);
            }
        }

        // CWAN fork: an update brings along the updates that it needs
        [TestCase(new string[] { "Mod" },          new string[] { },
                  new string[] { "Mod 2.0 <- ", "Kit 3.0 <- Mod 2.0", "Loader 2.0 <- Kit 3.0" },
                  TestName = "UpgradeableModulesWithNeeded_NeedsNewerKitAndLoader_BringsThemAlong"),
         TestCase(new string[] { "Kit" },          new string[] { },
                  new string[] { "Kit 3.0 <- ", "Loader 2.0 <- Kit 3.0" },
                  TestName = "UpgradeableModulesWithNeeded_KitAlone_LeavesModsAlone"),
         TestCase(new string[] { "Mod", "Kit" },   new string[] { },
                  new string[] { "Mod 2.0 <- ", "Kit 3.0 <- ", "Loader 2.0 <- Kit 3.0" },
                  TestName = "UpgradeableModulesWithNeeded_BothChosen_OnlyLoaderIsNeeded"),
         TestCase(new string[] { "Other" },        new string[] { },
                  new string[] { "Other 2.0 <- " },
                  TestName = "UpgradeableModulesWithNeeded_NothingNeeded_OnlyChosen"),
         TestCase(new string[] { "Mod" },          new string[] { "Kit" },
                  new string[] { "Mod 1.5 <- " },
                  TestName = "UpgradeableModulesWithNeeded_KitHeld_NewestThatFits"),
         TestCase(new string[] { "Mod" },          new string[] { "Loader" },
                  new string[] { "Mod 1.5 <- " },
                  TestName = "UpgradeableModulesWithNeeded_LoaderHeld_NewestThatFits"),
         TestCase(new string[] { "Lib" },          new string[] { },
                  new string[] { "Lib 2.0 <- ", "User 2.0 <- Lib 2.0" },
                  TestName = "UpgradeableModulesWithNeeded_OldDependerWouldBreak_BringsItAlong"),
         TestCase(new string[] { "NotInstalled" }, new string[] { },
                  new string[] { },
                  TestName = "UpgradeableModulesWithNeeded_NotInstalled_Nothing")]
        public void UpgradeableModulesWithNeeded_Works(string[] chosen, string[] held, string[] expected)
        {
            // Arrange
            var installed = new string[]
            {
                @"{ ""identifier"": ""Loader"", ""version"": ""1.0"" }",
                @"{ ""identifier"": ""Kit"",    ""version"": ""1.0"", ""depends"": [ { ""name"": ""Loader"" } ] }",
                @"{ ""identifier"": ""Mod"",    ""version"": ""1.0"", ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""1.0"" } ] }",
                @"{ ""identifier"": ""Other"",  ""version"": ""1.0"", ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""1.0"" } ] }",
                @"{ ""identifier"": ""Lib"",    ""version"": ""1.0"" }",
                @"{ ""identifier"": ""User"",   ""version"": ""1.0"", ""depends"": [ { ""name"": ""Lib"", ""max_version"": ""1.0"" } ] }",
            };
            var available = installed.Concat(new string[]
            {
                @"{ ""identifier"": ""Loader"", ""version"": ""2.0"" }",
                @"{ ""identifier"": ""Kit"",    ""version"": ""3.0"", ""depends"": [ { ""name"": ""Loader"", ""min_version"": ""2.0"" } ] }",
                @"{ ""identifier"": ""Mod"",    ""version"": ""1.5"", ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""1.0"" } ] }",
                @"{ ""identifier"": ""Mod"",    ""version"": ""2.0"", ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""3.0"" } ] }",
                @"{ ""identifier"": ""Other"",  ""version"": ""2.0"", ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""1.0"" } ] }",
                @"{ ""identifier"": ""Lib"",    ""version"": ""2.0"" }",
                @"{ ""identifier"": ""User"",   ""version"": ""2.0"", ""depends"": [ { ""name"": ""Lib"" } ] }",
            }).ToArray();
            var user = new NullUser();
            using (var gameInstWrapper = new DisposableKSP())
            using (var repo = new TemporaryRepository(RelationshipResolverTests.MergeWithDefaults(available)
                                                                               .ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                var registry = new CKAN.Registry(repoData.Manager, repo.repo);
                foreach (var m in RelationshipResolverTests.MergeWithDefaults(installed)
                                                           .Select(CkanModule.FromJson))
                {
                    registry.RegisterModule(m, Array.Empty<string>(), gameInstWrapper.KSP, false);
                }

                // Act
                var result = registry.UpgradeableModulesWithNeeded(gameInstWrapper.KSP, chosen,
                                                                   held.ToHashSet(),
                                                                   // The test mods have no files
                                                                   registry.Installed(false).Keys.ToHashSet());

                // Assert
                CollectionAssert.AreEquivalent(
                    expected,
                    result.Select(tuple => $"{tuple.module} <- {string.Join(", ", tuple.neededBy.Select(m => m.ToString()))}"));
            }
        }

        // CWAN fork: chosen updates that exclude each other are answered as without the needed ones
        [TestCase(@"""conflicts"": [ { ""name"": ""Right"", ""min_version"": ""2.0"" } ]", @"""depends"": []",
                  TestName = "UpgradeableModulesWithNeeded_ChosenConflict_SameAsChosenAlone"),
         TestCase(@"""depends"": [ { ""name"": ""Lib"", ""min_version"": ""2.0"" } ]",
                  @"""depends"": [ { ""name"": ""Lib"", ""max_version"": ""1.0"" } ]",
                  TestName = "UpgradeableModulesWithNeeded_ChosenNeedDifferentLibs_SameAsChosenAlone")]
        public void UpgradeableModulesWithNeeded_ChosenExcludeEachOther(string left, string right)
        {
            // Arrange
            var installed = new string[]
            {
                @"{ ""identifier"": ""Lib"",   ""version"": ""1.0"" }",
                @"{ ""identifier"": ""Left"",  ""version"": ""1.0"" }",
                @"{ ""identifier"": ""Right"", ""version"": ""1.0"" }",
            };
            var available = installed.Concat(new string[]
            {
                @"{ ""identifier"": ""Lib"",   ""version"": ""2.0"" }",
                @"{ ""identifier"": ""Left"",  ""version"": ""2.0"", " + left + " }",
                @"{ ""identifier"": ""Right"", ""version"": ""2.0"", " + right + " }",
            }).ToArray();
            var user = new NullUser();
            using (var gameInstWrapper = new DisposableKSP())
            using (var repo = new TemporaryRepository(RelationshipResolverTests.MergeWithDefaults(available)
                                                                               .ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                var registry = new CKAN.Registry(repoData.Manager, repo.repo);
                foreach (var m in RelationshipResolverTests.MergeWithDefaults(installed)
                                                           .Select(CkanModule.FromJson))
                {
                    registry.RegisterModule(m, Array.Empty<string>(), gameInstWrapper.KSP, false);
                }
                var chosen = new string[] { "Left", "Right" };
                // The test mods have no files
                var noFiles = registry.Installed(false).Keys.ToHashSet();

                // Act
                var result = registry.UpgradeableModulesWithNeeded(gameInstWrapper.KSP, chosen,
                                                                   new HashSet<string>(), noFiles);
                var before = registry.UpgradeableModules(gameInstWrapper.KSP,
                                                         new HashSet<string>() { "Lib" }, noFiles);

                // Assert
                CollectionAssert.AreEquivalent(before.Select(m => m.ToString()),
                                               result.Select(tuple => tuple.module.ToString()));
                CollectionAssert.IsEmpty(result.SelectMany(tuple => tuple.neededBy));
            }
        }

        [TestCase(new string[] { },
                  new string[] { },
                  new string[] { }),
         TestCase(new string[]
                  {
                      @"{
                          ""identifier"": ""RasterPropMonitor"",
                          ""version"":    ""2.0"",
                          ""conflicts"":  [ { ""name"": ""MechJeb2"" } ]
                      }",
                      @"{
                          ""identifier"": ""MechJeb2-dev"",
                          ""version"":    ""2.0"",
                          ""provides"":   [ ""MechJeb2"" ]
                      }",
                      @"{
                          ""identifier"": ""MakingHistory-DLC"",
                          ""version"":    ""2.0"",
                          ""kind"":       ""dlc""
                      }",
                  },
                  new string[]
                  {
                      @"{
                          ""identifier"": ""RasterPropMonitor"",
                          ""version"":    ""1.0""
                      }",
                      @"{
                          ""identifier"": ""MechJeb2-dev"",
                          ""version"":    ""1.0"",
                          ""provides"":   [ ""MechJeb2"" ]
                      }",
                  },
                  new string[] { "MechJeb2-dev 2.0" }),
        ]
        public void UpgradeableModules_RPMAndMechJeb2Dev_UpgradesMechJeb2Dev(
                string[] availableModules,
                string[] installedModules,
                string[] expectedUpgradeable)
        {
            // Arrange
            var user = new NullUser();
            using (var gameInstWrapper = new DisposableKSP())
            using (var repo = new TemporaryRepository(RelationshipResolverTests.MergeWithDefaults(availableModules)
                                                                               .ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                var registry = new CKAN.Registry(repoData.Manager, repo.repo);
                registry.SetDlcs(new Dictionary<string, UnmanagedModuleVersion>()
                                 {
                                     {
                                         "MakingHistory-DLC",
                                         new UnmanagedModuleVersion("1.0")
                                     },
                                 });
                foreach (var m in RelationshipResolverTests.MergeWithDefaults(installedModules)
                                                           .Select(CkanModule.FromJson))
                {
                    registry.RegisterModule(m, Array.Empty<string>(), gameInstWrapper.KSP, false);
                }

                // Act
                var upgradeable = registry.UpgradeableModules(gameInstWrapper.KSP,
                                                              new HashSet<string>());

                // Assert
                CollectionAssert.AreEquivalent(expectedUpgradeable,
                                               upgradeable.Select(m => m.ToString()));
            }
        }

        [TestCase(new string[] { },
                  new string[] { },
                  new string[] { }),
         TestCase(new string[]
                  {
                      @"{
                          ""identifier"": ""KnownMod1""
                      }",
                      @"{
                          ""identifier"": ""KnownMod2""
                      }",
                      @"{
                          ""identifier"": ""MakingHistory-DLC"",
                          ""version"":    ""2.0"",
                          ""kind"":       ""dlc""
                      }",
                  },
                  new string[] { "KnownMod1", "KnownMod2", "UnknownMod1", "UnknownMod2" },
                  new string[] { "KnownMod1 1.0", "KnownMod2 1.0" }),
         TestCase(new string[]
                  {
                      @"{
                          ""identifier"": ""Scatterer"",
                          ""depends"": [
                              {
                                  ""name"": ""Scatterer-config""
                              },
                              {
                                  ""name"": ""Scatterer-sunflare""
                              }
                          ]
                      }",
                      @"{
                          ""identifier"": ""Scatterer-config""
                      }",
                      @"{
                          ""identifier"": ""Scatterer-config-alternate"",
                          ""provides"":   [ ""Scatterer-config"" ]
                      }",
                      @"{
                          ""identifier"": ""Scatterer-sunflare""
                      }",
                      @"{
                          ""identifier"": ""Scatterer-sunflare-alternate"",
                          ""provides"": [ ""Scatterer-sunflare"" ]
                      }",
                  },
                  new string[] { "Scatterer" },
                  new string[] { "Scatterer 1.0" })
        ]
        public void UpgradeableModules_ManuallyInstalled_Upgradeable(
                string[] availableModules,
                string[] manuallyInstalledIdents,
                string[] expectedUpgradeable)
        {
            // Arrange
            var user = new NullUser();
            using (var gameInstWrapper = new DisposableKSP())
            using (var repo = new TemporaryRepository(RelationshipResolverTests.MergeWithDefaults(availableModules)
                                                                               .ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                var registry = new CKAN.Registry(repoData.Manager, repo.repo);
                registry.SetDlcs(new Dictionary<string, UnmanagedModuleVersion>()
                                 {
                                     {
                                         "MakingHistory-DLC",
                                         new UnmanagedModuleVersion("1.0")
                                     },
                                 });
                registry.SetDlls(manuallyInstalledIdents.ToDictionary(ident => ident,
                                                                      ident => $"{ident}/{ident}.dll"));

                // Act
                var upgradeable = registry.UpgradeableModules(gameInstWrapper.KSP,
                                                              new HashSet<string>());

                // Assert
                CollectionAssert.AreEquivalent(expectedUpgradeable,
                                               upgradeable.Select(m => m.ToString()));
            }
        }

        [Test,
            // Empty registry, return nothing
            TestCase(new string[] { },
                     new string[] { }),
            // One per host, sort by alphanumeric
            TestCase(new string[]
                     {
                         @"{
                            ""spec_version"": 1,
                            ""identifier"": ""ModA"",
                            ""author"": ""Modder"",
                            ""version"": ""1.0"",
                            ""download"": [
                                ""https://archive.org/"",
                                ""https://spacedock.info/"",
                                ""https://github.com/""
                            ]
                         }",
                     },
                     new string[]
                     {
                         "archive.org", "github.com", "spacedock.info"
                     }),
            // Multiple per host, sort by frequency
            TestCase(new string[]
                     {
                         @"{
                            ""spec_version"": 1,
                            ""identifier"": ""ModA"",
                            ""author"": ""Modder"",
                            ""version"": ""1.0"",
                            ""download"": [
                                ""https://archive.org/"",
                                ""https://spacedock.info/"",
                                ""https://github.com/""
                            ]
                         }",
                         @"{
                            ""spec_version"": 1,
                            ""identifier"": ""ModB"",
                            ""author"": ""Modder"",
                            ""version"": ""1.0"",
                            ""download"": [
                                ""https://spacedock.info/"",
                                ""https://github.com/""
                            ]
                         }",
                         @"{
                            ""spec_version"": 1,
                            ""identifier"": ""ModC"",
                            ""author"": ""Modder"",
                            ""version"": ""1.0"",
                            ""download"": [
                                ""https://github.com/""
                            ]
                         }",
                     },
                     new string[]
                     {
                         "github.com", "spacedock.info", "archive.org"
                     }),
        ]
        public void GetAllHosts_WithModules_ReturnsCorrectList(string[] modules,
                                                               string[] correctAnswer)
        {
            // Arrange
            var user = new NullUser();
            using (var repo = new TemporaryRepository(modules))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                // Act
                var registry = new CKAN.Registry(repoData.Manager, repo.repo);
                var allHosts = registry.GetAllHosts().ToArray();

                // Assert
                Assert.AreEqual(correctAnswer, allHosts);
            }
        }

        [Test]
        public void FindRemovableAutoInstalled_StillNeeded_Kept()
        {
            // Arrange
            var user = new NullUser();
            using (var gameInstWrapper = new DisposableKSP())
            using (var repo            = new TemporaryRepository(TestData.OuterPlanetsLibraryMetadata))
            using (var repoData        = new TemporaryRepositoryData(user, repo.repo))
            {
                var registry = new CKAN.Registry(repoData.Manager, repo.repo);
                var chosen   = registry.GetModuleByVersion("OuterPlanetsMod", "1.0")!;
                var kopt     = registry.GetModuleByVersion("KopernicusTech",  "1.0")!;
                var mm       = registry.GetModuleByVersion("ModuleManager",   "1.0")!;
                registry.RegisterModule(chosen, Array.Empty<string>(), gameInstWrapper.KSP, false);
                registry.RegisterModule(kopt,   Array.Empty<string>(), gameInstWrapper.KSP, true);
                registry.RegisterModule(mm,     Array.Empty<string>(), gameInstWrapper.KSP, true);
                var autoInstDep = registry.InstalledModule(kopt.identifier)!;
                var installed   = new InstalledModule[] { registry.InstalledModule(chosen.identifier)!,
                                                          registry.InstalledModule(kopt.identifier)!, };
                var installing  = Array.Empty<CkanModule>();

                // Act
                var removable = registry.FindRemovableAutoInstalled(
                                    installed, installing,
                                    gameInstWrapper.KSP.Game,
                                    stabilityTolerance,
                                    gameInstWrapper.KSP.VersionCriteria());

                // Assert
                CollectionAssert.AreEquivalent(Array.Empty<InstalledModule>(),
                                               removable);
            }
        }

        [Test]
        public void FindRemovableAutoInstalled_StillNeeded2_Kept()
        {
            // Arrange
            var user = new NullUser();
            using (var gameInstWrapper = new DisposableKSP())
            using (var repo            = new TemporaryRepository(TestData.OuterPlanetsLibraryMetadata))
            using (var repoData        = new TemporaryRepositoryData(user, repo.repo))
            {
                var registry   = new CKAN.Registry(repoData.Manager, repo.repo);
                var chosen     = registry.GetModuleByVersion("OuterPlanetsMod",         "2.0")!;
                var kop        = registry.GetModuleByVersion("Kopernicus",              "1.0")!;
                var mfi        = registry.GetModuleByVersion("ModularFlightIntegrator", "1.0")!;
                var mm         = registry.GetModuleByVersion("ModuleManager",           "1.0")!;
                var instChosen = registry.RegisterModule(chosen, Array.Empty<string>(), gameInstWrapper.KSP, false);
                var instKop    = registry.RegisterModule(kop,    Array.Empty<string>(), gameInstWrapper.KSP, true);
                var instMfi    = registry.RegisterModule(mfi,    Array.Empty<string>(), gameInstWrapper.KSP, true);
                var instMM     = registry.RegisterModule(mm,     Array.Empty<string>(), gameInstWrapper.KSP, true);
                var installed  = new InstalledModule[] { instChosen, instKop, instMfi, instMM, };
                var installing = Array.Empty<CkanModule>();

                // Act
                var removable = registry.FindRemovableAutoInstalled(
                                    installed, installing,
                                    gameInstWrapper.KSP.Game,
                                    stabilityTolerance,
                                    gameInstWrapper.KSP.VersionCriteria());

                // Assert
                CollectionAssert.AreEquivalent(Array.Empty<InstalledModule>(),
                                               removable);
            }
        }

        [Test]
        public void FindRemovableAutoInstalled_InstallingDepWithConflict_FindsOldConflictingDep()
        {
            // Arrange
            var user = new NullUser();
            using (var gameInstWrapper = new DisposableKSP())
            using (var repo            = new TemporaryRepository(TestData.OuterPlanetsLibraryMetadata))
            using (var repoData        = new TemporaryRepositoryData(user, repo.repo))
            {
                var registry     = new CKAN.Registry(repoData.Manager, repo.repo);
                var firstChosen  = registry.GetModuleByVersion("OuterPlanetsMod", "1.0")!;
                var kopt         = registry.GetModuleByVersion("KopernicusTech",  "1.0")!;
                var secondChosen = registry.GetModuleByVersion("OuterPlanetsMod", "2.0")!;
                var mm           = registry.GetModuleByVersion("ModuleManager",   "1.0")!;
                registry.RegisterModule(firstChosen, Array.Empty<string>(), gameInstWrapper.KSP, false);
                var instKopt     = registry.RegisterModule(kopt, Array.Empty<string>(),
                                                           gameInstWrapper.KSP, true);
                var instMM       = registry.RegisterModule(mm,   Array.Empty<string>(),
                                                           gameInstWrapper.KSP, true);
                var autoInstDeps = new InstalledModule[] { instKopt, };
                var installed    = new InstalledModule[] { instKopt, instMM, };
                var installing   = new CkanModule[] { secondChosen };

                // Act
                var removable = registry.FindRemovableAutoInstalled(
                                    installed, installing,
                                    gameInstWrapper.KSP.Game,
                                    stabilityTolerance,
                                    gameInstWrapper.KSP.VersionCriteria());

                // Assert
                CollectionAssert.AreEquivalent(autoInstDeps,
                                               removable);
            }
        }

        [Test]
        public void IncompatibleInstalled_WithSome_Works()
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
            using (var inst     = new DisposableKSP(TestData.TestRegistry()))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo }))
            {
                var registry = regMgr.registry;

                // Act
                var incomp = registry.IncompatibleInstalled(new GameVersionCriteria(new GameVersion(1, 12, 5)));

                // Assert
                CollectionAssert.AreEquivalent(new string[]
                                               {
                                                   "AGExt",
                                                   "AJE",
                                                   "AlternateResourcePanel",
                                                   "Chatterer",
                                                   "CIT-Util",
                                                   "CommunityResourcePack",
                                                   "CommunityTechTree",
                                                   "CrossFeedEnabler",
                                                   "CustomBiomes",
                                                   "DDSLoader",
                                                   "DeadlyReentry",
                                                   "DMagicOrbitalScience",
                                                   "EngineIgnitor-Unofficial-Repack",
                                                   "EVE-Overhaul-Core",
                                                   "FerramAerospaceResearch",
                                                   "FinalFrontier",
                                                   "FinePrint",
                                                   "HotRockets",
                                                   "InfernalRobotics",
                                                   "Karbonite",
                                                   "KAS",
                                                   "KerbalAlarmClock",
                                                   "KerbalConstructionTime",
                                                   "KerbalJointReinforcement",
                                                   "kOS",
                                                   "KronalVesselViewer",
                                                   "MechJeb2",
                                                   "ModuleManager",
                                                   "ModuleRCSFX",
                                                   "NathanKell-RVE-Haxx",
                                                   "ORSX",
                                                   "PartCatalog",
                                                   "PlanetShine",
                                                   "PreciseNode",
                                                   "ProceduralDynamics",
                                                   "ProceduralFairings",
                                                   "ProceduralParts",
                                                   "RealChute",
                                                   "RealFuels",
                                                   "RealismOverhaul",
                                                   "RealSolarSystem",
                                                   "RemoteTech-Config-RSS",
                                                   "RemoteTech",
                                                   "SCANsat",
                                                   "ScienceAlert",
                                                   "Service-Compartments-6S",
                                                   "ShipManifest",
                                                   "StageRecovery",
                                                   "SXT",
                                                   "TACLS",
                                                   "TechManager",
                                                   "Toolbar",
                                                   "TweakScale",
                                                   "UKS",
                                                   "UniversalStorage-KAS",
                                                   "UniversalStorage-TAC",
                                                   "UniversalStorage",
                                                   "USITools",
                                               },
                                               incomp.Select(im => im.identifier));
            }
        }

        [Test]
        public void TxEmbeddedCommit()
        {
            // Our registry should work when we initialise it inside our Tx and commit.
            // This one seemingly just makes sure adding a mod adds it
            // when the registry is created inside the transaction
            var module = CkanModule.FromJson(@"{
                             ""spec_version"": ""v1.4"",
                             ""identifier"":   ""InstalledMod"",
                             ""author"":       ""InstalledModder"",
                             ""version"":      ""1.0"",
                             ""download"":     ""https://github.com/""
                         }");
            CKAN.Registry reg;

            var user = new NullUser();
            using (var repoData = new TemporaryRepositoryData(user))
            using (var gameInstWrapper = new DisposableKSP())
            using (var tScope = new TransactionScope())
            {
                reg = CKAN.Registry.Empty(repoData.Manager);
                reg.RegisterModule(module, new List<string>(),
                                   gameInstWrapper.KSP, false);

                CollectionAssert.AreEqual(
                    Enumerable.Repeat(module, 1),
                    reg.InstalledModules.Select(im => im.Module));

                tScope.Complete();
            }
            CollectionAssert.AreEqual(
                Enumerable.Repeat(module, 1),
                reg.InstalledModules.Select(im => im.Module));
        }

        [Test]
        public void TxCommit()
        {
            var user = new NullUser();
            using (var repoData = new TemporaryRepositoryData(user))
            {
                // Our registry should work fine on committed transactions.
                // This one seemingly just makes sure adding a mod adds it
                // when the registry is created outside the transaction
                var module = CkanModule.FromJson(@"{
                                 ""spec_version"": ""v1.4"",
                                 ""identifier"":   ""InstalledMod"",
                                 ""author"":       ""InstalledModder"",
                                 ""version"":      ""1.0"",
                                 ""download"":     ""https://github.com/""
                             }");
                var registry = CKAN.Registry.Empty(repoData.Manager);

                using (var gameInstWrapper = new DisposableKSP())
                using (var tScope = new TransactionScope())
                {
                    registry.RegisterModule(module, new List<string>(),
                                            gameInstWrapper.KSP, false);

                    CollectionAssert.AreEqual(
                        Enumerable.Repeat(module, 1),
                        registry.InstalledModules.Select(im => im.Module));

                    tScope.Complete();
                }
                CollectionAssert.AreEqual(
                    Enumerable.Repeat(module, 1),
                    registry.InstalledModules.Select(im => im.Module));
            }
        }

        [Test]
        public void TxRollback()
        {
            var user = new NullUser();
            using (var repoData = new TemporaryRepositoryData(user))
            {
                // Our registry should roll-back any changes it made during a transaction.
                // This one makes sure that aborting the transaction rolls back the change
                var registry = CKAN.Registry.Empty(repoData.Manager);

                using (var gameInstWrapper = new DisposableKSP())
                using (var tScope = new TransactionScope())
                {
                    var module = CkanModule.FromJson(@"{
                                     ""spec_version"": ""v1.4"",
                                     ""identifier"":   ""InstalledMod"",
                                     ""author"":       ""InstalledModder"",
                                     ""version"":      ""1.0"",
                                     ""download"":     ""https://github.com/""
                                 }");
                    registry.RegisterModule(module, new List<string>(),
                                            gameInstWrapper.KSP, false);

                    CollectionAssert.AreEqual(
                        Enumerable.Repeat(module, 1),
                        registry.InstalledModules.Select(im => im.Module));

                    // Rollback, our module should no longer be registered
                    tScope.Dispose();
                }

                CollectionAssert.AreEqual(
                    Enumerable.Empty<CkanModule>(),
                    registry.InstalledModules.Select(im => im.Module));
            }
        }

        [Test]
        public void TxNested()
        {
            var user = new NullUser();
            using (var repoData = new TemporaryRepositoryData(user))
            {
                // Our registry doesn't understand how to do nested transactions,
                // make sure it throws on these.
                // This one makes sure that one transaction inside another both work
                // (except it doesn't check it? just that nothing throws?)
                var registry = CKAN.Registry.Empty(repoData.Manager);

                using (var gameInstWrapper = new DisposableKSP())
                using (var tScope = new TransactionScope())
                {
                    var module = CkanModule.FromJson(@"{
                                     ""spec_version"": ""v1.4"",
                                     ""identifier"":   ""InstalledMod"",
                                     ""author"":       ""InstalledModder"",
                                     ""version"":      ""1.0"",
                                     ""download"":     ""https://github.com/""
                                 }");
                    registry.RegisterModule(module, new List<string>(),
                                            gameInstWrapper.KSP, false);

                    using (var tScope2 = new TransactionScope(TransactionScopeOption.RequiresNew))
                    {
                        Assert.Throws<TransactionalKraken>(delegate
                        {
                            var module2 = CkanModule.FromJson(@"{
                                              ""spec_version"": ""v1.4"",
                                              ""identifier"":   ""InstalledMod2"",
                                              ""author"":       ""InstalledModder"",
                                              ""version"":      ""1.0"",
                                              ""download"":     ""https://github.com/""
                                          }");
                            registry.RegisterModule(module2, new List<string>(),
                                                    gameInstWrapper.KSP, false);
                        });
                        tScope2.Complete();
                    }
                    tScope.Complete();
                }
            }
        }

        [Test]
        public void TxAmbient()
        {
            var user = new NullUser();
            using (var repoData = new TemporaryRepositoryData(user))
            {
                // Our registry should be fine with ambient transactions, which join together.
                // Note the absence of TransactionScopeOption.RequiresNew
                var registry = CKAN.Registry.Empty(repoData.Manager);

                using (var gameInstWrapper = new DisposableKSP())
                using (var tScope = new TransactionScope())
                {
                    var module = CkanModule.FromJson(@"{
                                     ""spec_version"": ""v1.4"",
                                     ""identifier"":   ""InstalledMod"",
                                     ""author"":       ""InstalledModder"",
                                     ""version"":      ""1.0"",
                                     ""download"":     ""https://github.com/""
                                 }");
                    registry.RegisterModule(module, new List<string>(),
                                            gameInstWrapper.KSP, false);

                    using (var tScope2 = new TransactionScope())
                    {
                        Assert.DoesNotThrow(delegate
                        {
                            var module2 = CkanModule.FromJson(@"{
                                              ""spec_version"": ""v1.4"",
                                              ""identifier"":   ""InstalledMod2"",
                                              ""author"":       ""InstalledModder"",
                                              ""version"":      ""1.0"",
                                              ""download"":     ""https://github.com/""
                                          }");
                            registry.RegisterModule(module2, new List<string>(),
                                                    gameInstWrapper.KSP, false);
                        });
                        tScope2.Complete();
                    }
                    tScope.Complete();
                }
            }
        }
    }
}
