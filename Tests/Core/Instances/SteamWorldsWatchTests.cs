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
using CKAN.Games.WobblyLife;
using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: the look at the Steam worlds after the game, with temporary folders only.
    /// No test waits: time passes when the look asks to wait.
    /// </summary>
    [TestFixture]
    public class SteamWorldsWatchTests
    {
        [SetUp]
        public void SetUp()
        {
            game     = new TemporaryDirectory();
            userData = new TemporaryDirectory();
            WobblyLifeDirs.Make(game);
            meta     = new CopyMetadata() { Version = "1.2.0.0", BuildHash = "e212af2372d" };
            meta.Save(game);
            inst     = new GameInstance(new WobblyLife(), game, "copy");
            elapsed  = TimeSpan.Zero;
            later    = new List<(int, Action)>();
            running  = () => false;
            timing   = new WatchTiming()
            {
                UserDataDir = i => userData.Directory.FullName,
                IsRunning   = i => running(),
                Wait        = (time, token) =>
                {
                    token.ThrowIfCancellationRequested();
                    elapsed += time;
                    foreach (var (_, act) in later.Where(l => TimeSpan.FromSeconds(l.at) <= elapsed)
                                                  .ToArray())
                    {
                        later.RemoveAll(l => l.act == act);
                        act();
                    }
                },
            };
            Put("1", "the good world", Date);
        }

        [TearDown]
        public void TearDown()
        {
            game.Dispose();
            userData.Dispose();
        }

        [Test]
        public void NoWatch_Null_AndNoWait()
        {
            Assert.IsNull(AfterExit());
            Assert.IsNull(AtOpen());
            Assert.AreEqual(TimeSpan.Zero, elapsed);
        }

        [TestCase("the good world", 0,  WorldsChange.Same),
         TestCase("played on",      60, WorldsChange.Newer),
         TestCase("an old world",  -60, WorldsChange.Older)]
        public void AfterExit_Compares_After30Seconds(string text, int seconds, WorldsChange expected)
        {
            var backup = Play();
            Put("1", text, Date.AddSeconds(seconds));

            var news = AfterExit();

            Assert.AreEqual(expected, news?.Change);
            Assert.AreEqual(backup, news?.Backup);
            Assert.IsFalse(news!.AtOpen);
            Assert.AreEqual(TimeSpan.FromSeconds(30), elapsed);
            Assert.AreEqual(expected < WorldsChange.Older, Looked());
        }

        [Test]
        public void AfterExit_ASyncFiveSecondsAfterTheExit_Seen()
        {
            Play();
            later.Add((5, () => Put("1", "an old world", Date.AddDays(-1))));

            Assert.AreEqual(WorldsChange.Older, AfterExit()?.Change);
        }

        [Test]
        public void AfterExit_StillChangingAt30Seconds_WaitsForTenQuietOnes()
        {
            Play();
            for (var at = 3; at <= 45; at += 3)
            {
                var i = at;
                later.Add((i, () => Put("1", new string('x', i), Date.AddSeconds(i))));
            }

            AfterExit();

            // The last change is seen at 45 s, and 12 s is the first poll past 10 quiet ones
            Assert.AreEqual(TimeSpan.FromSeconds(57), elapsed);
        }

        [Test]
        public void AfterExit_NeverQuiet_StopsAt120Seconds()
        {
            Play();
            for (var at = 3; at <= 300; at += 3)
            {
                var i = at;
                later.Add((i, () => Put("1", new string('x', i), Date.AddSeconds(i))));
            }

            Assert.AreEqual(WorldsChange.Newer, AfterExit()?.Change);

            Assert.AreEqual(TimeSpan.FromSeconds(120), elapsed);
        }

        [Test]
        public void AfterExit_WaitsWhileTheGameRuns()
        {
            Play();
            var on = true;
            running = () => on;
            later.Add((60, () => on = false));

            Assert.AreEqual(WorldsChange.Same, AfterExit()?.Change);

            Assert.AreEqual(TimeSpan.FromSeconds(90), elapsed);
        }

        [Test]
        public void AfterExit_GameStartedAgain_Null_WatchStays()
        {
            Play();
            var on = false;
            running = () => on;
            later.Add((9, () => on = true));
            Put("1", "an old world", Date.AddDays(-1));

            Assert.IsNull(AfterExit());

            Assert.IsFalse(Looked());
        }

        [Test]
        public void AfterExit_Cancelled_Null_WatchStays()
        {
            Play();
            using (var cancel = new CancellationTokenSource())
            {
                later.Add((9, cancel.Cancel));

                Assert.IsNull(SteamWorldsWatch.AfterExit(inst, cancel.Token, timing));
            }
            Assert.IsFalse(Looked());
        }

        [Test]
        public void AfterExit_WorldsLocked_TriedFiveTimesMore_ThenLeftForLater()
        {
            Play();
            Put("1", "THE GOOD WORLD", Date.AddDays(-1));
            using (new FileStream(World("1"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.IsNull(AfterExit());
            }
            Assert.AreEqual(TimeSpan.FromSeconds(30 + 5 * 3), elapsed);
            Assert.IsFalse(Looked());
            Assert.AreEqual(WorldsChange.Older, AtOpen()?.Change);
        }

        /// <summary>Steam may bring old worlds after CWAN has looked</summary>
        [Test]
        public void AtOpen_LateSync_Found()
        {
            var backup = Play();
            AfterExit();
            Put("1", "an old world", Date.AddDays(-1));

            var news = AtOpen();

            Assert.AreEqual(WorldsChange.Older, news?.Change);
            Assert.AreEqual(backup, news?.Backup);
            Assert.IsTrue(news!.AtOpen);
        }

        /// <summary>CWAN was closed before the game, so nobody looked</summary>
        [TestCase(false), TestCase(true)]
        public void AtOpen_NobodyLooked_OlderAndGoneCount(bool gone)
        {
            Play();
            if (gone)
            {
                File.Delete(World("1"));
            }
            else
            {
                Put("1", "an old world", Date.AddDays(-1));
            }

            Assert.AreEqual(gone ? WorldsChange.Gone : WorldsChange.Older, AtOpen()?.Change);
        }

        [Test]
        public void AtOpen_Newer_Silent_AndLooked()
        {
            Play();
            Put("1", "played on", Date.AddHours(1));

            Assert.IsNull(AtOpen());

            Assert.IsTrue(Looked());
        }

        [Test]
        public void AtOpen_SlotDeletedAfterACleanLook_Silent()
        {
            Play();
            AfterExit();
            File.Delete(World("1"));

            Assert.IsNull(AtOpen());
        }

        [Test]
        public void AtOpen_GameRunning_Null()
        {
            Play();
            Put("1", "an old world", Date.AddDays(-1));
            running = () => true;

            Assert.IsNull(AtOpen());
        }

        [TestCase(false), TestCase(true)]
        public void NewPlay_WithNewsStillToTell_KeepsTheGoodBackup(bool gone)
        {
            var good = Play();
            if (gone)
            {
                File.Delete(World("1"));
                Put("2", "another", Date);
            }
            else
            {
                Put("1", "an old world", Date.AddDays(-1));
            }

            var second = Play();

            Assert.AreNotEqual(good, second);
            var news = AfterExit();
            Assert.AreEqual(good, news?.Backup);
            Assert.AreEqual(gone ? WorldsChange.Gone : WorldsChange.Older, news?.Change);
        }

        [TestCase(false), TestCase(true)]
        public void NewPlay_NothingToTell_NewBaseline(bool deletedAfterALook)
        {
            var first = Play();
            if (deletedAfterALook)
            {
                Put("2", "another", Date);
                first = Play();
                AfterExit();
                File.Delete(World("1"));
            }
            else
            {
                Put("1", "played on", Date.AddHours(1));
            }

            var second = Play();

            Assert.AreNotEqual(first, second);
            Assert.AreEqual(second, AfterExit()?.Backup);
        }

        [Test]
        public void Claim_WorksOnce_AndKeepsTheBackup()
        {
            var backup = Play();
            Put("1", "an old world", Date.AddDays(-1));
            var mine   = AfterExit()!;
            var theirs = AtOpen()!;

            Assert.IsTrue(SteamWorldsWatch.Claim(mine));
            Assert.IsFalse(SteamWorldsWatch.Claim(theirs));
            Assert.IsFalse(SteamWorldsWatch.Claim(mine));

            FileAssert.Exists(backup + ".keep");
            FileAssert.Exists(Path.Combine(Folder, "worlds-watch.told"));
            Assert.IsNull(AtOpen(), "told");

            // And the next time again, over the old .told
            Put("1", "the good world", Date);
            Play();
            Put("1", "an old world", Date.AddDays(-1));
            Assert.IsTrue(SteamWorldsWatch.Claim(AfterExit()!));
        }

        [Test]
        public void Claim_AnotherPlaySince_NotOurs()
        {
            Play();
            Put("1", "an old world", Date.AddDays(-1));
            var news = AfterExit()!;
            Play();

            Assert.IsFalse(SteamWorldsWatch.Claim(news));
            FileAssert.Exists(Path.Combine(Folder, "worlds-watch.json"));
        }

        [TestCase("{\"Backup\":\"steam-wor"), TestCase(""), TestCase("{}"), TestCase("[1]")]
        public void HalfWrittenWatch_Null_AndReplacedAtTheNextPlay(string json)
        {
            var backup = Play();
            File.WriteAllText(Path.Combine(Folder, "worlds-watch.json"), json);

            Assert.IsNull(AfterExit());
            Assert.IsNull(AtOpen());

            Put("1", "played on", Date.AddHours(1));
            var second = Play();
            Assert.AreEqual(second, AfterExit()?.Backup);
        }

        [Test]
        public void BackupAndBegin_WatchesTheBackupItMade()
        {
            SteamWorldsWatch.BackupAndBegin(game, userData);
            Put("1", "an old world", Date.AddDays(-1));

            Assert.AreEqual(WorldsChange.Older, AfterExit()?.Change);
        }

        [Test]
        public void AtOpen_OneDeletedAfterACleanLook_AnotherRolledBack_Told()
        {
            Put("2", "two", Date);
            Play();
            Assert.AreEqual(WorldsChange.Same, AfterExit()?.Change);
            File.Delete(World("2"));
            Put("1", "an old world", Date.AddDays(-3));

            Assert.IsNotNull(AtOpen());
            Play();
            Assert.IsNotNull(AtOpen(), "and after another Play");
        }

        [Test]
        public void AfterExit_RolledBack_OneFileLeftOver_Older()
        {
            var second = Path.Combine(Path.GetDirectoryName(World("1"))!, "PlayerData_2.sav");
            File.WriteAllText(second, "p2");
            File.SetLastWriteTimeUtc(second, Date);
            Play();
            Put("1", "an old world", Date.AddDays(-3));

            Assert.AreEqual(WorldsChange.Older, AfterExit()?.Change);
        }

        [Test]
        public void WholeRound_TheSteamWorldsAreOnlyRead()
        {
            var save = Path.Combine(userData, "Save");
            // Folder dates long past, so that anything made or removed in one of them
            // moves its date by days
            void Age()
            {
                foreach (var dir in Directory.GetDirectories(save, "*", SearchOption.AllDirectories)
                                             .OrderByDescending(d => d.Length)
                                             .Append(save))
                {
                    Directory.SetLastWriteTimeUtc(dir, Date.AddYears(-1));
                }
            }
            // Dates and attributes are asked for by path: those in a folder's listing
            // can be behind on Windows
            string Seen()
            {
                using (var sha = SHA256.Create())
                {
                    return string.Join("\n", Directory.GetFileSystemEntries(save, "*", SearchOption.AllDirectories)
                                                      .Append(save)
                                                      .OrderBy(p => p, StringComparer.Ordinal)
                                                      .Select(p => Directory.Exists(p)
                                                          ? $"{p}|{Directory.GetLastWriteTimeUtc(p).Ticks}|{File.GetAttributes(p)}"
                                                          : $"{p}|{File.GetLastWriteTimeUtc(p).Ticks}|{File.GetAttributes(p)}"
                                                            + $"|{new FileInfo(p).Length}"
                                                            + $"|{Convert.ToBase64String(sha.ComputeHash(File.ReadAllBytes(p)))}"));
                }
            }
            Put("2", "two", Date);
            Age();
            var seen = Seen();

            Play();
            AfterExit();
            AtOpen();
            SteamWorldsBackup.BeforeRiskyPlay(game, userData);
            Assert.AreEqual(seen, Seen());

            Put("1", "an old world", Date.AddDays(-1));
            Age();
            seen = Seen();
            Play();
            Assert.IsTrue(SteamWorldsWatch.Claim(AfterExit()!));
            Assert.AreEqual(seen, Seen());
        }

        /// <summary>All of PrepareLaunch on a copy, with a made-up Steam, Proton and steam process</summary>
        [Test]
        public void PrepareLaunch_Copy_BackupAndWatchWritten_ARollbackFound()
        {
            Assume.That(Platform.IsUnix && !Platform.IsMac && File.Exists("/usr/bin/sleep"),
                        "Linux only");
            using (var home = new TemporaryDirectory())
            {
                var steam = Path.Combine(home, "Steam");
                var apps  = Path.Combine(steam, "steamapps");
                var data  = Path.Combine(apps, "compatdata", "1211020", "pfx", "drive_c", "users",
                                         "steamuser", "AppData", "LocalLow", "RubberBandGames",
                                         "Wobbly Life");
                var world = Path.Combine(data, "Save", "76561190000000000", "GameSaves",
                                         "SaveSlot_1", "SlotInfo.sav");
                Directory.CreateDirectory(Path.GetDirectoryName(world)!);
                File.WriteAllText(world, "good");
                Directory.CreateDirectory(Path.Combine(steam, "config"));
                File.WriteAllText(Path.Combine(steam, "config", "libraryfolders.vdf"),
                                  $"\"libraryfolders\"\n{{\n\"0\"\n{{\n\"path\" \"{steam}\"\n}}\n}}\n");
                var proton = Path.Combine(apps, "common", "Proton 10");
                Directory.CreateDirectory(proton);
                File.WriteAllText(Path.Combine(proton, "proton"), "");
                var fake = Path.Combine(home, "steam");
                File.Copy("/usr/bin/sleep", fake);

                var old     = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
                var process = Process.Start(fake, "120");
                Environment.SetEnvironmentVariable("XDG_DATA_HOME", home);
                try
                {
                    // Never go on with the computer's own Steam
                    Assert.AreEqual(steam, new CKAN.IO.SteamLibrary().SteamRoot);
                    var user = new CapturingUser(false, q => false, (m, l) => 0);

                    Assert.IsTrue(inst.PrepareLaunch(user), string.Join("; ", user.RaisedErrors));

                    var folder = CopySaves.CopyDataDir(data, meta.Id);
                    FileAssert.Exists(Path.Combine(folder, "worlds-watch.json"));
                    Assert.AreEqual(1, Directory.GetDirectories(folder, "steam-worlds-*").Length);
                    File.WriteAllText(world, "older");
                    File.SetLastWriteTimeUtc(world, Date);
                    Assert.AreEqual(WorldsChange.Older, SteamWorldsWatch.AtOpen(inst)?.Change);
                }
                finally
                {
                    process.Kill();
                    process.WaitForExit();
                    Environment.SetEnvironmentVariable("XDG_DATA_HOME", old);
                }
            }
        }

        /// <summary>The news must not call a month-old backup the one from before this Play</summary>
        [Test]
        public void BeginMissed_AfterAFailedBackup_TheNewsSaysSo()
        {
            var old = Play();
            Put("1", "progress since", Date.AddDays(30));
            var failed = SteamWorldsBackup.BeforePlay(game, userData, clock.AddMinutes(1),
                                                      new BackupOptions()
                                                      {
                                                          FreeSpace = dir => 10L << 20,
                                                          Pause     = t => {},
                                                      });
            Assert.AreEqual(WorldsBackupState.Failed, failed.State);

            SteamWorldsWatch.BeginMissed(game, userData);
            Put("1", "an old world", Date.AddDays(-10));
            var news = AfterExit();

            Assert.AreEqual(WorldsChange.Older, news?.Change);
            Assert.AreEqual(old, news!.Backup);
            Assert.IsTrue(news.Missed);
        }

        [Test]
        public void BackupAndBegin_BackupFails_Missed_AndTheNextPlayKeepsThat()
        {
            var old = Play();
            Put("1", "progress since", Date.AddDays(30));
            using (new FileStream(World("1"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                SteamWorldsWatch.BackupAndBegin(game, userData);
            }
            Put("1", "an old world", Date.AddDays(-10));

            // The watch still has something to tell, so it keeps its old backup
            var second = Play();
            var news   = AtOpen();

            Assert.AreNotEqual(old, second);
            Assert.AreEqual(old, news?.Backup);
            Assert.IsTrue(news!.Missed);
        }

        [Test]
        public void NewPlay_AfterAMissedOne_NewBaseline_NotMissed()
        {
            Play();
            SteamWorldsWatch.BeginMissed(game, userData);
            Put("1", "played on", Date.AddHours(1));

            var second = Play();
            var news   = AfterExit();

            Assert.AreEqual(second, news?.Backup);
            Assert.IsFalse(news!.Missed);
        }

        [Test]
        public void BeginMissed_NoWatch_TheNewestBackup()
        {
            Play();
            Put("1", "played on", Date.AddHours(1));
            var newest = Play();
            File.Delete(Path.Combine(Folder, "worlds-watch.json"));

            SteamWorldsWatch.BeginMissed(game, userData);
            var news = AfterExit();

            Assert.AreEqual(newest, news?.Backup);
            Assert.IsTrue(news!.Missed);
        }

        [Test]
        public void BeginMissed_NoBackup_NoWatch()
        {
            SteamWorldsWatch.BeginMissed(game, userData);

            Assert.IsFalse(File.Exists(Path.Combine(Folder, "worlds-watch.json")));
        }

        [Test]
        public void BeginMissed_InPlaceGame_NoFile()
        {
            using (var f = new InPlaceFixture())
            {
                f.Modded();
                InPlaceFixture.AddWorld(Path.Combine(f.UserData, "Save"), "world");
                var before = Directory.GetFileSystemEntries(f.UserData, "*", SearchOption.AllDirectories);

                SteamWorldsWatch.BeginMissed(f.Game, f.UserData);

                CollectionAssert.AreEquivalent(
                    before, Directory.GetFileSystemEntries(f.UserData, "*", SearchOption.AllDirectories));
                CKAN.RegistryManager.DisposeAll();
            }
        }

        [Test]
        public void InPlaceGame_NeverLookedAt_SteamNeverAsked()
        {
            using (var f = new InPlaceFixture())
            {
                var modded = f.Modded();
                timing.UserDataDir = i => throw new AssertionException("asked for Steam's folder");

                Assert.IsNull(SteamWorldsWatch.AfterExit(modded, CancellationToken.None, timing));
                Assert.IsNull(SteamWorldsWatch.AtOpen(modded, timing));
                CKAN.RegistryManager.DisposeAll();
            }
        }

        private static readonly DateTime Date = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);

        /// <summary>A backup of the worlds as they are, and the watch on it, as at Play</summary>
        private string Play()
        {
            clock = clock.AddMinutes(1);
            var path = SteamWorldsBackup.BeforePlay(game, userData, clock).Path!;
            SteamWorldsWatch.Begin(game, userData, path, clock);
            return path;
        }

        private WorldsNews? AfterExit()
            => SteamWorldsWatch.AfterExit(inst, CancellationToken.None, timing);

        private WorldsNews? AtOpen()
            => SteamWorldsWatch.AtOpen(inst, timing);

        private bool Looked()
            => File.ReadAllText(Path.Combine(Folder, "worlds-watch.json")).Contains("\"Looked\":true");

        private string Folder => CopySaves.CopyDataDir(userData, meta.Id);

        private string World(string slot)
            => Path.Combine(userData, "Save", "76561190000000000", "GameSaves",
                            $"SaveSlot_{slot}", "PlayerData.sav");

        private void Put(string slot, string text, DateTime date)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(World(slot))!);
            File.WriteAllText(World(slot), text);
            File.SetLastWriteTimeUtc(World(slot), date);
        }

        private DateTime               clock = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        private TemporaryDirectory     game     = null!;
        private TemporaryDirectory     userData = null!;
        private CopyMetadata           meta     = null!;
        private GameInstance           inst     = null!;
        private WatchTiming            timing   = null!;
        private TimeSpan               elapsed;
        private List<(int at, Action act)> later = null!;
        private Func<bool>             running  = null!;
    }
}
