using System;
using System.IO;
using System.Linq;

using NUnit.Framework;

using CKAN;
using CKAN.Instances;
using Tests.Data;

namespace Tests.Core.Instances
{
    [TestFixture]
    public class InPlaceVerifyTests
    {
        [SetUp]
        public void SetUp()
        {
            fix = new InPlaceFixture();
        }

        [TearDown]
        public void TearDown()
        {
            fix.Dispose();
        }

        [Test]
        public void TryOn_CompletedChangeOverDamagedLoader_StaysOff()
        {
            var inst = fix.Modded();
            var dll  = fix.InGame(LoaderSwitch.LoaderDll);
            // Same size, so only the hash tells
            File.WriteAllBytes(dll, new byte[new FileInfo(dll).Length]);

            Assert.AreEqual(ProblemCode.R9,
                            LoaderSwitch.TryOn(inst, fix.Registry(inst).registry, false)?.Code);
            Assert.IsFalse(LoaderSwitch.IsInPlace(fix.Game));
        }

        [Test]
        public void TryOn_ReadOnlyFile_GoesOn()
        {
            var inst = fix.Modded();
            LoaderSwitch.Off(fix.Game, false);
            new FileInfo(fix.InGame(LoaderSwitch.LoaderDll)).IsReadOnly = true;

            Assert.IsNull(LoaderSwitch.TryOn(inst, fix.Registry(inst).registry, false));
            Assert.IsTrue(LoaderSwitch.IsInPlace(fix.Game));
        }

        [Test]
        public void Guard_StartedInBetweenWithoutProtection_NotPutBack()
        {
            var inst = fix.Enable();
            InPlaceFixture.Write(fix.InGame("winhttp.dll"), "someone's loader");
            var calls = 0;
            LoaderGuard.RunningCheck = dir => ++calls > 1;

            Assert.Throws<InPlaceRefusedKraken>(
                () => LoaderGuard.Begin(inst, fix.Registry(inst), GuardOperation.Change, fix.Mirror));
            Assert.IsFalse(LoaderSwitch.IsInPlace(fix.Game));
        }

        [Test]
        public void Unmod_ChangedSettingsAndModData_Kept()
        {
            var inst = fix.Modded();
            InPlaceFixture.Write(fix.InGame("BepInEx/config/BepInEx.cfg"), "my settings");
            InPlaceFixture.Write(fix.InGame("BepInEx/MyMod/data.txt"), "my data");
            InPlaceFixture.Write(fix.InGame("BepInEx/interop/Game.dll"), "generated");
            var id = fix.Id;

            fix.Modding.Unmod(inst);

            var kept = InPlaceFixture.Snapshot(Path.Combine(fix.Mirror.DirFor(id), "kept"))
                                     .Keys.Select(k => k.Substring(k.IndexOf('/') + 1)).ToArray();
            CollectionAssert.AreEquivalent(new string[] { "BepInEx/config/BepInEx.cfg",
                                                          "BepInEx/MyMod/data.txt" }, kept);
            Assert.AreEqual("my settings",
                            File.ReadAllText(Directory.GetFiles(fix.Mirror.DirFor(id), "BepInEx.cfg",
                                                                SearchOption.AllDirectories).Single()));
        }

        [Test]
        public void Enable_AnotherCwanHasTheFolder_RefusedAndNothingChanged()
        {
            fix.AddHandLoader();
            Directory.CreateDirectory(fix.InGame("CWAN"));
            var before = fix.GameFiles();
            using (var held = new FileStream(fix.InGame("CWAN/registry.locked"),
                                             FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                Assert.AreEqual(ProblemCode.T25,
                                Assert.Throws<InPlaceRefusedKraken>(() => fix.Enable())!.Problem.Code);
            }
            CollectionAssert.AreEqual(before, fix.GameFiles());
        }

        [Test]
        public void Adopt_OldMirrorWithoutWorlds_GamePassWorldsMoved()
        {
            var id = Guid.NewGuid();
            fix.Mirror.RememberTwoWorldSets(Guid.NewGuid(), InPlaceFixture.Family, fix.Game);
            InPlaceFixture.AddWorld(Path.Combine(fix.UserData, "CWAN", "GamePass", "Save"), "mine");

            Assert.AreEqual(AdoptResult.Moved,
                            CopySaves.AdoptInPlace(fix.UserData, id, fix.Mirror,
                                                   InPlaceFixture.Family, fix.Game));
            Assert.IsTrue(File.Exists(Path.Combine(fix.UserData, "CWAN", id.ToString("D"), "Save", "account",
                                                   "GameSaves", "SaveSlot_0", "SlotInfo.sav")));
        }

        [Test]
        public void Guard_Crashes_ParkedLoaderAlwaysHasAJournal()
        {
            var inst   = fix.Modded();
            var regMgr = fix.Registry(inst);
            foreach (var (step, root) in fix.Crashes(() =>
                     {
                         using (var guard = LoaderGuard.Begin(inst, regMgr, GuardOperation.Change, fix.Mirror))
                         {
                             guard.Complete();
                         }
                     }))
            {
                var game = InPlaceFixture.GameIn(root.Directory.FullName);
                InPlaceFixture.AssertInvariant(root.Directory.FullName, null, step);
                Assert.IsTrue(LoaderSwitch.IsInPlace(game) || File.Exists(ChangeJournal.PathIn(game)), step);
            }
        }

        private InPlaceFixture fix = null!;
    }
}
