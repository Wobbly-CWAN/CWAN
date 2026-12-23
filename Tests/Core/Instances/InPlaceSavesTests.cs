using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using NUnit.Framework;

using CKAN.Instances;

using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>CWAN fork: which modded worlds a game modded in place takes over</summary>
    [TestFixture]
    public class InPlaceSavesTests
    {
        private const string Family = InPlaceFixture.Family;

        private TemporaryDirectory dir = null!;
        private InPlaceMirror mirror = null!;
        private readonly Guid id = Guid.NewGuid();

        private string UserData => Path.Combine(dir, "LocalLow");
        private string Target   => CopySaves.SaveRoot(UserData, id);
        private string GamePass => Path.Combine(UserData, "CWAN", "GamePass", "Save");

        [SetUp]
        public void SetUp()
        {
            dir    = new TemporaryDirectory();
            mirror = new InPlaceMirror(Path.Combine(dir, "appdata"), Path.Combine(dir, "shared"));
        }

        [TearDown]
        public void TearDown()
        {
            LoaderSwitch.Step = null;
            dir.Dispose();
        }

        private AdoptResult Adopt()
            => CopySaves.AdoptInPlace(UserData, id, mirror, Family, "game");

        private string World(string saveRoot)
            => File.ReadAllText(Directory.GetFiles(saveRoot, "SlotInfo.sav", SearchOption.AllDirectories)
                                         .Single());

        /// <summary>What the main menu alone writes</summary>
        private static void AddSettings(string saveRoot)
            => InPlaceFixture.Write(Path.Combine(saveRoot, "account", "settings.sav"), "settings");

        [Test]
        public void TargetMissing_OldSetMoved()
        {
            InPlaceFixture.AddWorld(GamePass, "old");

            Assert.AreEqual(AdoptResult.Moved, Adopt());

            Assert.AreEqual("old", World(Target));
            DirectoryAssert.DoesNotExist(GamePass);
        }

        [Test]
        public void TargetWithOnlySettings_SetAsideThenMoved()
        {
            InPlaceFixture.AddWorld(GamePass, "old");
            AddSettings(Target);

            Assert.AreEqual(AdoptResult.Moved, Adopt());

            Assert.AreEqual("old", World(Target));
            var aside = Directory.GetDirectories(CopySaves.CopyDataDir(UserData, id), "Save-before-*")
                                 .Single();
            FileAssert.Exists(Path.Combine(aside, "account", "settings.sav"));
        }

        [Test]
        public void TargetWithOnlySettings_NoOldSet_Untouched()
        {
            AddSettings(Target);
            var before = InPlaceFixture.Snapshot(dir);

            Assert.AreEqual(AdoptResult.Nothing, Adopt());

            CollectionAssert.AreEqual(before, InPlaceFixture.Snapshot(dir));
        }

        [Test]
        public void BothHaveWorlds_NothingMovedAndSaidOnce()
        {
            InPlaceFixture.AddWorld(GamePass, "old");
            InPlaceFixture.AddWorld(Target,   "new");

            Assert.AreEqual(AdoptResult.TwoSets, Adopt());
            Assert.AreEqual(AdoptResult.Nothing, Adopt());

            Assert.AreEqual("old", World(GamePass));
            Assert.AreEqual("new", World(Target));
        }

        [Test]
        public void MoveFails_EverythingStays()
        {
            InPlaceFixture.AddWorld(GamePass, "old");
            // A file where the id's folder would go
            InPlaceFixture.Write(CopySaves.CopyDataDir(UserData, id), "in the way");

            Assert.AreEqual(AdoptResult.Failed, Adopt());

            Assert.AreEqual("old", World(GamePass));
        }

        [Test]
        public void OldMirror_ItsWorldsMovedAndItIsUsedOnce()
        {
            var oldId = Guid.NewGuid();
            mirror.RememberTwoWorldSets(oldId, Family, "game");
            InPlaceFixture.AddWorld(CopySaves.SaveRoot(UserData, oldId), "mirrored");
            InPlaceFixture.AddWorld(GamePass, "fallback");

            Assert.AreEqual(AdoptResult.Moved, Adopt());

            Assert.AreEqual("mirrored", World(Target));
            Assert.AreEqual("fallback", World(GamePass));
            CollectionAssert.IsEmpty(mirror.FamilyStates(Family).Where(s => s.Id == oldId));
        }

        [Test]
        public void Enable_SecondUser_TakesOverTheirOwnWorlds()
        {
            using (var f = new InPlaceFixture())
            {
                f.Mirror.WriteSharedId(Family, id);
                var gamePass = Path.Combine(f.UserData, "CWAN", "GamePass", "Save");
                InPlaceFixture.AddWorld(gamePass, "second user's");

                f.Enable();

                Assert.AreEqual(id, f.Id);
                Assert.AreEqual("second user's", World(CopySaves.SaveRoot(f.UserData, id)));
            }
        }

        [Test]
        public void AdoptSaves_WhileTheGameRuns_Skipped()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Enable();
                var gamePass = Path.Combine(f.UserData, "CWAN", "GamePass", "Save");
                InPlaceFixture.AddWorld(gamePass, "old");
                f.Running = true;

                Assert.AreEqual(AdoptResult.Nothing, f.Modding.AdoptSaves(inst));

                Assert.AreEqual("old", World(gamePass));
            }
        }
    }
}
