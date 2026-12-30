using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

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
                            File.ReadAllText(Path.Combine(second.Path!, Slot, "PlayerData.sav")));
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

        // The backup at every Play

        [Test]
        public void BeforePlay_First_MakesThePlainOneWithItsDates()
        {
            MakeWorlds();
            File.SetLastWriteTimeUtc(World, Time.AddDays(-7));
            var before = Snapshot(Save);

            var result = Play();

            Assert.AreEqual(WorldsBackupState.Made, result.State);
            Assert.AreEqual(Target("1.2.0.0-e212af2372d"), result.Path);
            CollectionAssert.AreEqual(before, Snapshot(result.Path!));
            CollectionAssert.AreEqual(before, Snapshot(Save));
            foreach (var file in Directory.GetFiles(Save, "*", SearchOption.AllDirectories))
            {
                var copy = Path.Combine(result.Path!, file.Substring(Save.Length + 1));
                Assert.That(File.GetLastWriteTimeUtc(copy),
                            Is.EqualTo(File.GetLastWriteTimeUtc(file)).Within(TimeSpan.FromSeconds(2)),
                            file);
            }
            Assert.AreEqual(Time.AddDays(-7), File.GetLastWriteTimeUtc(World), "only read");
        }

        [Test]
        public void BeforePlay_Unchanged_NoneMade()
        {
            MakeWorlds();
            var first = Play();

            var again = Play();

            Assert.AreEqual(first.Path, again.Path);
            Assert.AreEqual(1, Backups().Length);
            Assert.IsEmpty(Marks());
        }

        [Test]
        public void BeforePlay_Changed_DatedOne()
        {
            MakeWorlds();
            var first  = Play();
            var before = Snapshot(first.Path!);
            Change("changed since", TimeSpan.FromHours(1));

            var second = Play(Time);

            Assert.AreEqual(Target("1.2.0.0-e212af2372d-20261224-120000"), second.Path);
            CollectionAssert.AreEqual(Snapshot(Save), Snapshot(second.Path!));
            CollectionAssert.AreEqual(before, Snapshot(first.Path!));
            Assert.IsEmpty(Marks(), "newer worlds are nothing to worry about");
        }

        [Test]
        public void BeforePlay_OlderWorlds_TheNewestBackupIsKept()
        {
            MakeWorlds();
            Play();
            Change("the good world", TimeSpan.FromHours(1));
            var good = Play(Time);
            Change("an old world", TimeSpan.FromDays(-30));

            var bad = Play(Time.AddHours(1));

            CollectionAssert.AreEqual(Snapshot(Save), Snapshot(bad.Path!));
            CollectionAssert.AreEqual(new string[] { Path.GetFileName(good.Path) + ".keep" }, Marks());
        }

        /// <summary>The worlds went back to what an older backup has: nothing to copy</summary>
        [Test]
        public void BeforePlay_WorldsBackToAnOlderBackup_TheNewestIsStillKept()
        {
            MakeWorlds();
            var old    = File.ReadAllText(World);
            var date   = File.GetLastWriteTimeUtc(World);
            var first  = Play();
            Change("the good world", TimeSpan.FromHours(1));
            var good = Play(Time);
            File.WriteAllText(World, old);
            File.SetLastWriteTimeUtc(World, date);

            var again = Play(Time.AddHours(1));

            Assert.AreEqual(first.Path, again.Path);
            CollectionAssert.AreEqual(new string[] { Path.GetFileName(good.Path) + ".keep" }, Marks());
        }

        [Test]
        public void BeforePlay_AWorldGone_TheNewestBackupIsKept()
        {
            MakeWorlds();
            File.WriteAllText(Path.Combine(Save, "Settings.sav"), "settings");
            var first = Play();
            File.Delete(World);

            Play(Time);

            CollectionAssert.AreEqual(new string[] { Path.GetFileName(first.Path) + ".keep" }, Marks());
        }

        [Test]
        public void BeforePlay_TooManyDated_OldestRemoved_KeptBaselineAndPlainStay()
        {
            MakeWorlds();
            Play();
            MakeDated(23);
            var folder = CopySaves.CopyDataDir(userData, meta.Id);
            File.WriteAllText(Path.Combine(folder, DatedName(0) + ".keep"), "");
            WriteWatch(DatedName(1));
            Change("changed since", TimeSpan.FromHours(1));

            var made = Play(Time);

            var left = Backups();
            CollectionAssert.Contains(left, Path.GetFileName(made.Path));
            CollectionAssert.Contains(left, DatedName(0), "marked");
            CollectionAssert.Contains(left, DatedName(1), "the watch needs it");
            CollectionAssert.DoesNotContain(left, DatedName(2));
            CollectionAssert.DoesNotContain(left, DatedName(3));
            CollectionAssert.Contains(left, DatedName(4));
            CollectionAssert.Contains(left, "steam-worlds-1.2.0.0-e212af2372d");
        }

        [Test]
        public void BeforePlay_DatedTooBig_OldestRemoved_NewestFiveStay()
        {
            MakeWorlds();
            Play();
            MakeDated(10);
            var folder = CopySaves.CopyDataDir(userData, meta.Id);
            File.WriteAllText(Path.Combine(folder, DatedName(1) + ".keep"), "");
            WriteWatch(DatedName(2));
            Change("changed since", TimeSpan.FromHours(1));

            var made = Play(Time, new BackupOptions() { DatedBytes = 1 });

            CollectionAssert.AreEquivalent(
                new string[]
                {
                    "steam-worlds-1.2.0.0-e212af2372d",
                    Path.GetFileName(made.Path!),
                    DatedName(9), DatedName(8), DatedName(7), DatedName(6),
                    DatedName(1), DatedName(2),
                },
                Backups());
        }

        [Test]
        public void BeforePlay_DatedWithinTheSize_NoneRemoved()
        {
            MakeWorlds();
            Play();
            MakeDated(10);
            Change("changed since", TimeSpan.FromHours(1));

            Play(Time, new BackupOptions() { DatedBytes = 1000 });

            Assert.AreEqual(12, Backups().Length);
        }

        [TestCase("{ half"), TestCase(""), TestCase("{}")]
        public void BeforePlay_WatchUnreadable_NothingRemoved(string json)
        {
            MakeWorlds();
            Play();
            MakeDated(23);
            File.WriteAllText(Path.Combine(CopySaves.CopyDataDir(userData, meta.Id), "worlds-watch.json"),
                              json);
            Change("changed since", TimeSpan.FromHours(1));

            Play(Time, new BackupOptions() { DatedBytes = 1 });

            Assert.AreEqual(25, Backups().Length);
        }

        [Test]
        public void BeforePlay_WorldLocked_Failed_OlderBackupsIntact_NoHalfCopy()
        {
            MakeWorlds();
            var first  = Play();
            var before = Snapshot(first.Path!);
            MakeDated(23);
            var backups = Backups();
            Change("changed since", TimeSpan.FromHours(1));
            var waits = new List<TimeSpan>();

            using (new FileStream(World, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var result = Play(Time, new BackupOptions() { Pause = waits.Add });

                Assert.AreEqual(WorldsBackupState.Failed, result.State);
                Assert.IsNull(result.Path);
            }

            CollectionAssert.AreEqual(new TimeSpan[] { TimeSpan.FromSeconds(1) }, waits, "tried twice");
            CollectionAssert.AreEqual(backups, Backups());
            CollectionAssert.AreEqual(before, Snapshot(first.Path!));
            Assert.AreEqual("changed since", File.ReadAllText(World));
        }

        [Test]
        public void BeforePlay_WorldFreeAtTheSecondTry_Made()
        {
            MakeWorlds();
            Play();
            Change("changed since", TimeSpan.FromHours(1));
            var held = new FileStream(World, FileMode.Open, FileAccess.Read, FileShare.None);

            var result = Play(Time, new BackupOptions() { Pause = t => held.Dispose() });

            Assert.AreEqual(WorldsBackupState.Made, result.State);
            CollectionAssert.AreEqual(Snapshot(Save), Snapshot(result.Path!));
        }

        [Test]
        public void BeforePlay_DiskFull_NothingCopied()
        {
            MakeWorlds();
            var low = new BackupOptions() { FreeSpace = dir => 10L << 20, Pause = t => {} };

            Assert.AreEqual(WorldsBackupState.Failed, Play(Time, low).State);
            Assert.IsEmpty(Backups());

            var first = Play();
            Assert.AreEqual(first.Path, Play(Time, low).Path, "nothing to copy");
            Change("changed since", TimeSpan.FromHours(1));
            Assert.AreEqual(WorldsBackupState.Failed, Play(Time, low).State);
            Assert.AreEqual(1, Backups().Length);
        }

        [Test]
        public void BeforePlay_NoWorlds_NothingThere_NotACopy_Failed()
        {
            Assert.AreEqual(WorldsBackupState.NothingThere, Play().State);
            MakeWorlds();
            File.Delete(CopyMetadata.PathIn(game));
            Assert.AreEqual(WorldsBackupState.Failed, Play().State);
            Assert.IsFalse(Directory.Exists(Path.Combine(userData, "CWAN")));
        }

        [Test]
        public void BeforePlay_InPlaceGame_NoFileAtAll()
        {
            using (var f = new InPlaceFixture())
            {
                f.Modded();
                InPlaceFixture.AddWorld(Path.Combine(f.UserData, "Save"), "world");
                var before = Directory.GetFileSystemEntries(f.UserData, "*", SearchOption.AllDirectories);

                var result = SteamWorldsBackup.BeforePlay(f.Game, f.UserData);

                Assert.AreEqual(WorldsBackupState.Failed, result.State);
                Assert.IsFalse(SteamWorldsBackup.NeedsFirst(f.Game, f.UserData));
                CollectionAssert.AreEquivalent(
                    before, Directory.GetFileSystemEntries(f.UserData, "*", SearchOption.AllDirectories));
            }
        }

        [Test]
        public void NeedsFirst_UntilTheVersionHasOne()
        {
            MakeWorlds();
            Assert.IsTrue(SteamWorldsBackup.NeedsFirst(game, userData));

            Play();

            Assert.IsFalse(SteamWorldsBackup.NeedsFirst(game, userData));
        }

        /// <summary>The window's thread may be the caller, so no retry hides a failure</summary>
        [Test]
        public void Play_AnotherProcessBackingUp_WaitsThenFails_ItsHalfCopyStays()
        {
            MakeWorlds();
            var other = StartOther("hold");
            try
            {
                Assert.AreEqual("HELD", Line(other));
                var options = new BackupOptions() { LockWait = TimeSpan.FromMilliseconds(300) };

                Assert.AreEqual(WorldsBackupState.Failed, Play(Time, options).State);
                var watch = Stopwatch.StartNew();
                Assert.AreEqual(WorldsBackupState.Failed, Risky().State);
                Assert.That(watch.Elapsed, Is.InRange(TimeSpan.FromSeconds(4.5),
                                                      TimeSpan.FromSeconds(30)));
                Assert.IsEmpty(Backups().Where(n => !n.EndsWith(".partial")));

                other.StandardInput.WriteLine();
                other.StandardInput.Flush();
                Assert.AreEqual("Made", Line(other));
                Assert.IsTrue(other.WaitForExit(30000));
                Assert.AreEqual(WorldsBackupState.Made, Play(Time, options).State);
                Assert.AreEqual(1, Backups().Length);
            }
            finally
            {
                End(other);
            }
        }

        /// <summary>A shortcut clicked twice: each removed the other's half copies</summary>
        [Test]
        public void Play_TwoProcessesAtOnce_NoneFails_NoneIncomplete()
        {
            MakeWorlds();
            for (var i = 0; i < 60; ++i)
            {
                File.WriteAllText(Path.Combine(Save, $"{i:00}.sav"), new string('x', 300) + i);
            }
            var files = Snapshot(Save).Count;
            var other = StartOther("rounds");
            try
            {
                Assert.AreEqual("READY", Line(other));
                var folder = CopySaves.CopyDataDir(userData, meta.Id);
                var random = new Random(1);
                var watch  = Stopwatch.StartNew();
                for (var round = 0; watch.Elapsed < TimeSpan.FromSeconds(5); ++round)
                {
                    Change($"round {round}", TimeSpan.FromMinutes(1));
                    var at = Time.AddMinutes(round);
                    other.StandardInput.WriteLine(at.Ticks);
                    other.StandardInput.Flush();
                    // Start at different points of the other's copy
                    Thread.Sleep(random.Next(0, 6));

                    var retries = 0;
                    var mine    = Play(at.AddSeconds(30), new BackupOptions() { Pause = t => ++retries });
                    var theirs  = Line(other);

                    Assert.AreEqual(WorldsBackupState.Made, mine.State, $"mine, round {round}");
                    Assert.AreEqual(0, retries, $"mine tried twice, round {round}");
                    Assert.AreEqual("Made", theirs, $"theirs, round {round}");
                    foreach (var dir in Directory.GetDirectories(folder))
                    {
                        Assert.AreEqual(files,
                                        Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length,
                                        $"{dir}, round {round}");
                    }
                }
            }
            finally
            {
                End(other);
            }
        }

        [Test]
        public void BeforePlay_EmptySave_ThenNewWorlds_TheGoodBackupStays()
        {
            MakeWorlds();
            PlayAndWatch(Time);
            Change("GOOD", TimeSpan.FromHours(1));
            var good = PlayAndWatch(Time.AddMinutes(1)).Path!;
            Directory.Delete(Save, true);

            Assert.AreEqual(WorldsBackupState.NothingThere, Play(Time.AddMinutes(2)).State);
            MakeWorlds();
            for (var i = 0; i < 21; ++i)
            {
                Change($"new {i}", TimeSpan.FromDays(1));
                PlayAndWatch(Time.AddHours(i + 1));
            }

            Assert.AreEqual("GOOD", File.ReadAllText(Path.Combine(good, Slot, "PlayerData.sav")));
        }

        [TestCase(false), TestCase(true)]
        public void BeforePlay_AfterARiskyStartsBackup_TheGoodOneIsStillKept(bool risky)
        {
            MakeWorlds();
            Play(Time);
            Change("GOOD", TimeSpan.FromHours(1));
            var good = Play(Time.AddMinutes(1)).Path!;
            Change("old cloud", TimeSpan.FromDays(-9));

            if (risky)
            {
                Risky(Time.AddMinutes(2));
            }
            Play(Time.AddMinutes(3));

            FileAssert.Exists(good + ".keep");
        }

        [Test]
        public void BeforePlay_WorldsReplacedBeforeTheSecondTry_TheGoodBackupIsKept()
        {
            MakeWorlds();
            Play(Time);
            Change("GOOD", TimeSpan.FromHours(1));
            var good = Play(Time.AddMinutes(1)).Path!;
            Change("GOOD+", TimeSpan.FromHours(1));
            var held = new FileStream(World, FileMode.Open, FileAccess.Read, FileShare.None);

            var result = Play(Time.AddMinutes(2), new BackupOptions()
            {
                Pause = t =>
                {
                    held.Dispose();
                    Change("old cloud", TimeSpan.FromDays(-9));
                },
            });

            Assert.AreEqual(WorldsBackupState.Made, result.State);
            FileAssert.Exists(good + ".keep");
        }

        /// <summary>After a wrong date in the future, the names still say which is newest</summary>
        [TestCase(false), TestCase(true)]
        public void BeforePlay_ClockSetBack_TheLastGoodBackupStays(bool setBack)
        {
            MakeWorlds();
            var clock = Time;
            PlayAndWatch(clock);
            for (var i = 0; i < 20; ++i)
            {
                Change($"w{i}", TimeSpan.FromHours(1));
                PlayAndWatch(clock = clock.AddMinutes(1));
            }
            Change("GOOD", TimeSpan.FromDays(2));
            clock = setBack ? clock.AddYears(-6) : clock.AddMinutes(1);
            var good = PlayAndWatch(clock).Path!;
            // Rolled back, but newer than the one before the good one
            Change("old", TimeSpan.FromHours(-12));
            PlayAndWatch(clock = clock.AddMinutes(1));
            for (var i = 0; i < 2; ++i)
            {
                Change($"later{i}", TimeSpan.FromDays(1));
                PlayAndWatch(clock = clock.AddMinutes(1));
            }

            Assert.IsTrue(Directory.Exists(good), good);
            FileAssert.Exists(good + ".keep");
        }

        /// <summary>Steam's own note must not fill the 20 places</summary>
        [Test]
        public void BeforePlay_OnlySteamsNoteChanged_NoneMade()
        {
            MakeWorlds();
            var first = Play(Time);
            var note  = Path.Combine(Save, "76561190000000000", "steam_autocloud.vdf");

            for (var i = 0; i < 3; ++i)
            {
                File.WriteAllText(note, new string('x', i + 1));
                File.SetLastWriteTimeUtc(note, Time.AddDays(i));

                Assert.AreEqual(first.Path, Play(Time.AddMinutes(i + 1)).Path);
            }
        }

        [TestCase(4), TestCase(int.MaxValue)]
        public void BeforePlay_TheRenameBlocked_FiveTries(int blocked)
        {
            MakeWorlds();
            var moves  = 0;
            var pauses = new List<TimeSpan>();
            var options = new BackupOptions()
            {
                Move  = (from, to) =>
                {
                    if (++moves <= blocked)
                    {
                        throw new IOException("in use");
                    }
                    Directory.Move(from, to);
                },
                Pause = pauses.Add,
            };

            var result = Play(Time, options);

            if (blocked == 4)
            {
                Assert.AreEqual(WorldsBackupState.Made, result.State);
                Assert.AreEqual(5, moves);
                Assert.AreEqual(4, pauses.Count);
                CollectionAssert.AreEqual(Snapshot(Save), Snapshot(result.Path!));
            }
            else
            {
                // Five for the version's first backup and five for this Play's, at both tries
                Assert.AreEqual(WorldsBackupState.Failed, result.State);
                Assert.AreEqual(20, moves);
                Assert.IsEmpty(Backups());
            }
        }

        /// <summary>Steam may have a world open for writing while it's compared</summary>
        [Test]
        public void BeforeRiskyPlay_AWorldOpenForWriting_StillCompared()
        {
            MakeWorlds();
            var first = Risky();

            using (new FileStream(World, FileMode.Open, FileAccess.ReadWrite,
                                  FileShare.ReadWrite | FileShare.Delete))
            {
                Assert.AreEqual(first.Path, Risky(Time).Path);
            }
        }

        // How Play and the backup go beside each other

        [Test]
        public void Beside_ASlowBackup_IsDoneBeforeSteamIsOpened()
        {
            var done = false;
            var seen = false;

            SteamWorldsBackup.Beside(() => { seen = done; return true; },
                                     () =>
                                     {
                                         Thread.Sleep(300);
                                         done = true;
                                     },
                                     true, TimeSpan.FromSeconds(5));

            Assert.IsTrue(seen);
            Assert.AreEqual(TimeSpan.FromSeconds(60), SteamWorldsBackup.FirstWait);
        }

        [Test]
        public void Beside_TheBackupStartsBeforeTheChecks()
        {
            using (var started = new ManualResetEventSlim())
            {
                var seen = false;

                Assert.IsTrue(SteamWorldsBackup.Beside(() => seen = started.Wait(TimeSpan.FromSeconds(10)),
                                                       started.Set, false, TimeSpan.Zero));

                Assert.IsTrue(seen);
            }
        }

        [Test]
        public void Beside_AStuckBackup_LetsPlayGoOn()
        {
            using (var release = new ManualResetEventSlim())
            {
                var watch = Stopwatch.StartNew();

                Assert.IsTrue(SteamWorldsBackup.Beside(() => true,
                                                       () => release.Wait(TimeSpan.FromSeconds(60)),
                                                       false, TimeSpan.FromMilliseconds(200)));

                Assert.Less(watch.Elapsed, TimeSpan.FromSeconds(30));
                release.Set();
            }
            Assert.AreEqual(TimeSpan.FromSeconds(5), SteamWorldsBackup.PlayWait);
        }

        [Test]
        public void Beside_TheFirstBackup_IsWaitedFor()
        {
            var done = false;

            SteamWorldsBackup.Beside(() => true,
                                     () =>
                                     {
                                         Thread.Sleep(500);
                                         done = true;
                                     },
                                     true, TimeSpan.Zero);

            Assert.IsTrue(done);
        }

        [Test]
        public void Beside_Refused_OrTheBackupThrows()
        {
            Assert.IsFalse(SteamWorldsBackup.Beside(() => false, () => {}, false, TimeSpan.Zero));
            Assert.IsTrue(SteamWorldsBackup.Beside(() => true,
                                                   () => throw new InvalidOperationException("no"),
                                                   true, TimeSpan.Zero));
        }

        private WorldsBackup Play(DateTime? now = null, BackupOptions? options = null)
            => SteamWorldsBackup.BeforePlay(game, userData, now, options ?? new BackupOptions());

        /// <summary>As at Play: the backup, then the watch on it</summary>
        private WorldsBackup PlayAndWatch(DateTime now)
        {
            var result = Play(now);
            SteamWorldsWatch.Begin(game, userData, result.Path!, now);
            return result;
        }

        /// <summary>A second CWAN, as its own process</summary>
        private Process StartOther(string mode)
            => Tests.Core.Registry.RegistryLockStressTests.Start(
                   $"worlds \"{game.Directory.FullName}\" \"{userData.Directory.FullName}\" {mode}");

        private static string Line(Process other)
        {
            var line = other.StandardOutput.ReadLineAsync();
            Assert.IsTrue(line.Wait(30000), "the other process said nothing for 30 s");
            return line.Result ?? "(it ended without a word)";
        }

        private static void End(Process other)
        {
            if (!other.HasExited)
            {
                other.Kill();
                other.WaitForExit();
            }
            other.Dispose();
        }

        /// <summary>A different world, written so much later (or earlier) than the old one</summary>
        private void Change(string text, TimeSpan later)
        {
            var date = File.GetLastWriteTimeUtc(World) + later;
            File.WriteAllText(World, text);
            File.SetLastWriteTimeUtc(World, date);
        }

        private string[] Marks()
            => Directory.GetFiles(CopySaves.CopyDataDir(userData, meta.Id), "*.keep")
                        .Select(f => Path.GetFileName(f))
                        .OrderBy(n => n, StringComparer.Ordinal)
                        .ToArray();

        private void WriteWatch(string backup)
            => File.WriteAllText(
                   Path.Combine(CopySaves.CopyDataDir(userData, meta.Id), "worlds-watch.json"),
                   $"{{\"Backup\":\"{backup}\",\"Started\":\"2026-12-24T12:00:00Z\",\"Looked\":false}}");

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

        private string World => Path.Combine(Save, Slot, "PlayerData.sav");

        private static readonly string Slot = Path.Combine("76561190000000000", "GameSaves", "SaveSlot_1");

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
