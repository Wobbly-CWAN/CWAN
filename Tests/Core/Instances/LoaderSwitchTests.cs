using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Newtonsoft.Json.Linq;
using NUnit.Framework;

using CKAN;
using CKAN.Instances;

using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>CWAN fork: winhttp.dll, the switch of a game modded in place</summary>
    [TestFixture]
    public class LoaderSwitchTests
    {
        private const string Toolkit = "BepInEx/plugins/ModdingToolkit/ModdingToolkit.dll";

        private InPlaceFixture    f    = null!;
        private CKAN.GameInstance inst = null!;

        [SetUp]
        public void SetUp()
        {
            f    = new InPlaceFixture();
            inst = f.Modded();
        }

        [TearDown]
        public void TearDown()
        {
            f.Dispose();
        }

        private CKAN.Registry Registry => f.Registry(inst).registry;

        private LoaderState State => LoaderSwitch.State(inst);

        private void Off() => Assert.AreEqual(OffResult.Parked, LoaderSwitch.Off(f.Game, false));

        private LoaderGuard Change()
            => LoaderGuard.Begin(inst, f.Registry(inst), GuardOperation.Change, f.Mirror);

        private bool Stuck(string path) => path.EndsWith("winhttp.dll");

        [Test]
        public void State_On_AndOffParksTheProxy()
        {
            Assert.AreEqual(LoaderState.On, State);

            Off();

            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
            FileAssert.Exists(f.InGame("CWAN/winhttp.dll.off"));
            Assert.AreEqual(LoaderState.Broken, State, "parked for damage found");
            LoaderSwitch.PutBack(f.Game);
            Assert.AreEqual(LoaderState.On, State);
        }

        [Test]
        public void State_EachOfTheOthers()
        {
            new ChangeJournal() { Operation = ChangeOperation.Change }.Save(f.Game);
            Assert.AreEqual(LoaderState.Interrupted, State);
            new ChangeJournal() { Operation = ChangeOperation.Unmod }.Save(f.Game);
            Assert.AreEqual(LoaderState.Unmodding, State);
            InPlaceFixture.Write(ChangeJournal.PathIn(f.Game), "cut off");
            Assert.AreEqual(LoaderState.Interrupted, State, "unreadable");
            ChangeJournal.Delete(f.Game);

            var meta = CopyMetadata.Load(f.Game)!;
            meta.PendingToolkitInstall = true;
            meta.Save(f.Game);
            Assert.AreEqual(LoaderState.NotFinished, State);
            meta.PendingToolkitInstall = false;
            meta.Save(f.Game);

            File.Delete(f.InGame(Toolkit));
            Assert.AreEqual(LoaderState.Broken, State);

            File.Delete(f.InGame("winhttp.dll"));
            ProtectionRecord.Delete(f.Game);
            Assert.AreEqual(LoaderState.NoMods, State);
        }

        [Test]
        public void LooksWhole_MissingFileOrChangedSize()
        {
            Assert.IsTrue(LoaderSwitch.LooksWhole(f.Game));
            InPlaceFixture.Write(f.InGame("BepInEx/core/BepInEx.Unity.IL2CPP.dll"), "other size entirely");
            Assert.IsFalse(LoaderSwitch.LooksWhole(f.Game));
            Assert.IsFalse(LoaderSwitch.ToolkitTooOld(f.Game));
        }

        [Test]
        public void ToolkitTooOld_OnlyTheVersionIsWrong()
        {
            var old = f.Catalog.Module(GamePassCatalog.Toolkit, "0.4.9");
            Off();
            using (var zip = new ICSharpCode.SharpZipLib.Zip.ZipFile(f.Catalog.Zip(old)))
            using (var from = zip.GetInputStream(zip.GetEntry("ModdingToolkit/ModdingToolkit.dll")))
            using (var to = File.Create(f.InGame(Toolkit)))
            {
                from.CopyTo(to);
            }
            var record = ProtectionRecord.Read(f.Game)!;
            record.Protection.SelectMany(m => m.Files).Single(x => x.Path == Toolkit).Size
                = new FileInfo(f.InGame(Toolkit)).Length;
            record.Save(f.Game);

            Assert.IsTrue(LoaderSwitch.ToolkitTooOld(f.Game));
            Assert.IsFalse(LoaderSwitch.LooksWhole(f.Game));
        }

        [Test]
        public void TryOn_ModInstalledAndRemoved_OnlyItsEntryChanges()
        {
            var protection = JObject.Parse(File.ReadAllText(ProtectionRecord.PathIn(f.Game)))["protection"]!;
            f.Install(inst, (GamePassCatalog.LooseMod, "1.0"));
            Assert.IsNull(LoaderSwitch.TryOn(inst, Registry, false));

            var record = ProtectionRecord.Read(f.Game)!;
            CollectionAssert.AreEquivalent(new[] { GamePassCatalog.TestMod, GamePassCatalog.LooseMod },
                                           record.Mods.Select(m => m.Identifier));
            Assert.IsTrue(JToken.DeepEquals(protection,
                                            JObject.Parse(File.ReadAllText(ProtectionRecord.PathIn(f.Game)))["protection"]));
            Assert.AreEqual(LoaderState.On, State);
        }

        [Test]
        public void TryOn_DamageFromOutside_NeverRecordedAsGood()
        {
            string HashOf(string path)
                => ProtectionRecord.Read(f.Game)!.Mods.SelectMany(m => m.Files)
                                   .Single(x => x.Path == path).Sha256;
            const string mod = "BepInEx/plugins/TestMod/TestMod.dll";
            var before = HashOf(mod);
            InPlaceFixture.Write(f.InGame(mod), "edited by hand");
            f.Install(inst, (GamePassCatalog.LooseMod, "1.0"));
            Assert.IsNull(LoaderSwitch.TryOn(inst, Registry, false));

            Assert.AreEqual(before, HashOf(mod));
        }

        [Test]
        public void TryOn_NewModuleWithAFileMissing_LeftOut()
        {
            using (var guard = LoaderGuard.Begin(inst, f.Registry(inst), GuardOperation.Change, f.Mirror))
            {
                f.Install(inst, (GamePassCatalog.LooseMod, "1.0"));
                File.Delete(f.InGame("BepInEx/plugins/LooseMod/LooseMod.dll"));
                guard.Complete();
            }

            // Another mod's problem doesn't keep the mods off

            Assert.IsNull(ProtectionRecord.Read(f.Game)!.Find(GamePassCatalog.LooseMod));
            Assert.AreEqual(LoaderState.On, State);
        }

        [Test]
        public void TryOn_AfterCrash_WritesNoRecordAndRejectsWrongContent()
        {
            var record = File.ReadAllText(ProtectionRecord.PathIn(f.Game));
            Off();
            Assert.IsNull(LoaderSwitch.TryOn(inst, Registry, true));
            Assert.AreEqual(LoaderState.On, State);

            Off();
            // Same size, other contents
            var bytes = File.ReadAllBytes(f.InGame(Toolkit));
            bytes[bytes.Length - 1] ^= 1;
            File.WriteAllBytes(f.InGame(Toolkit), bytes);

            var problem = LoaderSwitch.TryOn(inst, Registry, true);

            Assert.AreEqual(ProblemCode.R9, problem!.Code);
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
            Assert.AreEqual(record, File.ReadAllText(ProtectionRecord.PathIn(f.Game)));
        }

        [Test]
        public void TryOn_ProblemWithTheProxyInPlace_SwitchesOff()
        {
            new ChangeJournal() { Operation = ChangeOperation.Change }.Save(f.Game);
            File.Delete(f.InGame(Toolkit));

            var problem = LoaderSwitch.TryOn(inst, Registry, true);

            Assert.AreEqual(ProblemCode.R8, problem!.Code, "installed just now");
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
            Assert.AreEqual(ProblemCode.R8, ChangeJournal.Read(f.Game)!.LastProblem!.Code);
        }

        [Test]
        public void TryOn_UnmodJournal_Refused()
        {
            Off();
            new ChangeJournal() { Operation = ChangeOperation.Unmod }.Save(f.Game);

            Assert.IsNotNull(LoaderSwitch.TryOn(inst, Registry, false));

            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
        }

        [Test]
        public void TryOn_AfterToolkitUpdate_EveryCrashKeepsTheRule()
        {
            using (var guard = Change())
            {
                f.Upgrade(inst, GamePassCatalog.Toolkit, "0.4.11");
                var registry = Registry;
                f.Registry(inst).Save();
                var crashes = f.Crashes(() =>
                {
                    guard.Complete();
                    guard.Dispose();
                });

                Assert.GreaterOrEqual(crashes.Count, 3);
                foreach (var (step, copy) in crashes)
                {
                    InPlaceFixture.AssertInvariant(copy.Directory.FullName, null, step);
                }
                InPlaceFixture.AssertInvariant(f.Root, null, "end");
            }
            Assert.AreEqual(LoaderState.On, State);
            Assert.AreEqual("0.4.11", ProtectionRecord.Read(f.Game)!.Find(GamePassCatalog.Toolkit)!.Version);
        }

        [Test]
        public void Guard_Change_OffWhileItLastsThenOnAndMirrored()
        {
            using (var guard = Change())
            {
                FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
                Assert.IsEmpty(ChangeJournal.Read(f.Game)!.HandAdded!);
                using (Change())
                {
                }
                FileAssert.DoesNotExist(f.InGame("winhttp.dll"), "the inner one does nothing");
                guard.Complete();
            }
            Assert.AreEqual(LoaderState.On, State);
            FileAssert.Exists(Path.Combine(f.Mirror.DirFor(f.Id), "registry.json"));
            FileAssert.Exists(Path.Combine(f.Mirror.DirFor(f.Id), "protection.json"));
        }

        [Test]
        public void Guard_GameStartedInBetween_RefusedAndPutBack()
        {
            var calls = 0;
            LoaderGuard.RunningCheck = dir => ++calls > 1;

            var kraken = Assert.Throws<InPlaceRefusedKraken>(() => Change());

            Assert.AreEqual(ProblemCode.T7, kraken!.Problem.Code);
            Assert.AreEqual(LoaderState.On, State);
        }

        [Test]
        public void Guard_ProxyFailsOnce_GoesThrough()
        {
            var tries = 0;
            LoaderSwitch.RenameFails = path => Stuck(path) && tries++ == 0;

            using (var guard = Change())
            {
                FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
                guard.Complete();
            }
            Assert.AreEqual(LoaderState.On, State);
        }

        [TestCase(GuardOperation.Change), TestCase(GuardOperation.Unmod)]
        public void Guard_ProxyStuck_RefusedAndNothingChanged(GuardOperation operation)
        {
            var before = f.GameFiles();
            LoaderSwitch.RenameFails = Stuck;

            var kraken = Assert.Throws<InPlaceRefusedKraken>(
                             () => LoaderGuard.Begin(inst, f.Registry(inst), operation, f.Mirror));

            Assert.AreEqual(ProblemCode.T12, kraken!.Problem.Code);
            var after = f.GameFiles();
            CollectionAssert.AreEqual(before, after);
            Assert.AreEqual(LoaderState.On, State);
        }

        [Test]
        public void Off_ToolkitMissingAndProxyStuck_FallbackUntilItComesFree()
        {
            var dll = f.InGame(LoaderSwitch.LoaderDll);
            File.Delete(f.InGame(Toolkit));
            LoaderSwitch.RenameFails = Stuck;

            Assert.AreEqual(OffResult.Blocked, LoaderSwitch.Off(f.Game, true));
            FileAssert.Exists(dll + ".off");
            FileAssert.DoesNotExist(dll);

            // Every change needs winhttp.dll moved first, and writes nothing
            var before = f.GameFiles();
            var change = Assert.Throws<InPlaceRefusedKraken>(() => Change());
            Assert.AreEqual(ProblemCode.T23, change!.Problem.Code);
            Assert.AreEqual(ProblemCode.R3, change.Problem.Reason!.Code);
            Assert.Throws<InPlaceRefusedKraken>(() => f.Modding.Unmod(inst));
            CollectionAssert.AreEqual(before, f.GameFiles());

            LoaderSwitch.RenameFails = null;
            Assert.AreEqual(OffResult.Parked, LoaderSwitch.Off(f.Game, true));
            FileAssert.Exists(dll);
            FileAssert.DoesNotExist(dll + ".off");
        }

        [Test]
        public void Off_LoaderDllCannotBeRenamedBack_ItCountsAsMissing()
        {
            var dll = f.InGame(LoaderSwitch.LoaderDll);
            LoaderSwitch.RenameFails = Stuck;
            LoaderSwitch.Off(f.Game, true);
            LoaderSwitch.RenameFails = path => path.EndsWith(".dll.off") && !path.EndsWith("winhttp.dll.off");

            Assert.AreEqual(OffResult.Parked, LoaderSwitch.Off(f.Game, true));

            FileAssert.DoesNotExist(dll);
            FileAssert.Exists(dll + ".off");
        }

        [Test]
        public void Off_FallbackFailsToo_CannotSwitchOff()
        {
            LoaderSwitch.RenameFails = path => true;

            Assert.AreEqual(OffResult.Stuck, LoaderSwitch.Off(f.Game, true));

            Assert.AreEqual(LoaderState.CannotSwitchOff, State);
            LoaderSwitch.RenameFails = null;
            Assert.AreEqual(OffResult.Parked, LoaderSwitch.Off(f.Game, true));
            Assert.AreNotEqual(LoaderState.CannotSwitchOff, State);
        }

        [Test]
        public void WrittenLately_ByTheOwnersInstallTime()
        {
            Assert.IsTrue(LoaderSwitch.WrittenLately(Registry, "winhttp.dll"));
            Assert.IsFalse(LoaderSwitch.WrittenLately(Registry, "nobody's.dll"));
        }

        [Test]
        public void PathFor_OnlyTheProxyIsRedirected()
        {
            StringAssert.EndsWith("CWAN/winhttp.dll.off",
                                  LoaderSwitch.PathFor(inst, "winhttp.dll").Replace('\\', '/'));
            Assert.AreEqual(inst.ToAbsoluteGameDir("doorstop_config.ini"),
                            LoaderSwitch.PathFor(inst, "doorstop_config.ini"));
        }
    }
}
