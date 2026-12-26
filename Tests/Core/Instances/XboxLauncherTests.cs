using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

using Newtonsoft.Json.Linq;
using ICSharpCode.SharpZipLib.Zip;
using NUnit.Framework;

using CKAN;
using CKAN.Games.WobblyLife;
using CKAN.Instances;
using CKAN.IO;

using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: starting the Xbox app's game, with a fake process list and a fake
    /// Explorer. No process is started.
    /// </summary>
    [TestFixture]
    public class XboxLauncherTests
    {
        private const string Shell = @"shell:AppsFolder\10192RubberBandGames.WobblyLife_cy31b6rjjkmkj!Game";

        [SetUp]
        public void SetUp()
        {
            f = new InPlaceFixture();
            processes = new FakeProcesses();
            ran = new List<string>();
            startGame = () => { };
            realProcesses = XboxLauncher.Processes;
            realRun       = XboxLauncher.Run;
            realTimeout   = XboxLauncher.StartTimeout;
            realPoll      = XboxLauncher.PollInterval;
            XboxLauncher.Processes    = processes.List;
            XboxLauncher.Run          = (binary, args) =>
            {
                ran.Add($"{binary} {args}");
                startGame();
            };
            XboxLauncher.StartTimeout = TimeSpan.FromSeconds(20);
            XboxLauncher.PollInterval = TimeSpan.FromMilliseconds(5);
        }

        [TearDown]
        public void TearDown()
        {
            XboxLauncher.Processes    = realProcesses;
            XboxLauncher.Run          = realRun;
            XboxLauncher.StartTimeout = realTimeout;
            XboxLauncher.PollInterval = realPoll;
            f.Dispose();
        }

        [Test]
        public void CommandLines_InPlace_OnlyTheShellEntry()
        {
            var inst = f.Modded();

            var lines = inst.Game.DefaultCommandLines(f.Manager.SteamLibrary,
                                                      new DirectoryInfo(f.Game));

            CollectionAssert.AreEqual(new string[] { $"explorer.exe {Shell}" }, lines);
            Assert.AreEqual("Xbox", WobblyLife.EditionName(lines.Single()));
        }

        [Test]
        public void CommandLines_FamilyFromTheGamesOwnRecord()
        {
            f.Enable();
            var meta = CopyMetadata.Load(f.Game)!;
            meta.PackageFamily = "10192RubberBandGames.WobblyLife_other";
            meta.Save(f.Game);

            StringAssert.EndsWith(@"WobblyLife_other!Game",
                                  new WobblyLife().DefaultCommandLines(f.Manager.SteamLibrary,
                                                                       new DirectoryInfo(f.Game))
                                                  .Single());
        }

        [TestCase("steam://rungameid/1211020"),
         TestCase("Wobbly Life.exe"),
         TestCase("./Wobbly Life.exe"),
         TestCase("Wobbly Life.exe -screen-fullscreen 0"),
         TestCase("\"C:\\XboxGames\\Wobbly Life\\Content\\Wobbly Life.exe\""),
         TestCase("C:\\Steam\\steam.exe -applaunch 1211020"),
         TestCase("STEAM://rungameid/1211020"),
         TestCase("Wobbly Life_EOS.exe")]
        public void SavedCommandLine_InPlace_BecomesTheShellEntry(string saved)
        {
            f.Enable();

            Assert.AreEqual($"explorer.exe {Shell}", WobblyLife.LaunchCommand(f.Game, saved));
        }

        [TestCase("steam://rungameid/1211020"), TestCase("Wobbly Life.exe")]
        public void SavedCommandLine_SteamGameOrCopy_Kept(string saved)
        {
            using (var dir = new TemporaryDirectory())
            {
                Assert.AreEqual(saved, WobblyLife.LaunchCommand(dir.Directory.FullName, saved));
            }
        }

        [Test]
        public void SavedCommandLine_ThePlayersOwn_Kept()
        {
            f.Enable();

            Assert.AreEqual(@"C:\tools\my.cmd", WobblyLife.LaunchCommand(f.Game, @"C:\tools\my.cmd"));
        }

        [TestCase("explorer.exe " + Shell), TestCase("steam://rungameid/1211020")]
        public void Play_InPlace_AsksExplorerNeverSteam(string command)
        {
            var inst = f.Modded();
            MakeInterop();

            PlayAndQuit(inst, command);

            Assert.IsEmpty(f.User.Errors);
            CollectionAssert.AreEqual(new string[] { $"explorer.exe {Shell}" }, ran);
        }

        /// <summary>L: the new process is found, and followed until it quits</summary>
        [Test]
        public void Play_NewProcessFound_FingerprintNotedThenExit()
        {
            var inst = f.Modded();
            MakeInterop();
            var old = processes.Start(path: @"D:\Steam\Wobbly Life.exe");
            FakeProcesses.Proc? game = null;
            var exited = new ManualResetEventSlim();

            startGame = () => game = processes.Start();
            Assert.IsTrue(inst.PlayGame($"explorer.exe {Shell}", f.User, exited.Set));
            WaitFor(() => File.Exists(LastStart));
            Assert.IsFalse(exited.IsSet, "still running");
            game!.Exit.Set();
            Wait(inst);

            Assert.IsTrue(exited.IsSet);
            Assert.IsEmpty(f.User.Errors);
            Assert.AreEqual(InPlaceModding.Fingerprint(f.Game),
                            (string?)JObject.Parse(File.ReadAllText(LastStart))["lastStartedFingerprint"]);
            old.Exit.Set();
        }

        /// <summary>
        /// The game that ran before, and the launch helper, aren't the one asked for
        /// </summary>
        [Test]
        public void Play_OnlyOldAndHelperProcesses_DidNotStart()
        {
            var inst = f.Modded();
            processes.Start();
            var order = new List<string>();
            f.User.OnProgress = null;
            startGame = () =>
            {
                processes.Start(name: "GameLaunchHelper");
                processes.Start(path: @"D:\Steam\Wobbly Life.exe");
            };
            XboxLauncher.StartTimeout = TimeSpan.FromMilliseconds(50);

            Assert.IsTrue(inst.PlayGame($"explorer.exe {Shell}", f.User,
                                        () => order.Add($"exit, {f.User.Errors.Count} errors")));
            Wait(inst);

            CollectionAssert.AreEqual(new string[] { "exit, 0 errors" }, order);
            Assert.AreEqual("Wobbly Life didn't start. Try starting it from the Xbox app. If it asks you to sign in or update, do that first, then press Play here.",
                            f.User.Errors.Single());
            Assert.IsFalse(File.Exists(LastStart));
            FileAssert.DoesNotExist(Note);
        }

        [Test]
        public void Play_ProcessThatCantBeReadOrWatched_PolledUntilGone()
        {
            var inst = f.Modded();
            MakeInterop();
            FakeProcesses.Proc? game = null;
            var exited = new ManualResetEventSlim();
            startGame = () =>
            {
                game = processes.Start(path: null);
                game.Unreadable = game.Unwatchable = true;
            };

            inst.PlayGame($"explorer.exe {Shell}", f.User, exited.Set);
            WaitFor(() => File.Exists(LastStart));
            Assert.IsFalse(exited.Wait(TimeSpan.FromMilliseconds(50)), "still running");
            game!.Exit.Set();
            Wait(inst);

            Assert.IsTrue(exited.IsSet);
        }

        /// <summary>L: offline at the first start, BepInEx makes nothing</summary>
        [TestCase(false), TestCase(true)]
        public void Play_InteropStillEmptyAfterwards_SaysSo(bool folderThere)
        {
            var inst = f.Modded();
            if (folderThere)
            {
                Directory.CreateDirectory(f.InGame("BepInEx/interop"));
            }

            PlayAndQuit(inst);

            Assert.AreEqual("The game started without mods. The first start with mods needs the internet and can take a few minutes. Go online, press Play again, and wait until you see the game's menu.",
                            f.User.Errors.Single());
        }

        /// <summary>BepInEx had the file it needs, so the internet wasn't what was missing</summary>
        [Test]
        public void Play_InteropEmptyWithAGoodZip_DoesntBlameTheInternet()
        {
            var inst = f.Modded();
            var zip  = UnityLibsFile();
            using (var output = new ZipOutputStream(File.Create(zip)))
            {
                output.PutNextEntry(new ZipEntry("UnityEngine.dll"));
                output.WriteByte(1);
                output.CloseEntry();
            }
            // Left by an update of the game that failed halfway
            InPlaceFixture.Write(f.InGame("BepInEx/interop/assembly-hash.txt"), "1234");

            PlayAndQuit(inst);

            Assert.AreEqual("The game started without mods. The first start with mods can take a few minutes, and the game may have been closed too early. Press Play again, and wait until you see the game's menu. If this keeps happening, ask the person who looks after this computer.",
                            f.User.Errors.Single());
            FileAssert.Exists(zip);
        }

        /// <summary>T26 says to go online and press Play again, which only helps without this file</summary>
        [Test]
        public void Play_InteropEmptyWithABrokenZip_ZipRemoved()
        {
            var inst = f.Modded();
            var zip  = UnityLibsFile();
            File.WriteAllText(zip, "<html>");

            PlayAndQuit(inst);

            FileAssert.DoesNotExist(zip);
            StringAssert.Contains("Go online", f.User.Errors.Single());
        }

        private string UnityLibsFile()
        {
            File.WriteAllBytes(f.InGame("Wobbly Life_Data/globalgamemanagers"),
                               new byte[0x30].Concat(System.Text.Encoding.ASCII.GetBytes("2099.2.0f1"))
                                             .Concat(new byte[8]).ToArray());
            Directory.CreateDirectory(f.InGame("BepInEx/unity-libs"));
            return f.InGame("BepInEx/unity-libs/2099.2.0.zip");
        }

        /// <summary>Without mods it is the normal game, with nothing for BepInEx to make</summary>
        [Test]
        public void Play_NoMods_NothingSaidAboutInterop()
        {
            var inst = f.Enable();

            PlayAndQuit(inst);

            Assert.IsEmpty(f.User.Errors);
        }

        [Test]
        public void Play_ExplorerCantRun_SaidAndNothingFollowed()
        {
            var inst = f.Modded();
            startGame = () => throw new IOException("no explorer");

            Assert.IsFalse(inst.PlayGame($"explorer.exe {Shell}", f.User));

            Assert.IsNull(inst.Launching);
            FileAssert.DoesNotExist(Note);
            StringAssert.Contains("no explorer", f.User.Errors.Single());
        }

        /// <summary>
        /// Between Play and the game's process, no CWAN may change files: another one finds
        /// the note in the game's folder
        /// </summary>
        [Test]
        public void Play_UntilTheProcessIsThere_ChangesRefused()
        {
            var inst = f.Modded();
            MakeInterop();
            LoaderGuard.RunningCheck = null;
            Assert.IsTrue(inst.PlayGame($"explorer.exe {Shell}", f.User));
            var before = f.GameFiles();

            foreach (var change in new Action[]
                                   {
                                       () => f.Install(inst, (GamePassCatalog.LooseMod, "1.0")),
                                       () => f.Modding.Unmod(inst),
                                   })
            {
                var refused = Assert.Throws<InPlaceRefusedKraken>(() => change())!;
                Assert.AreEqual(ProblemCode.T37, refused.Problem.Code);
                StringAssert.StartsWith("Wobbly Life is starting.", refused.Message);
                CollectionAssert.AreEqual(before, f.GameFiles());
            }

            var game = processes.Start();
            WaitFor(() => !File.Exists(Note) && File.Exists(LastStart));
            Assert.AreEqual(ProblemCode.T7, LoaderGuard.InUse(inst.Game, f.Game)?.Code);
            game.Exit.Set();
            Wait(inst);
            Assert.IsNull(LoaderGuard.InUse(inst.Game, f.Game));
        }

        /// <summary>The start is asked for after the change's first look at the game</summary>
        [Test]
        public void Play_AskedWhileAChangeSwitchesOff_SwitchedBackOnAndRefused()
        {
            var inst = f.Modded();
            LoaderGuard.RunningCheck = null;
            var looks = 0;
            XboxLauncher.Processes = name =>
            {
                if (++looks == 2)
                {
                    InPlaceHealth.NoteStarting(f.Game);
                }
                return processes.List(name);
            };

            var refused = Assert.Throws<InPlaceRefusedKraken>(
                () => f.Install(inst, (GamePassCatalog.LooseMod, "1.0")))!;

            Assert.AreEqual(ProblemCode.T37, refused.Problem.Code);
            FileAssert.Exists(f.InGame("winhttp.dll"));
            Assert.IsNull(ChangeJournal.Read(f.Game));
            InPlaceFixture.AssertInvariant(f.Root, null, "refused");
        }

        /// <summary>CWAN was closed or killed while it waited for the game</summary>
        [Test]
        public void StartNote_LeftBehind_StopsCountingByItself()
        {
            var inst = f.Modded();
            LoaderGuard.RunningCheck = null;
            InPlaceHealth.NoteStarting(f.Game);
            Assert.IsTrue(InPlaceHealth.Starting(f.Game));

            File.SetLastWriteTimeUtc(Note, DateTime.UtcNow - XboxLauncher.StartTimeout);
            Assert.IsFalse(InPlaceHealth.Starting(f.Game));
            // The clock was set back
            File.SetLastWriteTimeUtc(Note, DateTime.UtcNow + TimeSpan.FromHours(1));
            Assert.IsFalse(InPlaceHealth.Starting(f.Game));

            f.Install(inst, (GamePassCatalog.LooseMod, "1.0"));
            FileAssert.Exists(f.InGame("winhttp.dll"));
            f.Modding.Unmod(inst);
            FileAssert.DoesNotExist(Note);
        }

        [Test]
        public void StartNote_OfALaterStart_Left()
        {
            f.Modded();
            var first = InPlaceHealth.NoteStarting(f.Game);
            var later = InPlaceHealth.NoteStarting(f.Game);

            InPlaceHealth.StartingOver(f.Game, first);
            Assert.IsTrue(InPlaceHealth.Starting(f.Game));
            InPlaceHealth.StartingOver(f.Game, later);
            Assert.IsFalse(InPlaceHealth.Starting(f.Game));
        }

        /// <summary>Another CWAN began a change after the last look before the start</summary>
        [Test]
        public void Play_ChangeUnderWay_NotStarted()
        {
            var inst = f.Modded();
            new ChangeJournal() { Operation = ChangeOperation.Change }.Save(f.Game);

            Assert.IsFalse(inst.PlayGame($"explorer.exe {Shell}", f.User));

            Assert.IsEmpty(ran);
            Assert.AreEqual(new Problem(ProblemCode.T25).Text, f.User.Errors.Single());
            FileAssert.DoesNotExist(Note);
        }

        [Test]
        public void Running_ListCantBeRead_CountsAsRunning()
        {
            f.Modded();
            XboxLauncher.Processes = name => throw new InvalidOperationException("no list");

            Assert.IsTrue(XboxLauncher.IsRunning(f.Game));
        }

        /// <summary>The game appears, is found and quits</summary>
        private void PlayAndQuit(GameInstance inst, string command = "explorer.exe " + Shell)
        {
            FakeProcesses.Proc? game = null;
            startGame = () => game = processes.Start();
            Assert.IsTrue(inst.PlayGame(command, f.User));
            WaitFor(() => File.Exists(LastStart));
            game!.Exit.Set();
            Wait(inst);
        }

        /// <summary>A window may be gone by the time the game quits</summary>
        [Test]
        public void Play_OnExitThrows_StillSaid()
        {
            var inst = f.Modded();
            XboxLauncher.StartTimeout = TimeSpan.Zero;

            inst.PlayGame($"explorer.exe {Shell}", f.User,
                          () => throw new InvalidOperationException("the window is gone"));
            Wait(inst);

            StringAssert.StartsWith("Wobbly Life didn't start.", f.User.Errors.Single());
        }

        private string Note => f.InGame("CWAN/starting");

        private string LastStart => f.InGame("CWAN/last-start.json");

        private void MakeInterop()
            => InPlaceFixture.Write(f.InGame("BepInEx/interop/Game.dll"), "interop");

        private static void Wait(GameInstance inst)
            => Assert.IsTrue(inst.Launching!.Wait(TimeSpan.FromSeconds(30)), "the launch ends");

        private static void WaitFor(Func<bool> condition)
            => Assert.IsTrue(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(30)));

        private InPlaceFixture f = null!;
        private FakeProcesses  processes = null!;
        private List<string>   ran = null!;
        private Action         startGame = null!;
        private Func<string, IReadOnlyList<IGameProcess>> realProcesses = null!;
        private Action<string, string> realRun = null!;
        private TimeSpan realTimeout, realPoll;
    }
}
