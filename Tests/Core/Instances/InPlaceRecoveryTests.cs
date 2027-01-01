using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using Newtonsoft.Json.Linq;
using NUnit.Framework;

using CKAN;
using CKAN.Instances;
using CKAN.IO;

using Tests.Core.Configuration;
using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: repair after a crash or damage, through the crash harness. Every copy of
    /// what a crash would leave is opened again, by a new manager, with and without the
    /// downloads, and the rule is checked after every change on disk on the way.
    /// </summary>
    [TestFixture]
    public class InPlaceRecoveryTests
    {
        private const string Toolkit = "BepInEx/plugins/ModdingToolkit/ModdingToolkit.dll";
        private const string TestDll = "BepInEx/plugins/TestMod/TestMod.dll";

        [SetUp]
        public void SetUp()
        {
            f = new InPlaceFixture();
        }

        [TearDown]
        public void TearDown()
        {
            RegistryManager.DisposeAll();
            foreach (var disposable in Enumerable.Reverse(toDispose))
            {
                disposable.Dispose();
            }
            toDispose.Clear();
            f.Dispose();
        }

        #region Every operation, cut short at every step

        [TestCase("first install"),
         TestCase("install"),
         TestCase("update a mod"),
         TestCase("update toolkit and loader"),
         TestCase("replace"),
         TestCase("remove a mod"),
         TestCase("remove everything")]
        public void Change_CrashesThenOpenedAgain(string what)
        {
            var (crashes, states) = CutShort(what);

            foreach (var (step, copy) in crashes)
            {
                OpenCopy(copy, step, states, false);
                OpenCopy(copy, step, states, true);
            }
        }

        [Test]
        public void Unmod_CrashesThenOpenedAgain()
        {
            var inst    = f.Modded();
            var crashes = f.Crashes(() => f.Modding.Unmod(inst));

            foreach (var (step, copy) in crashes)
            {
                var again = Copied(copy);
                var open  = Open(again, false);
                if (open.Inst != null)
                {
                    Watch(again, step, null, () => OpenAgain(open));
                }
                var game = InPlaceFixture.GameIn(again);
                InPlaceFixture.AssertInvariant(again, null, step);
                if (CopyMetadata.Read(game).State == FolderState.Unmodded)
                {
                    FileAssert.DoesNotExist(Path.Combine(game, "winhttp.dll"), step);
                }
            }
        }

        [TestCase("toolkit deleted"),
         TestCase("toolkit cut off"),
         TestCase("mod deleted"),
         TestCase("CWAN deleted"),
         TestCase("registry lost for good"),
         TestCase("unreadable journal")]
        public void Repair_CrashesThenOpenedAgain(string damage)
        {
            var inst  = f.Modded();
            var state = State(f.Root);
            Damage(damage);
            var damaged = damage == "registry lost for good" ? null : State(f.Root);
            var open    = Open(f.Root, false);
            var states  = damaged == null ? null : new[] { state, damaged };

            var crashes = f.Crashes(() => Watch(f.Root, damage, states, () => Repair(open)));

            Assert.Greater(crashes.Count, 3);
            AssertEnd(f.Root, damage);
            foreach (var (step, copy) in crashes)
            {
                OpenCopy(copy, step, states, false);
                OpenCopy(copy, step, states, true);
            }
        }

        [TestCase("update toolkit and loader"),
         TestCase("update a mod"),
         TestCase("first install")]
        public void RecoveryCutShort_AgainAtEveryStep(string what)
        {
            var (crashes, states) = CutShort(what);
            // Some early, some in the middle, some late
            var some = Enumerable.Range(0, crashes.Count)
                                 .Where(i => i % 4 == 1)
                                 .Select(i => crashes[i])
                                 .ToArray();
            foreach (var (step, copy) in some)
            {
                var first = Copied(copy);
                var open  = Open(first, false);
                if (open.Inst == null)
                {
                    continue;
                }
                var second = f.Crashes(() => OpenAgain(open), first);
                foreach (var (again, cut) in second)
                {
                    OpenCopy(cut, $"{step}, then {again}", states, false);
                    OpenCopy(cut, $"{step}, then {again}", states, true);
                }
            }
        }

        [TestCase("game files gone"),
         TestCase("game updated"),
         TestCase("toolkit wiped"),
         TestCase("BepInEx wiped"),
         TestCase("CWAN wiped"),
         TestCase("everything added wiped")]
        public void RecoveryCutShort_ThenTheXboxAppChangesTheFolder(string what)
        {
            var (crashes, _) = CutShort("update toolkit and loader");
            foreach (var (step, copy) in crashes.Where((c, i) => i % 3 == 0))
            {
                var first = Copied(copy);
                var open  = Open(first, false);
                if (open.Inst == null)
                {
                    continue;
                }
                var second = f.Crashes(() => OpenAgain(open), first);
                foreach (var (again, cut) in second.Where((c, i) => i % 4 == 0))
                {
                    var root = Copied(cut);
                    XboxApp(root, what);
                    var after = Open(root, false);
                    if (after.Inst != null)
                    {
                        Watch(root, $"{what} at {step}, then {again}", null, () => OpenAgain(after));
                        AssertEnd(root, $"{what} at {step}, then {again}");
                    }
                    InPlaceFixture.AssertInvariant(root, null, $"{what} at {step}, then {again}");
                }
            }
        }

        #endregion

        #region Script packs

        private const string PackMain = "CWAN/scripts/football/server/main.lua";
        private const string MyPack   = "CWAN/scripts/mine/server/main.lua";

        /// <summary>An update cut short: a file of the pack that no mod owns, beside a hand-made one</summary>
        private CKAN.GameInstance LeaveHalfAPack(List<string>? handAddedPacks)
        {
            var inst = f.Modded();
            InPlaceFixture.Write(f.InGame(MyPack), "-- mine");
            new ChangeJournal()
            {
                Operation      = ChangeOperation.Change,
                HandAdded      = new List<string>(),
                HandAddedPacks = handAddedPacks,
            }.Save(f.Game);
            LoaderSwitch.Off(f.Game, false);
            InPlaceFixture.Write(f.InGame(PackMain), "half");
            return inst;
        }

        [Test]
        public void HalfPack_GoesToTheKeptFolder_HandMadeStays()
        {
            var inst = LeaveHalfAPack(new List<string>() { MyPack });

            var result = Repair(inst);

            Assert.AreEqual(RepairOutcome.PutRight, result.Outcome, result.Text);
            FileAssert.DoesNotExist(f.InGame(PackMain));
            Assert.AreEqual("half", File.ReadAllText(Path.Combine(result.KeptDir!, PackMain)));
            Assert.AreEqual("-- mine", File.ReadAllText(f.InGame(MyPack)));
            AssertOn();
        }

        [Test]
        public void OldJournalWithoutPacks_ScriptsUntouched()
        {
            var inst = LeaveHalfAPack(null);

            Repair(inst);

            Assert.AreEqual("half", File.ReadAllText(f.InGame(PackMain)));
            Assert.AreEqual("-- mine", File.ReadAllText(f.InGame(MyPack)));
            AssertOn();
        }

        [Test]
        public void ListLost_ScriptsUntouched()
        {
            LeaveHalfAPack(new List<string>());
            Damage("registry lost for good");
            var open = Open(f.Root, false);

            var result = Repair(open);

            Assert.AreEqual(RepairOutcome.ListLost, result.Outcome, result.Text);
            Assert.AreEqual("half", File.ReadAllText(f.InGame(PackMain)));
            Assert.AreEqual("-- mine", File.ReadAllText(f.InGame(MyPack)));
        }

        [Test]
        public void BrokenPack_InstalledAgain()
        {
            var inst = f.Modded();
            InPlaceFixture.Write(f.InGame(MyPack), "-- mine");
            f.Install(inst, (GamePassCatalog.Pack, "1.0"));
            var old = "CWAN/scripts/football/server/old.lua";
            File.WriteAllText(f.InGame(PackMain), "edited");
            File.Delete(f.InGame(old));
            new ChangeJournal() { Operation = ChangeOperation.Change }.Save(f.Game);
            LoaderSwitch.Off(f.Game, false);

            var result = Repair(inst);

            Assert.AreEqual(RepairOutcome.PutRight, result.Outcome, result.Text);
            Assert.AreEqual("-- main 1.0", File.ReadAllText(f.InGame(PackMain)));
            Assert.AreEqual("-- old", File.ReadAllText(f.InGame(old)));
            Assert.AreEqual("edited", File.ReadAllText(Path.Combine(result.KeptDir!, PackMain)));
            Assert.AreEqual("-- mine", File.ReadAllText(f.InGame(MyPack)));
            AssertOn();
        }

        [TestCase("install"), TestCase("update")]
        public void PackChange_CrashesThenOpenedAgain_HandMadeWholeAndNoHalfPack(string what)
        {
            var inst = f.Modded();
            InPlaceFixture.Write(f.InGame(MyPack), "-- mine");
            if (what == "update")
            {
                f.Install(inst, (GamePassCatalog.Pack, "1.0"));
            }
            var crashes = f.Crashes(() =>
            {
                if (what == "update")
                {
                    f.Upgrade(inst, GamePassCatalog.Pack, "1.1");
                }
                else
                {
                    f.Install(inst, (GamePassCatalog.Pack, "1.0"));
                }
            });
            RegistryManager.DisposeAll();

            var sawHalf = false;
            foreach (var (step, copy) in crashes)
            {
                var mark = toDispose.Count;
                try
                {
                    var root = Copied(copy);
                    var game = InPlaceFixture.GameIn(root);
                    Assert.AreEqual("-- mine", File.ReadAllText(Path.Combine(game, MyPack)), step);
                    sawHalf |= PackState(game) == null;
                    var open = Open(root, false);
                    OpenAgain(open);
                    Assert.AreEqual("-- mine", File.ReadAllText(Path.Combine(game, MyPack)), step);
                    Assert.IsNotNull(PackState(game), $"{step}: half a pack, {last}");
                }
                finally
                {
                    Release(mark);
                }
            }
            Assert.IsTrue(sawHalf, "no cut was in the middle of the pack");
        }

        /// <summary>
        /// The pack's files and what the list of mods says about it, or null if they disagree
        /// </summary>
        private static string? PackState(string game)
        {
            var root  = Path.Combine(game, "CWAN", "scripts", "football");
            var files = InPlaceFixture.Snapshot(root).Keys
                                      .Select(k => $"CWAN/scripts/football/{k}")
                                      .ToArray();
            var pack = JObject.Parse(File.ReadAllText(Path.Combine(game, "CWAN", "registry.json")))
                           ["installed_modules"]![GamePassCatalog.Pack];
            var owned = ((JObject?)pack?["installed_files"])?.Properties()
                        .Select(p => p.Name)
                        .Where(p => !Directory.Exists(Path.Combine(game, p)))
                        .OrderBy(p => p, StringComparer.Ordinal)
                        .ToArray() ?? Array.Empty<string>();
            return files.SequenceEqual(owned) ? string.Join(",", files) : null;
        }

        #endregion

        #region Repair

        [Test]
        public void DamagedToolkit_PutBackFromTheCache()
        {
            var inst = f.Modded();
            var good = File.ReadAllText(f.InGame(Toolkit));
            File.WriteAllText(f.InGame(Toolkit), "MZ");

            var result = Repair(inst);

            Assert.AreEqual(RepairOutcome.Done, result.Outcome, result.Text);
            Assert.AreEqual(good, File.ReadAllText(f.InGame(Toolkit)));
            AssertOn();
        }

        [Test]
        public void TruncatedToolkitAfterACrash_Reinstalled()
        {
            var inst = f.Modded();
            new ChangeJournal() { Operation = ChangeOperation.Change }.Save(f.Game);
            var length = new FileInfo(f.InGame(Toolkit)).Length;
            File.WriteAllText(f.InGame(Toolkit), new string('x', (int)length));

            var result = Repair(inst);

            Assert.AreEqual(RepairOutcome.PutRight, result.Outcome, result.Text);
            Assert.AreNotEqual(new string('x', (int)length), File.ReadAllText(f.InGame(Toolkit)));
            AssertOn();
        }

        [Test]
        public void NothingWrong_NothingChangedAndNoDownload()
        {
            var inst   = f.Modded();
            var before = f.GameFiles();

            using (f.Catalog.Offline())
            {
                ClearCache();
                Assert.AreEqual(RepairOutcome.Done, Repair(inst).Outcome);
            }

            CollectionAssert.AreEqual(before.Keys, f.GameFiles().Keys);
            AssertOn();
        }

        [Test]
        public void CrashBeforeAnythingChanged_PutRightWithoutADownload()
        {
            var inst = f.Modded();
            new ChangeJournal() { Operation = ChangeOperation.Change }.Save(f.Game);
            ClearCache();

            var result = Repair(inst);

            Assert.AreEqual(RepairOutcome.PutRight, result.Outcome);
            StringAssert.Contains("put everything right", result.Text);
            AssertOn();
        }

        [Test]
        public void PlayersOwnModsStay_LeftoversGoToTheKeptFolder()
        {
            var inst = f.Modded();
            InPlaceFixture.Write(f.InGame("BepInEx/plugins/Mine/Mine.dll"), "mine");
            InPlaceFixture.Write(f.InGame("BepInEx/config/mine.cfg"), "my settings");
            new ChangeJournal()
            {
                Operation = ChangeOperation.Change,
                HandAdded = new List<string>() { "BepInEx/plugins/Mine/Mine.dll" },
            }.Save(f.Game);
            File.Delete(f.InGame(Toolkit));
            InPlaceFixture.Write(f.InGame("BepInEx/plugins/Half/Half.dll"), "half");
            InPlaceFixture.Write(f.InGame("BepInEx/core/leftover.dll"), "half");
            InPlaceFixture.Write(f.InGame("dotnet/leftover.dll"), "half");

            var result = Repair(inst);

            AssertOn();
            Assert.AreEqual("mine", File.ReadAllText(f.InGame("BepInEx/plugins/Mine/Mine.dll")));
            Assert.AreEqual("my settings", File.ReadAllText(f.InGame("BepInEx/config/mine.cfg")));
            foreach (var left in new[] { "BepInEx/plugins/Half/Half.dll", "BepInEx/core/leftover.dll",
                                         "dotnet/leftover.dll" })
            {
                FileAssert.DoesNotExist(f.InGame(left));
                Assert.AreEqual("half", File.ReadAllText(Path.Combine(result.KeptDir!, left)), left);
            }
        }

        [Test]
        public void UnreadableJournal_HandAddedModsComeBack()
        {
            var inst = f.Modded();
            InPlaceFixture.Write(f.InGame("BepInEx/plugins/Mine/Mine.dll"), "mine");
            File.WriteAllText(ChangeJournal.PathIn(f.Game), "{ cut");
            File.Delete(f.InGame(Toolkit));

            Repair(inst);

            AssertOn();
            Assert.AreEqual("mine", File.ReadAllText(f.InGame("BepInEx/plugins/Mine/Mine.dll")));
        }

        /// <summary>R3: nothing behind a link leaves its folder</summary>
        [Test]
        public void LinkedModFolder_LeftAlone()
        {
            var inst    = f.Modded();
            var outside = Path.Combine(f.Root, "outside");
            InPlaceFixture.Write(Path.Combine(outside, "Theirs.dll"), "theirs");
            if (Platform.IsWindows)
            {
                Assert.Ignore("Making a symbolic link needs rights on Windows");
            }
            using (var ln = System.Diagnostics.Process.Start("ln", $"-s \"{outside}\" \"{f.InGame("BepInEx/plugins/Linked")}\""))
            {
                ln.WaitForExit();
            }
            new ChangeJournal() { Operation = ChangeOperation.Change, HandAdded = new List<string>() }
                .Save(f.Game);
            File.Delete(f.InGame(Toolkit));

            Repair(inst);

            Assert.AreEqual("theirs", File.ReadAllText(Path.Combine(outside, "Theirs.dll")));
        }

        /// <summary>R4</summary>
        [Test]
        public void CrashBeforeTheCommit_OfflineOnWithoutADownload()
        {
            var (crashes, states) = CutShort("install");
            var (step, copy)      = crashes.Last(c => c.step.EndsWith(": file written"));
            var root = Copied(copy);
            var open = Open(root, true);

            using (f.Catalog.Offline())
            {
                Watch(root, step, states, () => OpenAgain(open));
            }

            Assert.AreEqual(LoaderState.On, LoaderSwitch.State(open.Inst!));
        }

        /// <summary>R5 with a mirror: the same mods are back</summary>
        [Test]
        public void DamagedRegistry_RestoredFromTheMirror()
        {
            var inst  = f.Modded();
            var state = State(f.Root);
            RegistryManager.DisposeAll();
            File.WriteAllText(f.InGame("CWAN/registry.json"), "{ cut");
            var open = Open(f.Root, false);

            OpenAgain(open);

            Assert.AreEqual(state, State(f.Root));
            AssertOn();
        }

        /// <summary>R5 without one: everything old is kept, a fresh toolkit is installed</summary>
        [Test]
        public void RegistryLostForGood_StartsOver()
        {
            f.Modded();
            Damage("registry lost for good");
            var open = Open(f.Root, false);

            var result = Repair(open);

            Assert.AreEqual(RepairOutcome.ListLost, result.Outcome, result.Text);
            Assert.IsTrue(result.Ok, last);
            StringAssert.Contains("pick your mods again", result.Text);
            FileAssert.DoesNotExist(f.InGame(TestDll));
            FileAssert.Exists(Path.Combine(result.KeptDir!, TestDll));
            Assert.AreEqual(LoaderState.On, LoaderSwitch.State(open.Inst!));
            InPlaceFixture.AssertInvariant(f.Root, null, "end");
        }

        /// <summary>R6</summary>
        [Test]
        public void LockHeld_NothingChanged()
        {
            var inst = f.Modded();
            RegistryManager.DisposeAll();
            File.Delete(f.InGame(Toolkit));
            var open = Open(f.Root, false);
            RegistryManager.DisposeAll();
            File.WriteAllText(f.InGame("CWAN/registry.locked"),
                              System.Diagnostics.Process.GetCurrentProcess().Id.ToString());
            var before = f.GameFiles();
            var command = new CKAN.CmdLine.GameInstance(open.Manager, f.User);

            Assert.AreEqual(CKAN.CmdLine.Exit.ERROR, command.RepairInPlace(open.Inst!, f.RepoData));

            CollectionAssert.Contains(f.User.Errors, new Problem(ProblemCode.T25).Text);
            CollectionAssert.AreEqual(before, f.GameFiles());
        }

        /// <summary>R7</summary>
        [Test]
        public void NewInstallWhileUnfinished_Refused()
        {
            var inst = f.Modded();
            new ChangeJournal() { Operation = ChangeOperation.Change }.Save(f.Game);

            var refused = Assert.Throws<InPlaceRefusedKraken>(
                              () => f.Install(inst, (GamePassCatalog.LooseMod, "1.0")))!;

            Assert.AreEqual(ProblemCode.T23, refused.Problem.Code);
        }

        /// <summary>R9, and T32</summary>
        [Test]
        public void OneModCantBeDownloaded_TheOthersAreRepaired()
        {
            var inst = f.Modded();
            f.Install(inst, (GamePassCatalog.LooseMod, "1.0"));
            foreach (var file in new[] { Toolkit, TestDll, "BepInEx/plugins/LooseMod/LooseMod.dll" })
            {
                File.Delete(f.InGame(file));
            }
            new ChangeJournal() { Operation = ChangeOperation.Change }.Save(f.Game);
            f.Manager.Cache!.Purge(f.Catalog.Module(GamePassCatalog.TestMod, "1.0"));

            RepairResult result;
            List<(string step, CrashCopy root)> crashes;
            using (f.Catalog.Offline(GamePassCatalog.TestMod))
            {
                RepairResult? got = null;
                crashes = f.Crashes(() => got = Repair(inst));
                result  = got!;
            }

            Assert.AreEqual(RepairOutcome.ModsFailed, result.Outcome, result.Text);
            CollectionAssert.AreEqual(new[] { GamePassCatalog.TestMod }, result.Failed);
            Assert.AreEqual(ProblemCode.R1, result.Reason!.Code);
            StringAssert.Contains(GamePassCatalog.TestMod, result.Text);
            FileAssert.Exists(f.InGame("BepInEx/plugins/LooseMod/LooseMod.dll"));
            // The rest of it went, so half a mod is never loaded
            FileAssert.DoesNotExist(f.InGame(TestDll));
            FileAssert.DoesNotExist(f.InGame("BepInEx/plugins/TestMod/big.assets"));
            AssertOn();
            // Off from the first step to the last, with the journal and its count
            var live = crashes.FindIndex(c => c.step.EndsWith(": renamed to winhttp.dll"));
            foreach (var (step, copy) in crashes.Take(live)
                                                .SkipWhile(c => ChangeJournal.Read(InPlaceFixture.GameIn(c.root.Directory.FullName))!
                                                                             .Attempts == 0))
            {
                var game = InPlaceFixture.GameIn(copy.Directory.FullName);
                FileAssert.DoesNotExist(Path.Combine(game, "winhttp.dll"), step);
                Assert.AreEqual(1, ChangeJournal.Read(game)!.Attempts, step);
            }
            // The next look finds it again, and removing it works
            var again = Repair(inst);
            Assert.AreEqual(RepairOutcome.Done, again.Outcome, again.Text);
            FileAssert.Exists(f.InGame(TestDll));
        }

        [Test]
        public void OneModCantBeDownloaded_CanBeRemoved()
        {
            var inst = f.Modded();
            File.Delete(f.InGame(TestDll));
            f.Manager.Cache!.Purge(f.Catalog.Module(GamePassCatalog.TestMod, "1.0"));
            using (f.Catalog.Offline(GamePassCatalog.TestMod))
            {
                Assert.AreEqual(RepairOutcome.ModsFailed, Repair(inst).Outcome);
            }
            HashSet<string>? dirs = null;

            new ModuleInstaller(inst, f.Manager.Cache!, f.Config, f.User)
                .UninstallList(new[] { GamePassCatalog.TestMod }, ref dirs, f.Registry(inst), false);

            AssertOn();
        }

        [Test]
        public void ToolkitCantBeDownloaded_OffWithTheReason()
        {
            var inst = f.Modded();
            File.Delete(f.InGame(Toolkit));
            RepairResult result;
            using (f.Catalog.Offline())
            {
                ClearCache();
                result = Repair(inst);
            }

            Assert.AreEqual(RepairOutcome.Off, result.Outcome);
            Assert.AreEqual(ProblemCode.R1, result.Reason!.Code);
            StringAssert.Contains("Your mods are off right now", result.Text);
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
            Assert.AreEqual(ProblemCode.R1, InPlaceHealth.Reason(inst, f.Registry(inst).registry).Code);
            Assert.AreEqual(ProblemCode.R1, ChangeJournal.Read(f.Game)!.LastProblem!.Code);
            Assert.AreEqual(1, ChangeJournal.Read(f.Game)!.Attempts);

            f.Catalog.FillCache(f.Manager.Cache!);
            Assert.AreEqual(RepairOutcome.PutRight, Repair(inst).Outcome);
            AssertOn();
        }

        [Test]
        public void GameRunning_NothingTouched()
        {
            var inst = f.Modded();
            File.Delete(f.InGame(TestDll));
            var before = f.GameFiles();
            f.Running = true;

            var result = Repair(inst);

            Assert.AreEqual(RepairOutcome.Stopped, result.Outcome);
            Assert.AreEqual(ProblemCode.T7, result.Reason!.Code);
            CollectionAssert.AreEqual(before, f.GameFiles());
        }

        /// <summary>R10</summary>
        [Test]
        public void FullDisk_TheModsStillGoOffAndUnmodFinishes()
        {
            var inst = f.Modded();
            File.Delete(f.InGame(TestDll));
            LoaderSwitch.Step = step =>
            {
                if (step is "journal written" or "file written")
                {
                    throw new IOException("disk full", unchecked((int)0x80070070));
                }
            };

            var result = Repair(inst);
            LoaderSwitch.Step = null;

            Assert.AreEqual(RepairOutcome.ModsFailed, result.Outcome, result.Text);
            Assert.AreEqual(ProblemCode.R2, result.Reason!.Code);
            InPlaceFixture.AssertInvariant(f.Root, null, "full disk");
            f.Modding.Unmod(inst);
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
        }

        [Test]
        public void SettingsSetAsideOnAFullDisk_SaysNoSpace()
        {
            var inst = f.Modded();
            File.AppendAllText(f.InGame(LoaderSettings.Cfg), "\n[Mine]\nKey = 1\n");
            LoaderSwitch.Step = step =>
            {
                if (step == "settings set aside")
                {
                    throw new IOException("disk full", unchecked((int)0x80070070));
                }
            };

            var refused = Assert.Throws<InPlaceRefusedKraken>(
                              () => f.Install(inst, (GamePassCatalog.LooseMod, "1.0")))!;
            LoaderSwitch.Step = null;

            Assert.AreEqual(ProblemCode.R2, refused.Problem.Code);
        }

        /// <summary>R11: the right names with the wrong contents</summary>
        [Test]
        public void ModUpdateCutShort_Reinstalled()
        {
            var inst = f.Modded();
            var good = File.ReadAllText(f.InGame(TestDll));
            File.WriteAllText(f.InGame(TestDll), "half of the new one");
            new ChangeJournal() { Operation = ChangeOperation.Change }.Save(f.Game);

            // The record only holds the toolkit and loader to the switch: step 1 would
            // switch on. A recovery that got as far as Off comes to the mods.
            Assert.AreEqual(OffResult.Parked, LoaderSwitch.Off(f.Game, false));
            var result = Repair(inst);

            Assert.AreEqual(RepairOutcome.PutRight, result.Outcome, result.Text);
            Assert.AreEqual(good, File.ReadAllText(f.InGame(TestDll)));
            Assert.AreEqual("half of the new one",
                            File.ReadAllText(Path.Combine(result.KeptDir!, TestDll)));
            AssertOn();
        }

        [Test]
        public void ModUpdateCutShortOffline_MovedAsideAndNamed()
        {
            var inst = f.Modded();
            File.WriteAllText(f.InGame(TestDll), "half of the new one");
            new ChangeJournal() { Operation = ChangeOperation.Change }.Save(f.Game);
            LoaderSwitch.Off(f.Game, false);

            RepairResult result;
            using (f.Catalog.Offline())
            {
                ClearCache();
                result = Repair(inst);
            }

            Assert.AreEqual(RepairOutcome.ModsFailed, result.Outcome, result.Text);
            FileAssert.DoesNotExist(f.InGame(TestDll));
            AssertOn();
        }

        /// <summary>
        /// Files the record knows nothing about were never confirmed: a power cut can leave
        /// any of them with the wrong contents. They aren't taken for good, not even when
        /// the repair fails.
        /// </summary>
        [TestCase(false), TestCase(true)]
        public void NeverRecorded_WrongContents_NotTrusted(bool offline)
        {
            var inst = f.Modded();
            var good = File.ReadAllText(f.InGame(LoaderSwitch.LoaderDll));
            File.WriteAllText(f.InGame(LoaderSwitch.LoaderDll), "half");
            File.Delete(ProtectionRecord.PathIn(f.Game));
            new ChangeJournal() { Operation = ChangeOperation.Change }.Save(f.Game);

            RepairResult result;
            using (offline ? f.Catalog.Offline() : null)
            {
                if (offline)
                {
                    ClearCache();
                }
                result = Repair(inst);
            }

            if (offline)
            {
                Assert.AreEqual(RepairOutcome.Off, result.Outcome, result.Text);
                FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
                FileAssert.DoesNotExist(ProtectionRecord.PathIn(f.Game));
            }
            else
            {
                Assert.AreEqual(good, File.ReadAllText(f.InGame(LoaderSwitch.LoaderDll)));
                AssertOn();
            }
        }

        /// <summary>R8's repair part: a CWAN update raised the minimum</summary>
        [Test]
        public void ToolkitBelowTheMinimum_UpdateIt()
        {
            var inst = f.Modded();
            XboxConstants.ToolkitMinOverride = new CKAN.Versioning.ModuleVersion("0.4.11");
            Assert.AreEqual(LoaderState.Broken, LoaderSwitch.State(inst));

            var result = Repair(inst);

            Assert.AreEqual(RepairOutcome.Done, result.Outcome, result.Text);
            Assert.AreEqual("0.4.11",
                            f.Registry(inst).registry.InstalledModule(GamePassCatalog.Toolkit)!
                             .Module.version.ToString());
            Assert.AreEqual(LoaderState.On, LoaderSwitch.State(inst));
        }

        [TestCase("offline", ProblemCode.R1),
         TestCase("not in the catalog", ProblemCode.R7)]
        public void ToolkitBelowTheMinimum_CantUpdate(string why, ProblemCode expected)
        {
            var inst = f.Modded();
            XboxConstants.ToolkitMinOverride = new CKAN.Versioning.ModuleVersion(
                why == "offline" ? "0.4.11" : "0.4.12");
            ClearCache();

            RepairResult result;
            using (why == "offline" ? f.Catalog.Offline() : null)
            {
                result = Repair(inst);
            }

            Assert.AreEqual(RepairOutcome.Off, result.Outcome, result.Text);
            Assert.AreEqual(expected, result.Reason!.Code);
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
        }

        [Test]
        public void FirstInstallFails_AlmostReady()
        {
            var inst = f.Enable();
            using (f.Catalog.Offline())
            {
                ClearCache();
                var result = Repair(inst);

                Assert.AreEqual(RepairOutcome.NotFinished, result.Outcome, result.Text);
                StringAssert.Contains("Almost ready", result.Text);
                Assert.AreEqual(ProblemCode.R1, InPlaceHealth.Reason(inst, f.Registry(inst).registry).Code);
            }
            Assert.IsTrue(CopyMetadata.Load(f.Game)!.PendingToolkitInstall);
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
        }

        [Test]
        public void CopyInTheRealFolder_EnabledAndRepaired_SameId()
        {
            var inst = f.Modded();
            var id   = f.Id;
            RegistryManager.DisposeAll();
            var meta = CopyMetadata.Load(f.Game)!;
            meta.InPlace = false;
            meta.Save(f.Game);
            File.Delete(ProtectionRecord.PathIn(f.Game));
            LoaderSwitch.Off(f.Game, false);
            f.Manager.RemoveInstance(inst.Name);

            // The test catalog's address doesn't survive the registry: it's saved as a path,
            // which reads back as a relative one on Linux
            var registry = JObject.Parse(File.ReadAllText(f.InGame("CWAN/registry.json")));
            foreach (var repo in ((JObject)registry["sorted_repositories"]!).Properties())
            {
                repo.Value["uri"] = f.Repos[0].uri.AbsoluteUri;
            }
            File.WriteAllText(f.InGame("CWAN/registry.json"), registry.ToString());
            var enabled = f.Enable();
            var result  = Repair(enabled);

            Assert.AreEqual(RepairOutcome.Done, result.Outcome, result.Text);
            Assert.AreEqual(id, f.Id);
            Assert.AreEqual(LoaderState.On, LoaderSwitch.State(enabled));
            InPlaceFixture.AssertInvariant(f.Root, null, "end");
        }

        #region Findings of the review

        /// <summary>What a repair can't move away must not run: off, and found again</summary>
        [TestCase("leftover"),
         TestCase("half a mod")]
        public void LeftoversCantBeMoved_StaysOffUntilTheNextRepair(string what)
        {
            var inst = f.Modded();
            LeaveHalf(what);

            var result = Run(inst, NoKeptFolder());

            Assert.AreEqual(RepairOutcome.Off, result.Outcome, result.Text);
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
            FileAssert.Exists(ChangeJournal.PathIn(f.Game));
            Assert.IsNotNull(ChangeJournal.Read(f.Game)!.LastProblem);

            Assert.AreEqual(RepairOutcome.PutRight, Repair(inst).Outcome);
            AssertOn();
            FileAssert.DoesNotExist(f.InGame("BepInEx/plugins/Half/Half.dll"));
            Assert.AreNotEqual("half", File.ReadAllText(f.InGame(TestDll)));
        }

        [Test]
        public void ListLostAndTheRepairStops_NotReportedAsDone()
        {
            f.Modded();
            Damage("registry lost for good");
            var open = Open(f.Root, false);

            var result = Run(open.Inst!, NoKeptFolder(), open.Manager);

            Assert.AreEqual(RepairOutcome.Off, result.Outcome, result.Text);
            Assert.IsFalse(result.Ok);
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
        }

        /// <summary>A change that failed, and undoing it failed too</summary>
        [Test]
        public void FailedChangeLeavesFiles_StaysOffUntilRepaired()
        {
            var inst = f.Modded();
            InPlaceFixture.Write(f.InGame("BepInEx/plugins/Mine/Mine.dll"), "mine");
            using (LoaderGuard.Begin(inst, f.Registry(inst), GuardOperation.Change))
            {
                InPlaceFixture.Write(f.InGame("BepInEx/plugins/Half/Half.dll"), "half");
            }

            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
            FileAssert.Exists(ChangeJournal.PathIn(f.Game));

            Assert.AreEqual(RepairOutcome.PutRight, Repair(inst).Outcome);
            AssertOn();
            FileAssert.DoesNotExist(f.InGame("BepInEx/plugins/Half/Half.dll"));
            FileAssert.Exists(f.InGame("BepInEx/plugins/Mine/Mine.dll"));
        }

        /// <summary>The settings always are those of the loader that is installed</summary>
        [Test]
        public void LoaderUpdateCutShort_SettingsOfTheInstalledLoader()
        {
            var (crashes, _) = CutShort("update toolkit and loader");
            var was = File.ReadAllText(Path.Combine(InPlaceFixture.GameIn(crashes[0].root.Directory.FullName),
                                                    LoaderSettings.Cfg));
            var isNow = File.ReadAllText(f.InGame(LoaderSettings.Cfg));
            Assert.AreNotEqual(was, isNow);
            var seen = new HashSet<string>();
            foreach (var (step, copy) in crashes)
            {
                var mark = toDispose.Count;
                var root = Copied(copy);
                var open = Open(root, false);
                OpenAgain(open);
                var version = RegistryManager.Instance(open.Inst!, f.RepoData, f.Repos).registry
                                             .InstalledModule(GamePassCatalog.Loader)!.Module.version.ToString();
                seen.Add(version);
                Assert.AreEqual(version == "6.0.0-be.2" ? isNow : was,
                                File.ReadAllText(Path.Combine(open.Inst!.GameDir, LoaderSettings.Cfg)),
                                $"{step}: {version}");
                Release(mark);
            }
            Assert.AreEqual(2, seen.Count);
        }

        [Test]
        public void SettingsChangedAfterTheCrash_CopyKept()
        {
            var inst = f.Modded();
            new ChangeJournal()
            {
                Operation         = ChangeOperation.Change,
                HandAdded         = new List<string>(),
                SettingsUnchanged = true,
            }.Save(f.Game);
            File.WriteAllText(f.InGame(LoaderSettings.Cfg), "[Mine]\nkey = mine\n");
            File.Delete(f.InGame(Toolkit));

            Repair(inst);

            AssertOn();
            Assert.IsTrue(Directory.EnumerateFiles(f.Root, "BepInEx.cfg", SearchOption.AllDirectories)
                                   .Any(p => File.ReadAllText(p) == "[Mine]\nkey = mine\n"));
        }

        [Test]
        public void RegistryLost_PlayersSettingsComeBack()
        {
            f.Modded();
            var mine = File.ReadAllText(f.InGame(LoaderSettings.Cfg)) + "\n[Mine]\nkey = mine\n";
            File.WriteAllText(f.InGame(LoaderSettings.Cfg), mine);
            Damage("registry lost for good");

            var result = Repair(Open(f.Root, false));

            Assert.AreEqual(RepairOutcome.ListLost, result.Outcome, result.Text);
            Assert.AreEqual(mine, File.ReadAllText(f.InGame(LoaderSettings.Cfg)));
            AssertOn();
        }

        [Test]
        public void RepairWhileTheGameRunsWithMods_DoesntSayTheyAreOff()
        {
            var inst = f.Modded();
            new ChangeJournal() { Operation = ChangeOperation.Change }.Save(f.Game);
            LoaderGuard.RunningCheck = dir => true;

            var result = Repair(inst);

            Assert.IsFalse(result.Ok);
            Assert.AreEqual(new Problem(ProblemCode.T7).Text, result.Text);
            FileAssert.Exists(f.InGame("winhttp.dll"));
        }

        [Test]
        public void RepairOfAnUnfinishedUnmod_NamesTheCommand()
        {
            var inst = f.Modded();
            new ChangeJournal() { Operation = ChangeOperation.Unmod }.Save(f.Game);

            Assert.AreEqual(CKAN.CmdLine.Exit.ERROR,
                            new CKAN.CmdLine.GameInstance(f.Manager, f.User).RepairInPlace(inst, f.RepoData));

            Assert.IsTrue(f.User.Errors.Any(e => e.Contains("cwan instance unmod")));
        }

        private void LeaveHalf(string what)
        {
            new ChangeJournal() { Operation = ChangeOperation.Change, HandAdded = new List<string>() }
                .Save(f.Game);
            LoaderSwitch.Off(f.Game, false);
            InPlaceFixture.Write(what == "leftover" ? f.InGame("BepInEx/plugins/Half/Half.dll")
                                                    : f.InGame(TestDll),
                                 "half");
        }

        /// <summary>A mirror whose folders can't be made</summary>
        private InPlaceMirror NoKeptFolder()
        {
            var file = Path.Combine(f.Root, "a-file");
            File.WriteAllText(file, "");
            return new InPlaceMirror(Path.Combine(file, "appdata"), Path.Combine(file, "shared"));
        }

        private RepairResult Run(CKAN.GameInstance inst, InPlaceMirror mirror,
                                 GameInstanceManager? manager = null)
            => new InPlaceRecovery(inst, RegistryManager.Instance(inst, f.RepoData, f.Repos),
                                   (manager ?? f.Manager).Cache!, (manager ?? f.Manager).Configuration,
                                   f.User, f.RepoData, mirror)
                   .Run();

        #endregion

        [Test]
        public void UnfinishedUnmod_NeverRepaired()
        {
            var inst = f.Modded();
            new ChangeJournal() { Operation = ChangeOperation.Unmod }.Save(f.Game);
            LoaderSwitch.Off(f.Game, false);
            var before = f.GameFiles();

            var refused = Assert.Throws<InPlaceRefusedKraken>(() => Repair(inst))!;

            Assert.AreEqual(ProblemCode.T24, refused.Problem.Code);
            CollectionAssert.AreEqual(before, f.GameFiles());
        }

        [Test]
        public void HandCopy_NotRepaired()
        {
            f.Modded();
            RegistryManager.DisposeAll();
            var dir = CKANPathUtils.NormalizePath(Path.Combine(f.Root, "hand", "Content"));
            InPlaceFixture.Copy(f.Game, dir);
            File.Delete(Path.Combine(dir, Toolkit));
            f.Config.Instances.Add(Tuple.Create("Copied", dir, "WobblyLife"));
            var manager = Keep(f.NewManager(f.Root, f.Config));
            var copy    = manager.Instances["Copied"];
            var command = new CKAN.CmdLine.GameInstance(manager, f.User);
            var before  = InPlaceFixture.Snapshot(dir);

            Assert.AreEqual(CKAN.CmdLine.Exit.ERROR, command.RepairInPlace(copy, f.RepoData));

            FileAssert.DoesNotExist(Path.Combine(dir, "winhttp.dll"));
            CollectionAssert.AreEqual(before.Keys.Where(k => !k.StartsWith("CWAN/")),
                                      InPlaceFixture.Snapshot(dir).Keys.Where(k => !k.StartsWith("CWAN/")));
            CollectionAssert.Contains(f.User.Errors, new Problem(ProblemCode.T28).Text);
        }

        [Test]
        public void DriveUnplugged_EntryKeptAndListed_NothingCreated()
        {
            var inst = f.Modded();
            var name = inst.Name;
            RegistryManager.DisposeAll();
            var away = f.Drive + "-unplugged";
            Directory.Move(f.Drive, away);
            var manager = Keep(f.NewManager(f.Root, f.Config));
            var command = new CKAN.CmdLine.GameInstance(manager, f.User);

            Assert.AreEqual(CKAN.CmdLine.Exit.ERROR, command.RepairInPlace(inst, f.RepoData));
            var user = new AnsweringUser();
            new CKAN.CmdLine.GameInstance(manager, user)
                .RunSubCommand(null, new CKAN.CmdLine.SubCommandOptions(new[] { "instance", "list" }));

            var line = user.Messages.Single(m => m.StartsWith(name));
            StringAssert.Contains("unplugged", line);
            StringAssert.Contains("still on this computer", line);
            DirectoryAssert.DoesNotExist(f.Drive);
            Assert.AreEqual(1, f.Config.Instances.Count);
            Directory.Move(away, f.Drive);
        }

        [Test]
        public void CmdlineRefusal_NamesTheRepairCommand()
        {
            var inst = f.Modded();
            File.Delete(f.InGame(Toolkit));
            var kraken = Assert.Throws<InPlaceRefusedKraken>(
                             () => f.Install(inst, (GamePassCatalog.LooseMod, "1.0")))!;

            CKAN.CmdLine.InPlaceRefusal.Report(f.User, kraken);

            Assert.AreEqual("Run: cwan instance repair", f.User.Errors.Last());
        }

        [Test]
        public void Reasons()
        {
            var module = f.Catalog.Module(GamePassCatalog.TestMod, "1.0");
            ProblemCode? code(Exception exc) => InPlaceRecovery.ReasonFor(exc)?.Code;
            var locked = new IOException("in use", unchecked((int)0x80070020));

            Assert.AreEqual(ProblemCode.R2, code(new NotEnoughSpaceKraken("", new DirectoryInfo(f.Root), 0, 9)));
            Assert.AreEqual(ProblemCode.R3, code(locked));
            Assert.AreEqual(ProblemCode.R3, code(new FailedToDeleteFilesKraken("x", new List<string>())));
            Assert.AreEqual(ProblemCode.R4, code(new UnauthorizedAccessException()));
            Assert.AreEqual(ProblemCode.R5, code(new InvalidModuleFileKraken(module, "x", "wrong hash")));
            Assert.AreEqual(ProblemCode.R6, code(new Kraken("odd")));
            Assert.AreEqual(ProblemCode.R6, code(new IOException("odd")));
            Assert.AreEqual(ProblemCode.T8, code(new InPlaceRefusedKraken(new Problem(ProblemCode.T8))));
            Assert.IsNull(code(new CancelledActionKraken()));
        }

        /// <summary>
        /// I20: winhttp.dll can't be moved, so the loader DLL is renamed. Nothing builds
        /// on that: every change is refused until the file is free.
        /// </summary>
        [TestCase("free again"), TestCase("loader DLL stays .off")]
        public void Stuck_EverythingRefusedUntilFree(string then)
        {
            var inst  = f.Modded();
            var state = State(f.Root);
            var good  = File.ReadAllText(f.InGame(LoaderSwitch.LoaderDll));
            RegistryManager.DisposeAll();
            File.Delete(f.InGame(Toolkit));
            LoaderSwitch.RenameFails = path => CKANPathUtils.NormalizePath(path).EndsWith("Content/winhttp.dll");
            var open = Open(f.Root, false);
            FileAssert.Exists(f.InGame(LoaderSwitch.LoaderDll + ".off"));
            var before = f.GameFiles();

            var refused = Assert.Throws<InPlaceRefusedKraken>(
                              () => f.Install(open.Inst!, (GamePassCatalog.LooseMod, "1.0")))!;
            Assert.AreEqual(ProblemCode.R3, refused.Problem.Reason!.Code);
            Assert.Throws<InPlaceRefusedKraken>(() => f.Upgrade(open.Inst!, GamePassCatalog.TestMod, "1.1"));
            Assert.Throws<InPlaceRefusedKraken>(
                () => new InPlaceModding(open.Manager, f.RepoData, InPlaceMirror.Default(), f.Repos)
                          .Unmod(open.Inst!));
            var result = Repair(open);

            Assert.AreEqual(RepairOutcome.Off, result.Outcome, result.Text);
            Assert.AreEqual(ProblemCode.R3, result.Reason!.Code);
            // Only the journal of the try is new
            CollectionAssert.AreEqual(before, f.GameFiles().Where(kv => kv.Key != "CWAN/change.json"));

            LoaderSwitch.RenameFails = then == "free again"
                ? null
                : path => path.EndsWith("BepInEx.Unity.IL2CPP.dll.off");
            var again = Open(f.Root, false);
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
            var crashes = f.Crashes(() => Watch(f.Root, then, null, () => result = Repair(again)));

            Assert.AreEqual(LoaderState.On, LoaderSwitch.State(again.Inst!), result.Text);
            Assert.AreEqual(good, File.ReadAllText(f.InGame(LoaderSwitch.LoaderDll)));
            FileAssert.DoesNotExist(f.InGame(LoaderSwitch.LoaderDll + ".off"));
            if (then != "free again")
            {
                FileAssert.Exists(Path.Combine(result.KeptDir!, LoaderSwitch.LoaderDll + ".off"));
            }
            LoaderSwitch.RenameFails = null;
            foreach (var (step, copy) in crashes)
            {
                OpenCopy(copy, step, new[] { state }, false);
            }
        }

        [Test]
        public void NothingCanBeMoved_DontStart()
        {
            f.Modded();
            RegistryManager.DisposeAll();
            File.Delete(f.InGame(Toolkit));
            LoaderSwitch.RenameFails = path => true;
            var open = Open(f.Root, false);
            Assert.AreEqual(LoaderState.CannotSwitchOff, LoaderSwitch.State(open.Inst!));

            var result = Repair(open);

            Assert.AreEqual(RepairOutcome.Off, result.Outcome);
            Assert.AreEqual(new Problem(ProblemCode.T30).Text, result.Text);
        }

        /// <summary>I21: what was never recorded as good is installed again</summary>
        [Test]
        public void CrashBetweenTheCommitAndTheRecord_ModReinstalled()
        {
            var (crashes, _) = CutShort("update a mod");
            var (step, copy) = crashes.First(c => c.step.EndsWith(": registry saved"));
            var root      = Copied(copy);
            var open      = Open(root, false);
            var installed = RegistryManager.Instance(open.Inst!, f.RepoData, f.Repos)
                                           .registry.InstalledModule(GamePassCatalog.TestMod)!.InstallTime;
            // Off, as far as a recovery gets before it can be cut short itself
            LoaderSwitch.Off(open.Inst!.GameDir, false);

            Repair(open);

            var module = RegistryManager.Instance(open.Inst!, f.RepoData, f.Repos)
                                        .registry.InstalledModule(GamePassCatalog.TestMod)!;
            Assert.Greater(module.InstallTime, installed, step);
            Assert.AreEqual("1.1", module.Module.version.ToString());
        }

        /// <summary>
        /// The drive goes away in the middle of a repair: nothing is made where it was,
        /// and the game stays listed
        /// </summary>
        [Test]
        public void DriveGoneDuringARepair_NothingRecreated()
        {
            var inst = f.Modded();
            var name = inst.Name;
            RegistryManager.DisposeAll();
            File.Delete(f.InGame(Toolkit));
            var start = Copied(f.Root);
            var count = 0;
            {
                var open = Open(Copied(start), false);
                count = f.Crashes(() => Repair(open), open.Root).Count;
            }
            Assert.Greater(count, 5);
            var moved = 0;
            for (var at = 0; at < count; ++at)
            {
                var root  = Copied(start);
                var open  = Open(root, false);
                var drive = Path.Combine(root, "drive");
                var away  = drive + "-unplugged";
                var i     = 0;
                var what  = "";
                LoaderSwitch.Step = step =>
                {
                    if (i++ == at)
                    {
                        what = $"after {at}: {step}";
                        if (Platform.IsWindows)
                        {
                            // A real drive takes the open lock with it, but Windows doesn't
                            // move a folder with an open file in it
                            RegistryManager.DisposeAll();
                        }
                        Directory.Move(drive, away);
                        // Like a drive letter without a drive: nothing can be made there
                        File.WriteAllText(drive, "unplugged");
                    }
                };
                try
                {
                    Repair(open);
                }
                catch (Exception exc) when (exc is IOException or Kraken or UnauthorizedAccessException)
                {
                }
                LoaderSwitch.Step = null;
                RegistryManager.DisposeAll();
                if (Directory.Exists(away))
                {
                    ++moved;
                    Assert.IsTrue(File.Exists(drive), what);
                    var later = Keep(f.NewManager(root, (FakeConfiguration)open.Manager.Configuration));
                    Assert.IsTrue(later.HasInstance("Wobbly Life (Xbox)"), what);
                    Assert.IsTrue(later.Unavailable.Count == 1 || later.Instances.Count == 1, what);
                    File.Delete(drive);
                    Directory.Move(away, drive);
                    // Ours, since this process is still running
                    File.Delete(Path.Combine(InPlaceFixture.GameIn(root), "CWAN", "registry.locked"));
                    InPlaceFixture.AssertInvariant(root, null, what);
                    var back = Open(root, false);
                    OpenAgain(back);
                    AssertEnd(root, what);
                }
            }
            Assert.Greater(moved, 5, "The drive never went away");
        }

        /// <summary>A folder that isn't there at all</summary>
        [Test]
        public void FolderGone_RepairSaysSoAndCreatesNothing()
        {
            var inst = f.Modded();
            var regMgr = f.Registry(inst);
            var away = f.Drive + "-unplugged";
            // Windows doesn't move a folder with an open file in it, here the registry's lock
            RegistryManager.DisposeAll();
            Directory.Move(f.Drive, away);

            var refused = Assert.Throws<InPlaceRefusedKraken>(
                () => new InPlaceRecovery(inst, regMgr, f.Manager.Cache!, f.Config, f.User, f.RepoData).Run())!;

            Assert.AreEqual(ProblemCode.T4, refused.Problem.Code);
            DirectoryAssert.DoesNotExist(f.Drive);
            Directory.Move(away, f.Drive);
        }

        #endregion

        #region Harness

        private sealed class Opened
        {
            public Opened(string root, GameInstanceManager manager, CKAN.GameInstance? inst)
            {
                Root    = root;
                Manager = manager;
                Inst    = inst;
            }

            public readonly string              Root;
            public readonly GameInstanceManager Manager;
            public readonly CKAN.GameInstance?  Inst;
        }

        /// <summary>A game with mods, then an operation on it cut short at every step</summary>
        private (List<(string step, CrashCopy root)> crashes, string[] states) CutShort(string what)
        {
            var inst = what == "first install" ? f.Enable() : f.Modded();
            if (what == "update toolkit and loader")
            {
                HashSet<string>? old = null;
                new ModuleInstaller(inst, f.Manager.Cache!, f.Config, f.User)
                    .Upgrade(new[] { f.Catalog.Module(GamePassCatalog.Loader, "6.0.0-be.1") },
                             new NetAsyncModulesDownloader(f.User, f.Manager.Cache!), ref old,
                             f.Registry(inst), ConfirmPrompt: false);
            }
            var before  = State(f.Root);
            var crashes = f.Crashes(() => Do(inst, what));
            Assert.Greater(crashes.Count, 5);
            RegistryManager.DisposeAll();
            return (crashes, new[] { before, State(f.Root) });
        }

        private void Do(CKAN.GameInstance inst, string what)
        {
            var regMgr = f.Registry(inst);
            var installer = new ModuleInstaller(inst, f.Manager.Cache!, f.Config, f.User);
            var downloader = new NetAsyncModulesDownloader(f.User, f.Manager.Cache!);
            HashSet<string>? dirs = null;
            switch (what)
            {
                case "first install":
                    Assert.IsTrue(CopyToolkit.Install(inst, regMgr, f.Manager.Cache!, f.Config, f.User,
                                                      null, null));
                    break;
                case "install":
                    f.Install(inst, (GamePassCatalog.LooseMod, "1.0"));
                    break;
                case "update a mod":
                    f.Upgrade(inst, GamePassCatalog.TestMod, "1.1");
                    break;
                case "update toolkit and loader":
                    installer.Upgrade(new[] { f.Catalog.Module(GamePassCatalog.Loader,  "6.0.0-be.2"),
                                              f.Catalog.Module(GamePassCatalog.Toolkit, "0.4.11") },
                                      downloader, ref dirs, regMgr, ConfirmPrompt: false);
                    break;
                case "replace":
                    installer.Replace(
                        new[] { new ModuleReplacement(f.Catalog.Module(GamePassCatalog.TestMod,  "1.0"),
                                                      f.Catalog.Module(GamePassCatalog.LooseMod, "1.0")) },
                        new RelationshipResolverOptions(inst.StabilityToleranceConfig),
                        downloader, ref dirs, regMgr);
                    break;
                case "remove a mod":
                    installer.UninstallList(new[] { GamePassCatalog.TestMod }, ref dirs, regMgr, false);
                    break;
                case "remove everything":
                    installer.UninstallList(regMgr.registry.InstalledModules
                                                  .Where(m => !m.Module.IsDLC)
                                                  .Select(m => m.identifier)
                                                  .ToArray(),
                                            ref dirs, regMgr, false);
                    break;
            }
        }

        /// <summary>A mod with only some of its files, or a plugin nobody owns</summary>
        private static string? HalfAMod(string root)
        {
            var game     = InPlaceFixture.GameIn(root);
            var registry = Path.Combine(game, "CWAN", "registry.json");
            var owned    = new HashSet<string>();
            foreach (var mod in ((JObject)JObject.Parse(File.ReadAllText(registry))["installed_modules"]!)
                                .Properties())
            {
                var files = ((JObject?)mod.Value["installed_files"])?.Properties()
                            .Select(p => p.Name)
                            .Where(p => !p.StartsWith("BepInEx/config/")
                                        && !Directory.Exists(Path.Combine(game, p)))
                            .ToArray() ?? Array.Empty<string>();
                owned.UnionWith(files);
                var there = files.Count(p => File.Exists(Path.Combine(game, p)));
                if (there > 0 && there < files.Length)
                {
                    return mod.Name;
                }
            }
            return InPlaceFixture.Snapshot(game).Keys
                                 .FirstOrDefault(k => k.StartsWith("BepInEx/plugins/") && !owned.Contains(k));
        }

        /// <summary>The list of installed mods and every file that isn't CWAN's own</summary>
        private static string State(string root)
        {
            var game     = InPlaceFixture.GameIn(root);
            var registry = Path.Combine(game, "CWAN", "registry.json");
            var mods     = File.Exists(registry)
                               ? ((JObject?)JObject.Parse(File.ReadAllText(registry))["installed_modules"])
                                 ?.Properties()
                                 .Select(p => $"{p.Name} {p.Value["source_module"]?["version"]}")
                                 .Where(m => !m.StartsWith("WobblyLife"))
                               : null;
            var files = InPlaceFixture.Snapshot(game)
                                      // The settings aren't a mod
                                      .Where(kv => !kv.Key.StartsWith("CWAN/") && kv.Key != LoaderSettings.Cfg)
                                      .Select(kv => $"{kv.Key} {kv.Value}");
            return string.Join("\n", (mods ?? Enumerable.Empty<string>()).OrderBy(m => m, StringComparer.Ordinal)
                                                                        .Concat(files));
        }

        /// <summary>A client on a folder, as a player would start it after the crash</summary>
        private Opened Open(string root, bool offline)
        {
            last = null;
            RegistryManager.DisposeAll();
            InPlaceMirror.DefaultOverride = new InPlaceMirror(Path.Combine(root, "appdata"),
                                                              Path.Combine(root, "shared"));
            var downloads = Path.Combine(root, offline ? "no-downloads" : "downloads");
            Directory.CreateDirectory(downloads);
            var config = new FakeConfiguration(new List<Tuple<string, string, string>>(), null, downloads);
            // Not disposed: that would delete the downloads, which go with their folder anyway
            var game = CKANPathUtils.NormalizePath(InPlaceFixture.GameIn(root));
            config.Instances.Add(Tuple.Create("Wobbly Life (Xbox)", game, "WobblyLife"));
            var manager = Keep(f.NewManager(root, config));
            // CKAN goes on without a cache if the system has no file watcher left, and then
            // every download ends in a NullReferenceException
            Assert.IsNotNull(manager.Cache, "Out of inotify instances?");
            return new Opened(root, manager,
                              manager.Instances.Values.FirstOrDefault(i => i.GameDir == game));
        }

        private RepairResult Repair(Opened open)
            => new InPlaceRecovery(open.Inst!, RegistryManager.Instance(open.Inst!, f.RepoData, f.Repos),
                                   open.Manager.Cache!, open.Manager.Configuration, f.User, f.RepoData)
                   .Run() is var result
               && (last = $"{result.Outcome} {result.Reason} {string.Join(",", result.Failed)}") != null
                   ? result : null!;

        private RepairResult Repair(CKAN.GameInstance inst)
            => new InPlaceRecovery(inst, f.Registry(inst), f.Manager.Cache!, f.Config, f.User, f.RepoData)
                   .Run();

        /// <summary>What opening the game does, and the player saying yes to what is offered</summary>
        private void OpenAgain(Opened open)
        {
            var check = InPlaceHealth.Check(open.Manager, open.Inst!, f.RepoData, f.User, true,
                                            InPlaceMirror.Default(), f.Repos);
            last = $"check: {check.Problem} {check.Problem?.Reason} {check.Question} "
                   + string.Join(" | ", check.Messages);
            // Put mods back, Update it, Finish and Try again are the only buttons
            if (!check.Unmodded
                && (check.Question != CheckQuestion.None
                    || check.Problem is { Code: ProblemCode.T23 }
                                     or { Code: ProblemCode.T24, Arg: null }))
            {
                Repair(open);
            }
        }

        /// <summary>
        /// The rule after every change on disk, and whenever the loader is on the mods are
        /// as before the operation or as after it
        /// </summary>
        private void Watch(string root, string what, string[]? states, Action action, bool wholeMods = false)
        {
            var broken = new List<string>();
            var previous = LoaderSwitch.Step;
            LoaderSwitch.Step = step =>
            {
                previous?.Invoke(step);
                try
                {
                    InPlaceFixture.AssertInvariant(root, null, $"{what}: {step}");
                    if (wholeMods && File.Exists(Path.Combine(InPlaceFixture.GameIn(root), "winhttp.dll"))
                        && HalfAMod(root) is string half
                        // Damage from outside was there before CWAN did anything
                        && !(states?.Contains(State(root)) ?? false))
                    {
                        broken.Add($"{what}: {step}: live with half a mod: {half}");
                    }
                    if (states != null && !wholeMods
                        && File.Exists(Path.Combine(InPlaceFixture.GameIn(root), "winhttp.dll"))
                        && State(root) is var now
                        && !states.Contains(now))
                    {
                        var live = now.Split('\n');
                        broken.Add($"{what}: {step}: live with something else: "
                                   + string.Join(" / ", states.Select(s => string.Join(", ",
                                         live.Except(s.Split('\n')).Select(l => "+" + l.Split(' ')[0] + " " + l.Split(' ').Last().Substring(0, 3))
                                             .Concat(s.Split('\n').Except(live).Select(l => "-" + l.Split(' ')[0]))))));
                    }
                }
                catch (Exception exc)
                {
                    broken.Add($"{what}: {step}: {exc.Message}");
                }
            };
            try
            {
                action();
            }
            finally
            {
                LoaderSwitch.Step = previous;
            }
            CollectionAssert.IsEmpty(broken.Take(3));
        }

        /// <summary>A copy of a crash copy, to be changed</summary>
        private string Copied(string root)
        {
            var copy = new TemporaryDirectory();
            toDispose.Add(copy);
            InPlaceFixture.Copy(root, copy.Directory.FullName);
            return copy.Directory.FullName;
        }

        private string Copied(CrashCopy crash, bool downloads = true)
        {
            var copy = new TemporaryDirectory();
            toDispose.Add(copy);
            crash.WriteTo(copy.Directory.FullName, downloads);
            return copy.Directory.FullName;
        }

        private void OpenCopy(CrashCopy copy, string step, string[]? states, bool offline)
        {
            // Hundreds of clients at once would run out of file watchers
            var mark = toDispose.Count;
            try
            {
                OpenedCopy(copy, step, states, offline);
            }
            finally
            {
                Release(mark);
            }
        }

        private void Release(int mark)
        {
            RegistryManager.DisposeAll();
            foreach (var disposable in Enumerable.Reverse(toDispose.Skip(mark).ToArray()))
            {
                disposable.Dispose();
            }
            toDispose.RemoveRange(mark, toDispose.Count - mark);
        }

        private void OpenedCopy(CrashCopy copy, string step, string[]? states, bool offline)
        {
            // An offline client has an empty cache of its own
            var root = Copied(copy, !offline);
            InPlaceFixture.AssertInvariant(root, null, step);
            var open = Open(root, offline);
            var how  = offline ? $"{step} (offline)" : step;
            Assert.IsNotNull(open.Inst, how);
            using (offline ? f.Catalog.Offline() : null)
            {
                // Offline a mod may be left out, but never half of one
                Watch(root, how, states, () => OpenAgain(open), offline);
            }
            if (!offline)
            {
                AssertEnd(root, how);
                return;
            }
            var inst  = open.Inst!;
            var state = LoaderSwitch.State(inst);
            InPlaceFixture.AssertInvariant(root, null, how);
            if (state is not (LoaderState.On or LoaderState.NoMods))
            {
                FileAssert.DoesNotExist(Path.Combine(inst.GameDir, "winhttp.dll"), how);
                Assert.IsNotEmpty(InPlaceHealth.Reason(inst, RegistryManager.Instance(inst, f.RepoData, f.Repos)
                                                                             .registry).Text, how);
                // Removing all mods needs nothing from the internet
                new InPlaceModding(open.Manager, f.RepoData, InPlaceMirror.Default(), f.Repos).Unmod(inst);
                FileAssert.DoesNotExist(Path.Combine(InPlaceFixture.GameIn(root), "winhttp.dll"), how);
            }
        }

        /// <summary>On with nothing left open, or without mods</summary>
        private void AssertEnd(string root, string what)
        {
            InPlaceFixture.AssertInvariant(root, null, what);
            var game = InPlaceFixture.GameIn(root);
            what = $"{what}: last repair {last}, journal {ChangeJournal.Read(game)?.LastProblem}";
            if (CopyMetadata.Read(game).State == FolderState.Unmodded)
            {
                return;
            }
            FileAssert.DoesNotExist(ChangeJournal.PathIn(game), what);
            Assert.IsFalse(CopyMetadata.Load(game)!.PendingToolkitInstall, what);
            var record = File.Exists(ProtectionRecord.PathIn(game));
            Assert.AreEqual(record, File.Exists(Path.Combine(game, "winhttp.dll")), what);
        }

        private void AssertOn()
        {
            FileAssert.Exists(f.InGame("winhttp.dll"));
            FileAssert.DoesNotExist(ChangeJournal.PathIn(f.Game));
            InPlaceFixture.AssertInvariant(f.Root, null, "end");
        }

        private void Damage(string what)
        {
            RegistryManager.DisposeAll();
            switch (what)
            {
                case "toolkit deleted":
                    File.Delete(f.InGame(Toolkit));
                    break;
                case "toolkit cut off":
                    File.WriteAllText(f.InGame(Toolkit), "MZ");
                    break;
                case "mod deleted":
                    File.Delete(f.InGame(TestDll));
                    break;
                case "CWAN deleted":
                    Directory.Delete(f.InGame("CWAN"), true);
                    break;
                case "registry lost for good":
                    File.WriteAllText(f.InGame("CWAN/registry.json"), "{ cut");
                    File.Delete(Path.Combine(f.Mirror.DirFor(f.Id), "registry.json"));
                    break;
                case "unreadable journal":
                    File.WriteAllText(ChangeJournal.PathIn(f.Game), "{ cut");
                    File.Delete(f.InGame(Toolkit));
                    break;
                default:
                    throw new ArgumentException(what);
            }
        }

        private static void XboxApp(string root, string what)
        {
            var game = InPlaceFixture.GameIn(root);
            void wipe(string rel)
            {
                var path = Path.Combine(game, rel);
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
                else if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            switch (what)
            {
                case "game files gone":
                    foreach (var file in new[] { "GameAssembly.dll", "UnityPlayer.dll", "Wobbly Life_Data",
                                                 "MicrosoftGame.config", "gamelaunchhelper.exe" })
                    {
                        wipe(file);
                    }
                    break;
                case "game updated":
                    var config = Path.Combine(game, "MicrosoftGame.config");
                    // Still four numbers, or the game counts as half there
                    File.WriteAllText(config, Regex.Replace(File.ReadAllText(config),
                                                            "Version=\"1\\.2[^\"]*\"",
                                                            "Version=\"1.2.9.0\""));
                    File.WriteAllText(Path.Combine(game, "GameAssembly.dll"), "a newer game, longer");
                    break;
                case "toolkit wiped":
                    wipe("BepInEx/plugins/ModdingToolkit");
                    break;
                case "BepInEx wiped":
                    wipe("BepInEx");
                    break;
                case "CWAN wiped":
                    wipe("CWAN");
                    break;
                case "everything added wiped":
                    foreach (var added in new[] { "BepInEx", "dotnet", "CWAN", "winhttp.dll",
                                                  "doorstop_config.ini", ".doorstop_version" })
                    {
                        wipe(added);
                    }
                    break;
            }
        }

        private void ClearCache()
        {
            f.Manager.Cache!.RemoveAll();
        }

        private GameInstanceManager Keep(GameInstanceManager manager)
        {
            toDispose.Add(manager);
            return manager;
        }

        #endregion

        private InPlaceFixture f = null!;
        private string? last;
        private readonly List<IDisposable> toDispose = new List<IDisposable>();
    }
}
