using System;
using System.IO;

using NUnit.Framework;

using CKAN.Instances;
using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>CWAN fork: whether the Steam worlds got better or worse, with temporary folders only</summary>
    [TestFixture]
    public class SteamWorldsCompareTests
    {
        [SetUp]
        public void SetUp()
        {
            before = new TemporaryDirectory();
            after  = new TemporaryDirectory();
        }

        [TearDown]
        public void TearDown()
        {
            before.Dispose();
            after.Dispose();
        }

        [Test]
        public void SameBytes_Same()
        {
            Both("a/GameSaves/SaveSlot_1/PlayerData.sav", "world");

            Assert.AreEqual(WorldsChange.Same, Compare());
        }

        [Test]
        public void SameBytesWithAnOlderDate_Same()
        {
            Before("a/GameSaves/SaveSlot_1/PlayerData.sav", "world", Date);
            After("a/GameSaves/SaveSlot_1/PlayerData.sav", "world", Date.AddDays(-3));

            Assert.AreEqual(WorldsChange.Same, Compare());
        }

        [TestCase("WORLD",  -60, WorldsChange.Older), TestCase("WORLD",  60, WorldsChange.Newer),
         TestCase("longer", -1,  WorldsChange.Newer), TestCase("longer", 0,  WorldsChange.Newer),
         // Equal length and date: not read
         TestCase("WORLD",  1,   WorldsChange.Same)]
        public void ChangedContent(string text, int seconds, WorldsChange expected)
        {
            Before("a/GameSaves/SaveSlot_1/PlayerData.sav", "world", Date);
            After("a/GameSaves/SaveSlot_1/PlayerData.sav", text, Date.AddSeconds(seconds));

            Assert.AreEqual(expected, Compare());
        }

        /// <summary>Whichever of the two has the slot's newest date</summary>
        [TestCase(30), TestCase(-3600)]
        public void OneFileBackAndOneForward_Mixed(int seconds)
        {
            Before("a/GameSaves/SaveSlot_1/PlayerData.sav", "world", Date);
            Before("a/GameSaves/SaveSlot_1/SlotInfo.sav",   "info",  Date.AddDays(-9));
            After("a/GameSaves/SaveSlot_1/PlayerData.sav", "older", Date.AddDays(-1));
            After("a/GameSaves/SaveSlot_1/SlotInfo.sav",   "info!", Date.AddSeconds(seconds));

            Assert.AreEqual(WorldsChange.Mixed, Compare());
        }

        /// <summary>
        /// A slot after a real Steam Cloud download. The settings file had been
        /// saved again unchanged, so Steam left it, and it kept the slot's newest date.
        /// </summary>
        [Test]
        public void ARealDownload_SomeBackSomeForwardOneUntouched_Mixed()
        {
            foreach (var (name, was, now) in new (string, DateTime, DateTime)[]
                     {
                         ("WorldData",            Utc(12, 13, 0, 31),  Utc(12, 6, 18, 40)),
                         ("MissionData",          Utc(12, 13, 0, 31),  Utc(12, 6, 18, 40)),
                         ("PlayerData_4",         Utc(12, 13, 0, 31),  Utc(12, 6, 18, 40)),
                         ("SlotInfo",             Utc(12, 12, 4, 35),  Utc(12, 6, 18, 40)),
                         ("PlayerData_2",         Utc(12, 6, 17, 19),  Utc(12, 6, 18, 40)),
                         ("PlayerData_3",         Utc(10, 29, 11, 31), Utc(12, 6, 17, 27)),
                         ("PlayerSettingsData_4", Utc(12, 13, 0, 31),  Utc(12, 13, 0, 31)),
                     })
            {
                Before($"a/GameSaves/SaveSlot_1/{name}.sav", "B", was);
                After($"a/GameSaves/SaveSlot_1/{name}.sav", was == now ? "B" : "A", now);
            }

            Assert.AreEqual(WorldsChange.Mixed, Compare());
            Assert.AreEqual(WorldsChange.Mixed, SteamWorldsCompare.Compare(after, before));
        }

        /// <summary>Played on another PC: what changed is newer, a third player joined</summary>
        [Test]
        public void PlayedOnElsewhere_Newer()
        {
            Both("a/GameSaves/SaveSlot_1/StatsData.sav", "stats");
            Before("a/GameSaves/SaveSlot_1/PlayerData_1.sav",         "one",      Date.AddDays(-9));
            Before("a/GameSaves/SaveSlot_1/PlayerSettingsData_1.sav", "settings", Date);
            Before("a/GameSaves/SaveSlot_1/WorldData.sav",            "world",    Date);
            After("a/GameSaves/SaveSlot_1/PlayerData_1.sav",          "one",      Date.AddDays(-9));
            // The same bytes with an older date, as after a save that changed nothing
            After("a/GameSaves/SaveSlot_1/PlayerSettingsData_1.sav",  "settings", Date.AddDays(-1));
            After("a/GameSaves/SaveSlot_1/WorldData.sav",             "WORLD",    Date.AddDays(1));
            After("a/GameSaves/SaveSlot_1/PlayerData_3.sav",          "three",    Date.AddDays(1));

            Assert.AreEqual(WorldsChange.Newer, Compare());
        }

        /// <summary>Its bytes are the same, so its date says nothing, also as the newest one</summary>
        [Test]
        public void OnlyTheUnchangedFileHasAnOlderDate_Newer()
        {
            Before("a/GameSaves/SaveSlot_1/PlayerSettingsData_1.sav", "settings", Date);
            Before("a/GameSaves/SaveSlot_1/WorldData.sav",            "world",    Date.AddDays(-9));
            After("a/GameSaves/SaveSlot_1/PlayerSettingsData_1.sav",  "settings", Date.AddDays(-9));
            After("a/GameSaves/SaveSlot_1/WorldData.sav",             "WORLD",    Date.AddDays(-1));

            Assert.AreEqual(WorldsChange.Newer, Compare());
        }

        [Test]
        public void TheNewestFileGone_AnotherForward_Mixed()
        {
            Before("a/GameSaves/SaveSlot_1/PlayerData_4.sav", "four", Date);
            Before("a/GameSaves/SaveSlot_1/PlayerData_2.sav", "two",  Date.AddDays(-9));
            After("a/GameSaves/SaveSlot_1/PlayerData_2.sav",  "TWO",  Date.AddDays(-1));

            Assert.AreEqual(WorldsChange.Mixed, Compare());
        }

        /// <summary>The players of the deleted world are gone, its other files are newer</summary>
        [Test]
        public void ANewWorldInTheSlotOfADeletedOne_Newer()
        {
            Before("a/GameSaves/SaveSlot_1/WorldData.sav",    "world", Date);
            Before("a/GameSaves/SaveSlot_1/PlayerData_2.sav", "two",   Date);
            After("a/GameSaves/SaveSlot_1/WorldData.sav",     "new",   Date.AddHours(1));

            Assert.AreEqual(WorldsChange.Newer, Compare());
        }

        [Test]
        public void AFileGoneFromTheSlot_OlderByDate()
        {
            Before("a/GameSaves/SaveSlot_1/PlayerData.sav", "world", Date);
            Before("a/GameSaves/SaveSlot_1/SlotInfo.sav",   "info",  Date.AddDays(-2));
            After("a/GameSaves/SaveSlot_1/SlotInfo.sav",    "info",  Date.AddDays(-2));

            Assert.AreEqual(WorldsChange.Older, Compare());
        }

        /// <summary>Steam may leave a file it has no older one of</summary>
        [TestCase(false), TestCase(true)]
        public void AFileLeftOver_TheRestBackOrGone_Older(bool gone)
        {
            Before("a/GameSaves/SaveSlot_1/PlayerData_1.sav", "world",  Date);
            Before("a/GameSaves/SaveSlot_1/PlayerData_2.sav", "second", Date);
            After("a/GameSaves/SaveSlot_1/PlayerData_2.sav",  "second", Date);
            if (!gone)
            {
                After("a/GameSaves/SaveSlot_1/PlayerData_1.sav", "older", Date.AddDays(-3));
            }

            Assert.AreEqual(WorldsChange.Older, Compare());
        }

        [Test]
        public void GoneIgnored_AnOlderWorldStillCounts()
        {
            Before("a/GameSaves/SaveSlot_1/PlayerData.sav", "one", Date);
            Before("a/GameSaves/SaveSlot_2/PlayerData.sav", "two", Date);
            After("a/GameSaves/SaveSlot_1/PlayerData.sav",  "ONE", Date.AddDays(-1));

            Assert.AreEqual(WorldsChange.Gone,  Compare());
            Assert.AreEqual(WorldsChange.Older, SteamWorldsCompare.Compare(before, after, true));
        }

        [Test]
        public void SlotWithoutFiles_Gone()
        {
            Before("a/GameSaves/SaveSlot_1/PlayerData.sav", "world", Date);
            Directory.CreateDirectory(Path.Combine(after, "a", "GameSaves", "SaveSlot_1"));

            Assert.AreEqual(WorldsChange.Gone, Compare());
        }

        [Test]
        public void NothingLeftAtAll_Gone()
        {
            Before("a/GameSaves/SaveSlot_1/PlayerData.sav", "world", Date);
            Assert.AreEqual(WorldsChange.Gone,
                            SteamWorldsCompare.Compare(before, Path.Combine(after, "not there")));
        }

        [Test]
        public void NewSlot_Newer()
        {
            Both("a/GameSaves/SaveSlot_1/PlayerData.sav", "world");
            After("a/GameSaves/SaveSlot_2/PlayerData.sav", "new", Date.AddDays(-9));

            Assert.AreEqual(WorldsChange.Newer, Compare());
        }

        [Test]
        public void GoneIsWorseThanOlderWhichIsWorseThanNewer()
        {
            Before("a/GameSaves/SaveSlot_1/PlayerData.sav", "one", Date);
            After("a/GameSaves/SaveSlot_1/PlayerData.sav",  "ONE", Date.AddDays(1));
            Before("a/GameSaves/SaveSlot_2/PlayerData.sav", "two", Date);
            After("a/GameSaves/SaveSlot_2/PlayerData.sav",  "TWO", Date.AddDays(-1));

            Assert.AreEqual(WorldsChange.Older, Compare());

            Before("a/GameSaves/SaveSlot_3/PlayerData.sav", "three", Date);

            Assert.AreEqual(WorldsChange.Gone, Compare());
        }

        [Test]
        public void TwoSteamIds_OneOlder()
        {
            Both("76561190000000001/GameSaves/SaveSlot_1/PlayerData.sav", "mine");
            Before("76561190000000002/GameSaves/SaveSlot_1/PlayerData.sav", "theirs", Date);
            After("76561190000000002/GameSaves/SaveSlot_1/PlayerData.sav",  "THEIRS", Date.AddDays(-1));

            Assert.AreEqual(WorldsChange.Older, Compare());
        }

        [TestCase("Settings/Settings.sav"),
         TestCase("a/Settings/Settings.sav"),
         TestCase("a_Backups/GameSaves/SaveSlot_1/PlayerData.sav"),
         TestCase("a/GameSaves/SaveInfo.sav"),
         TestCase("a/GameSaves/SaveSlot_1/SaveInfo.sav"),
         TestCase("a/GameSaves/SaveSlot_1/notes.txt")]
        public void OnlyWorldsCount(string other)
        {
            Both("a/GameSaves/SaveSlot_1/PlayerData.sav", "world");
            Before(other, "x", Date);

            Assert.AreEqual(WorldsChange.Same, Compare());
        }

        private static readonly DateTime Date = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);

        private static DateTime Utc(int month, int day, int hour, int minute)
            => new DateTime(2026, month, day, hour, minute, 0, DateTimeKind.Utc);

        private WorldsChange Compare() => SteamWorldsCompare.Compare(before, after);

        private void Before(string rel, string text, DateTime date) => Write(before, rel, text, date);

        private void After(string rel, string text, DateTime date) => Write(after, rel, text, date);

        private void Both(string rel, string text)
        {
            Before(rel, text, Date);
            After(rel, text, Date);
        }

        private static void Write(string root, string rel, string text, DateTime date)
        {
            var path = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            File.SetLastWriteTimeUtc(path, date);
        }

        private TemporaryDirectory before = null!;
        private TemporaryDirectory after  = null!;
    }
}
