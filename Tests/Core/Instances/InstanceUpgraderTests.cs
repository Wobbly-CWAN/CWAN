using System;
using System.IO;
using System.Linq;
using System.Threading;

using NUnit.Framework;

using CKAN;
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

        private static void AddMod(string dir, string name, string registry)
        {
            Directory.CreateDirectory(Path.Combine(dir, "BepInEx", "plugins", name));
            File.WriteAllText(Path.Combine(dir, "BepInEx", "plugins", name, $"{name}.dll"), name);
            File.WriteAllText(Path.Combine(dir, "winhttp.dll"), "doorstop");
            File.WriteAllText(Path.Combine(dir, "CWAN", "registry.json"), registry);
        }

        private static void BumpSource(string gameDir)
        {
            File.WriteAllText(Path.Combine(gameDir, "version.txt"), "STANDALONEWINDOWS64_1.2.1.0-bbbbbbbbbbb\r\n");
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
                        .Where(f => !f.Contains("TxFileMgr") && !f.Contains(Path.Combine("CWAN", "history")))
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
