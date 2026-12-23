using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using NUnit.Framework;

using CKAN;
using CKAN.Games.WobblyLife;
using CKAN.Instances;
using CKAN.IO;
using CKAN.Versioning;

using Tests.Core.Configuration;
using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: instance.json, its states, and what the client does with them
    /// </summary>
    [TestFixture]
    public class CopyMetadataTests
    {
        private const string SomeId = "0b8f9a3e-5b7a-4a53-9d0b-2b6f7c0d1e2f";

        [TestCase(null,                                                   FolderState.Missing),
         TestCase("",                                                     FolderState.Damaged),
         TestCase("{",                                                    FolderState.Damaged),
         TestCase("not json",                                             FolderState.Damaged),
         TestCase("{}",                                                   FolderState.Damaged),
         TestCase(@"{ ""id"": ""nonsense"" }",                            FolderState.Damaged),
         TestCase(@"{ ""Id"": """ + SomeId + @""" }",                     FolderState.Damaged),
         TestCase("null",                                                 FolderState.Damaged),
         // Ids that .NET reads and ModdingToolkit doesn't: it would close the game
         TestCase(@"{ ""id"": ""{" + SomeId + @"}"" }",                   FolderState.Damaged),
         TestCase(@"{ ""id"": ""0b8f9a3e5b7a4a539d0b2b6f7c0d1e2f"" }",    FolderState.Damaged),
         // It takes the first of two, .NET the last
         TestCase(@"{ ""id"": ""11111111-5b7a-4a53-9d0b-2b6f7c0d1e2f"", ""id"": """ + SomeId + @""" }",
                  FolderState.Damaged),
         TestCase(@"{ ""id"": """ + SomeId + @""" }",                     FolderState.Copy),
         TestCase(@"{ ""id"": """ + SomeId + @""", ""inPlace"": true }",  FolderState.InPlace),
         TestCase(@"{ ""id"": """ + SomeId + @""", ""unmodded"": true }", FolderState.Unmodded),
         TestCase(@"{ ""id"": """ + SomeId + @""", ""inPlace"": true, ""unmodded"": true }",
                  FolderState.Unmodded)]
        public void Read_InstanceJson_State(string? json, FolderState expected)
        {
            using (var dir = new TemporaryDirectory())
            {
                if (json != null)
                {
                    Write(dir, json);
                }

                var (state, meta) = CopyMetadata.Read(dir);

                Assert.AreEqual(expected, state);
                Assert.AreEqual(expected is not (FolderState.Missing or FolderState.Damaged), meta != null);
                Assert.AreEqual(expected is FolderState.Copy or FolderState.InPlace,
                                CopyMetadata.LoadActive(dir) != null);
                if (meta != null)
                {
                    Assert.AreEqual(Guid.Parse(SomeId), meta.Id);
                }
            }
        }

        [Test]
        public void Save_EveryFieldSet_ToolkitFindsTheId()
        {
            using (var dir = new TemporaryDirectory())
            {
                var meta = new CopyMetadata()
                {
                    SourcePath            = "somewhere",
                    SourceKind            = GameSourceKind.Added,
                    Version               = "1.2.0.0",
                    BuildHash             = "abc",
                    SteamManifest         = "1",
                    PendingToolkitInstall = true,
                    Shortcuts             = new List<string>() { @"""id"": ""nonsense""" },
                    InPlace               = true,
                    Unmodded              = true,
                    PackageFamily         = "family",
                    GameFingerprint       = "1.2.0.0|1|2",
                };
                meta.Save(dir);
                // Twice, to replace an existing file
                meta.Save(dir);

                var text = File.ReadAllText(CopyMetadata.PathIn(dir));
                // ModdingToolkit's own pattern (SaveIsolation.cs): the first match counts
                var match = Regex.Match(text, "\"id\"\\s*:\\s*\"(?<id>[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12})\"");
                Assert.AreEqual(meta.Id, Guid.Parse(match.Groups["id"].Value));
                StringAssert.StartsWith("\"id\"", text.Substring(1).TrimStart());
                FileAssert.DoesNotExist(CopyMetadata.PathIn(dir) + ".tmp");
                var back = CopyMetadata.Load(dir)!;
                Assert.IsTrue(back.InPlace);
                Assert.IsTrue(back.Unmodded);
                Assert.AreEqual("family", back.PackageFamily);
                Assert.AreEqual("1.2.0.0|1|2", back.GameFingerprint);
            }
        }

        [Test]
        public void Save_Copy_SameKeysAsBefore()
        {
            using (var dir = new TemporaryDirectory())
            {
                new CopyMetadata()
                {
                    Id          = Guid.Parse(SomeId),
                    SourcePath  = "src",
                    SourceKind  = GameSourceKind.Steam,
                    Version     = "1.2.0.0",
                    BuildHash   = "e212af2372d",
                    CreatedUtc  = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
                }.Save(dir);

                Assert.AreEqual(string.Join(Environment.NewLine,
                                            "{",
                                            $@"  ""id"": ""{SomeId}"",",
                                            @"  ""sourcePath"": ""src"",",
                                            @"  ""sourceKind"": ""Steam"",",
                                            @"  ""version"": ""1.2.0.0"",",
                                            @"  ""buildHash"": ""e212af2372d"",",
                                            @"  ""steamManifest"": null,",
                                            @"  ""createdUtc"": ""2026-01-02T03:04:05Z"",",
                                            @"  ""pendingToolkitInstall"": false",
                                            "}"),
                                File.ReadAllText(CopyMetadata.PathIn(dir)));
            }
        }

        [Test]
        public void LoadInstances_UnmoddedInAnotherConfig_LeavesTheList()
        {
            using (var dir   = new TemporaryDirectory())
            using (var other = new TemporaryDirectory())
            {
                WobblyLifeDirs.MakeGamePass(dir);
                WobblyLifeDirs.MakeGamePass(other);
                Write(dir,   $@"{{ ""id"": ""{SomeId}"", ""inPlace"": true }}");
                Write(other, $@"{{ ""id"": ""{Guid.NewGuid()}"", ""inPlace"": true }}");
                using (var configB = Config(("Xbox", dir)))
                {
                    using (var before = new GameInstanceManager(new NullUser(), configB))
                    {
                        Assert.IsTrue(before.HasInstance("Xbox"));
                    }
                    Write(dir, $@"{{ ""id"": ""{SomeId}"", ""inPlace"": true, ""unmodded"": true }}");

                    using (var after = new GameInstanceManager(new NullUser(), configB))
                    {
                        Assert.IsFalse(after.HasInstance("Xbox"));
                        // The next save of the list drops it
                        after.AddInstance(new CKAN.GameInstance(new WobblyLife(), other, "Other"));
                        CollectionAssert.AreEqual(new[] { "Other" },
                                                  configB.Instances.Select(t => t.Item1));
                    }
                }
            }
        }

        [Test]
        public void LoadInstances_DamagedMetadata_Kept()
        {
            using (var dir = new TemporaryDirectory())
            {
                WobblyLifeDirs.MakeGamePass(dir);
                Write(dir, "");
                using (var config  = Config(("Xbox", dir)))
                using (var manager = new GameInstanceManager(new NullUser(), config))
                {
                    var inst = manager.Instances["Xbox"];

                    // Not to be treated as protected
                    Assert.IsTrue(CopyToolkit.Applies(inst));
                    Assert.IsFalse(CopyToolkit.Installed(inst, CKAN.Registry.Empty(new RepositoryDataManager())));
                }
            }
        }

        [Test]
        public void LoadInstances_DamagedSteamCopy_KeptAndTreatedAsBefore()
        {
            using (var dir = new TemporaryDirectory())
            {
                WobblyLifeDirs.Make(dir);
                Write(dir, "{}");
                using (var config  = Config(("Copy", dir)))
                using (var manager = new GameInstanceManager(new NullUser(), config))
                {
                    var inst = manager.Instances["Copy"];

                    Assert.IsFalse(CopyToolkit.Applies(inst));
                    Assert.IsTrue(CopyToolkit.Installed(inst, CKAN.Registry.Empty(new RepositoryDataManager())));
                    Assert.AreEqual("{}", File.ReadAllText(CopyMetadata.PathIn(dir)), "never given a new id");
                }
            }
        }

        [TestCase("MicrosoftGame.config"),
         TestCase("GameAssembly.dll")]
        public void Installed_DamagedWhileTheXboxAppUpdates_NotProtected(string gone)
        {
            using (var dir = new TemporaryDirectory())
            {
                WobblyLifeDirs.MakeGamePass(dir);
                Write(dir, "");
                File.Delete(Path.Combine(dir, gone));
                var inst = new CKAN.GameInstance(new WobblyLife(), dir, "Xbox");

                Assert.IsTrue(CopyToolkit.Applies(inst));
                Assert.IsFalse(CopyToolkit.Installed(inst, CKAN.Registry.Empty(new RepositoryDataManager())));
                Assert.AreEqual(GamePassCatalog.Toolkit, new WobblyLife().RequiredMod(dir).Identifier);
            }
        }

        [TestCase(true),
         TestCase(false)]
        public void EnsureUniqueCopyId_InPlaceAndItsCopy_OnlyTheCopyChanges(bool inPlaceFirst)
        {
            using (var game     = new TemporaryDirectory())
            using (var copy     = new TemporaryDirectory())
            using (var userData = new TemporaryDirectory())
            using (var config   = Config())
            using (var manager  = new GameInstanceManager(new NullUser(), config))
            {
                manager.userDataDirOverride = g => userData.Directory.FullName;
                WobblyLifeDirs.MakeGamePass(game);
                WobblyLifeDirs.Make(copy);
                Write(game, $@"{{ ""id"": ""{SomeId}"", ""inPlace"": true }}");
                Write(copy, $@"{{ ""id"": ""{SomeId}"" }}");
                var dirs = inPlaceFirst ? new[] { game, copy } : new[] { copy, game };

                foreach (var (d, i) in dirs.Select((d, i) => (d, i)))
                {
                    manager.AddInstance(new CKAN.GameInstance(new WobblyLife(), d, $"inst{i}"));
                }

                Assert.AreEqual(Guid.Parse(SomeId), CopyMetadata.Load(game)!.Id);
                Assert.AreNotEqual(Guid.Parse(SomeId), CopyMetadata.Load(copy)!.Id);
            }
        }

        [Test]
        public void EnsureUniqueCopyId_TwoSayInPlace_NeitherChanges()
        {
            using (var one     = new TemporaryDirectory())
            using (var two     = new TemporaryDirectory())
            using (var config  = Config())
            using (var manager = new GameInstanceManager(new NullUser(), config))
            {
                foreach (var (d, name) in new[] { (one, "one"), (two, "two") })
                {
                    WobblyLifeDirs.MakeGamePass(d);
                    Write(d, $@"{{ ""id"": ""{SomeId}"", ""inPlace"": true }}");
                    manager.AddInstance(new CKAN.GameInstance(new WobblyLife(), d, name));
                }

                Assert.AreEqual(Guid.Parse(SomeId), CopyMetadata.Load(one)!.Id);
                Assert.AreEqual(Guid.Parse(SomeId), CopyMetadata.Load(two)!.Id);
            }
        }

        [Test]
        public void CloneAndUpgrade_InPlace_Refused()
        {
            using (var game    = new TemporaryDirectory())
            using (var target  = new TemporaryDirectory())
            using (var config  = Config())
            using (var manager = new GameInstanceManager(new NullUser(), config))
            {
                WobblyLifeDirs.MakeGamePass(game);
                Write(game, $@"{{ ""id"": ""{SomeId}"", ""inPlace"": true }}");
                var inst = manager.AddInstance(new CKAN.GameInstance(new WobblyLife(), game, "Xbox"));
                var source = new GameSource(new WobblyLife(), game, GameSourceKind.Added);

                foreach (var change in new TestDelegate[]
                                       {
                                           () => manager.CloneInstance(inst, "Clone", Path.Combine(target, "c")),
                                           () => InstanceUpgrader.Upgrade(manager, inst, source, null),
                                           () => InstanceUpgrader.Rollback(manager, inst, false),
                                       })
                {
                    // The reason matters: they throw Krakens for other things too
                    StringAssert.Contains("The Xbox app updates this game",
                                          Assert.Throws<Kraken>(change)!.Message);
                }
                DirectoryAssert.DoesNotExist(Path.Combine(target, "c"));
            }
        }

        [Test]
        public void DeduplicateAll_CopyAndInPlace_InPlaceFilesAlone()
        {
            var user = new NullUser();
            using (var catalog  = new GamePassCatalog())
            using (var copyA    = new TemporaryDirectory())
            using (var copyB    = new TemporaryDirectory())
            using (var inPlace  = new TemporaryDirectory())
            using (var cacheDir = new TemporaryDirectory())
            using (var repo     = new TemporaryRepository(catalog.Json))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var config   = Config())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                catalog.FillCache(cache);
                var insts = new List<CKAN.GameInstance>();
                // One object, as in KnownGames: the deduplicator compares them
                var game  = new WobblyLife();
                var files = new List<string>();
                foreach (var (dir, name, extra) in new[] { (copyA,   "a",    ""),
                                                           (copyB,   "b",    ""),
                                                           (inPlace, "xbox", @", ""inPlace"": true") })
                {
                    // Mono mods: the rule goes by instance.json, not by the edition
                    WobblyLifeDirs.Make(dir);
                    Write(dir, $@"{{ ""id"": ""{Guid.NewGuid()}""{extra} }}");
                    var inst = new CKAN.GameInstance(game, dir, name);
                    insts.Add(inst);
                    using (var regMgr = RegistryManager.Instance(inst, repoData.Manager,
                                                                 new Repository[] { repo.repo }))
                    {
                        HashSet<string>? dirs = null;
                        new ModuleInstaller(inst, cache, config, user)
                            .InstallList(new[] { catalog.Module("TestMod", "1.0") },
                                         new RelationshipResolverOptions(inst.StabilityToleranceConfig),
                                         regMgr, ref dirs, ConfirmPrompt: false);
                        regMgr.Save();
                    }
                    files.Add(Path.Combine(dir, "BepInEx", "plugins", "TestMod", "big.assets"));
                }

                // Installing into one: files for a copy come from the other copy only,
                // files for the game modded in place from nowhere
                string[] sourcesFor(CKAN.GameInstance dest)
                    => new InstalledFilesDeduplicator(dest, insts, repoData.Manager)
                           .ModuleCandidateDuplicates("TestMod", new ModuleVersion("1.0"))
                           .Values.SelectMany(paths => paths)
                           .Select(CKANPathUtils.NormalizePath)
                           .ToArray();
                CollectionAssert.AreEqual(new[] { CKANPathUtils.NormalizePath(files[1]) }, sourcesFor(insts[0]));
                CollectionAssert.IsEmpty(sourcesFor(insts[2]));

                new InstalledFilesDeduplicator(insts, repoData.Manager).DeduplicateAll(user);

                var links = HardLink.GetLinkCounts(files).ToArray();
                Assert.AreEqual(2UL, links[0], "copies are linked");
                Assert.AreEqual(2UL, links[1], "copies are linked");
                Assert.AreEqual(1UL, links[2], "the game modded in place isn't");
            }
        }

        [Test]
        public void InstallAndUninstall_Il2CppLoader_DotnetFolderComesAndGoes()
        {
            var user = new NullUser();
            using (var catalog  = new GamePassCatalog())
            using (var dir      = new TemporaryDirectory())
            using (var cacheDir = new TemporaryDirectory())
            using (var repo     = new TemporaryRepository(catalog.Json))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var config   = Config())
            using (var cache    = new NetModuleCache(cacheDir))
            {
                catalog.FillCache(cache);
                WobblyLifeDirs.MakeGamePass(dir);
                Write(dir, $@"{{ ""id"": ""{SomeId}"", ""inPlace"": true }}");
                var inst = new CKAN.GameInstance(new WobblyLife(), dir, "Xbox");
                using (var regMgr = RegistryManager.Instance(inst, repoData.Manager,
                                                             new Repository[] { repo.repo }))
                {
                    HashSet<string>? dirs = null;
                    var installer = new ModuleInstaller(inst, cache, config, user);
                    installer.InstallList(new[] { catalog.Module(GamePassCatalog.Loader, "6.0.0-be.2") },
                                          new RelationshipResolverOptions(inst.StabilityToleranceConfig),
                                          regMgr, ref dirs, ConfirmPrompt: false);
                    FileAssert.Exists(Path.Combine(dir, "dotnet", "coreclr.dll"));

                    installer.UninstallList(new[] { GamePassCatalog.Loader }, ref dirs, regMgr, false);
                    DirectoryAssert.DoesNotExist(Path.Combine(dir, "dotnet"));
                }
            }
        }

        [TestCase("0.4.9",  false),
         TestCase("0.4.10", true)]
        public void Installed_InPlace_NeedsTheIl2CppMinimum(string version, bool expected)
        {
            using (var catalog = new GamePassCatalog())
            using (var dir     = new TemporaryDirectory())
            {
                WobblyLifeDirs.MakeGamePass(dir);
                Write(dir, $@"{{ ""id"": ""{SomeId}"", ""inPlace"": true }}");
                var inst = new CKAN.GameInstance(new WobblyLife(), dir, "Xbox");
                var registry = CKAN.Registry.Empty(new RepositoryDataManager());
                Assert.IsFalse(CopyToolkit.Installed(inst, registry), "nothing installed");

                registry.RegisterModule(catalog.Module(GamePassCatalog.Toolkit, version),
                                        new List<string>(), inst, false);

                Assert.AreEqual(expected, CopyToolkit.Installed(inst, registry));
            }
        }

        private static FakeConfiguration Config(params (string name, string path)[] instances)
            => new FakeConfiguration(instances.Select(i => Tuple.Create(i.name, i.path, "WobblyLife"))
                                              .ToList(),
                                     null, null);

        private static void Write(string gameDir, string json)
        {
            Directory.CreateDirectory(Path.Combine(gameDir, GameInstance.CkanDirName));
            File.WriteAllText(CopyMetadata.PathIn(gameDir), json);
        }
    }
}
