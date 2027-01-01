using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using ICSharpCode.SharpZipLib.Zip;
using Newtonsoft.Json.Linq;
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

        // CWAN fork: --headless never installs without a needed mod

        [TestCase("depends",    TestName = "RunCommand_HeadlessChoice_StopsAndInstallsNothing")]
        [TestCase("recommends", TestName = "RunCommand_HeadlessChoiceInRecommends_StillInstalls")]
        public void RunCommand_HeadlessChoice(string relationship)
        {
            var choice = new JObject()
            {
                { "any_of", new JArray(EditionCatalog.Need("One"), EditionCatalog.Need("Two")) },
            };
            var pack = relationship == "depends"
                           ? EditionCatalog.Mod("Pack", "1.0", choice)
                           : EditionCatalog.Recommending("Pack", choice);
            HeadlessInstall(new string[]
                            {
                                EditionCatalog.Mod("One", "1.0"),
                                EditionCatalog.Mod("Two", "1.0"),
                                pack,
                            },
                            (result, user, installed) =>
            {
                if (relationship == "depends")
                {
                    Assert.AreEqual(Exit.ERROR, result);
                    CollectionAssert.IsEmpty(installed);
                    CollectionAssert.AreEqual(
                        new string[] { "Pack needs one of these mods: One, Two. Add the one you want to the command. Nothing was changed." },
                        user.RaisedErrors);
                }
                else
                {
                    Assert.AreEqual(Exit.OK, result);
                    CollectionAssert.IsEmpty(user.RaisedErrors);
                    CollectionAssert.AreEquivalent(new string[] { "Pack" }, installed);
                }
            });
        }

        [Test]
        public void RunCommand_HeadlessEditionPair_InstallsAll()
            => HeadlessInstall(new string[]
                               {
                                   EditionCatalog.Mod("Pack", "1.0",
                                                      EditionCatalog.Pair(EditionCatalog.Script)),
                               },
                               (result, user, installed) =>
               {
                   Assert.AreEqual(Exit.OK, result);
                   CollectionAssert.IsEmpty(user.RaisedErrors);
                   CollectionAssert.AreEquivalent(
                       new string[] { "Pack", "BepInEx", "ModdingToolkit", "WobblyScript" },
                       installed);
               });

        // The needed mod is there, but too old: it's updated along and stays auto-installed
        [Test]
        public void RunCommand_HeadlessEditionPairTooOld_UpdatesAndStaysAutoInstalled()
            => HeadlessInstall(new string[]
                               {
                                   EditionCatalog.Mod("Pack", "1.0",
                                                      EditionCatalog.Pair(EditionCatalog.Script, "1.2"),
                                                      EditionCatalog.Pair(EditionCatalog.Utilities)),
                               },
                               (result, user, installed) =>
               {
                   Assert.AreEqual(Exit.OK, result, string.Join("; ", user.RaisedErrors));
                   CollectionAssert.AreEquivalent(
                       new string[] { "Pack", "BepInEx", "ModdingToolkit", "WobblyScript",
                                      "WobblyScript-Utilities" },
                       installed);
               },
               (inst, registry) =>
               {
                   foreach (var (ident, version) in new (string, string)[]
                            {
                                ("BepInEx", "5.4"), ("ModdingToolkit", "0.7.2"), ("WobblyScript", "1.1"),
                            })
                   {
                       registry.RegisterModule(registry.GetModuleByVersion(ident, version)!,
                                               Array.Empty<string>(), inst, true);
                   }
               },
               (inst, registry) =>
               {
                   Assert.AreEqual("1.2", registry.InstalledModule("WobblyScript")!.Module.version.ToString());
                   // Updated along, but still there only because others need it
                   Assert.IsTrue(registry.InstalledModule("WobblyScript")!.AutoInstalled);
               });

        // An update of a pack that needs one more mod: brings only that, the rest stays as it is
        [Test]
        public void UpgradeCommand_HeadlessPackNeedsAnotherPair_AddsOnlyThat()
            => HeadlessInstall(new string[]
                               {
                                   EditionCatalog.Mod("Pack", "1.0", EditionCatalog.Pair(EditionCatalog.Script)),
                                   EditionCatalog.Mod("Pack", "2.0", EditionCatalog.Pair(EditionCatalog.Script),
                                                                     EditionCatalog.Pair(EditionCatalog.Utilities)),
                               },
                               (result, user, installed) =>
               {
                   Assert.AreEqual(Exit.OK, result, string.Join("; ", user.RaisedErrors));
                   CollectionAssert.AreEquivalent(
                       new string[] { "Pack", "BepInEx", "ModdingToolkit", "WobblyScript",
                                      "WobblyScript-Utilities" },
                       installed);
               },
               (inst, registry) =>
               {
                   foreach (var (ident, version) in new (string, string)[]
                            {
                                ("BepInEx", "5.4"), ("ModdingToolkit", "0.7.2"), ("WobblyScript", "1.1"),
                                ("Pack", "1.0"),
                            })
                   {
                       registry.RegisterModule(registry.GetModuleByVersion(ident, version)!,
                                               Array.Empty<string>(), inst, ident != "Pack");
                   }
               },
               (inst, registry) =>
               {
                   Assert.AreEqual("2.0", registry.InstalledModule("Pack")!.Module.version.ToString());
                   Assert.AreEqual("1.1", registry.InstalledModule("WobblyScript")!.Module.version.ToString());
                   Assert.IsTrue(registry.InstalledModule("WobblyScript")!.AutoInstalled);
               },
               (inst, manager, repoData, user) =>
                   new Upgrade(manager, repoData, user).RunCommand(
                       inst, new UpgradeOptions() { modules = new List<string> { "Pack" } }));

        // CWAN fork: a WobblyScript DLL put there by hand satisfies either edition, and stays as it is

        [TestCase("BepInEx/plugins/WobblyScript.dll",              true),
         TestCase("BepInEx/plugins/WobblyScript.dll",              false),
         TestCase("BepInEx/plugins/WobblyScript/WobblyScript.dll", true),
         TestCase("BepInEx/plugins/WobblyScript/WobblyScript.dll", false)]
        public void RunCommand_EditionPairWithHandDll_InstallsPackAndKeepsDll(string dll, bool headless)
            => HeadlessInstall(new string[]
                               {
                                   EditionCatalog.Mod("Pack", "1.0",
                                                      EditionCatalog.Pair(EditionCatalog.Script, "1.2")),
                               },
                               (result, user, installed) =>
               {
                   Assert.AreEqual(Exit.OK, result, string.Join("; ", user.RaisedErrors));
                   CollectionAssert.IsEmpty(user.RaisedErrors);
                   CollectionAssert.IsEmpty(user.RaisedSelectionDialogs);
                   CollectionAssert.AreEquivalent(new string[] { "Pack" }, installed);
               },
               (inst, registry) => WriteHandDll(inst, dll),
               (inst, registry) => Assert.AreEqual("by hand", File.ReadAllText(inst.ToAbsoluteGameDir(dll))),
               headless: headless);

        // CWAN fork: over a DLL put there by hand, installing the mod itself doesn't crash. In the
        // mod's own folder the DLL is replaced, anywhere else the player is told where it is.
        [TestCase("BepInEx/plugins/WobblyScript.dll",              true,  false),
         TestCase("BepInEx/plugins/WobblyScript.dll",              false, false),
         TestCase("BepInEx/plugins/WobblyScript/WobblyScript.dll", true,  true),
         TestCase("BepInEx/plugins/WobblyScript/WobblyScript.dll", false, true)]
        public void RunCommand_InstallOverHandDll(string dll, bool headless, bool replaced)
        {
            // Newer than the catalog's metapackages, and with a file of its own
            var script = JObject.Parse(EditionCatalog.WithFiles(EditionCatalog.Script));
            script["version"] = "1.3";
            script.Add("install", new JArray(new JObject()
            {
                { "find",       EditionCatalog.Script },
                { "install_to", "BepInEx/plugins" },
            }));
            HeadlessInstall(
                new string[] { script.ToString() },
                (result, user, installed) =>
                {
                    var errors = string.Join("; ", user.RaisedErrors);
                    if (replaced)
                    {
                        Assert.AreEqual(Exit.OK, result, errors);
                        CollectionAssert.Contains(installed, EditionCatalog.Script);
                    }
                    else
                    {
                        Assert.AreEqual(Exit.ERROR, result, errors);
                        StringAssert.Contains("WobblyScript.dll", errors);
                        CollectionAssert.IsEmpty(installed);
                    }
                },
                (inst, registry) => WriteHandDll(inst, dll),
                (inst, registry) => Assert.AreEqual(replaced ? "from the catalog" : "by hand",
                                                    File.ReadAllText(inst.ToAbsoluteGameDir(dll))),
                (inst, manager, repoData, user) =>
                {
                    using (var dir = new TemporaryDirectory())
                    {
                        var zip = Path.Combine(dir, "script.zip");
                        using (var output = new ZipOutputStream(File.Create(zip)))
                        {
                            output.PutNextEntry(new ZipEntry("WobblyScript/WobblyScript.dll"));
                            var data = System.Text.Encoding.ASCII.GetBytes("from the catalog");
                            output.Write(data, 0, data.Length);
                            output.CloseEntry();
                        }
                        manager.Cache!.Store(CkanModule.FromJson(script.ToString()), zip, null);
                    }
                    return new Install(manager, repoData, user).RunCommand(
                        inst, new InstallOptions()
                        {
                            modules = new List<string> { EditionCatalog.Script },
                        });
                },
                headless);
        }

        private static void WriteHandDll(CKAN.GameInstance inst, string relPath)
        {
            var path = inst.ToAbsoluteGameDir(relPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "by hand");
        }

        private static void HeadlessInstall(string[]                                  more,
                                            Action<int, CapturingUser, string[]>      assert,
                                            Action<CKAN.GameInstance, CKAN.Registry>? before = null,
                                            Action<CKAN.GameInstance, CKAN.Registry>? after  = null,
                                            Func<CKAN.GameInstance, GameInstanceManager,
                                                 RepositoryDataManager, IUser, int>?  run    = null,
                                            bool                                      headless = true)
        {
            var user = new CapturingUser(headless, q => true, (msg, objs) => -1);
            using (var gameDir  = new TemporaryDirectory())
            using (var repo     = new TemporaryRepository(EditionCatalog.Mods.Concat(more).ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                EditionCatalog.MakeInstall(gameDir, false);
                var inst = new CKAN.GameInstance(new CKAN.Games.WobblyLife.WobblyLife(), gameDir, "editions");
                try
                {
                    using (var config  = new FakeConfiguration(inst, inst.Name))
                    using (var manager = new GameInstanceManager(user, config))
                    using (var regMgr  = RegistryManager.Instance(inst, repoData.Manager,
                                                                  new Repository[] { repo.repo }))
                    {
                        manager.SetCurrentInstance(inst);
                        regMgr.ScanDlc();
                        before?.Invoke(inst, regMgr.registry);
                        var result = run?.Invoke(inst, manager, repoData.Manager, user)
                                     ?? new Install(manager, repoData.Manager, user).RunCommand(
                                            inst, new InstallOptions()
                                            {
                                                modules = new List<string> { "Pack" },
                                            });
                        assert(result, user,
                               regMgr.registry.InstalledModules
                                              .Where(m => !m.Module.IsDLC)
                                              .Select(m => m.identifier)
                                              .ToArray());
                        after?.Invoke(inst, regMgr.registry);
                    }
                }
                finally
                {
                    RegistryManager.DisposeInstance(inst);
                }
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
