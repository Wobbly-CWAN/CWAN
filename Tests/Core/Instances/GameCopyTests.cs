using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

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
    /// CWAN fork: game sources and modded copies (D26, D28, D29)
    /// </summary>
    [TestFixture]
    public class GameCopyTests
    {
        [Test]
        public void FindSources_SteamInstall_ReadsVersionBuildAndManifest()
        {
            using (var steam = new SteamFixture())
            {
                var sources = steam.Manager.FindSources();

                Assert.AreEqual(1, sources.Count);
                var src = sources[0];
                Assert.AreEqual(GameSourceKind.Steam, src.Kind);
                Assert.IsTrue(src.Valid);
                Assert.AreEqual(new GameVersion(1, 2, 0, 0), src.Version);
                Assert.AreEqual(WobblyLifeDirs.BuildHash, src.BuildHash);
                Assert.AreEqual("4367422623285986484", src.SteamManifest);
                Assert.AreEqual(26808143UL, src.SteamBuildId);
                Assert.AreEqual("1.2.0.0 (build e212af2372d)", src.VersionDescription);
                DirectoryAssert.DoesNotExist(Path.Combine(steam.GameDir, GameInstance.CkanDirName));
            }
        }

        [Test]
        public void AddSource_InstallElsewhere_ListedAfterSteamAndKeptInConfig()
        {
            using (var steam = new SteamFixture())
            using (var other = new TemporaryDirectory())
            {
                WobblyLifeDirs.Make(other, "1.1.5.0", "0123456789a");

                steam.Manager.AddSource(other);
                // Adding it twice keeps one entry
                steam.Manager.AddSource(other);

                var sources = steam.Manager.FindSources();
                Assert.AreEqual(2, sources.Count);
                Assert.AreEqual(GameSourceKind.Added, sources[1].Kind);
                Assert.AreEqual(new GameVersion(1, 1, 5, 0), sources[1].Version);
                Assert.AreEqual(1, steam.Config.GameSources.Length);
                DirectoryAssert.DoesNotExist(Path.Combine(other, GameInstance.CkanDirName));

                steam.Manager.RemoveSource(other);
                Assert.AreEqual(1, steam.Manager.FindSources().Count);
            }
        }

        [Test]
        public void CopyFromSource_ModdedInPlace_CopiesOnlyStockFilesWithoutLinks()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                WobblyLifeDirs.AddModLoader(steam.GameDir);
                Directory.CreateDirectory(Path.Combine(steam.GameDir, GameInstance.CkanDirName));
                File.WriteAllText(Path.Combine(steam.GameDir, GameInstance.CkanDirName, "registry.json"), "{}");
                var copyDir = Path.Combine(target, "copy");
                var source  = steam.Manager.FindSources().Single();
                var reports = new List<CopyProgress>();

                var inst = steam.Manager.CopyFromSource(source, "Modded", copyDir,
                                                        new ProgressImmediate<CopyProgress>(reports.Add),
                                                        CancellationToken.None);

                // Stock files are there
                foreach (var f in new string[]
                                  {
                                      "Wobbly Life.exe", "Wobbly Life_EOS.exe", "version.txt", "steam_appid.txt",
                                      "Wobbly Life_Data/sharedassets0.assets", "Wobbly Life_Data/Managed/Game.dll",
                                  })
                {
                    FileAssert.Exists(Path.Combine(copyDir, f));
                }
                // The mod loader and the source's client data are not
                foreach (var f in new string[] { "winhttp.dll", "doorstop_config.ini", ".doorstop_version" })
                {
                    FileAssert.DoesNotExist(Path.Combine(copyDir, f));
                }
                DirectoryAssert.DoesNotExist(Path.Combine(copyDir, "BepInEx"));
                FileAssert.DoesNotExist(Path.Combine(copyDir, GameInstance.CkanDirName, "registry.json"));
                // No hard links and no symlinks (D28)
                var files = Directory.GetFiles(copyDir, "*", SearchOption.AllDirectories);
                Assert.IsTrue(HardLink.GetLinkCounts(files).All(c => c == null || c == 1));
                Assert.IsFalse(files.Concat(Directory.GetDirectories(copyDir, "*", SearchOption.AllDirectories))
                                    .Any(p => new FileInfo(p).Attributes.HasFlag(FileAttributes.ReparsePoint)));
                // Progress reached the total
                Assert.AreEqual(100, reports.Last().Percent);
                // The copy knows where it came from and still needs the toolkit
                var meta = CopyMetadata.Load(copyDir)!;
                Assert.AreEqual(source.GameDir, meta.SourcePath);
                Assert.AreEqual(GameSourceKind.Steam, meta.SourceKind);
                Assert.AreEqual("1.2.0.0", meta.Version);
                Assert.AreEqual(WobblyLifeDirs.BuildHash, meta.BuildHash);
                Assert.AreEqual("4367422623285986484", meta.SteamManifest);
                Assert.IsTrue(meta.PendingToolkitInstall);
                Assert.AreNotEqual(Guid.Empty, meta.Id);
                var list = GameFileList.Load(copyDir)!;
                CollectionAssert.Contains(list.Files.Select(f => f.Path).ToList(),
                                          "Wobbly Life_Data/sharedassets0.assets");
                // Registered, with the exact version as its only compatible version and no prompt
                Assert.IsTrue(steam.Manager.HasInstance("Modded"));
                FileAssert.Exists(Path.Combine(inst.CkanDir, inst.Game.CompatibleVersionsFile));
                Assert.AreEqual(new GameVersion(1, 2, 0, 0), inst.GameVersionWhenCompatibleVersionsWereStored);
                Assert.IsFalse(inst.CompatibleVersionsAreFromDifferentGameVersion);
                Assert.AreEqual(new GameVersionCriteria(new GameVersion(1, 2, 0, 0)).ToString(),
                                inst.VersionCriteria().ToString());
                // The source is untouched
                FileAssert.Exists(Path.Combine(steam.GameDir, "winhttp.dll"));
                FileAssert.DoesNotExist(Path.Combine(steam.GameDir, GameInstance.CkanDirName,
                                                     CopyMetadata.FileName));
            }
        }

        [Test]
        public void CopyFromSource_WithSaves_CopiesSavesAndLeavesSteamSavesAlone()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var steamSave = Path.Combine(steam.UserData, "Save", "76561190000000001", "Save_0", "world.sav");
                Directory.CreateDirectory(Path.GetDirectoryName(steamSave)!);
                File.WriteAllText(steamSave, "steam world");
                var backup = Path.Combine(steam.UserData, "Save", "_Backups", "Save_1.zip");
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                File.WriteAllText(backup, "zip");

                var inst = steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                        Path.Combine(target, "copy"), null,
                                                        CancellationToken.None);

                var id       = CopyMetadata.Load(inst.GameDir)!.Id;
                var saveRoot = CopySaves.SaveRoot(steam.UserData, id);
                Assert.AreEqual(Path.Combine(steam.UserData, "CWAN", id.ToString("D"), "Save"), saveRoot);
                Assert.AreEqual("steam world",
                                File.ReadAllText(Path.Combine(saveRoot, "76561190000000001", "Save_0", "world.sav")));
                FileAssert.Exists(Path.Combine(saveRoot, "_Backups", "Save_1.zip"));
                Assert.AreEqual("steam world", File.ReadAllText(steamSave));
            }
        }

        [Test]
        public void CopyFromSource_UpdateOnlyQueued_Copies()
        {
            // 6 = installed + update required: Steam waits to update, the files are complete
            using (var steam = new SteamFixture(stateFlags: 6))
            using (var target = new TemporaryDirectory())
            {
                steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                             Path.Combine(target, "copy"), null, CancellationToken.None);

                Assert.IsTrue(steam.Manager.HasInstance("Modded"));
            }
        }

        [TestCase(1026), TestCase(4 | 131072), TestCase(4 | 1048576), TestCase(2)]
        public void CopyFromSource_SteamUpdating_RefusesAndCreatesNothing(int stateFlags)
        {
            using (var steam = new SteamFixture(stateFlags: stateFlags))
            using (var target = new TemporaryDirectory())
            {
                var copyDir = Path.Combine(target, "copy");

                Assert.Throws<Kraken>(() =>
                    steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                 copyDir, null, CancellationToken.None));

                DirectoryAssert.DoesNotExist(copyDir);
                Assert.IsFalse(steam.Manager.HasInstance("Modded"));
            }
        }

        [Test]
        public void CopyFromSource_Cancelled_RemovesTheFolderItCreated()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            using (var cancel = new CancellationTokenSource())
            {
                var copyDir = Path.Combine(target, "copy");
                cancel.Cancel();

                Assert.Throws<OperationCanceledException>(() =>
                    steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                 copyDir, null, cancel.Token));

                DirectoryAssert.DoesNotExist(copyDir);
                DirectoryAssert.Exists(target);
                Assert.IsFalse(steam.Manager.HasInstance("Modded"));
            }
        }

        [Test]
        public void CopyFromSource_TargetNotEmpty_Refuses()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                File.WriteAllText(Path.Combine(target, "keep.txt"), "mine");

                Assert.Throws<PathErrorKraken>(() =>
                    steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                 target, null, CancellationToken.None));

                Assert.AreEqual("mine", File.ReadAllText(Path.Combine(target, "keep.txt")));
            }
        }

        [Test]
        public void CopyFromSource_FolderOfACopyThatWasCutOff_ClearsItAndCopies()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                // What a killed client leaves: the marker and some of the files
                File.WriteAllText(Path.Combine(target, GameCopier.UnfinishedMarker), "");
                File.WriteAllText(Path.Combine(target, "half-copied.dat"), "partial");

                var copy = steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                        target, null, CancellationToken.None);

                FileAssert.DoesNotExist(Path.Combine(target, "half-copied.dat"));
                FileAssert.DoesNotExist(Path.Combine(target, GameCopier.UnfinishedMarker));
                FileAssert.Exists(Path.Combine(copy.GameDir, "Wobbly Life.exe"));
                Assert.IsTrue(steam.Manager.HasInstance("Modded"));
            }
        }

        [Test]
        public void CopyFromSource_RegisteredCopyWithLeftoverMarker_Refuses()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var first = steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                         Path.Combine(target, "copy"), null,
                                                         CancellationToken.None);
                File.WriteAllText(Path.Combine(first.GameDir, GameCopier.UnfinishedMarker), "");

                Assert.Throws<PathErrorKraken>(() =>
                    steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Again",
                                                 first.GameDir, null, CancellationToken.None));

                FileAssert.Exists(Path.Combine(first.GameDir, "CWAN", CopyMetadata.FileName));
            }
        }

        [Test]
        public void CopyFromSource_InsideSource_Refuses()
        {
            using (var steam = new SteamFixture())
            {
                Assert.Throws<PathErrorKraken>(() =>
                    steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                 Path.Combine(steam.GameDir, "copy"), null,
                                                 CancellationToken.None));
                DirectoryAssert.DoesNotExist(Path.Combine(steam.GameDir, "copy"));
            }
        }

        [Test]
        public void AddInstanceAndInstanceAt_GameSource_RefuseWithoutWriting()
        {
            using (var steam = new SteamFixture())
            {
                Assert.Throws<PathErrorKraken>(() =>
                    steam.Manager.AddInstance(steam.GameDir, "Steam", new NullUser()));
                Assert.Throws<PathErrorKraken>(() =>
                    steam.Manager.InstanceAt(steam.GameDir));
                Assert.Throws<PathErrorKraken>(() =>
                    steam.Manager.SetCurrentInstanceByPath(steam.GameDir));

                DirectoryAssert.DoesNotExist(Path.Combine(steam.GameDir, GameInstance.CkanDirName));
                CollectionAssert.IsEmpty(steam.Manager.Instances);
            }
        }

        [Test]
        public void CloneInstance_ModdedCopy_FullCopyWithNewIdAndSaves()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var orig = steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                        Path.Combine(target, "copy"), null,
                                                        CancellationToken.None);
                var origId = CopyMetadata.Load(orig.GameDir)!.Id;
                var origSave = Path.Combine(CopySaves.SaveRoot(steam.UserData, origId), "1", "a.sav");
                Directory.CreateDirectory(Path.GetDirectoryName(origSave)!);
                File.WriteAllText(origSave, "modded world");
                Directory.CreateDirectory(Path.Combine(orig.GameDir, GameInstance.CkanDirName,
                                                       InstanceUpgrader.RollbackDirName, "1.1.0.0"));
                File.WriteAllText(Path.Combine(orig.GameDir, GameInstance.CkanDirName,
                                               InstanceUpgrader.RollbackDirName, "1.1.0.0", "old.exe"), "old");

                var clone = steam.Manager.CloneInstance(orig, "Clone", Path.Combine(target, "clone"),
                                                        shareStockFolders: true);

                var cloneId = CopyMetadata.Load(clone.GameDir)!.Id;
                Assert.AreNotEqual(origId, cloneId);
                Assert.AreEqual("modded world",
                                File.ReadAllText(Path.Combine(CopySaves.SaveRoot(steam.UserData, cloneId), "1", "a.sav")));
                DirectoryAssert.DoesNotExist(Path.Combine(clone.GameDir, GameInstance.CkanDirName,
                                                          InstanceUpgrader.RollbackDirName));
                // Even when asked to share stock folders, a copy's clone gets real files
                var files = Directory.GetFiles(clone.GameDir, "*", SearchOption.AllDirectories);
                Assert.IsTrue(HardLink.GetLinkCounts(files).All(c => c == null || c == 1));
                Assert.IsFalse(Directory.GetDirectories(clone.GameDir, "*", SearchOption.AllDirectories)
                                        .Any(p => new DirectoryInfo(p).Attributes.HasFlag(FileAttributes.ReparsePoint)));
            }
        }

        [Test]
        public void AddInstance_FolderDuplicatedByHand_GetsItsOwnIdAndSaves()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var orig = steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                        Path.Combine(target, "copy"), null,
                                                        CancellationToken.None);
                var origId   = CopyMetadata.Load(orig.GameDir)!.Id;
                var origSave = Path.Combine(CopySaves.SaveRoot(steam.UserData, origId), "1", "a.sav");
                Directory.CreateDirectory(Path.GetDirectoryName(origSave)!);
                File.WriteAllText(origSave, "modded world");
                var dupDir = Path.Combine(target, "dup");
                Utilities.CopyDirectory(orig.GameDir, dupDir, Array.Empty<string>(), Array.Empty<string>(),
                                        Array.Empty<string>(), Array.Empty<string>());

                var dup = steam.Manager.AddInstance(new GameInstance(new WobblyLife(), dupDir, "Dup"));

                var dupId = CopyMetadata.Load(dup.GameDir)!.Id;
                Assert.AreNotEqual(origId, dupId);
                Assert.AreEqual(origId, CopyMetadata.Load(orig.GameDir)!.Id);
                FileAssert.Exists(Path.Combine(CopySaves.SaveRoot(steam.UserData, dupId), "1", "a.sav"));
            }
        }

        [Test]
        public void DefaultCommandLines_Copy_OnlyItsOwnExes()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var inst = steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                                        Path.Combine(target, "copy"), null,
                                                        CancellationToken.None);

                var cmds = inst.Game.DefaultCommandLines(steam.Manager.SteamLibrary,
                                                         new DirectoryInfo(inst.GameDir));

                Assert.IsTrue(cmds.Length > 0);
                Assert.IsTrue(cmds.All(c => c.Contains(".exe")));
                Assert.IsFalse(cmds.Any(c => c.Contains("steam://")));
            }
        }

        [Test]
        public void DefaultCompatibleVersions_WobblyLife_None()
        {
            CollectionAssert.IsEmpty(new WobblyLife().DefaultCompatibleVersions(new GameVersion(1, 2, 0, 0)));
        }

        [Test]
        public void GameInstance_NewWobblyLifeInstance_WritesExactCompatWithoutAsking()
        {
            using (var dir = new TemporaryDirectory())
            {
                WobblyLifeDirs.Make(dir);

                var inst = new GameInstance(new WobblyLife(), dir, "test");

                FileAssert.Exists(Path.Combine(inst.CkanDir, inst.Game.CompatibleVersionsFile));
                Assert.AreEqual(new GameVersion(1, 2, 0, 0), inst.GameVersionWhenCompatibleVersionsWereStored);
                Assert.IsFalse(inst.CompatibleVersionsAreFromDifferentGameVersion);
                Assert.AreEqual(new GameVersionCriteria(new GameVersion(1, 2, 0, 0)).ToString(),
                                inst.VersionCriteria().ToString());
            }
        }

        [Test]
        public void SteamAppManifest_Read_ParsesStateBuildAndDepots()
        {
            using (var dir = new TemporaryDirectory())
            {
                WobblyLifeDirs.WriteAppManifest(dir, 1026, 123, "999");

                var mf = SteamAppManifest.Read(dir, 1211020)!;

                Assert.AreEqual(1026, mf.StateFlags);
                Assert.IsFalse(mf.IsFullyInstalled);
                Assert.AreEqual(123UL, mf.BuildId);
                Assert.AreEqual("999", mf.DepotManifests["1211023"]);
                Assert.IsNull(SteamAppManifest.Read(dir, 1));
            }
        }

        [Test]
        public void GameCopier_Plan_SkipsNestedPathsOnlyWhereAsked()
        {
            using (var dir = new TemporaryDirectory())
            {
                WobblyLifeDirs.Make(dir);
                WobblyLifeDirs.AddModLoader(dir);
                File.WriteAllText(Path.Combine(dir, "BepInExtra.txt"), "not BepInEx");

                var plan = GameCopier.Plan(dir, new WobblyLife().NotCopiedFromSource);

                var paths = plan.Files.Select(f => f.Path).ToList();
                CollectionAssert.Contains(paths, "BepInExtra.txt");
                CollectionAssert.DoesNotContain(paths, "BepInEx/plugins/SomeMod/SomeMod.dll");
                CollectionAssert.DoesNotContain(paths, "winhttp.dll");
                Assert.AreEqual(plan.Files.Sum(f => f.Size), plan.TotalBytes);
            }
        }
    }
}
