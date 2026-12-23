using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

using Newtonsoft.Json.Linq;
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

            Assert.AreEqual("The game started without mods, because the first start with mods needs the internet. Go online, then press Play again.",
                            f.User.Errors.Single());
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
            StringAssert.Contains("no explorer", f.User.Errors.Single());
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
