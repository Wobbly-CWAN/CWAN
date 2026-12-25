using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

using NUnit.Framework;

using CKAN;
using CKAN.Instances;
using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: the backup of the Steam worlds before a copy's first Play on a game version,
    /// with temporary folders only
    /// </summary>
    [TestFixture]
    public class SteamWorldsBackupTests
    {
        [SetUp]
        public void SetUp()
        {
            game     = new TemporaryDirectory();
            userData = new TemporaryDirectory();
            meta     = new CopyMetadata() { Version = "1.2.0.0", BuildHash = "e212af2372d" };
            meta.Save(game);
        }

        [TearDown]
        public void TearDown()
        {
            game.Dispose();
            userData.Dispose();
        }

        [Test]
        public void BeforeFirstPlay_MakesAnEqualCopy_AndOnlyReadsTheWorlds()
        {
            MakeWorlds();
            var before = Snapshot(Save);

            Backup();

            CollectionAssert.AreEqual(before, Snapshot(Target("1.2.0.0-e212af2372d")));
            CollectionAssert.AreEqual(before, Snapshot(Save));
            CollectionAssert.AreEqual(new string[] { "steam-worlds-1.2.0.0-e212af2372d" }, Backups());
        }

        [Test]
        public void BeforeFirstPlay_Again_LeavesTheOlderBackupAlone()
        {
            MakeWorlds();
            Backup();
            var first = Snapshot(Target("1.2.0.0-e212af2372d"));

            Backup();
            File.WriteAllText(World, "changed since");
            File.WriteAllText(Path.Combine(Save, "new.sav"), "new since");
            Backup();

            CollectionAssert.AreEqual(first, Snapshot(Target("1.2.0.0-e212af2372d")));
            CollectionAssert.AreEqual(new string[] { "steam-worlds-1.2.0.0-e212af2372d" }, Backups());
        }

        [Test]
        public void BeforeFirstPlay_NewGameVersion_MakesASecondBackup()
        {
            MakeWorlds();
            Backup();
            var first = Snapshot(Target("1.2.0.0-e212af2372d"));
            File.WriteAllText(World, "changed since");
            meta.Version   = "1.3.0.0";
            meta.BuildHash = "abcdef";
            meta.Save(game);

            Backup();

            CollectionAssert.AreEqual(first, Snapshot(Target("1.2.0.0-e212af2372d")));
            CollectionAssert.AreEqual(Snapshot(Save), Snapshot(Target("1.3.0.0-abcdef")));
        }

        [Test]
        public void BeforeFirstPlay_NoVersionOrHash_NamedUnknown()
        {
            MakeWorlds();
            meta.Version   = null;
            meta.BuildHash = null;
            meta.Save(game);

            Backup();

            CollectionAssert.AreEqual(new string[] { "steam-worlds-unknown-unknown" }, Backups());
        }

        [Test]
        public void BeforeFirstPlay_LeftoverHalfCopy_IsReplaced()
        {
            MakeWorlds();
            var partial = Target("1.2.0.0-e212af2372d") + ".partial";
            Directory.CreateDirectory(partial);
            File.WriteAllText(Path.Combine(partial, "half.sav"), "half");

            Backup();

            CollectionAssert.AreEqual(Snapshot(Save), Snapshot(Target("1.2.0.0-e212af2372d")));
            CollectionAssert.AreEqual(new string[] { "steam-worlds-1.2.0.0-e212af2372d" }, Backups());
        }

        [Test]
        public void BeforeFirstPlay_NoSaveFolder_NothingMade()
        {
            Backup();

            Assert.IsFalse(Directory.Exists(Path.Combine(userData, "CWAN")));
        }

        [Test]
        public void BeforeFirstPlay_EmptySaveFolder_NothingMade()
        {
            Directory.CreateDirectory(Path.Combine(Save, "76561190000000000", "SaveSlot_1"));

            Backup();

            Assert.IsFalse(Directory.Exists(Path.Combine(userData, "CWAN")));
        }

        [Test]
        public void BeforeFirstPlay_NotACopy_NothingMade()
        {
            MakeWorlds();
            File.Delete(CopyMetadata.PathIn(game));

            Backup();

            Assert.IsFalse(Directory.Exists(Path.Combine(userData, "CWAN")));
        }

        /// <summary>A game modded in place has an instance.json too, and its worlds aren't Steam's</summary>
        [Test]
        public void InPlaceGame_NeitherBackupMakesAFolder()
        {
            using (var f = new InPlaceFixture())
            {
                f.Modded();
                InPlaceFixture.AddWorld(Path.Combine(f.UserData, "Save"), "world");
                var before = Directory.GetDirectories(f.UserData, "*", SearchOption.AllDirectories);

                SteamWorldsBackup.BeforeFirstPlay(f.Game, f.UserData);
                var risky = SteamWorldsBackup.BeforeRiskyPlay(f.Game, f.UserData);

                Assert.AreEqual(WorldsBackupState.Failed, risky.State);
                CollectionAssert.AreEquivalent(
                    before, Directory.GetDirectories(f.UserData, "*", SearchOption.AllDirectories));
            }
        }

        [Test]
        public void BeforeFirstPlay_NoUserDataFolder_NoException()
        {
            Assert.DoesNotThrow(() => SteamWorldsBackup.BeforeFirstPlay(game, null));
        }

        [Test]
        public void BeforeFirstPlay_TargetCannotBeWritten_NoException()
        {
            MakeWorlds();
            // A file where the backup's folder would go
            File.WriteAllText(Path.Combine(userData, "CWAN"), "in the way");

            Assert.DoesNotThrow(Backup);

            Assert.AreEqual("in the way", File.ReadAllText(Path.Combine(userData, "CWAN")));
        }

        [Test]
        public void BeforeFirstPlay_WorldCannotBeRead_NoException_AndTriedAgain()
        {
            Assume.That(Platform.IsUnix, "Takes the read permission away with chmod");
            MakeWorlds();
            Chmod("000", World);
            try
            {
                Assert.DoesNotThrow(Backup);
                // No backup under the real name, so the next Play tries again
                Assert.IsFalse(Directory.Exists(Target("1.2.0.0-e212af2372d")));
            }
            finally
            {
                Chmod("644", World);
            }

            Backup();

            CollectionAssert.AreEqual(Snapshot(Save), Snapshot(Target("1.2.0.0-e212af2372d")));
        }

        [Test]
        public void BeforeRiskyPlay_NoBackupYet_MakesAnEqualOne_AndOnlyReadsTheWorlds()
        {
            MakeWorlds();
            var before = Snapshot(Save);

            var result = Risky();

            Assert.AreEqual(WorldsBackupState.Made, result.State);
            Assert.AreEqual(Target("1.2.0.0-e212af2372d"), result.Path);
            CollectionAssert.AreEqual(before, Snapshot(result.Path!));
            CollectionAssert.AreEqual(before, Snapshot(Save));
        }

        [Test]
        public void BeforeRiskyPlay_WorldsUnchanged_SameBackup()
        {
            MakeWorlds();
            var first = Risky();

            var again = Risky();

            Assert.AreEqual(WorldsBackupState.Made, again.State);
            Assert.AreEqual(first.Path, again.Path);
            Assert.AreEqual(1, Backups().Length);
        }

        [Test]
        public void BeforeRiskyPlay_WorldsChanged_SecondDatedBackup()
        {
            MakeWorlds();
            var first  = Risky();
            var before = Snapshot(first.Path!);
            File.WriteAllText(World, "changed since");

            var second = Risky(Time);

            Assert.AreEqual(Target("1.2.0.0-e212af2372d-20261224-120000"), second.Path);
            CollectionAssert.AreEqual(Snapshot(Save), Snapshot(second.Path!));
            CollectionAssert.AreEqual(before, Snapshot(first.Path!));
        }

        [Test]
        public void BeforeRiskyPlay_ChangedFileOfTheSameLength_CountsAsChanged()
        {
            MakeWorlds();
            var first = Risky();
            File.WriteAllText(World, "the Steam WORLD");

            var second = Risky();

            Assert.AreNotEqual(first.Path, second.Path);
            Assert.AreEqual("the Steam WORLD",
                            File.ReadAllText(Path.Combine(second.Path!, "76561190000000000",
                                                          "SaveSlot_1", "PlayerData.sav")));
        }

        [Test]
        public void BeforeRiskyPlay_TwiceInOneSecond_BothKept()
        {
            MakeWorlds();
            Risky();
            File.WriteAllText(World, "one");
            var one = Risky(Time);
            File.WriteAllText(World, "two");

            var two = Risky(Time);

            Assert.AreEqual(one.Path + "-2", two.Path);
            Assert.AreEqual(3, Backups().Length);
        }

        [Test]
        public void BeforeRiskyPlay_TooManyDated_OldestRemoved_PlainKept()
        {
            MakeWorlds();
            meta.Version = "1.1.0.0";
            meta.Save(game);
            Risky();
            meta.Version = "1.2.0.0";
            meta.Save(game);
            File.WriteAllText(World, "plain");
            Risky();
            MakeDated(21);
            File.WriteAllText(World, "the newest");

            var made = Risky(Time);

            var left = Backups();
            var dated = left.Where(n => n.Contains("-2026")).ToArray();
            Assert.AreEqual(SteamWorldsBackup.KeepLater, dated.Length);
            CollectionAssert.Contains(dated, Path.GetFileName(made.Path));
            CollectionAssert.DoesNotContain(left, DatedName(0));
            CollectionAssert.DoesNotContain(left, DatedName(1));
            CollectionAssert.Contains(left, DatedName(2));
            CollectionAssert.Contains(left, "steam-worlds-1.1.0.0-e212af2372d");
            CollectionAssert.Contains(left, "steam-worlds-1.2.0.0-e212af2372d");
        }

        [Test]
        public void BeforeRiskyPlay_CopyFails_NothingRemoved_NoHalfCopy()
        {
            Assume.That(Platform.IsUnix, "Takes the read permission away with chmod");
            MakeWorlds();
            Risky();
            MakeDated(21);
            var before = Backups();
            File.WriteAllText(World, "changed since");
            Chmod("000", World);
            try
            {
                var result = Risky(Time);

                Assert.AreEqual(WorldsBackupState.Failed, result.State);
                Assert.IsNull(result.Path);
                CollectionAssert.AreEqual(before, Backups());
            }
            finally
            {
                Chmod("644", World);
            }
        }

        [Test]
        public void BeforeRiskyPlay_WorldCannotBeRead_Failed_AndTriedAgain()
        {
            Assume.That(Platform.IsUnix, "Takes the read permission away with chmod");
            MakeWorlds();
            Chmod("000", World);
            try
            {
                Assert.AreEqual(WorldsBackupState.Failed, Risky().State);
            }
            finally
            {
                Chmod("644", World);
            }

            Assert.AreEqual(WorldsBackupState.Made, Risky().State);
        }

        [Test]
        public void BeforeRiskyPlay_TargetCannotBeWritten_Failed()
        {
            MakeWorlds();
            // A file where the backup's folder would go
            File.WriteAllText(Path.Combine(userData, "CWAN"), "in the way");

            Assert.AreEqual(WorldsBackupState.Failed, Risky().State);
        }

        [Test]
        public void BeforeRiskyPlay_NoWorlds_NothingThere()
        {
            Assert.AreEqual(WorldsBackupState.NothingThere, Risky().State);
            Directory.CreateDirectory(Path.Combine(Save, "76561190000000000", "SaveSlot_1"));
            Assert.AreEqual(WorldsBackupState.NothingThere, Risky().State);
            Assert.IsFalse(Directory.Exists(Path.Combine(userData, "CWAN")));
        }

        [Test]
        public void BeforeRiskyPlay_NoUserDataFolder_Failed()
        {
            Assert.AreEqual(WorldsBackupState.Failed,
                            SteamWorldsBackup.BeforeRiskyPlay(game, null).State);
        }

        [Test]
        public void BeforeRiskyPlay_OldBackupUnreadable_NewOneMade()
        {
            Assume.That(Platform.IsUnix, "Takes the read permission away with chmod");
            MakeWorlds();
            var first = Risky();
            var file  = Path.Combine(first.Path!, "Backups", "old.bak");
            Chmod("000", file);
            try
            {
                var second = Risky(Time);

                Assert.AreEqual(WorldsBackupState.Made, second.State);
                Assert.AreNotEqual(first.Path, second.Path);
            }
            finally
            {
                Chmod("644", file);
            }
        }

        [Test]
        public void BeforeRiskyPlay_LeftoverHalfCopyCannotBeRemoved_StillMade()
        {
            Assume.That(Platform.IsUnix, "Takes the write permission away with chmod");
            MakeWorlds();
            var stuck = Target("1.2.0.0-e212af2372d") + ".partial";
            Directory.CreateDirectory(Path.Combine(stuck, "sub"));
            File.WriteAllText(Path.Combine(stuck, "sub", "half.sav"), "half");
            Chmod("500", Path.Combine(stuck, "sub"));
            try
            {
                var result = Risky();

                Assert.AreEqual(WorldsBackupState.Made, result.State);
                CollectionAssert.AreEqual(Snapshot(Save), Snapshot(result.Path!));
            }
            finally
            {
                Chmod("700", Path.Combine(stuck, "sub"));
            }
        }

        [Test]
        public void BeforeRiskyPlay_OldOneOnlyPartlyRemovable_DoesNotLookComplete()
        {
            Assume.That(Platform.IsUnix, "Takes the write permission away with chmod");
            MakeWorlds();
            Backup();
            MakeDated(SteamWorldsBackup.KeepLater);
            var oldest = Path.Combine(CopySaves.CopyDataDir(userData, meta.Id), DatedName(0));
            Directory.CreateDirectory(Path.Combine(oldest, "sub"));
            File.WriteAllText(Path.Combine(oldest, "sub", "stuck.sav"), "stuck");
            Chmod("500", Path.Combine(oldest, "sub"));
            try
            {
                File.WriteAllText(World, "changed since");
                Assert.AreEqual(WorldsBackupState.Made, Risky().State);
                Assert.IsFalse(Directory.Exists(oldest));
            }
            finally
            {
                Chmod("700", Path.Combine(Directory.Exists(oldest) ? oldest : oldest + ".partial", "sub"));
            }
        }

        private static readonly DateTime Time = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

        private WorldsBackup Risky(DateTime? now = null)
            => SteamWorldsBackup.BeforeRiskyPlay(game, userData, now);

        private string DatedName(int i)
            => $"steam-worlds-1.2.0.0-e212af2372d-202601{i + 1:00}-000000";

        private void MakeDated(int count)
        {
            for (var i = 0; i < count; ++i)
            {
                var dir = Path.Combine(CopySaves.CopyDataDir(userData, meta.Id), DatedName(i));
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "older.sav"), $"older {i}");
            }
        }

        private string Save => Path.Combine(userData, "Save");

        private string World => Path.Combine(Save, "76561190000000000", "SaveSlot_1", "PlayerData.sav");

        private string Target(string version)
            => Path.Combine(CopySaves.CopyDataDir(userData, meta.Id), $"steam-worlds-{version}");

        private void Backup() => SteamWorldsBackup.BeforeFirstPlay(game, userData);

        private string[] Backups()
            => Directory.GetDirectories(CopySaves.CopyDataDir(userData, meta.Id))
                        .Select(d => Path.GetFileName(d))
                        .OrderBy(n => n, StringComparer.Ordinal)
                        .ToArray();

        private void MakeWorlds()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(World)!);
            File.WriteAllText(World, "the Steam world");
            Directory.CreateDirectory(Path.Combine(Save, "Backups"));
            File.WriteAllBytes(Path.Combine(Save, "Backups", "old.bak"), new byte[] { 1, 2, 3 });
        }

        private static List<string> Snapshot(string dir)
        {
            using (var sha = SHA256.Create())
            {
                return Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
                                .Select(f => $"{f.Substring(dir.Length + 1)} {Convert.ToBase64String(sha.ComputeHash(File.ReadAllBytes(f)))}")
                                .OrderBy(s => s, StringComparer.Ordinal)
                                .ToList();
            }
        }

        private static void Chmod(string mode, string path)
        {
            using (var proc = Process.Start("chmod", $"{mode} \"{path}\"")!)
            {
                proc.WaitForExit();
            }
        }

        private TemporaryDirectory game     = null!;
        private TemporaryDirectory userData = null!;
        private CopyMetadata       meta     = null!;
    }
}
