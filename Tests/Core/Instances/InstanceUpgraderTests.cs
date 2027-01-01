using System;
using System.IO;
using System.Linq;
using System.Threading;

using Moq;
using NUnit.Framework;

using CKAN;
using CKAN.IO;
using CKAN.Instances;
using CKAN.Versioning;

using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: upgrading a modded copy from its source and rolling it back (D14, D33)
    /// </summary>
    [TestFixture]
    public class InstanceUpgraderTests
    {
        [Test]
        public void UpgradeThenRollBack_BothWays_FilesModsAndSavesFollow()
        {
            using (var steam  = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var copy = steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                        Path.Combine(target, "copy"), null,
                                                        CancellationToken.None);
                var dir  = copy.GameDir;
                var id   = CopyMetadata.Load(dir)!.Id;
                var live = CopySaves.SaveRoot(steam.UserData, id);
                // A mod and a save in the 1.2.0.0 copy
                AddMod(dir, "ModX", "registry 1");
                WriteSave(live, "world at 1.2.0.0");
                // Steam updates the source
                BumpSource(steam.GameDir);

                var src = steam.Manager.FindSources().Single();
                var upgraded = InstanceUpgrader.Upgrade(steam.Manager, copy, src, null);

                Assert.AreEqual(new GameVersion(1, 2, 1, 0), upgraded.Version());
                Assert.AreEqual(new GameVersion(1, 2, 1, 0), steam.Manager.Instances["Modded"].Version());
                Assert.AreEqual("new game code", File.ReadAllText(Path.Combine(dir, "Wobbly Life_Data", "Managed", "Game.dll")));
                FileAssert.Exists(Path.Combine(dir, "Wobbly Life_Data", "new.assets"));
                // Mods stay, the client's files stay
                FileAssert.Exists(Path.Combine(dir, "BepInEx", "plugins", "ModX", "ModX.dll"));
                FileAssert.Exists(Path.Combine(dir, "winhttp.dll"));
                Assert.AreEqual("registry 1", File.ReadAllText(Path.Combine(dir, "CWAN", "registry.json")));
                var meta = CopyMetadata.Load(dir)!;
                Assert.AreEqual("1.2.1.0", meta.Version);
                Assert.AreEqual("bbbbbbbbbbb", meta.BuildHash);
                Assert.AreEqual(id, meta.Id);
                Assert.AreEqual(new GameVersion(1, 2, 1, 0), upgraded.GameVersionWhenCompatibleVersionsWereStored);
                Assert.IsNull(UpgradeJournal.Load(dir));
                // The old version is kept for rollback, with the saves as they were
                var rb = InstanceUpgrader.LatestRollback(dir)!;
                Assert.AreEqual("1.2.0.0", rb.Version);
                Assert.AreEqual(new string('\0', 2048),
                                File.ReadAllText(Path.Combine(rb.Dir, "game", "Wobbly Life_Data", "Managed", "Game.dll")));
                Assert.IsNotNull(rb.SaveSnapshot);
                Assert.AreEqual("world at 1.2.0.0", ReadSave(live));

                // Play on 1.2.1.0, add a mod, then go back with the pre-upgrade saves
                AddMod(dir, "ModY", "registry 2");
                WriteSave(live, "world at 1.2.1.0");
                var back = InstanceUpgrader.Rollback(steam.Manager, upgraded, restoreSaves: true);

                Assert.AreEqual(new GameVersion(1, 2, 0, 0), back.Version());
                Assert.AreEqual(new string('\0', 2048),
                                File.ReadAllText(Path.Combine(dir, "Wobbly Life_Data", "Managed", "Game.dll")));
                FileAssert.DoesNotExist(Path.Combine(dir, "Wobbly Life_Data", "new.assets"));
                FileAssert.Exists(Path.Combine(dir, "BepInEx", "plugins", "ModX", "ModX.dll"));
                DirectoryAssert.DoesNotExist(Path.Combine(dir, "BepInEx", "plugins", "ModY"));
                Assert.AreEqual("registry 1", File.ReadAllText(Path.Combine(dir, "CWAN", "registry.json")));
                Assert.AreEqual("world at 1.2.0.0", ReadSave(live));
                Assert.AreEqual("1.2.0.0", CopyMetadata.Load(dir)!.Version);
                // 1.2.1.0 is now the one kept, saves and ModY included
                var fwd = InstanceUpgrader.LatestRollback(dir)!;
                Assert.AreEqual("1.2.1.0", fwd.Version);
                Assert.AreEqual(1, InstanceUpgrader.Rollbacks(dir).Count);
                FileAssert.Exists(Path.Combine(fwd.Dir, "loader", "BepInEx", "plugins", "ModY", "ModY.dll"));
                Assert.AreEqual("world at 1.2.1.0",
                                ReadSave(Path.Combine(CopySaves.CopyDataDir(steam.UserData, id), fwd.SaveSnapshot!)));

                // And forward again, keeping the current saves
                var again = InstanceUpgrader.Rollback(steam.Manager, back, restoreSaves: false);

                Assert.AreEqual(new GameVersion(1, 2, 1, 0), again.Version());
                FileAssert.Exists(Path.Combine(dir, "BepInEx", "plugins", "ModY", "ModY.dll"));
                Assert.AreEqual("registry 2", File.ReadAllText(Path.Combine(dir, "CWAN", "registry.json")));
                Assert.AreEqual("world at 1.2.0.0", ReadSave(live));
                Assert.AreEqual("1.2.0.0", InstanceUpgrader.LatestRollback(dir)!.Version);
            }
        }

        [Test]
        public void Upgrade_InterruptedWhileFilling_UndoRestoresTheCopyExactly()
        {
            using (var steam  = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var copy = steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                        Path.Combine(target, "copy"), null,
                                                        CancellationToken.None);
                AddMod(copy.GameDir, "ModX", "registry 1");
                var before = Snapshot(copy.GameDir);
                BumpSource(steam.GameDir);
                var src = steam.Manager.FindSources().Single();

                Assert.Throws<IOException>(() =>
                    InstanceUpgrader.Upgrade(steam.Manager, copy, src, FailAfter(2)));
                Assert.AreEqual(UpgradePhase.Filling, UpgradeJournal.Load(copy.GameDir)!.Phase);
                Assert.Throws<Kraken>(() =>
                    InstanceUpgrader.Upgrade(steam.Manager, copy, src, null));

                var undone = InstanceUpgrader.Undo(steam.Manager, copy);

                CollectionAssert.AreEquivalent(before, Snapshot(copy.GameDir));
                Assert.AreEqual(new GameVersion(1, 2, 0, 0), undone.Version());
                Assert.IsNull(UpgradeJournal.Load(copy.GameDir));
                Assert.IsNull(InstanceUpgrader.LatestRollback(copy.GameDir));
            }
        }

        [Test]
        public void Upgrade_InterruptedWhileFilling_ResumeFinishesIt()
        {
            using (var steam  = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var copy = steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                        Path.Combine(target, "copy"), null,
                                                        CancellationToken.None);
                BumpSource(steam.GameDir);
                var src = steam.Manager.FindSources().Single();
                Assert.Throws<IOException>(() =>
                    InstanceUpgrader.Upgrade(steam.Manager, copy, src, FailAfter(1)));

                var done = InstanceUpgrader.Resume(steam.Manager, copy);

                Assert.AreEqual(new GameVersion(1, 2, 1, 0), done.Version());
                Assert.AreEqual("new game code",
                                File.ReadAllText(Path.Combine(copy.GameDir, "Wobbly Life_Data", "Managed", "Game.dll")));
                Assert.IsNull(UpgradeJournal.Load(copy.GameDir));
                Assert.AreEqual("1.2.0.0", InstanceUpgrader.LatestRollback(copy.GameDir)!.Version);
            }
        }

        [Test]
        public void Rollback_NothingToRollBackTo_Refuses()
        {
            using (var steam  = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var copy = steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                        Path.Combine(target, "copy"), null,
                                                        CancellationToken.None);
                var before = Snapshot(copy.GameDir);

                Assert.Throws<Kraken>(() => InstanceUpgrader.Rollback(steam.Manager, copy, true));
                CollectionAssert.AreEquivalent(before, Snapshot(copy.GameDir));
            }
        }

        [Test]
        [Platform(Exclude = "Win")]
        public void Upgrade_GameRunningFromTheCopy_RefusesAndChangesNothing()
        {
            using (var steam  = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var copy = steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                        Path.Combine(target, "copy"), null,
                                                        CancellationToken.None);
                BumpSource(steam.GameDir);
                var before = Snapshot(copy.GameDir);
                // Stands in for Proton's launcher, which names the copy's exe in its command line
                using (var game = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                                      "/bin/sh", $"-c \"sleep 30; true\" \"{Path.Combine(copy.GameDir, "Wobbly Life.exe")}\"")
                                  {
                                      UseShellExecute = false,
                                  })!)
                {
                    try
                    {
                        // Process.Start can return before the child has exec'd (Mono forks first)
                        var started = DateTime.UtcNow;
                        while (!CKAN.IO.ProtonLauncher.ProcessesRunningFrom(copy.GameDir).Any()
                               && DateTime.UtcNow - started < TimeSpan.FromSeconds(10))
                        {
                            System.Threading.Thread.Sleep(50);
                        }
                        Assert.Throws<Kraken>(() => InstanceUpgrader.Upgrade(steam.Manager, copy,
                                                                             steam.Manager.FindSources().Single(),
                                                                             null));
                        CollectionAssert.AreEquivalent(before, Snapshot(copy.GameDir));
                    }
                    finally
                    {
                        game.Kill();
                    }
                }
            }
        }

        [Test]
        public void Upgrade_ToAVersionTheToolkitDoesNotSupport_StillUpgradesAndRollsBack()
        {
            using (var steam    = new SteamFixture())
            using (var target   = new TemporaryDirectory())
            using (var repo     = ToolkitUpTo("1.2"))
            using (var repoData = new TemporaryRepositoryData(new NullUser(), repo.repo))
            {
                var copy = steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                        Path.Combine(target, "copy"), null,
                                                        CancellationToken.None);
                using var regMgr = AddCatalog(copy, repo, repoData);
                BumpSource(steam.GameDir, "1.3.0.0");
                Assert.IsNotNull(PlayGuard.UpgradeProblem(
                                     copy, RegistryManager.ReadOnlyRegistry(copy, repoData.Manager),
                                     new GameVersion(1, 3, 0, 0)));

                var upgraded = InstanceUpgrader.Upgrade(steam.Manager, copy,
                                                        steam.Manager.FindSources().Single(), null);
                Assert.AreEqual(new GameVersion(1, 3, 0, 0), upgraded.Version());

                var back = InstanceUpgrader.Rollback(steam.Manager, upgraded, true);
                Assert.AreEqual(new GameVersion(1, 2, 0, 0), back.Version());
            }
        }

        [TestCase("1.2", false, true)]
        [TestCase("1.2", true,  true)]
        [TestCase("1.3", true,  true)]
        [TestCase("1.2", true,  false)]
        public void ResolveUnfinished_Filling_WarnsOnlyIfUnsupportedAndTold(string toolkitMax,
                                                                            bool   yes,
                                                                            bool   passRepoData)
        {
            using (var steam    = new SteamFixture())
            using (var target   = new TemporaryDirectory())
            using (var repo     = ToolkitUpTo(toolkitMax))
            using (var repoData = new TemporaryRepositoryData(new NullUser(), repo.repo))
            {
                var copy = steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                        Path.Combine(target, "copy"), null,
                                                        CancellationToken.None);
                var before = Snapshot(copy.GameDir);
                BumpSource(steam.GameDir, "1.3.0.0");
                Assert.Throws<IOException>(() =>
                    InstanceUpgrader.Upgrade(steam.Manager, copy, steam.Manager.FindSources().Single(),
                                             FailAfter(1)));
                // After the upgrade, which lets go of the registry
                using var regMgr = AddCatalog(copy, repo, repoData);
                var asked = "";
                var risky = "";
                var user  = new Mock<IUser>();
                user.Setup(u => u.RaiseYesNoDialog(It.IsAny<string>()))
                    .Returns((string q) => { asked = q; return yes; });

                Assert.IsTrue(InstanceUpgrader.ResolveUnfinished(steam.Manager, copy, user.Object,
                                                                 passRepoData ? repoData.Manager : null,
                                                                 q => { risky = q; return yes; }));

                // One question only: the one where undoing is the default if it's a risk
                if (toolkitMax == "1.2" && passRepoData)
                {
                    Assert.AreEqual("", asked);
                    StringAssert.Contains("safer to undo it", risky);
                    StringAssert.Contains("1.3.0.0 yet", risky);
                    StringAssert.Contains("back at 1.2.0.0", risky);
                }
                else
                {
                    Assert.AreEqual("", risky);
                    StringAssert.Contains("Yes: finish it now.", asked);
                }
                Assert.IsNull(UpgradeJournal.Load(copy.GameDir));
                if (yes)
                {
                    Assert.AreEqual("1.3.0.0", CopyMetadata.Load(copy.GameDir)!.Version);
                }
                else
                {
                    // The registry was written by this test, so it isn't compared
                    CollectionAssert.AreEquivalent(before,
                                                   Snapshot(copy.GameDir).Where(f => !f.Contains("registry.json")));
                }
            }
        }

        [TestCase("{ not json")]
        [TestCase("")]
        public void ResolveUnfinished_UnreadableJournal_SaysSoAndChangesNothing(string json)
        {
            using (var steam  = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var copy = steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                        Path.Combine(target, "copy"), null,
                                                        CancellationToken.None);
                File.WriteAllText(UpgradeJournal.PathIn(copy.GameDir), json);
                var before = Snapshot(copy.GameDir);
                var user   = new CapturingUser(false, q => true, (q, args) => 0);

                Assert.IsTrue(InstanceUpgrader.ResolveUnfinished(steam.Manager, copy, user));

                Assert.AreEqual(1, user.RaisedErrors.Count);
                StringAssert.Contains("can't read", user.RaisedErrors[0]);
                CollectionAssert.IsEmpty(user.RaisedYesNoDialogQuestions);
                CollectionAssert.AreEquivalent(before, Snapshot(copy.GameDir));
            }
        }

        [Test]
        public void ResolveUnfinished_Finishing_FinishesWithoutAsking()
        {
            using (var steam    = new SteamFixture())
            using (var target   = new TemporaryDirectory())
            using (var repo     = ToolkitUpTo("1.2"))
            using (var repoData = new TemporaryRepositoryData(new NullUser(), repo.repo))
            {
                var copy = steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                        Path.Combine(target, "copy"), null,
                                                        CancellationToken.None);
                using var regMgr = AddCatalog(copy, repo, repoData);
                new UpgradeJournal()
                {
                    Operation = UpgradeOperation.Upgrade,
                    Phase     = UpgradePhase.Finishing,
                    ToVersion = "1.3.0.0",
                    SourcePath = steam.GameDir,
                }.Save(copy.GameDir);
                var user = new Mock<IUser>(MockBehavior.Loose);

                Assert.IsTrue(InstanceUpgrader.ResolveUnfinished(steam.Manager, copy, user.Object,
                                                                 repoData.Manager));

                user.Verify(u => u.RaiseYesNoDialog(It.IsAny<string>()), Times.Never);
                Assert.IsNull(UpgradeJournal.Load(copy.GameDir));
            }
        }

        [Test]
        public void RollBack_CatalogPack_FilesMatchTheList()
            => WithCopy((steam, copy) =>
            {
                var dir = copy.GameDir;
                InstallPack(dir, pack10);
                var upgraded = Upgrade(steam, copy);
                InstallPack(dir, pack11);

                var back = InstanceUpgrader.Rollback(steam.Manager, upgraded, restoreSaves: false);
                CollectionAssert.AreEquivalent(Lines(pack10), Scripts(dir));

                InstanceUpgrader.Rollback(steam.Manager, back, restoreSaves: false);
                CollectionAssert.AreEquivalent(Lines(pack11), Scripts(dir));
            });

        [Test]
        public void RollBack_HandMadePack_Untouched()
            => WithCopy((steam, copy) =>
            {
                var dir = copy.GameDir;
                InstallPack(dir, pack10);
                WriteScript(dir, "mine/server/main.lua", "-- mine");
                var upgraded = Upgrade(steam, copy);
                InstallPack(dir, pack11);
                WriteScript(dir, "later/server/main.lua", "-- made after the upgrade");
                var hand = new string[]
                {
                    "mine/server/main.lua=-- mine",
                    "later/server/main.lua=-- made after the upgrade",
                };

                var back = InstanceUpgrader.Rollback(steam.Manager, upgraded, restoreSaves: false);
                CollectionAssert.AreEquivalent(Lines(pack10).Concat(hand), Scripts(dir));

                InstanceUpgrader.Rollback(steam.Manager, back, restoreSaves: false);
                CollectionAssert.AreEquivalent(Lines(pack11).Concat(hand), Scripts(dir));
            });

        [Test]
        public void RollBack_PlayersFileInTheWay_ComesBackGoingForward()
            => WithCopy((steam, copy) =>
            {
                var dir = copy.GameDir;
                InstallPack(dir, pack10);
                var upgraded = Upgrade(steam, copy);
                InstallPack(dir, pack11);
                // Where 1.0 has a file of its own
                WriteScript(dir, "football/server/old.lua", "my own");

                var back = InstanceUpgrader.Rollback(steam.Manager, upgraded, restoreSaves: false);
                CollectionAssert.AreEquivalent(Lines(pack10), Scripts(dir));
                Assert.AreEqual("my own",
                                File.ReadAllText(Path.Combine(InstanceUpgrader.LatestRollback(dir)!.Dir,
                                                              "scripts", "football", "server", "old.lua")));

                InstanceUpgrader.Rollback(steam.Manager, back, restoreSaves: false);
                CollectionAssert.AreEquivalent(
                    Lines(pack11).Append("football/server/old.lua=my own"), Scripts(dir));
            });

        [Test]
        public void RollBack_OldRollbackFolderWithoutScripts()
            => WithCopy((steam, copy) =>
            {
                var dir = copy.GameDir;
                AddMod(dir, "ModX", "{ \"installed_files\": {} }");
                var upgraded = Upgrade(steam, copy);
                DirectoryAssert.DoesNotExist(Path.Combine(InstanceUpgrader.LatestRollback(dir)!.Dir,
                                                          "scripts"));
                InstallPack(dir, pack11);
                WriteScript(dir, "mine/server/main.lua", "-- mine");

                InstanceUpgrader.Rollback(steam.Manager, upgraded, restoreSaves: false);

                CollectionAssert.AreEquivalent(new string[] { "mine/server/main.lua=-- mine" },
                                               Scripts(dir));
                FileAssert.Exists(Path.Combine(InstanceUpgrader.LatestRollback(dir)!.Dir,
                                               "scripts", "football", "server", "new.lua"));
            });

        [TestCase("rollback stashed",       false),
         TestCase("rollback stashed",       true),
         TestCase("pack file put back",     false),
         TestCase("pack file put back",     true),
         TestCase("packs swapped",          false),
         TestCase("packs swapped",          true)]
        public void RollBack_CutShortAtEachStep_ResumeAndUndo(string step, bool undo)
            => WithCopy((steam, copy) =>
            {
                var dir = copy.GameDir;
                InstallPack(dir, pack10);
                WriteScript(dir, "mine/server/main.lua", "-- mine");
                var upgraded = Upgrade(steam, copy);
                InstallPack(dir, pack11);
                var hand   = "mine/server/main.lua=-- mine";
                var before = Scripts(dir);
                var list   = File.ReadAllText(Path.Combine(dir, "CWAN", "registry.json"));

                try
                {
                    LoaderSwitch.Step = what =>
                    {
                        if (what == step)
                        {
                            throw new IOException("Simulated cut");
                        }
                    };
                    Assert.Throws<IOException>(
                        () => InstanceUpgrader.Rollback(steam.Manager, upgraded, restoreSaves: false));
                }
                finally
                {
                    LoaderSwitch.Step = null;
                }
                CollectionAssert.Contains(Scripts(dir), hand);

                if (undo)
                {
                    InstanceUpgrader.Undo(steam.Manager, upgraded);
                    CollectionAssert.AreEquivalent(before, Scripts(dir));
                    Assert.AreEqual(list, File.ReadAllText(Path.Combine(dir, "CWAN", "registry.json")));
                }
                else
                {
                    InstanceUpgrader.Resume(steam.Manager, upgraded);
                    CollectionAssert.AreEquivalent(Lines(pack10).Append(hand), Scripts(dir));
                }
            });

        [Test]
        public void RollBack_UnreadableList_ScriptsUntouched()
            => WithCopy((steam, copy) =>
            {
                var dir = copy.GameDir;
                AddMod(dir, "ModX", "registry 1");
                WriteScript(dir, "football/server/main.lua", "-- anyone's");
                var upgraded = Upgrade(steam, copy);
                WriteScript(dir, "football/server/new.lua", "-- added");
                var before = Scripts(dir);

                InstanceUpgrader.Rollback(steam.Manager, upgraded, restoreSaves: false);

                CollectionAssert.AreEquivalent(before, Scripts(dir));
            });

        private static readonly (string rel, string text)[] pack10 =
        {
            ("football/wobblyscript.json", "{ 1.0 }"),
            ("football/server/main.lua",   "-- main 1.0"),
            ("football/server/old.lua",    "-- old"),
        };

        private static readonly (string rel, string text)[] pack11 =
        {
            ("football/wobblyscript.json", "{ 1.1 }"),
            ("football/server/main.lua",   "-- main 1.1"),
            ("football/server/new.lua",    "-- new"),
        };

        private static void WithCopy(Action<SteamFixture, CKAN.GameInstance> test)
        {
            using (var steam  = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                test(steam, steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                         Path.Combine(target, "copy"), null,
                                                         CancellationToken.None));
            }
        }

        private static CKAN.GameInstance Upgrade(SteamFixture steam, CKAN.GameInstance copy)
        {
            BumpSource(steam.GameDir);
            return InstanceUpgrader.Upgrade(steam.Manager, copy,
                                            steam.Manager.FindSources().Single(), null);
        }

        private static void WriteScript(string dir, string rel, string text)
        {
            var path = Path.Combine(dir, "CWAN", "scripts", rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        /// <summary>What installing or updating the pack leaves: its files and a list that owns them</summary>
        private static void InstallPack(string dir, (string rel, string text)[] files)
        {
            foreach (var (rel, _) in pack10.Concat(pack11))
            {
                var path = Path.Combine(dir, "CWAN", "scripts", rel);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            foreach (var (rel, text) in files)
            {
                WriteScript(dir, rel, text);
            }
            var owned = files.Select(f => $"CWAN/scripts/{f.rel}")
                             .Concat(new string[]
                             {
                                 "CWAN/scripts/football", "CWAN/scripts/football/server",
                             })
                             .Select(f => $"\"{f}\": \"GameMode-Test\"");
            File.WriteAllText(Path.Combine(dir, "CWAN", "registry.json"),
                              $"{{ \"installed_files\": {{ {string.Join(", ", owned)} }} }}");
        }

        private static string[] Lines((string rel, string text)[] files)
            => files.Select(f => $"{f.rel}={f.text}").ToArray();

        private static string[] Scripts(string dir)
        {
            var root = Path.Combine(dir, "CWAN", "scripts");
            return Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                            .Select(f => $"{CKANPathUtils.NormalizePath(f.Substring(root.Length + 1))}"
                                         + $"={File.ReadAllText(f)}")
                            .ToArray();
        }

        private static void AddMod(string dir, string name, string registry)
        {
            Directory.CreateDirectory(Path.Combine(dir, "BepInEx", "plugins", name));
            File.WriteAllText(Path.Combine(dir, "BepInEx", "plugins", name, $"{name}.dll"), name);
            File.WriteAllText(Path.Combine(dir, "winhttp.dll"), "doorstop");
            File.WriteAllText(Path.Combine(dir, "CWAN", "registry.json"), registry);
        }

        /// <summary>Give a copy a catalog whose newest toolkit is for 1.2, or one that covers 1.3</summary>
        /// <returns>The copy's registry, kept open: a test repository's address doesn't read back</returns>
        private static RegistryManager AddCatalog(CKAN.GameInstance copy, TemporaryRepository repo,
                                                  TemporaryRepositoryData repoData)
        {
            var regMgr = RegistryManager.Instance(copy, repoData.Manager, new[] { repo.repo });
            regMgr.registry.RepositoriesClear();
            regMgr.registry.RepositoriesAdd(repo.repo);
            regMgr.Save(false);
            return regMgr;
        }

        private static TemporaryRepository ToolkitUpTo(string max)
            => new TemporaryRepository(
                   $@"{{""spec_version"": ""v1.4"", ""identifier"": ""ModdingToolkit"", ""version"": ""0.2.0"",
                        ""ksp_version_min"": ""1.2"", ""ksp_version_max"": ""{max}"",
                        ""download"": ""https://example.invalid/t.zip""}}");

        private static void BumpSource(string gameDir, string version = "1.2.1.0")
        {
            File.WriteAllText(Path.Combine(gameDir, "version.txt"), $"STANDALONEWINDOWS64_{version}-bbbbbbbbbbb\r\n");
            File.WriteAllText(Path.Combine(gameDir, "Wobbly Life_Data", "Managed", "Game.dll"), "new game code");
            File.WriteAllText(Path.Combine(gameDir, "Wobbly Life_Data", "new.assets"), "new");
        }

        private static void WriteSave(string saveRoot, string text)
        {
            Directory.CreateDirectory(Path.Combine(saveRoot, "1"));
            File.WriteAllText(Path.Combine(saveRoot, "1", "world.sav"), text);
        }

        private static string ReadSave(string saveRoot)
            => File.ReadAllText(Path.Combine(saveRoot, "1", "world.sav"));

        /// <summary>Every file below a folder with its content, except the client's own bookkeeping</summary>
        private static string[] Snapshot(string dir)
            => Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
                        .Where(f => !f.Contains("TxFileMgr") && !f.Contains(Path.Combine("CWAN", "history"))
                                    && !f.EndsWith("registry.locked")
                                    && !f.Contains(Path.Combine("CWAN", "installed-")))
                        .Select(f => $"{f.Substring(dir.Length)}={Convert.ToBase64String(File.ReadAllBytes(f))}")
                        .ToArray();

        private static IProgress<CopyProgress> FailAfter(int files)
        {
            int n = 0;
            return new ProgressImmediate<CopyProgress>(p =>
            {
                if (++n > files)
                {
                    throw new IOException("Simulated failure while copying");
                }
            });
        }
    }
}
