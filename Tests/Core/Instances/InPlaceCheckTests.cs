using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Newtonsoft.Json.Linq;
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
    /// CWAN fork: the look at a game modded in place when it is opened or started. After
    /// each one the rule holds, and whenever the mods are off the player is told.
    /// </summary>
    [TestFixture]
    public class InPlaceCheckTests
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

        [Test]
        public void Healthy_NothingSaidNothingChanged()
        {
            f.Modded();
            var (manager, inst) = Open();
            var before = f.GameFiles();

            var result = Check(manager, inst);

            Assert.IsEmpty(result.Messages);
            Assert.IsNull(result.Problem);
            Assert.AreEqual(CheckQuestion.None, result.Question);
            Assert.IsTrue(result.CanPlay);
            CollectionAssert.AreEqual(before, f.GameFiles());
        }

        /// <summary>H1</summary>
        [TestCase("BepInEx/core/BepInEx.Unity.IL2CPP.dll"),
         TestCase("BepInEx"),
         TestCase("everything")]
        public void LoaderGone_OffAndAskedToPutBack(string what)
        {
            f.Modded();
            var id = f.Id;
            RegistryManager.DisposeAll();
            if (what == "everything")
            {
                Directory.Delete(f.InGame("BepInEx"), true);
                Directory.Delete(f.InGame("dotnet"), true);
                File.Delete(f.InGame("doorstop_config.ini"));
            }
            else if (what == "BepInEx")
            {
                Directory.Delete(f.InGame(what), true);
            }
            else
            {
                File.Delete(f.InGame(what));
            }
            var (manager, inst) = Open();

            var result = Check(manager, inst);

            AssertOffAndSaid(result);
            Assert.AreEqual(CheckQuestion.PutModsBack, result.Question);
            StringAssert.Contains("Until the files are back", result.QuestionText);
            Assert.AreEqual(RepairOutcome.Done, Repair(manager, inst).Outcome);
            AssertOn();
            Assert.AreEqual(id, f.Id);
        }

        /// <summary>H1: only CWAN/ is gone, which the mirror can restore</summary>
        [TestCase(false), TestCase(true)]
        public void CwanFolderGone_RestoredAndOnWithoutADownload(bool whileOpen)
        {
            f.Modded();
            var mods = Mods();
            RegistryManager.DisposeAll();
            if (!whileOpen)
            {
                Directory.Delete(f.InGame("CWAN"), true);
            }
            var (manager, inst) = Open();
            if (whileOpen)
            {
                Directory.Delete(f.InGame("CWAN"), true);
            }

            using (f.Catalog.Offline())
            {
                var result = Check(manager, inst);

                Assert.AreEqual(CheckQuestion.None, result.Question);
                Assert.IsNull(result.Problem);
            }
            AssertOn();
            CollectionAssert.AreEqual(mods, Mods());
        }

        /// <summary>Opening a lost registry writes an empty one, so restoring comes first</summary>
        [TestCase(false, false), TestCase(false, true),
         TestCase(true,  false), TestCase(true,  true)]
        public void RegistryLostWhileOpen_RestoredNotReplaced(bool damaged, bool registryOpen)
        {
            f.Modded();
            var mods = Mods();
            RegistryManager.DisposeAll();
            var (manager, inst) = Open();
            if (registryOpen)
            {
                RegistryManager.Instance(inst, f.RepoData, f.Repos);
            }
            if (damaged)
            {
                File.WriteAllText(f.InGame("CWAN/registry.json"), "{ cut");
            }
            else
            {
                File.Delete(f.InGame("CWAN/registry.json"));
            }

            var result = Check(manager, inst);

            Assert.IsNull(result.Problem);
            AssertOn();
            CollectionAssert.AreEqual(mods, Mods());
        }

        [Test]
        public void RegistryCantBeRestored_NotReplacedByAnEmptyOne()
        {
            f.Modded();
            RegistryManager.DisposeAll();
            var (manager, inst) = Open();
            File.Delete(f.InGame("CWAN/registry.json"));
            // A folder in its way: the mirror's copy can't be written
            Directory.CreateDirectory(f.InGame("CWAN/registry.json"));

            var result = Check(manager, inst);

            Assert.AreEqual(ProblemCode.T12, result.Problem?.Code);
            AssertOffAndSaid(result);
            Assert.IsTrue(Directory.Exists(f.InGame("CWAN/registry.json")));
        }

        /// <summary>H2: the Xbox app updated the game and took mod files with it</summary>
        [Test]
        public void GameUpdatedAndFilesMissing_SaysBothAndPutsTheSameVersionsBack()
        {
            var inst0 = f.Modded();
            var mods  = Mods();
            UpdateTheGame();
            File.Delete(f.InGame(Toolkit));
            File.Delete(f.InGame(TestDll));
            var (manager, inst) = Open();

            var result = Check(manager, inst);

            Assert.AreEqual(CheckQuestion.PutModsBack, result.Question);
            Assert.IsTrue(result.Messages.Any(m => m.Contains("updated to 1.3")), string.Join("|", result.Messages));
            AssertOffAndSaid(result);
            Repair(manager, inst);
            AssertOn();
            CollectionAssert.AreEqual(mods, Mods());
        }

        /// <summary>H11: a toolkit that came along with something else stays</summary>
        [TestCase(false), TestCase(true)]
        public void GameUpdatedWithAnAutoInstalledToolkit_ItStays(bool filesMissing)
        {
            var enabled = f.Enable();
            f.Install(enabled, (GamePassCatalog.Loader,  "6.0.0-be.2"),
                               (GamePassCatalog.Toolkit, "0.4.10"));
            RegistryManager.DisposeAll();
            var path     = f.InGame("CWAN/registry.json");
            var registry = JObject.Parse(File.ReadAllText(path));
            registry["installed_modules"]![GamePassCatalog.Toolkit]!["auto_installed"] = true;
            File.WriteAllText(path, registry.ToString());
            var mods = Mods();
            UpdateTheGame();
            if (filesMissing)
            {
                File.Delete(f.InGame(Toolkit));
            }
            var (manager, inst) = Open();

            var result = Check(manager, inst);

            if (filesMissing)
            {
                Assert.AreEqual(CheckQuestion.PutModsBack, result.Question);
                Repair(manager, inst);
            }
            CollectionAssert.AreEqual(mods, Mods());
            AssertOn();
        }

        [TestCase(false), TestCase(true)]
        public void GameUpdated_NotedOnceAndNotWhileItRuns(bool running)
        {
            f.Modded();
            var (manager, inst) = Open();
            var before = CopyMetadata.Load(f.Game)!.GameFingerprint;
            UpdateTheGame();
            f.Running = running;

            var result = Check(manager, inst);

            if (running)
            {
                Assert.IsEmpty(result.Messages);
                Assert.AreEqual(before, CopyMetadata.Load(f.Game)!.GameFingerprint);
                return;
            }
            Assert.AreEqual(1, result.Messages.Count);
            Assert.AreNotEqual(before, CopyMetadata.Load(f.Game)!.GameFingerprint);
            StringAssert.StartsWith("1.3", CopyMetadata.Load(f.Game)!.Version);
            Assert.IsTrue(inst.VersionCriteria().Versions.All(v => v.ToString()!.StartsWith("1.3")),
                          inst.VersionCriteria().ToString());
            Assert.IsEmpty(Check(manager, inst).Messages);
            AssertOn();
        }

        /// <summary>R8: a CWAN update raised the toolkit's minimum</summary>
        [Test]
        public void ToolkitTooOld_OfferedAnUpdateAndPlaySaysWhy()
        {
            f.Modded();
            XboxConstants.ToolkitMinOverride = new ModuleVersion("0.4.11");
            KeepTheCatalogsAddress();
            var (manager, inst) = Open();

            var result = Check(manager, inst);

            Assert.AreEqual(CheckQuestion.UpdateToolkit, result.Question);
            AssertOffAndSaid(result);
            // Not now, then Play
            var play = BeforePlay(manager, inst);
            Assert.IsFalse(play.CanPlay);
            Assert.AreEqual(ProblemCode.T23, play.Problem?.Code);
            Assert.AreEqual(ProblemCode.R10, play.Problem?.Reason?.Code);
            var repair = Repair(manager, inst);
            Assert.AreEqual(RepairOutcome.Done, repair.Outcome, repair.Text);
            AssertOn();
            Assert.IsTrue(BeforePlay(manager, inst).CanPlay);
        }

        /// <summary>R12</summary>
        [TestCase(1, "are gone again", ProblemCode.R8),
         TestCase(48, "Some mod files are missing", ProblemCode.R9)]
        public void ToolkitDeleted_TextDependsOnWhenItWasWritten(int hoursAgo, string text, ProblemCode reason)
        {
            f.Modded();
            RegistryManager.DisposeAll();
            Age(TimeSpan.FromHours(hoursAgo));
            File.Delete(f.InGame(Toolkit));
            var (manager, inst) = Open();

            var result = Check(manager, inst);

            StringAssert.Contains(text, result.QuestionText);
            Assert.AreEqual(reason, BeforePlay(manager, inst).Problem?.Reason?.Code);
        }

        [Test]
        public void AnotherModsFileGone_AskedWhileTheModsStayOn()
        {
            f.Modded();
            File.Delete(f.InGame(TestDll));
            var (manager, inst) = Open();

            var result = Check(manager, inst);

            Assert.AreEqual(CheckQuestion.PutModsBack, result.Question);
            StringAssert.DoesNotContain("Until the files are back", result.QuestionText);
            Assert.IsTrue(result.CanPlay);
            Assert.IsNull(result.Problem);
            var play = BeforePlay(manager, inst);
            Assert.IsTrue(play.CanPlay);
            Assert.AreEqual(CheckQuestion.PutModsBack, play.Question);
            Repair(manager, inst);
            FileAssert.Exists(f.InGame(TestDll));
        }

        /// <summary>A settings file the player deleted isn't damage</summary>
        [Test]
        public void ModSettingsDeleted_NotAsked()
        {
            f.Modded();
            foreach (var cfg in Directory.GetFiles(f.InGame("BepInEx/config"), "*", SearchOption.AllDirectories))
            {
                File.Delete(cfg);
            }
            var (manager, inst) = Open();

            var result = Check(manager, inst);

            Assert.AreEqual(CheckQuestion.None, result.Question);
            Assert.IsTrue(result.CanPlay);
        }

        /// <summary>R13</summary>
        [Test]
        public void InteropWithoutGameDll_HashDeleted()
        {
            f.Modded();
            InPlaceFixture.Write(f.InGame("BepInEx/interop/assembly-hash.txt"), "1234");
            var (manager, inst) = Open();

            Check(manager, inst);

            FileAssert.DoesNotExist(f.InGame("BepInEx/interop/assembly-hash.txt"));
            AssertOn();
        }

        [Test]
        public void InterruptedChange_PutRightWithoutAQuestion()
        {
            f.Modded();
            new ChangeJournal() { Operation = ChangeOperation.Change }.Save(f.Game);
            LoaderSwitch.Off(f.Game, false);
            File.Delete(f.InGame(Toolkit));
            var (manager, inst) = Open();

            var result = Check(manager, inst);

            Assert.AreEqual(CheckQuestion.None, result.Question);
            Assert.AreEqual(1, result.Messages.Count);
            StringAssert.Contains("put everything right", result.Messages[0]);
            AssertOn();
        }

        /// <summary>A crash before Off, then opened while the game runs: the mods are on</summary>
        [TestCase(false), TestCase(true)]
        public void InterruptedWhileTheGameRunsWithMods_DoesntSayTheyAreOff(bool noCache)
        {
            f.Modded();
            new ChangeJournal() { Operation = ChangeOperation.Change }.Save(f.Game);
            var (manager, inst) = Open();
            if (noCache)
            {
                manager.Cache = null;
            }
            f.Running = true;

            var result = Check(manager, inst);

            Assert.AreEqual(ProblemCode.T7, result.Problem?.Code);
            Assert.IsEmpty(result.Messages);
            FileAssert.Exists(f.InGame("winhttp.dll"));
        }

        /// <summary>R2</summary>
        [Test]
        public void TwoFailedTries_NotStartedByItself()
        {
            f.Modded();
            new ChangeJournal() { Operation = ChangeOperation.Change, Attempts = 2 }.Save(f.Game);
            LoaderSwitch.Off(f.Game, false);
            File.Delete(f.InGame(Toolkit));
            var (manager, inst) = Open();

            var result = Check(manager, inst);

            Assert.AreEqual(ProblemCode.T23, result.Problem?.Code);
            AssertOffAndSaid(result);
            FileAssert.DoesNotExist(f.InGame(Toolkit));
        }

        [TestCase("damaged"), TestCase("interrupted")]
        public void NoDownloadCache_NoRepairAndSaidWhy(string what)
        {
            f.Modded();
            if (what == "interrupted")
            {
                new ChangeJournal() { Operation = ChangeOperation.Change }.Save(f.Game);
                LoaderSwitch.Off(f.Game, false);
            }
            File.Delete(f.InGame(Toolkit));
            var (manager, inst) = Open();
            manager.Cache = null;

            var result = Check(manager, inst);

            Assert.AreEqual(CheckQuestion.None, result.Question);
            Assert.AreEqual(ProblemCode.T23, result.Problem?.Code);
            StringAssert.Contains("download folder", result.Problem!.Text);
            AssertOffAndSaid(result);
        }

        /// <summary>A crash before the first Off needs no downloads</summary>
        [Test]
        public void NoDownloadCache_NothingBrokenIsPutRight()
        {
            f.Modded();
            new ChangeJournal() { Operation = ChangeOperation.Change }.Save(f.Game);
            var (manager, inst) = Open();
            manager.Cache = null;

            var result = Check(manager, inst);

            Assert.IsNull(result.Problem);
            AssertOn();
        }

        [Test]
        public void UnfinishedUnmod_FinishedWithoutAQuestion()
        {
            f.Modded();
            LoaderSwitch.Off(f.Game, false);
            new ChangeJournal() { Operation = ChangeOperation.Unmod }.Save(f.Game);
            var (manager, inst) = Open();
            f.User.Answer = false;

            var result = Check(manager, inst);

            Assert.IsTrue(result.Unmodded);
            Assert.IsFalse(result.CanPlay);
            Assert.AreEqual(FolderState.Unmodded, CopyMetadata.Read(f.Game).State);
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
            Assert.IsFalse(manager.Instances.Values.Any(i => i.GameDir == f.Game));
        }

        [Test]
        public void Check_InterruptedUnmodWithPacks_FinishedAndPacksStay()
        {
            f.Modded();
            var packs = InPlaceModdingTests.AddPacks(f);
            LoaderSwitch.Off(f.Game, false);
            new ChangeJournal() { Operation = ChangeOperation.Unmod }.Save(f.Game);
            var (manager, inst) = Open();

            var result = Check(manager, inst);

            Assert.IsTrue(result.Unmodded);
            foreach (var kvp in packs)
            {
                Assert.AreEqual(kvp.Value, File.ReadAllText(f.InGame(kvp.Key)), kvp.Key);
            }
            var folders = new[] { "CWAN/scripts", "CWAN/scripts-dev" }
                              .Select(d => Platform.FormatPath(Path.Combine(f.Game, d)));
            CollectionAssert.Contains(result.Messages,
                $"{CKAN.Properties.Resources.XboxUnmodDone} {string.Format(CKAN.Properties.Resources.XboxUnmodPacks, string.Join(", ", folders))}");
        }

        [Test]
        public void UnmodAskedByThePlayer_StillAsks()
        {
            var inst = f.Modded();
            f.User.Answer = false;

            Assert.Throws<CancelledActionKraken>(() => f.Modding.Unmod(inst));

            AssertOn();
        }

        [Test]
        public void CrashBeforeMarkDone_MarkedDone()
        {
            f.Modded();
            var meta = CopyMetadata.Load(f.Game)!;
            meta.PendingToolkitInstall = true;
            meta.Save(f.Game);
            var (manager, inst) = Open();

            Check(manager, inst);

            Assert.IsFalse(CopyMetadata.Load(f.Game)!.PendingToolkitInstall);
            AssertOn();
        }

        [Test]
        public void FirstInstallNotDone_SaysAlmostReady()
        {
            f.Enable();
            var (manager, inst) = Open();

            var result = Check(manager, inst);

            Assert.AreEqual(ProblemCode.T24, result.Problem?.Code);
            AssertOffAndSaid(result);
            var play = BeforePlay(manager, inst);
            Assert.AreEqual(ProblemCode.T23, play.Problem?.Code);
            Assert.AreEqual(ProblemCode.T24, play.Problem?.Reason?.Code);
        }

        [Test]
        public void SwitchedOffForDamageThatIsGone_OnAgainSilently()
        {
            f.Modded();
            LoaderSwitch.Off(f.Game, false);
            var (manager, inst) = Open();

            var result = Check(manager, inst);

            Assert.IsEmpty(result.Messages);
            Assert.IsNull(result.Problem);
            AssertOn();
        }

        /// <summary>Antivirus, while CWAN is open: the loader goes off before anything else</summary>
        [Test]
        public void DamagedWhileOpen_SwitchedOff()
        {
            f.Modded();
            var (manager, inst) = Open();
            File.Delete(f.InGame(Toolkit));

            var result = Check(manager, inst);

            AssertOffAndSaid(result);
            Assert.AreEqual(CheckQuestion.PutModsBack, result.Question);
        }

        /// <summary>Right size, wrong contents: only the hashes can tell</summary>
        [Test]
        public void ParkedWithWrongContents_NotSwitchedOn()
        {
            f.Modded();
            LoaderSwitch.Off(f.Game, false);
            var length = (int)new FileInfo(f.InGame(Toolkit)).Length;
            var bytes  = File.ReadAllBytes(f.InGame(Toolkit));
            bytes[length - 1] ^= 1;
            File.WriteAllBytes(f.InGame(Toolkit), bytes);
            var (manager, inst) = Open();

            var result = Check(manager, inst);

            AssertOffAndSaid(result);
        }

        [Test]
        public void NewFolder_NotedInTheRecord()
        {
            f.Modded();
            var (manager, inst) = Open();
            var record = ProtectionRecord.Read(f.Game)!;
            record.GameDir = "/elsewhere/Content";
            record.Save(f.Game);

            Check(manager, inst);

            Assert.AreEqual(inst.GameDir, ProtectionRecord.Read(f.Game)!.GameDir);
        }

        [Test]
        public void HandCopy_OffAndNothingElse()
        {
            f.Modded();
            RegistryManager.DisposeAll();
            var copy = Path.Combine(f.Root, "handcopy", "Content");
            InPlaceFixture.Copy(f.Game, copy);
            File.Delete(Path.Combine(copy, Toolkit));
            var (manager, _) = Open();
            var inst   = new CKAN.GameInstance(new WobblyLife(), copy, "copy");
            var id     = CopyMetadata.Load(copy)!.Id;

            var result = Check(manager, inst);

            Assert.AreEqual(ProblemCode.T28, result.Problem?.Code);
            Assert.IsFalse(result.CanPlay);
            FileAssert.DoesNotExist(Path.Combine(copy, "winhttp.dll"));
            FileAssert.DoesNotExist(Path.Combine(copy, Toolkit));
            Assert.AreEqual(id, CopyMetadata.Load(copy)!.Id);
        }

        [TestCase(true), TestCase(false)]
        public void WholeHandCopy_NotStartedAndNothingChanged(bool xboxConfig)
        {
            f.Modded();
            RegistryManager.DisposeAll();
            var copy = Path.Combine(f.Root, "handcopy", "Content");
            InPlaceFixture.Copy(f.Game, copy);
            var meta = CopyMetadata.Load(copy)!;
            meta.InPlace = false;
            meta.Save(copy);
            if (!xboxConfig)
            {
                File.Delete(Path.Combine(copy, "MicrosoftGame.config"));
            }
            var (manager, _) = Open();
            var inst = new CKAN.GameInstance(new WobblyLife(), copy, "copy");

            var result = Check(manager, inst);

            Assert.AreEqual(ProblemCode.T28, result.Problem?.Code);
            Assert.IsFalse(result.CanPlay);
            // Nothing switches a copy on again, so not for another store's IL2CPP build
            Assert.AreEqual(!xboxConfig, File.Exists(Path.Combine(copy, "winhttp.dll")));
        }

        [TestCase("MicrosoftGame.config", ProblemCode.T12),
         TestCase("GameAssembly.dll", ProblemCode.T2)]
        public void GameBeingUpdated_NothingChangedButTheSwitch(string gone, ProblemCode expected)
        {
            f.Modded();
            var (manager, inst) = Open();
            File.Delete(f.InGame(gone));
            File.Delete(f.InGame(Toolkit));
            var before = f.GameFiles();

            var result = Check(manager, inst);

            Assert.AreEqual(expected, result.Problem?.Code);
            AssertOffAndSaid(result);
            before.Remove("winhttp.dll");
            var after = f.GameFiles();
            after.Remove("CWAN/winhttp.dll.off");
            before.Remove("CWAN/winhttp.dll.off");
            CollectionAssert.AreEqual(before, after);
        }

        [Test]
        public void SteamGame_NotLookedAt()
        {
            var dir = Path.Combine(f.Root, "steam", "Wobbly Life");
            WobblyLifeDirs.Make(dir);
            InPlaceFixture.Write(Path.Combine(dir, "winhttp.dll"), "hand loader");
            f.Modded();
            var (manager, _) = Open();
            var inst   = new CKAN.GameInstance(new WobblyLife(), dir, "steam");
            var before = InPlaceFixture.Snapshot(dir);

            var result = Check(manager, inst);
            var play   = BeforePlay(manager, inst);

            Assert.IsTrue(result.CanPlay && play.CanPlay);
            Assert.IsNull(result.Problem);
            CollectionAssert.AreEqual(before, InPlaceFixture.Snapshot(dir));
        }

        /// <summary>A second Windows user's open gives them a mirror, which a wipe needs</summary>
        [Test]
        public void SecondUser_MirrorWrittenAtOpenAndRestoresAfterAWipe()
        {
            f.Modded();
            var mods = Mods();
            RegistryManager.DisposeAll();
            var second = new InPlaceMirror(Path.Combine(f.Root, "appdata2"), Path.Combine(f.Root, "shared"));
            InPlaceMirror.DefaultOverride = second;
            var config = new FakeConfiguration(new List<Tuple<string, string, string>>(), null,
                                               Path.Combine(f.Root, "downloads"));
            var manager = Keep(f.NewManager(f.Root, config));
            var inst    = manager.Instances.Values.Single();
            Assert.IsFalse(second.HasRegistry(f.Id));

            InPlaceHealth.Check(manager, inst, f.RepoData, f.User, true, second, f.Repos);
            Assert.IsTrue(second.HasRegistry(f.Id));
            RegistryManager.DisposeAll();
            Directory.Delete(f.InGame("CWAN"), true);
            var again = Keep(f.NewManager(f.Root, config));
            InPlaceHealth.Check(again, again.Instances.Values.Single(), f.RepoData, f.User, true, second, f.Repos);

            AssertOn();
            CollectionAssert.AreEqual(mods, Mods());
        }

        [Test]
        public void OldMirror_RefreshedByCheckButNotByPlay()
        {
            f.Modded();
            var (manager, inst) = Open();
            var path = Path.Combine(f.Mirror.DirFor(f.Id), "registry.json");
            File.WriteAllText(path, "{}");

            BeforePlay(manager, inst);
            Assert.AreEqual("{}", File.ReadAllText(path));
            Check(manager, inst);

            Assert.AreEqual(File.ReadAllText(f.InGame("CWAN/registry.json")), File.ReadAllText(path));
        }

        [Test]
        public void ModsOff_MirrorNotWritten()
        {
            f.Modded();
            var path = Path.Combine(f.Mirror.DirFor(f.Id), "registry.json");
            var good = File.ReadAllText(path);
            File.Delete(f.InGame(Toolkit));
            var (manager, inst) = Open();
            File.AppendAllText(f.InGame("CWAN/registry.json"), "\n");

            Check(manager, inst);

            Assert.AreEqual(good, File.ReadAllText(path));
        }

        /// <summary>T21 comes back with the result; Check prints nothing itself</summary>
        [TestCase(false), TestCase(true)]
        public void SavesAdoptedAtOpenAndAtPlay(bool play)
        {
            f.Modded();
            var (manager, inst) = Open();
            var old = Path.Combine(f.UserData, "CWAN", "GamePass", "Save");
            InPlaceFixture.AddWorld(old, "mine");

            var result = play ? BeforePlay(manager, inst) : Check(manager, inst);

            Assert.IsTrue(result.CanPlay);
            Assert.IsFalse(Directory.Exists(old));
            Assert.AreEqual(1, Directory.GetFiles(Path.Combine(f.UserData, "CWAN", f.Id.ToString("D")),
                                                  "SlotInfo.sav", SearchOption.AllDirectories).Length);
            InPlaceFixture.AddWorld(old, "more");
            var said = f.User.Messages.Count;
            var two = Check(manager, inst);
            Assert.IsTrue(two.Messages.Any(m => m.Contains("two sets")));
            Assert.AreEqual(said, f.User.Messages.Count);
            Assert.IsTrue(Directory.Exists(old));
        }

        [Test]
        public void Play_HealthyGameTakesNoLock()
        {
            f.Modded();
            var (manager, inst) = Open();
            HoldTheLock();

            var result = BeforePlay(manager, inst);

            Assert.IsTrue(result.CanPlay);
            Assert.IsNull(result.Problem);
        }

        [Test]
        public void Play_BrokenWhileAnotherCwanHasIt_Refused()
        {
            f.Modded();
            var (manager, inst) = Open();
            File.Delete(f.InGame(Toolkit));
            HoldTheLock();

            var result = BeforePlay(manager, inst);

            Assert.IsFalse(result.CanPlay);
            Assert.AreEqual(ProblemCode.T25, result.Problem?.Code);
        }

        [Test]
        public void BeforeLaunch_BrokenGameNotStarted()
        {
            f.Modded();
            var (_, inst) = Open();
            File.Delete(f.InGame(Toolkit));

            Assert.IsFalse(inst.PrepareLaunch(f.User));

            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
            Assert.IsNotEmpty(f.User.Errors);
        }

        /// <summary>
        /// The test catalog's address doesn't survive the registry: it's saved as a path,
        /// which reads back as a relative one on Linux
        /// </summary>
        private void KeepTheCatalogsAddress()
        {
            RegistryManager.DisposeAll();
            var path     = f.InGame("CWAN/registry.json");
            var registry = JObject.Parse(File.ReadAllText(path));
            foreach (var repo in ((JObject)registry["sorted_repositories"]!).Properties())
            {
                repo.Value["uri"] = f.Repos[0].uri.AbsoluteUri;
            }
            File.WriteAllText(path, registry.ToString());
        }

        private void HoldTheLock()
        {
            RegistryManager.DisposeAll();
            File.WriteAllText(f.InGame("CWAN/registry.locked"),
                              System.Diagnostics.Process.GetCurrentProcess().Id.ToString());
        }

        private void UpdateTheGame()
        {
            var config = f.InGame("MicrosoftGame.config");
            File.WriteAllText(config, WobblyLifeDirs.GameConfig("1.3.0.0"));
            File.WriteAllBytes(f.InGame("GameAssembly.dll"), new byte[9000]);
        }

        /// <summary>As if the mods had been installed that long ago</summary>
        private void Age(TimeSpan by)
        {
            var path     = f.InGame("CWAN/registry.json");
            var registry = JObject.Parse(File.ReadAllText(path));
            foreach (var mod in ((JObject)registry["installed_modules"]!).Properties())
            {
                mod.Value["install_time"] = DateTime.UtcNow - by;
            }
            File.WriteAllText(path, registry.ToString());
        }

        private string[] Mods()
            => ((JObject)JObject.Parse(File.ReadAllText(f.InGame("CWAN/registry.json")))["installed_modules"]!)
                   .Properties()
                   .Select(p => $"{p.Name} {p.Value["source_module"]?["version"]}")
                   .OrderBy(m => m, StringComparer.Ordinal)
                   .ToArray();

        /// <summary>The game as a new start of CWAN finds it</summary>
        private (GameInstanceManager manager, CKAN.GameInstance inst) Open()
        {
            RegistryManager.DisposeAll();
            var manager = Keep(f.NewManager(f.Root, f.Config));
            return (manager, manager.Instances.Values.First(i => i.GameDir == f.Game));
        }

        private T Keep<T>(T disposable) where T : IDisposable
        {
            toDispose.Add(disposable);
            return disposable;
        }

        private CheckResult Check(GameInstanceManager manager, CKAN.GameInstance inst)
        {
            var result = InPlaceHealth.Check(manager, inst, f.RepoData, f.User, true, f.Mirror, f.Repos);
            if (inst.GameDir == f.Game)
            {
                InPlaceFixture.AssertInvariant(f.Root, null, "after Check");
            }
            return result;
        }

        private CheckResult BeforePlay(GameInstanceManager manager, CKAN.GameInstance inst)
            => InPlaceHealth.BeforePlay(manager, inst, f.RepoData, f.User, f.Mirror, f.Repos);

        private RepairResult Repair(GameInstanceManager manager, CKAN.GameInstance inst)
            => new InPlaceRecovery(inst, RegistryManager.Instance(inst, f.RepoData, f.Repos),
                                   manager.Cache!, f.Config, f.User, f.RepoData, f.Mirror)
                   .Run();

        private void AssertOn()
        {
            FileAssert.Exists(f.InGame("winhttp.dll"));
            FileAssert.DoesNotExist(ChangeJournal.PathIn(f.Game));
            InPlaceFixture.AssertInvariant(f.Root, null, "end");
        }

        /// <summary>The rule of 4.6: while the mods are off, say so</summary>
        private void AssertOffAndSaid(CheckResult result)
        {
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
            Assert.IsFalse(result.CanPlay);
            Assert.IsTrue(result.Problem != null || result.Question != CheckQuestion.None);
        }

        private InPlaceFixture              f         = null!;
        private readonly List<IDisposable> toDispose = new List<IDisposable>();
    }
}
