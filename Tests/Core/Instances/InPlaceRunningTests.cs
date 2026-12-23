using System;
using System.IO;

using NUnit.Framework;

using CKAN;
using CKAN.Games.WobblyLife;
using CKAN.Instances;
using CKAN.IO;

using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: noticing that the Xbox app's game runs, and refusing changes meanwhile.
    /// Here the client's own look at the process list is used, with a fake list.
    /// </summary>
    [TestFixture]
    public class InPlaceRunningTests
    {
        [SetUp]
        public void SetUp()
        {
            f = new InPlaceFixture();
            processes = new FakeProcesses();
            real = XboxLauncher.Processes;
            XboxLauncher.Processes = processes.List;
        }

        [TearDown]
        public void TearDown()
        {
            XboxLauncher.Processes = real;
            f.Dispose();
        }

        [TestCase(FakeProcesses.StorePath, false, true),
         // The junction's other end is as good as WindowsApps
         TestCase("game", false, true),
         // Another user's process: Windows doesn't say, so it counts
         TestCase(null, true, true),
         TestCase(null, false, true),
         // Steam's game
         TestCase(@"D:\SteamLibrary\steamapps\common\Wobbly Life\Wobbly Life.exe", false, false),
         TestCase(@"C:\Program Files\WindowsApps\Some.OtherGame_1_x64__abc\Wobbly Life.exe", false, false)]
        public void Running_ByTheProgramsPath(string? path, bool unreadable, bool running)
        {
            processes.Start(path == "game" ? f.InGame("Wobbly Life.exe") : path).Unreadable = unreadable;

            Assert.AreEqual(running, new WobblyLife().IsRunningFrom(f.Game));
        }

        /// <summary>L: other Xbox games have a launch helper too</summary>
        [Test]
        public void Running_LaunchHelpersIgnored()
        {
            processes.Start(name: "GameLaunchHelper");
            processes.Start(name: "gamelaunchhelper").Unreadable = true;

            Assert.IsFalse(new WobblyLife().IsRunningFrom(f.Game));
        }

        [Test]
        public void Running_UnreadableProcessThatHasEnded_DoesNotCount()
        {
            var proc = processes.Start(path: null);
            Assert.IsTrue(new WobblyLife().IsRunningFrom(f.Game));

            proc.Exit.Set();

            Assert.IsFalse(new WobblyLife().IsRunningFrom(f.Game));
        }

        [Test]
        public void Running_UnreadableAndUnwatchable_Counts()
        {
            var proc = processes.Start(path: null);
            proc.Unreadable = proc.Unwatchable = true;

            Assert.IsTrue(new WobblyLife().IsRunningFrom(f.Game));
        }

        /// <summary>A Steam game or copy is looked at as before</summary>
        [Test]
        public void Running_SteamFolder_NotAskedAboutTheXboxGame()
        {
            using (var dir = new TemporaryDirectory())
            {
                processes.Start(path: null).Unreadable = true;
                processes.Start();

                Assert.IsFalse(new WobblyLife().IsRunningFrom(dir.Directory.FullName));
            }
        }

        /// <summary>While the Xbox app updates the game, its own files may be missing</summary>
        [Test]
        public void Running_GameModdedInPlaceWithoutItsConfig_StillNoticed()
        {
            f.Enable();
            File.Delete(f.InGame("MicrosoftGame.config"));
            processes.Start();

            Assert.IsTrue(new WobblyLife().IsRunningFrom(f.Game));
        }

        [Test]
        public void StartedJustBeforeAChange_RefusedAndNothingTouched()
        {
            var inst = Modded();
            var before = f.GameFiles();
            processes.Start(path: null).Unreadable = true;

            var refused = Assert.Throws<InPlaceRefusedKraken>(
                () => f.Install(inst, (GamePassCatalog.LooseMod, "1.0")))!;

            Assert.AreEqual(ProblemCode.T7, refused.Problem.Code);
            CollectionAssert.AreEqual(before, f.GameFiles());
        }

        [Test]
        public void StartedWhileTheChangeSwitchesOff_SwitchedBackOnAndRefused()
        {
            var inst = Modded();
            var looks = 0;
            XboxLauncher.Processes = name =>
            {
                // The first look finds nothing, the next one the game
                if (++looks == 2)
                {
                    processes.Start();
                }
                return processes.List(name);
            };

            var refused = Assert.Throws<InPlaceRefusedKraken>(
                () => f.Install(inst, (GamePassCatalog.LooseMod, "1.0")))!;

            Assert.AreEqual(ProblemCode.T7, refused.Problem.Code);
            Assert.AreEqual(2, looks);
            Assert.IsTrue(File.Exists(f.InGame("winhttp.dll")));
            Assert.IsNull(ChangeJournal.Read(f.Game));
            InPlaceFixture.AssertInvariant(f.Root, null, "refused");
        }

        /// <summary>
        /// A game started from the Xbox app during a change finds no loader, so it is the
        /// normal game; the change ends as always and the next one is refused
        /// </summary>
        [Test]
        public void StartedDuringAChange_NormalGameAndTheRuleHolds()
        {
            var inst = Modded();
            var loaderAtStart = true;
            var copies = f.Crashes(() =>
            {
                var step = LoaderSwitch.Step!;
                LoaderSwitch.Step = name =>
                {
                    // The first of the mod's files is there, so the change is well under way
                    if (processes.List(XboxLauncher.ProcessName).Count == 0
                        && Directory.Exists(f.InGame("BepInEx/plugins/LooseMod")))
                    {
                        processes.Start();
                        loaderAtStart = File.Exists(f.InGame("winhttp.dll"));
                    }
                    step(name);
                };
                f.Install(inst, (GamePassCatalog.LooseMod, "1.0"));
            });

            Assert.IsFalse(loaderAtStart, "the game must not find a loader mid-change");
            foreach (var (step, root) in copies)
            {
                InPlaceFixture.AssertInvariant(root.Directory.FullName, null, step);
            }
            Assert.IsTrue(File.Exists(f.InGame("winhttp.dll")));
            var refused = Assert.Throws<InPlaceRefusedKraken>(
                () => f.Upgrade(inst, GamePassCatalog.Toolkit, "0.4.11"))!;
            Assert.AreEqual(ProblemCode.T7, refused.Problem.Code);
        }

        [Test]
        public void GameRunning_UnmodRefused()
        {
            var inst = Modded();
            var before = f.GameFiles();
            processes.Start();

            var refused = Assert.Throws<InPlaceRefusedKraken>(() => f.Modding.Unmod(inst))!;

            Assert.AreEqual(ProblemCode.T7, refused.Problem.Code);
            CollectionAssert.AreEqual(before, f.GameFiles());
        }

        /// <summary>The fixture's game, with the client looking at the fake process list</summary>
        private GameInstance Modded()
        {
            var inst = f.Modded();
            LoaderGuard.RunningCheck = null;
            return inst;
        }

        private InPlaceFixture f = null!;
        private FakeProcesses  processes = null!;
        private Func<string, System.Collections.Generic.IReadOnlyList<IGameProcess>> real = null!;
    }
}
