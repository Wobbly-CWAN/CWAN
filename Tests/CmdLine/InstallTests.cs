using System;
using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

using CKAN;
using CKAN.CmdLine;

using Tests.Data;
using Tests.Core.Configuration;
using Tests.Core.Relationships;

namespace Tests.CmdLine
{
    [TestFixture]
    public class InstallTests
    {
        [TestCase(new string[]
                  {
                      @"{
                          ""spec_version"": 1,
                          ""identifier"":   ""InstallableMod"",
                          ""version"":      ""1.0.0"",
                          ""download"":     ""https://github.com/"",
                          ""install"": [
                              {
                                  ""find"": ""DogeCoinFlag"",
                                  ""install_to"": ""GameData""
                              }
                          ]
                      }",
                      @"{
                          ""spec_version"": 1,
                          ""identifier"":   ""InstallableMod"",
                          ""version"":      ""1.1.0"",
                          ""download"":     ""https://github.com/"",
                          ""install"": [
                              {
                                  ""find"": ""DogeCoinFlag"",
                                  ""install_to"": ""GameData""
                              }
                          ]
                      }",
                      @"{
                          ""spec_version"": 1,
                          ""identifier"":   ""InstallableMod"",
                          ""version"":      ""1.2.0"",
                          ""download"":     ""https://github.com/"",
                          ""install"": [
                              {
                                  ""find"": ""DogeCoinFlag"",
                                  ""install_to"": ""GameData""
                              }
                          ]
                      }"
                  },
                  "InstallableMod",
                  "1.1.0"),
        ]
        public void RunCommand_IdentifierEqualsVersionSyntax_InstallsCorrectVersion(
            string[] modules,
            string   identifier,
            string   version)
        {
            // Arrange
            var user = new CapturingUser(false, q => true, (msg, objs) => 0);
            using (var inst     = new DisposableKSP())
            using (var repo     = new TemporaryRepository(modules))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var manager  = new GameInstanceManager(user, config))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            {
                manager.SetCurrentInstance(inst.KSP);
                var module = regMgr.registry.GetModuleByVersion(identifier, version)!;
                manager.Cache?.Store(module, TestData.DogeCoinFlagZip(), null);
                var opts = new InstallOptions()
                {
                    modules = new List<string> { $"{identifier}={version}" },
                };
                ICommand cmd = new Install(manager, repoData.Manager, user);

                // Act
                cmd.RunCommand(inst.KSP, opts);

                // Assert
                CollectionAssert.IsEmpty(user.RaisedErrors);
                CollectionAssert.AreEqual(new CkanModule[] { module },
                                          regMgr.registry.InstalledModules.Select(m => m.Module));
            }
        }

        [TestCase("GoneMod")]
        [TestCase("GoneMod=1.0")]
        public void RunCommand_NotInTheCatalog_SaysSoAndFails(string arg)
        {
            // Arrange
            var user = new CapturingUser(false, q => true, (msg, objs) => 0);
            using (var inst     = new DisposableKSP())
            using (var repo     = new TemporaryRepository())
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var manager  = new GameInstanceManager(user, config))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            {
                manager.SetCurrentInstance(inst.KSP);
                // Installed, and since then taken out of the catalog
                regMgr.registry.RegisterModule(
                    CkanModule.FromJson(RelationshipResolverTests.MergeWithDefaults(
                        @"{""identifier"": ""GoneMod"", ""version"": ""1.0""}")),
                    Array.Empty<string>(), inst.KSP, false);
                var opts = new InstallOptions() { modules = new List<string> { arg } };
                ICommand cmd = new Install(manager, repoData.Manager, user);

                // Act
                var result = cmd.RunCommand(inst.KSP, opts);

                // Assert
                Assert.AreEqual(Exit.ERROR, result);
                StringAssert.Contains("GoneMod", user.RaisedErrors.Single());
                CollectionAssert.AreEqual(new string[] { "GoneMod" },
                                          regMgr.registry.InstalledModules.Select(m => m.identifier));
            }
        }

        // CWAN fork: a new mod brings along the update of an installed one, or says why it can't be installed
        [TestCase("New",      true,     new string[] { "Kit 2.0", "New 1.0" }, null)]
        [TestCase("New=1.0",  true,     new string[] { "Kit 2.0", "New 1.0" }, null)]
        [TestCase("Kit New",  true,     new string[] { "Kit 2.0", "New 1.0" }, null)]
        [TestCase("Never",    false, new string[] { "Kit 1.0" }, "it needs Kit 3.0 or later")]
        [TestCase("New Never", false, new string[] { "Kit 1.0" }, "it needs Kit 3.0 or later")]
        public void RunCommand_NeedsNewerInstalledMod_UpdatesItOrSaysWhy(string   args,
                                                                         bool     expectedOk,
                                                                         string[] expectedInstalled,
                                                                         string?  expectedError)
        {
            // Arrange
            const string install = @"""download"": ""https://github.com/"", ""name"": ""Kit"",
                                     ""install"": [ { ""find"": ""DogeCoinFlag"", ""install_to"": ""GameData/";
            var user = new CapturingUser(false, q => true, (msg, objs) => 0);
            using (var inst     = new DisposableKSP())
            using (var repo     = new TemporaryRepository(
                                      @"{ ""spec_version"": 1, ""identifier"": ""Kit"", ""version"": ""1.0"", " + install + @"Kit"" } ] }",
                                      @"{ ""spec_version"": 1, ""identifier"": ""Kit"", ""version"": ""2.0"", " + install + @"Kit"" } ] }",
                                      @"{ ""spec_version"": 1, ""identifier"": ""New"", ""version"": ""1.0"",
                                          ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""2.0"" } ], " + install + @"New"" } ] }",
                                      @"{ ""spec_version"": 1, ""identifier"": ""Never"", ""version"": ""1.0"",
                                          ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""3.0"" } ], " + install + @"Never"" } ] }"))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var manager  = new GameInstanceManager(user, config))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            {
                manager.SetCurrentInstance(inst.KSP);
                foreach (var module in new string[] { "Kit", "New", "Never" }
                                           .SelectMany(regMgr.registry.AvailableByIdentifier))
                {
                    manager.Cache?.Store(module, TestData.DogeCoinFlagZip(), null);
                }
                ICommand cmd = new Install(manager, repoData.Manager, user);
                Assert.AreEqual(Exit.OK, cmd.RunCommand(inst.KSP, new InstallOptions()
                {
                    modules = new List<string> { "Kit=1.0" },
                }));

                // Act
                var result = cmd.RunCommand(inst.KSP, new InstallOptions()
                {
                    modules = args.Split(' ').ToList(),
                });

                // Assert
                Assert.AreEqual(expectedOk ? Exit.OK : Exit.ERROR, result, string.Join("; ", user.RaisedErrors));
                CollectionAssert.AreEquivalent(expectedInstalled,
                                               regMgr.registry.InstalledModules.Select(m => m.Module.ToString()));
                if (expectedError != null)
                {
                    StringAssert.Contains(expectedError, user.RaisedErrors.Single());
                }
            }
        }

        // CWAN fork: a new mod brings what it recommends. The update it needs doesn't, and neither
        // does an auto-installed mod that stays although there's a newer one.
        [Test]
        public void RunCommand_NeededUpdateRecommendsMod_NotInstalled()
        {
            // Arrange
            static string Mod(string ident, string version, string relationships)
                => $@"{{ ""spec_version"": 1, ""identifier"": ""{ident}"", ""version"": ""{version}"",
                         ""download"": ""https://github.com/"", {relationships}
                         ""install"": [ {{ ""find"": ""DogeCoinFlag"", ""install_to"": ""GameData/{ident}"" }} ] }}";
            const string kitRecommends = @"""recommends"": [ { ""name"": ""KitExtra"" } ],";
            const string kitDepends    = @"""depends"": [ { ""name"": ""Loader"" } ],";
            var user = new CapturingUser(false, q => true, (msg, objs) => 0);
            using (var inst     = new DisposableKSP())
            using (var repo     = new TemporaryRepository(
                                      Mod("Loader",   "1.0", kitRecommends),
                                      Mod("Loader",   "2.0", kitRecommends),
                                      Mod("Kit",      "1.0", kitDepends + kitRecommends),
                                      Mod("Kit",      "2.0", kitDepends + kitRecommends),
                                      Mod("KitExtra", "1.0", ""),
                                      Mod("NewExtra", "1.0", ""),
                                      Mod("New",      "1.0",
                                          @"""depends"":    [ { ""name"": ""Loader"" },
                                                              { ""name"": ""Kit"", ""min_version"": ""2.0"" } ],
                                            ""recommends"": [ { ""name"": ""NewExtra"" } ],")))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var manager  = new GameInstanceManager(user, config))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            {
                manager.SetCurrentInstance(inst.KSP);
                foreach (var module in new string[] { "Loader", "Kit", "KitExtra", "New", "NewExtra" }
                                           .SelectMany(regMgr.registry.AvailableByIdentifier))
                {
                    manager.Cache?.Store(module, TestData.DogeCoinFlagZip(), null);
                }
                ICommand cmd = new Install(manager, repoData.Manager, user);
                Assert.AreEqual(Exit.OK, cmd.RunCommand(inst.KSP, new InstallOptions()
                {
                    modules       = new List<string> { "Loader=1.0", "Kit=1.0" },
                    no_recommends = true,
                }));
                regMgr.registry.InstalledModule("Loader")!.AutoInstalled = true;

                // Act
                var result = cmd.RunCommand(inst.KSP, new InstallOptions()
                {
                    modules = new List<string> { "New" },
                });

                // Assert
                Assert.AreEqual(Exit.OK, result, string.Join("; ", user.RaisedErrors));
                CollectionAssert.AreEquivalent(new string[] { "Loader 1.0", "Kit 2.0", "New 1.0", "NewExtra 1.0" },
                                               regMgr.registry.InstalledModules.Select(m => m.Module.ToString()));
            }
        }

        [Test]
        public void RunCommand_FromCkanFile_Works()
        {
            // Arrange
            var user = new CapturingUser(false, q => true, (msg, objs) => 0);
            using (var inst     = new DisposableKSP())
            using (var repo     = new TemporaryRepository())
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var manager  = new GameInstanceManager(user, config))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            {
                manager.SetCurrentInstance(inst.KSP);
                manager.Cache?.Store(TestData.ModuleManagerModule(),
                                     TestData.ModuleManagerZip(), null);
                var opts = new InstallOptions()
                {
                    ckan_files = new string[] { TestData.ModuleManagerModuleCkan() },
                };
                ICommand cmd = new Install(manager, repoData.Manager, user);

                // Act
                cmd.RunCommand(inst.KSP, opts);

                // Assert
                CollectionAssert.IsEmpty(user.RaisedErrors);
                CollectionAssert.AreEqual(new CkanModule[] { TestData.ModuleManagerModule() },
                                          regMgr.registry.InstalledModules.Select(m => m.Module));
            }
        }

        [Test]
        public void RunCommand_NoArguments_PrintsHelp()
        {
            // Arrange
            var user = new CapturingUser(false, q => true, (msg, objs) => 0);
            using (var inst     = new DisposableKSP())
            using (var repo     = new TemporaryRepository())
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var manager  = new GameInstanceManager(user, config))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            {
                manager.SetCurrentInstance(inst.KSP);
                var opts = new InstallOptions()
                {
                    modules = new List<string>(),
                };
                ICommand cmd = new Install(manager, repoData.Manager, user);

                // Act
                cmd.RunCommand(inst.KSP, opts);

                // Assert
                CollectionAssert.AreEqual(new string[]
                                          {
                                              "argument missing, perhaps you forgot it?",
                                              " ",
                                              "Usage: cwan install [options] module [module2 ...]"
                                          },
                                          user.RaisedErrors);
            }
        }

        // CWAN fork: an older version fits the installed Kit, the newest needs a newer one
        [Test]
        public void RunCommand_OlderFitsInstalledKit_InstallsNewestAndKit()
        {
            // Arrange
            var    user = new CapturingUser(false, q => true, (msg, objs) => 0);
            string Mod(string identifier, string version, string rest = "")
                => $@"{{ ""identifier"": ""{identifier}"", ""version"": ""{version}""{rest},
                         ""install"": [ {{ ""find"": ""DogeCoinFlag"", ""install_to"": ""GameData"",
                                           ""as"": ""{identifier}"" }} ] }}";
            using (var inst     = new DisposableKSP())
            using (var repo     = new TemporaryRepository(RelationshipResolverTests.MergeWithDefaults(
                                      Mod("Kit", "1.0"),
                                      Mod("Kit", "2.0"),
                                      Mod("Multi", "1.0", @", ""depends"": [ { ""name"": ""Kit"" } ]"),
                                      Mod("Multi", "2.0",
                                          @", ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""2.0"" } ]"))
                                      .ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var manager  = new GameInstanceManager(user, config))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            {
                manager.SetCurrentInstance(inst.KSP);
                var registry = regMgr.registry;
                foreach (var module in registry.CompatibleModules(inst.KSP.StabilityToleranceConfig,
                                                                  inst.KSP.VersionCriteria())
                                               .SelectMany(m => registry.AvailableByIdentifier(m.identifier)))
                {
                    manager.Cache!.Store(module, TestData.DogeCoinFlagZip(), null);
                }
                ICommand cmd = new Install(manager, repoData.Manager, user);
                cmd.RunCommand(inst.KSP, new InstallOptions()
                {
                    modules = new List<string> { "Kit=1.0" },
                });

                // Act
                cmd.RunCommand(inst.KSP, new InstallOptions()
                {
                    modules = new List<string> { "Multi" },
                });

                // Assert
                CollectionAssert.IsEmpty(user.RaisedErrors);
                CollectionAssert.AreEquivalent(
                    new string[] { "Kit 2.0", "Multi 2.0" },
                    registry.InstalledModules.Select(im => $"{im.identifier} {im.Module.version}"));
            }
        }

        [TestCase(-1, new string[] {}),
         TestCase( 0, new string[] { "InstallingMod", "Provider1" }),
         TestCase( 1, new string[] { "InstallingMod", "Provider2" }),
        ]
        public void RunCommand_VirtualDepends_PromptsUser(int answer, string[] expectedInstalled)
        {
            // Arrange
            var     asked    = false;
            string? question = null;
            var user = new CapturingUser(false, q => true,
                                         (msg, objs) =>
                                         {
                                             asked    = true;
                                             question = msg;
                                             return answer;
                                         });
            using (var inst     = new DisposableKSP())
            using (var repo     = new TemporaryRepository(RelationshipResolverTests.MergeWithDefaults(
                                      @"{
                                          ""identifier"": ""InstallingMod"",
                                          ""depends"":    [ { ""name"": ""Virtual"" } ],
                                          ""install"":    [
                                              {
                                                  ""find"":       ""DogeCoinFlag"",
                                                  ""install_to"": ""GameData"",
                                                  ""as"":         ""InstallingMod""
                                              }
                                          ]
                                      }",
                                      @"{
                                          ""identifier"": ""Provider1"",
                                          ""provides"":   [ ""Virtual"" ],
                                          ""install"":    [
                                              {
                                                  ""find"":       ""DogeCoinFlag"",
                                                  ""install_to"": ""GameData"",
                                                  ""as"":         ""Provider1""
                                              }
                                          ]
                                      }",
                                      @"{
                                          ""identifier"": ""Provider2"",
                                          ""provides"":   [ ""Virtual"" ],
                                          ""install"":    [
                                              {
                                                  ""find"":       ""DogeCoinFlag"",
                                                  ""install_to"": ""GameData"",
                                                  ""as"":         ""Provider2""
                                              }
                                          ]
                                      }")
                                      .ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var manager  = new GameInstanceManager(user, config))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            {
                manager.SetCurrentInstance(inst.KSP);
                var opts = new InstallOptions()
                {
                    modules = new List<string> { "InstallingMod" },
                };
                ICommand cmd = new Install(manager, repoData.Manager, user);

                // Act
                foreach (var module in regMgr.registry.CompatibleModules(inst.KSP.StabilityToleranceConfig,
                                                                         inst.KSP.VersionCriteria()))
                {
                    manager.Cache!.Store(module, TestData.DogeCoinFlagZip(), null);
                }
                cmd.RunCommand(inst.KSP, opts);

                // Assert
                Assert.Multiple(() =>
                {
                    CollectionAssert.IsEmpty(user.RaisedErrors);
                    Assert.IsTrue(asked);
                    CollectionAssert.AreEqual(new string[]
                                              {
                                                  "A mod or modpack requires Virtual, which can be provided by multiple mods.",
                                                  "",
                                                  "Which Virtual provider would you like to install?",
                                              },
                                              question?.Split(new string[] { "\r\n" },
                                                              StringSplitOptions.None));
                    CollectionAssert.AreEquivalent(expectedInstalled,
                                                   regMgr.registry.InstalledModules.Select(im => im.identifier));
                });
            }
        }
    }
}
