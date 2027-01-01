using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using NUnit.Framework;
using ICSharpCode.SharpZipLib.Zip;

using CKAN;
using CKAN.IO;
using CKAN.Versioning;
using CKAN.Games.WobblyLife;
using CKAN.Games.WobblyLife.DLC;
using Tests.Core.Configuration;
using Tests.Core.Relationships;
using Tests.Data;

namespace Tests.Core.Games
{
    [TestFixture]
    public class WobblyLifeTests
    {
        [Test]
        public void GameInFolder_VanillaInstall_True()
        {
            using (var dir = new TemporaryDirectory())
            {
                MakeVanillaInstall(dir);
                Assert.IsTrue(new WobblyLife().GameInFolder(dir.Directory));
            }
        }

        [Test]
        public void GameInFolder_NoDataFolder_False()
        {
            using (var dir = new TemporaryDirectory())
            {
                File.WriteAllText(Path.Combine(dir, "Wobbly Life.exe"), "");
                Assert.IsFalse(new WobblyLife().GameInFolder(dir.Directory));
            }
        }

        [Test]
        public void GameInFolder_KSPInstall_False()
        {
            Assert.IsFalse(new WobblyLife().GameInFolder(new DirectoryInfo(TestData.good_ksp_dir())));
        }

        [TestCase("STANDALONEWINDOWS64_1.2.0.0-e212af2372d\r\n", "1.2.0.0"),
         TestCase("STANDALONEWINDOWS64_1.0.0.5-0123abcdef",      "1.0.0.5"),
         TestCase("STANDALONEWINDOWS64_0.9.6.5-0123abcdef\n",    "0.9.6.5"),
         TestCase("1.1.0.0\n",                                   "1.1.0.0")]
        public void DetectVersion_VersionTxt_KeepsAllFourParts(string versionTxt, string expected)
        {
            using (var dir = new TemporaryDirectory())
            {
                MakeVanillaInstall(dir, versionTxt);
                Assert.AreEqual(GameVersion.Parse(expected),
                                new WobblyLife().DetectVersion(dir.Directory));
            }
        }

        [Test]
        public void DetectVersion_FakeInstanceExe_ReadsExeText()
        {
            using (var dir = new TemporaryDirectory())
            {
                Directory.CreateDirectory(Path.Combine(dir, "Wobbly Life_Data"));
                File.WriteAllText(Path.Combine(dir, "Wobbly Life.exe"), "1.0.0.4");
                Assert.AreEqual(GameVersion.Parse("1.0.0.4"),
                                new WobblyLife().DetectVersion(dir.Directory));
            }
        }

        [TestCase(null),
         TestCase("garbage")]
        public void DetectVersion_NoVersionFound_LatestKnown(string? versionTxt)
        {
            using (var dir = new TemporaryDirectory())
            {
                MakeVanillaInstall(dir, versionTxt);
                var game = new WobblyLife();
                Assert.AreEqual(game.KnownVersions.Max(),
                                game.DetectVersion(dir.Directory));
            }
        }

        [Test]
        public void DetectVersion_NoVersionFoundUnsortedBuildMap_HighestKnown()
        {
            using (var dir = new TemporaryDirectory())
            {
                MakeVanillaInstall(dir, null);
                var game = new WobblyLife();
                var highest = game.KnownVersions.Max();
                // A hand-edited builds.json with an old version appended
                game.KnownVersions.Add(GameVersion.Parse("0.9.4.0"));
                Assert.AreNotEqual(highest, game.KnownVersions.Last());

                Assert.AreEqual(highest, game.DetectVersion(dir.Directory));
            }
        }

        [Test]
        public void EmbeddedGameVersions_FourPartsInOrder()
        {
            var versions = new WobblyLife().EmbeddedGameVersions;
            Assert.IsTrue(versions.All(v => v.IsFullyDefined));
            CollectionAssert.IsOrdered(versions);
            CollectionAssert.Contains(versions, GameVersion.Parse("1.0.0.5"));
            CollectionAssert.Contains(versions, GameVersion.Parse("1.2.0.0"));
        }

        [TestCase("1.2.0.0"),
         TestCase("1.0.0.5"),
         TestCase("0.9.6.5")]
        public void DefaultCompatibleVersions_OnlyTheExactVersion(string installed)
        {
            // GameVersionCriteria always includes the installed version itself (D27)
            CollectionAssert.IsEmpty(new WobblyLife().DefaultCompatibleVersions(GameVersion.Parse(installed)));
        }

        [TestCase(@"""ksp_version"": ""1.2.0.0""",     "1.2.0.0", new string[] { },      ExpectedResult = true),
         TestCase(@"""ksp_version"": ""1.2.0.0""",     "1.2.0.1", new string[] { },      ExpectedResult = false),
         TestCase(@"""ksp_version"": ""1.2.0.5""",     "1.2.0.0", new string[] { },      ExpectedResult = false),
         TestCase(@"""ksp_version"": ""1.2.0.0""",     "1.2.0.1", new string[] { "1.2" }, ExpectedResult = true),
         TestCase(@"""ksp_version"": ""1.2.0.0""",     "1.3.0.0", new string[] { "1.3" }, ExpectedResult = false),
         TestCase(@"""ksp_version"": ""1.2""",         "1.2.0.5", new string[] { },      ExpectedResult = true),
         TestCase(@"""ksp_version_min"": ""1.0.0.4"", ""ksp_version_max"": ""1.0.0.5""",
                  "1.0.0.5", new string[] { }, ExpectedResult = true),
         TestCase(@"""ksp_version_min"": ""1.0.0.4"", ""ksp_version_max"": ""1.0.0.5""",
                  "1.0.0.3", new string[] { }, ExpectedResult = false),
         TestCase(@"""ksp_version_min"": ""1.0.0.4"", ""ksp_version_max"": ""1.0.0.5""",
                  "1.1.0.0", new string[] { }, ExpectedResult = false),
         TestCase(@"""ksp_version_min"": ""1.0.0.4""",
                  "1.2.0.0", new string[] { }, ExpectedResult = true),
        ]
        public bool IsCompatible_FourPartVersions_MatchesExactly(string   compatJson,
                                                                 string   installed,
                                                                 string[] compatibleVersions)
        {
            // Arrange
            var module = CkanModule.FromJson(RelationshipResolverTests.MergeWithDefaults(
                $@"{{ ""identifier"": ""FourPartMod"", {compatJson} }}"));
            var crit = new GameVersionCriteria(GameVersion.Parse(installed),
                                               compatibleVersions.Select(GameVersion.Parse)
                                                                 .ToList());

            // Act
            return module.IsCompatible(crit);
        }

        [TestCase(@"""ksp_version"": ""1.2.0.0""",
                  @"""install_to"": ""BepInEx/plugins"""),
         TestCase(@"""ksp_version_min"": ""1.0.0.4"", ""ksp_version_max"": ""1.2.0.0""",
                  @"""install_to"": ""BepInEx/plugins/MyMod"""),
         TestCase(@"""ksp_version"": ""1.2""",
                  @"""install_to"": ""BepInEx/patchers"""),
         TestCase(@"""ksp_version"": ""any""",
                  @"""install_to"": ""GameRoot"""),
         TestCase(@"""ksp_version"": ""1.2""",
                  @"""install_to"": ""CWAN/scripts"""),
        ]
        public void Schema_WobblyLifeModule_Valid(string compatJson, string installToJson)
        {
            var errors = CKANSchema.schema!.Validate(SchemaTestModule(compatJson, installToJson));
            CollectionAssert.IsEmpty(errors, string.Join(Environment.NewLine, errors));
        }

        [TestCase(@"""ksp_version"": ""1.2.0.0.0""",
                  @"""install_to"": ""BepInEx/plugins"""),
         TestCase(@"""ksp_version"": ""1.2.0.0""",
                  @"""install_to"": ""BepInEx/config"""),
         TestCase(@"""ksp_version"": ""1.2.0.0""",
                  @"""install_to"": ""BepInEx/patchers/MyMod"""),
         TestCase(@"""ksp_version"": ""1.2.0.0""",
                  @"""install_to"": ""CWAN/scripts/football"""),
         TestCase(@"""ksp_version"": ""1.2.0.0""",
                  @"""install_to"": ""CWAN/scripts-dev"""),
        ]
        public void Schema_BadWobblyLifeModule_Invalid(string compatJson, string installToJson)
        {
            CollectionAssert.IsNotEmpty(CKANSchema.schema!.Validate(SchemaTestModule(compatJson, installToJson)));
        }

        // GameInstance.PlayGame splits the command line on spaces before calling AdjustCommandLine
        [TestCase("Wobbly Life.exe",                            ExpectedResult = "Wobbly Life.exe"),
         TestCase("./Wobbly Life.exe -screen-fullscreen 0",     ExpectedResult = "./Wobbly Life.exe|-screen-fullscreen|0"),
         TestCase("Wobbly Life_EOS.exe",                        ExpectedResult = "Wobbly Life_EOS.exe"),
         TestCase("./Wobbly Life_EOS.exe -screen-fullscreen 0", ExpectedResult = "./Wobbly Life_EOS.exe|-screen-fullscreen|0"),
         TestCase("wine ./Wobbly Life.exe",                     ExpectedResult = "wine|\"./Wobbly Life.exe\""),
         TestCase("gamemoderun ./Wobbly Life_EOS.exe -x",       ExpectedResult = "gamemoderun|\"./Wobbly Life_EOS.exe\"|-x"),
         TestCase("steam://rungameid/1211020",                  ExpectedResult = "steam://rungameid/1211020"),
         TestCase("NotWobbly Life.exe",                         ExpectedResult = "NotWobbly|Life.exe"),
         TestCase("Wobbly Life_Other.exe",                      ExpectedResult = "Wobbly|Life_Other.exe"),
        ]
        public string AdjustCommandLine_SplitExeName_Rejoined(string command)
            => string.Join("|", new WobblyLife().AdjustCommandLine(command.Split(' '), null));

        [TestCase(true,  ExpectedResult = "Wobbly Life_EOS.exe|Wobbly Life.exe"),
         TestCase(false, ExpectedResult = "Wobbly Life.exe")]
        public string DefaultCommandLines_EditionsPresent_OnePerEditionCrossplayFirst(bool withEos)
        {
            using (var dir = new TemporaryDirectory())
            {
                File.WriteAllText(Path.Combine(dir, "Wobbly Life.exe"), "");
                if (withEos)
                {
                    File.WriteAllText(Path.Combine(dir, "Wobbly Life_EOS.exe"), "");
                }
                // No Steam library, so no steam:// URLs
                var cmdLines = new WobblyLife().DefaultCommandLines(new SteamLibrary(null),
                                                                    new DirectoryInfo(dir));
                var prefix = Platform.IsWindows ? "" : "./";
                Assert.That(cmdLines, Has.All.StartsWith(prefix));
                return string.Join("|", cmdLines.Select(c => c.Substring(prefix.Length)));
            }
        }

        [TestCase("Wobbly Life_EOS.exe",                    ExpectedResult = "Crossplay"),
         TestCase("./Wobbly Life_EOS.exe -screen-width 1", ExpectedResult = "Crossplay"),
         TestCase("Wobbly Life.exe",                        ExpectedResult = "Steam Workshop"),
         TestCase("wine ./Wobbly Life.exe",                 ExpectedResult = "Steam Workshop"),
         TestCase("steam://rungameid/1211020",              ExpectedResult = null)]
        public string? EditionName_CommandLine_SteamsName(string cmdLine)
            => WobblyLife.EditionName(cmdLine);

        // CWAN fork: only a line that is just the exe loses its command in the Play menu
        [TestCase("Wobbly Life.exe",                     ExpectedResult = "Steam Workshop"),
         TestCase("./Wobbly Life_EOS.exe",               ExpectedResult = "Crossplay"),
         TestCase(" Wobbly Life.exe ",                   ExpectedResult = "Steam Workshop"),
         TestCase("Wobbly Life.exe -screen-width 1",     ExpectedResult = null),
         TestCase("wine ./Wobbly Life.exe",              ExpectedResult = null),
         TestCase("steam://rungameid/1211020",           ExpectedResult = null)]
        public string? PlainEdition_OnlyTheExe(string cmdLine)
            => WobblyLife.PlainEdition(cmdLine);

        [TestCase("wine ./Wobbly Life.exe -screen-fullscreen 0",
                  "wine", @"""./Wobbly Life.exe"" -screen-fullscreen 0"),
         TestCase("./Wobbly Life_EOS.exe -screen-fullscreen 0",
                  "./Wobbly Life_EOS.exe", "-screen-fullscreen 0")]
        public void AdjustCommandLine_AsPlayGameUsesIt_ExeStaysOneArgument(string command,
                                                                            string expectedFileName,
                                                                            string expectedArguments)
        {
            // Act, the way GameInstance.PlayGame builds its ProcessStartInfo
            var split = new WobblyLife().AdjustCommandLine(command.Split(' '), null);

            // Assert
            Assert.AreEqual(expectedFileName,  split[0]);
            Assert.AreEqual(expectedArguments, string.Join(" ", split.Skip(1)));
        }

        [Test]
        public void AllowInstallationIn_Patchers_AllowedButConfigIsNot()
        {
            var game = new WobblyLife();
            Assert.IsTrue(game.AllowInstallationIn("BepInEx/patchers", out string? path));
            Assert.AreEqual("BepInEx/patchers", path);
            Assert.IsFalse(game.AllowInstallationIn("BepInEx/config", out _));
            Assert.IsFalse(game.AllowInstallationIn("BepInEx", out _));
        }

        [Test]
        public void AllowInstallationIn_Scripts_OnlyTheFolderItself()
        {
            var game = new WobblyLife();
            Assert.IsTrue(game.AllowInstallationIn("CWAN/scripts", out string? path));
            Assert.AreEqual("CWAN/scripts", path);
            Assert.IsFalse(game.AllowInstallationIn("CWAN", out _));
            Assert.IsFalse(game.AllowInstallationIn("CWAN/scripts/x", out _));
            Assert.IsFalse(game.AllowInstallationIn("CWAN/scripts-dev", out _));
        }

        [Test]
        public void IsReservedDirectory_ScriptFolders()
        {
            var game = new WobblyLife();
            using (var gameDir = new TemporaryDirectory())
            {
                MakeVanillaInstall(gameDir);
                var inst = new CKAN.GameInstance(game, gameDir, "scripts");
                bool Reserved(string rel)
                    => game.IsReservedDirectory(
                           inst, CKANPathUtils.NormalizePath(Path.Combine(inst.GameDir, rel)));

                Assert.IsTrue(Reserved("CWAN/scripts"));
                Assert.IsTrue(Reserved("CWAN/scripts-dev"));
                Assert.IsFalse(Reserved("CWAN/scripts/football"));
            }
        }

        [Test]
        public void Install_ScriptPack_GoesToTheScriptsFolder()
            => WithScriptPack((gameDir, installer, regMgr, install) =>
            {
                DirectoryAssert.DoesNotExist(Path.Combine(gameDir, "CWAN", "scripts"));

                install();

                FileAssert.Exists(Path.Combine(gameDir, "CWAN", "scripts", "football",
                                               "wobblyscript.json"));
                FileAssert.Exists(Path.Combine(gameDir, "CWAN", "scripts", "football",
                                               "server", "main.lua"));
            });

        [Test]
        public void UninstallList_LastPackBesideHandMadeOne_NothingOffered()
            => WithScriptPack((gameDir, installer, regMgr, install) =>
            {
                install();
                var mine = Path.Combine(gameDir, "CWAN", "scripts", "mine", "server", "main.lua");
                Directory.CreateDirectory(Path.GetDirectoryName(mine)!);
                File.WriteAllText(mine, "-- mine");

                HashSet<string>? possibleConfigOnlyDirs = null;
                installer.UninstallList(new string[] { "GameMode-Test" },
                                        ref possibleConfigOnlyDirs, regMgr,
                                        ConfirmPrompt: false);

                CollectionAssert.IsEmpty(possibleConfigOnlyDirs ?? new HashSet<string>());
                Assert.AreEqual("-- mine", File.ReadAllText(mine));
                DirectoryAssert.DoesNotExist(Path.Combine(gameDir, "CWAN", "scripts", "football"));
            });

        [Test]
        public void UninstallList_PlayersFileInThePack_OnlyThatFolderOffered()
            => WithScriptPack((gameDir, installer, regMgr, install) =>
            {
                install();
                var notes = Path.Combine(gameDir, "CWAN", "scripts", "football", "notes.txt");
                File.WriteAllText(notes, "my notes");

                HashSet<string>? possibleConfigOnlyDirs = null;
                installer.UninstallList(new string[] { "GameMode-Test" },
                                        ref possibleConfigOnlyDirs, regMgr,
                                        ConfirmPrompt: false);

                CollectionAssert.AreEqual(
                    new string[] { "CWAN/scripts/football" },
                    (possibleConfigOnlyDirs ?? new HashSet<string>())
                        .Select(d => CKANPathUtils.ToRelative(CKANPathUtils.NormalizePath(d), gameDir)));
                Assert.AreEqual("my notes", File.ReadAllText(notes));
            });

        /// <summary>A Steam install and a script pack that can be installed into it</summary>
        private static void WithScriptPack(Action<string, ModuleInstaller, RegistryManager, Action> test)
        {
            var user = new NullUser();
            using (var gameDir  = new TemporaryDirectory())
            using (var zipDir   = new TemporaryDirectory())
            using (var cacheDir = new TemporaryDirectory())
            {
                MakeVanillaInstall(gameDir);
                var zip = Path.Combine(zipDir, "GameMode-Test.zip");
                WriteZip(zip, "football/wobblyscript.json", "football/server/main.lua");
                using (var repo = new TemporaryRepository(RelationshipResolverTests.MergeWithDefaults(
                           @"{
                               ""identifier"":  ""GameMode-Test"",
                               ""version"":     ""1.0"",
                               ""download"":    ""https://example.com/GameMode-Test.zip"",
                               ""ksp_version"": ""any"",
                               ""install"": [
                                   { ""find"": ""football"", ""install_to"": ""CWAN/scripts"" }
                               ]
                           }")))
                using (var repoData = new TemporaryRepositoryData(user, repo.repo))
                {
                    var inst = new CKAN.GameInstance(new WobblyLife(), gameDir, "scripts");
                    try
                    {
                        using (var config = new FakeConfiguration(inst, inst.Name))
                        using (var regMgr = RegistryManager.Instance(inst, repoData.Manager,
                                                                     new Repository[] { repo.repo }))
                        using (var cache  = new NetModuleCache(cacheDir))
                        {
                            var pack = regMgr.registry.LatestAvailable("GameMode-Test",
                                                                       inst.StabilityToleranceConfig,
                                                                       inst.VersionCriteria())!;
                            cache.Store(pack, zip, null);
                            var installer = new ModuleInstaller(inst, cache, config, user);
                            test(gameDir, installer, regMgr, () =>
                            {
                                HashSet<string>? dirs = null;
                                installer.InstallList(new CkanModule[] { pack },
                                                      new RelationshipResolverOptions(inst.StabilityToleranceConfig),
                                                      regMgr, ref dirs,
                                                      ConfirmPrompt: false);
                            });
                        }
                    }
                    finally
                    {
                        RegistryManager.DisposeInstance(inst);
                    }
                }
            }
        }

        [Test]
        public void FakeInstance_FourPartVersion_DetectedWithAllFourParts()
        {
            // Arrange
            var user = new NullUser();
            using (var instDir = new TemporaryDirectory())
            using (var config  = new FakeConfiguration(new List<Tuple<string, string, string>>(),
                                                       null, null))
            using (var manager = new GameInstanceManager(user, config))
            {
                // Act
                var inst = manager.FakeInstance(new WobblyLife(), "fake", instDir,
                                                GameVersion.Parse("1.0.0.5"));

                // Assert
                Assert.AreEqual(GameVersion.Parse("1.0.0.5"), inst.Version());
                DirectoryAssert.Exists(Path.Combine(instDir, "BepInEx", "plugins"));
            }
        }

        [Test]
        public void InstallAndUninstall_VanillaFolderWithBepInExAndPlugin_OnlyCKANFolderLeft()
        {
            // Arrange
            var user = new NullUser();
            using (var gameDir  = new TemporaryDirectory())
            using (var zipDir   = new TemporaryDirectory())
            using (var cacheDir = new TemporaryDirectory())
            {
                MakeVanillaInstall(gameDir);
                var vanillaFiles = RelativeFiles(gameDir);

                // The layout of BepInEx_win_x64_5.4.23.x.zip
                var bepInExZip = Path.Combine(zipDir, "BepInEx.zip");
                WriteZip(bepInExZip,
                         ".doorstop_version",
                         "changelog.txt",
                         "doorstop_config.ini",
                         "winhttp.dll",
                         "BepInEx/core/0Harmony.dll",
                         "BepInEx/core/BepInEx.dll",
                         "BepInEx/core/BepInEx.Preloader.dll");
                var pluginZip = Path.Combine(zipDir, "TestPlugin.zip");
                WriteZip(pluginZip,
                         "TestPlugin/TestPlugin.dll",
                         "TestPlugin/README.md",
                         "patchers/TestPatcher.dll");

                using (var repo = new TemporaryRepository(RelationshipResolverTests.MergeWithDefaults(
                           @"{
                               ""identifier"":  ""BepInEx"",
                               ""version"":     ""5.4.23.3"",
                               ""download"":    ""https://example.com/BepInEx.zip"",
                               ""ksp_version"": ""any"",
                               ""install"": [
                                   { ""file"": ""winhttp.dll"",         ""install_to"": ""GameRoot"" },
                                   { ""file"": ""doorstop_config.ini"", ""install_to"": ""GameRoot"" },
                                   { ""file"": "".doorstop_version"",   ""install_to"": ""GameRoot"" },
                                   { ""find"": ""BepInEx"",             ""install_to"": ""GameRoot"",
                                     ""include_only"": [ ""core"" ] }
                               ]
                           }",
                           @"{
                               ""identifier"":  ""TestPlugin"",
                               ""version"":     ""1.0"",
                               ""download"":    ""https://example.com/TestPlugin.zip"",
                               ""ksp_version"": ""1.2.0.0"",
                               ""depends"":     [ { ""name"": ""BepInEx"" } ],
                               ""install"": [
                                   { ""find"": ""TestPlugin"",               ""install_to"": ""BepInEx/plugins"" },
                                   { ""file"": ""patchers/TestPatcher.dll"", ""install_to"": ""BepInEx/patchers"" }
                               ]
                           }").ToArray()))
                using (var repoData = new TemporaryRepositoryData(user, repo.repo))
                {
                    var inst = new CKAN.GameInstance(new WobblyLife(), gameDir, "vanilla");
                    try
                    {
                        using (var config = new FakeConfiguration(inst, inst.Name))
                        using (var regMgr = RegistryManager.Instance(inst, repoData.Manager,
                                                                     new Repository[] { repo.repo }))
                        using (var cache  = new NetModuleCache(cacheDir))
                        {
                            Assert.AreEqual(GameVersion.Parse("1.2.0.0"), inst.Version());
                            // No BepInEx folder yet, scanning must cope
                            Assert.DoesNotThrow(() => regMgr.ScanUnmanagedFiles());

                            var bepInEx = regMgr.registry.LatestAvailable("BepInEx",
                                                                          inst.StabilityToleranceConfig,
                                                                          inst.VersionCriteria())!;
                            var plugin  = regMgr.registry.LatestAvailable("TestPlugin",
                                                                          inst.StabilityToleranceConfig,
                                                                          inst.VersionCriteria())!;
                            Assert.IsNotNull(bepInEx);
                            Assert.IsNotNull(plugin);
                            cache.Store(bepInEx, bepInExZip, null);
                            cache.Store(plugin,  pluginZip,  null);
                            var installer = new ModuleInstaller(inst, cache, config, user);
                            HashSet<string>? possibleConfigOnlyDirs = null;

                            // Act
                            installer.InstallList(new CkanModule[] { plugin },
                                                  new RelationshipResolverOptions(inst.StabilityToleranceConfig),
                                                  regMgr, ref possibleConfigOnlyDirs,
                                                  ConfirmPrompt: false);

                            // Assert
                            CollectionAssert.AreEquivalent(
                                vanillaFiles.Concat(new string[]
                                {
                                    ".doorstop_version",
                                    "doorstop_config.ini",
                                    "winhttp.dll",
                                    "BepInEx/core/0Harmony.dll",
                                    "BepInEx/core/BepInEx.dll",
                                    "BepInEx/core/BepInEx.Preloader.dll",
                                    "BepInEx/plugins/TestPlugin/TestPlugin.dll",
                                    "BepInEx/plugins/TestPlugin/README.md",
                                    "BepInEx/patchers/TestPatcher.dll",
                                }),
                                RelativeFiles(gameDir));
                            CollectionAssert.AreEquivalent(new string[] { "WobblyLife-Mono", "BepInEx", "TestPlugin" },
                                                           regMgr.registry.InstalledModules
                                                                          .Select(im => im.identifier));
                            // Files installed by CKAN are not reported as unmanaged
                            CollectionAssert.IsEmpty(inst.UnmanagedFiles(regMgr.registry)
                                                         .Except(vanillaFiles));

                            // Act
                            installer.UninstallList(new string[] { "TestPlugin", "BepInEx" },
                                                    ref possibleConfigOnlyDirs, regMgr,
                                                    ConfirmPrompt: false);

                            // Assert
                            CollectionAssert.AreEquivalent(vanillaFiles, RelativeFiles(gameDir));
                            // Only the detected Mono flavour is left
                            CollectionAssert.AreEquivalent(new string[] { "WobblyLife-Mono" },
                                                           regMgr.registry.InstalledModules
                                                                          .Select(im => im.identifier));
                            DirectoryAssert.DoesNotExist(Path.Combine(gameDir, "BepInEx", "core"));
                            DirectoryAssert.DoesNotExist(Path.Combine(gameDir, "BepInEx", "patchers"));
                        }
                    }
                    finally
                    {
                        RegistryManager.DisposeInstance(inst);
                    }
                }
            }
        }

        [TestCase(new string[] { },       "1.0.0.5", "1.0.0.5", "v1.37"),
         TestCase(new string[] { "1.0" }, "1",       "1.0",     "v1.37")]
        public void GenerateModpack_FourPartVersion_KeepsFourthNumber(string[] compatibleVersions,
                                                                      string   expectedMin,
                                                                      string   expectedMax,
                                                                      string   expectedSpecVersion)
        {
            // Arrange
            var user = new NullUser();
            using (var gameDir  = new TemporaryDirectory())
            using (var repo     = new TemporaryRepository())
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                MakeVanillaInstall(gameDir, "STANDALONEWINDOWS64_1.0.0.5-0123abcdef");
                var inst = new CKAN.GameInstance(new WobblyLife(), gameDir, "modpack");
                try
                {
                    inst.SetCompatibleVersions(compatibleVersions.Select(GameVersion.Parse)
                                                                 .ToList());
                    using (var regMgr = RegistryManager.Instance(inst, repoData.Manager,
                                                                 new Repository[] { repo.repo }))
                    {
                        // Act
                        var modpack = regMgr.GenerateModpack();

                        // Assert
                        Assert.AreEqual(GameVersion.Parse(expectedMin), modpack.ksp_version_min);
                        Assert.AreEqual(GameVersion.Parse(expectedMax), modpack.ksp_version_max);
                        Assert.AreEqual(expectedSpecVersion, modpack.spec_version?.ToString());
                    }
                }
                finally
                {
                    RegistryManager.DisposeInstance(inst);
                }
            }
        }

        [Test]
        public void FlavourDetectors_RegisteredWithGame()
        {
            CollectionAssert.AreEquivalent(
                new string[] { "WobblyLife-Mono", "WobblyLife-IL2CPP" },
                new WobblyLife().DlcDetectors.Select(d => d.IdentifierBaseName));
        }

        [Test]
        public void ScanDlc_MonoLayout_OnlyMonoFlavour()
        {
            CollectionAssert.AreEqual(new string[] { "WobblyLife-Mono" },
                            FlavourIdentifiers(dir => MakeVanillaInstall(dir)));
        }

        [Test]
        public void ScanDlc_Il2CppLayout_OnlyIl2CppFlavour()
        {
            CollectionAssert.AreEqual(new string[] { "WobblyLife-IL2CPP" },
                            FlavourIdentifiers(MakeIl2CppInstall));
        }

        [Test]
        public void ScanDlc_NeitherLayout_NoFlavour()
        {
            CollectionAssert.IsEmpty(FlavourIdentifiers(dir =>
            {
                MakeVanillaInstall(dir);
                File.Delete(Path.Combine(dir, "Wobbly Life_Data", "Managed", "Game.dll"));
            }));
        }

        [Test]
        public void IsInstalled_FlavourVersion_IsGameVersion()
        {
            using (var dir = new TemporaryDirectory())
            {
                MakeVanillaInstall(dir);
                var inst = new CKAN.GameInstance(new WobblyLife(), dir, "vanilla");
                Assert.IsTrue(new MonoFlavourDetector().IsInstalled(inst, out string? ident,
                                                                    out UnmanagedModuleVersion? ver));
                Assert.AreEqual("WobblyLife-Mono", ident);
                Assert.AreEqual("1.2.0.0", ver?.OriginalString);
                Assert.IsFalse(new Il2CppFlavourDetector().IsInstalled(inst, out _, out _));
            }
        }

        [TestCase(true,  "WobblyLife-Mono",   ExpectedResult = true),
         TestCase(true,  "WobblyLife-IL2CPP", ExpectedResult = false),
         TestCase(false, "WobblyLife-IL2CPP", ExpectedResult = true),
         TestCase(false, "WobblyLife-Mono",   ExpectedResult = false)]
        public bool Resolver_DependsOnFlavour_OnlyInstallableOnThatFlavour(bool   monoInstance,
                                                                          string flavour)
        {
            // Arrange
            var user = new NullUser();
            using (var gameDir = new TemporaryDirectory())
            {
                if (monoInstance)
                {
                    MakeVanillaInstall(gameDir);
                }
                else
                {
                    MakeIl2CppInstall(gameDir);
                }
                using (var repo = new TemporaryRepository(new string[]
                       {
                           RelationshipResolverTests.MergeWithDefaults($@"{{
                               ""identifier"":  ""FlavourMod"",
                               ""version"":     ""1.0"",
                               ""ksp_version"": ""1.2.0.0"",
                               ""depends"":     [ {{ ""name"": ""{flavour}"" }} ]
                           }}")
                       }))
                using (var repoData = new TemporaryRepositoryData(user, repo.repo))
                {
                    var inst = new CKAN.GameInstance(new WobblyLife(), gameDir, "vanilla");
                    try
                    {
                        using (var regMgr = RegistryManager.Instance(inst, repoData.Manager,
                                                                     new Repository[] { repo.repo }))
                        {
                            regMgr.ScanDlc();
                            var mod = regMgr.registry.LatestAvailable("FlavourMod",
                                                                      inst.StabilityToleranceConfig,
                                                                      inst.VersionCriteria())!;

                            // Act
                            try
                            {
                                new RelationshipResolver(new CkanModule[] { mod }, null,
                                                         new RelationshipResolverOptions(inst.StabilityToleranceConfig),
                                                         regMgr.registry, inst.Game, inst.VersionCriteria());
                                return true;
                            }
                            catch (DependenciesNotSatisfiedKraken)
                            {
                                return false;
                            }
                        }
                    }
                    finally
                    {
                        RegistryManager.DisposeInstance(inst);
                    }
                }
            }
        }

        private static string[] FlavourIdentifiers(Action<string> makeInstall)
        {
            var user = new NullUser();
            using (var gameDir = new TemporaryDirectory())
            using (var repoData = new TemporaryRepositoryData(user))
            {
                makeInstall(gameDir);
                var inst = new CKAN.GameInstance(new WobblyLife(), gameDir, "flavour");
                try
                {
                    using (var regMgr = RegistryManager.Instance(inst, repoData.Manager))
                    {
                        regMgr.ScanDlc();
                        return regMgr.registry.InstalledDlc.Keys.ToArray();
                    }
                }
                finally
                {
                    RegistryManager.DisposeInstance(inst);
                }
            }
        }

        /// <summary>
        /// Lay out the parts of an Xbox app / Game Pass install that the flavour detector looks at.
        /// The real folder layout is unknown, so this is a vanilla install
        /// with the Mono assemblies swapped for the IL2CPP game library.
        /// </summary>
        private static void MakeIl2CppInstall(string dir)
        {
            MakeVanillaInstall(dir);
            foreach (var game in Directory.EnumerateFiles(dir, "Game.dll", SearchOption.AllDirectories))
            {
                File.Delete(game);
            }
            File.WriteAllBytes(Path.Combine(dir, "GameAssembly.dll"), new byte[16]);
        }

        /// <summary>
        /// Lay out the parts of a Steam install that the game definition looks at
        /// </summary>
        private static void MakeVanillaInstall(string  dir,
                                               string? versionTxt = "STANDALONEWINDOWS64_1.2.0.0-e212af2372d\r\n")
        {
            // Stand-ins for the Unity player, too big to pass for a fake instance's version file
            File.WriteAllBytes(Path.Combine(dir, "Wobbly Life.exe"),     new byte[1024]);
            File.WriteAllBytes(Path.Combine(dir, "Wobbly Life_EOS.exe"), new byte[1024]);
            File.WriteAllBytes(Path.Combine(dir, "UnityPlayer.dll"),     new byte[16]);
            File.WriteAllText(Path.Combine(dir, "steam_appid.txt"), "1211020");
            foreach (var managed in new string[] { "Wobbly Life_Data", "Wobbly Life_EOS_Data" })
            {
                Directory.CreateDirectory(Path.Combine(dir, managed, "Managed"));
                File.WriteAllBytes(Path.Combine(dir, managed, "Managed", "Game.dll"), new byte[16]);
            }
            Directory.CreateDirectory(Path.Combine(dir, "MonoBleedingEdge"));
            if (versionTxt != null)
            {
                File.WriteAllText(Path.Combine(dir, "version.txt"), versionTxt);
            }
        }

        private static string[] RelativeFiles(string dir)
            => Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                        .Select(CKANPathUtils.NormalizePath)
                        .Select(f => CKANPathUtils.ToRelative(f, dir))
                        // The client's own folder (registry, history) is expected to appear
                        .Where(f => !f.StartsWith($"{CKAN.GameInstance.CkanDirName}/"))
                        .ToArray();

        private static void WriteZip(string path, params string[] entries)
        {
            using (var zos = new ZipOutputStream(File.Create(path)))
            {
                foreach (var name in entries)
                {
                    zos.PutNextEntry(new ZipEntry(name));
                    var bytes = System.Text.Encoding.UTF8.GetBytes(name);
                    zos.Write(bytes, 0, bytes.Length);
                    zos.CloseEntry();
                }
            }
        }

        private static string SchemaTestModule(string compatJson, string installToJson)
            => $@"{{
                ""spec_version"": ""v1.34"",
                ""identifier"":   ""WobblyMod"",
                ""name"":         ""Wobbly Mod"",
                ""abstract"":     ""A module for Wobbly Life"",
                ""author"":       ""Someone"",
                ""version"":      ""1.0.0"",
                ""license"":      ""MIT"",
                ""download"":     ""https://example.com/WobblyMod.zip"",
                {compatJson},
                ""install"": [ {{ ""find"": ""WobblyMod"", {installToJson} }} ]
            }}";
    }
}
