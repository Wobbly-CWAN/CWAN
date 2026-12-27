using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

using NUnit.Framework;

using CKAN;
using Play = CKAN.CmdLine.Play;
using CKAN.Games;
using CKAN.Instances;
using CKAN.IO;

using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: what is looked at right before the Xbox app's game is started. Nothing
    /// here starts a process.
    /// </summary>
    [TestFixture]
    public class InPlaceLaunchTests
    {
        [SetUp]
        public void SetUp()
        {
            f = new InPlaceFixture();
            told.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            f.Dispose();
        }

        /// <summary>No Steam here, so going on to Steam's part would refuse</summary>
        [Test]
        public void PrepareLaunch_InPlace_NeverGoesOnToSteam()
        {
            var inst = f.Modded();
            UseFixtureCheck();
            f.User.Messages.Clear();

            Assert.IsTrue(inst.PrepareLaunch(f.User));

            Assert.IsEmpty(f.User.Errors);
            Assert.IsEmpty(f.User.Messages);
        }

        [Test]
        public void PrepareLaunch_NoModsWithoutLoader_TheNormalGame()
        {
            var inst = f.Enable();
            UseFixtureCheck();
            Assert.AreEqual(LoaderState.NotFinished, LoaderSwitch.State(inst));
            f.Install(inst, (GamePassCatalog.Loader,  "6.0.0-be.2"),
                            (GamePassCatalog.Toolkit, "0.4.10"));
            CopyToolkit.MarkDone(inst);
            Uninstall(inst, GamePassCatalog.Toolkit, GamePassCatalog.Loader);
            Assert.AreEqual(LoaderState.NoMods, LoaderSwitch.State(inst));

            Assert.IsTrue(inst.PrepareLaunch(f.User), string.Join(" ", f.User.Errors));

            Assert.IsNull(Play.ProblemWith(inst, (ICopyBasedGame)inst.Game));
        }

        [Test]
        public void MayLaunch_FirstInstallPending_RefusedWithModsOff()
        {
            var inst = f.Enable();

            Assert.IsFalse(MayLaunch(inst));

            StringAssert.StartsWith("Your mods are off right now.", f.User.Errors.Single());
        }

        /// <summary>L: loader off, refused with T23</summary>
        [Test]
        public void MayLaunch_ToolkitGone_RefusedAndSwitchedOff()
        {
            var inst = f.Modded();
            File.Delete(f.InGame("BepInEx/plugins/ModdingToolkit/ModdingToolkit.dll"));

            Assert.IsFalse(MayLaunch(inst));

            StringAssert.StartsWith("Your mods are off right now.", f.User.Errors.Single());
            Assert.IsFalse(File.Exists(f.InGame("winhttp.dll")));
        }

        [Test]
        public void MayLaunch_GameRunning_Refused()
        {
            var inst = f.Modded();
            f.Running = true;

            Assert.IsFalse(MayLaunch(inst));

            StringAssert.StartsWith("Wobbly Life is running.", f.User.Errors.Single());
        }

        [Test]
        public void MayLaunch_NotInstalledForThisUser_Refused()
        {
            var inst = f.Modded();
            var manager = f.NewManager(f.Root, f.Config);
            using (manager)
            {
                ((FakeXboxSystem)manager.XboxSystem!).FullName = null;
                manager.ForgetXboxInstalls();

                Assert.IsFalse(InPlaceHealth.MayLaunch(manager, inst, f.RepoData, f.User, f.Mirror));
            }

            StringAssert.StartsWith("Wobbly Life was installed by someone else",
                                    f.User.Errors.Single());
        }

        [Test]
        public void SlowStart_UntilStartedOnceWithThisGameVersion()
        {
            var inst = f.Modded();
            StringAssert.StartsWith("The first start with mods", InPlaceHealth.SlowStartNotice(inst)!);

            InPlaceFixture.Write(f.InGame("BepInEx/interop/Game.dll"), "interop");
            Assert.IsNotNull(InPlaceHealth.SlowStartNotice(inst), "never started");

            InPlaceHealth.NoteStart(f.Game);
            Assert.IsNull(InPlaceHealth.SlowStartNotice(inst));

            // The Xbox app updated the game
            var meta = CopyMetadata.Load(f.Game)!;
            meta.GameFingerprint = "1.3.0.0|1|2";
            meta.Save(f.Game);
            Assert.IsNotNull(InPlaceHealth.SlowStartNotice(inst));

            InPlaceHealth.NoteStart(f.Game);
            meta.GameFingerprint = InPlaceModding.Fingerprint(f.Game);
            meta.Save(f.Game);
            File.Delete(f.InGame("BepInEx/interop/Game.dll"));
            Assert.IsNotNull(InPlaceHealth.SlowStartNotice(inst), "interop gone");
        }

        [Test]
        public void SlowStart_NoMods_Nothing()
        {
            var inst = f.Enable();

            Assert.IsNull(InPlaceHealth.SlowStartNotice(inst));
        }

        /// <summary>Unmod leaves only instance.json</summary>
        [Test]
        public void Unmod_RemovesTheNoteOfTheLastStart()
        {
            var inst = f.Modded();
            InPlaceHealth.NoteStart(f.Game);
            Assert.IsTrue(File.Exists(f.InGame("CWAN/last-start.json")));

            f.Modding.Unmod(inst);

            Assert.IsFalse(File.Exists(f.InGame("CWAN/last-start.json")));
        }

        [Test]
        public void PlayInWindow_Healthy_NothingSaidAndTheListStays()
        {
            var inst = f.Modded();
            f.User.Messages.Clear();

            Assert.IsFalse(InPlaceHealth.MayRewrite(inst));
            Assert.IsTrue(PlayInWindow(inst).CanPlay);

            Assert.IsEmpty(told);
            Assert.IsEmpty(f.User.Errors);
        }

        /// <summary>The window reads its list again after this, once</summary>
        [Test]
        public void PlayInWindow_InterruptedChange_RepairedAndSaid()
        {
            var inst = f.Modded();
            new ChangeJournal() { Operation = ChangeOperation.Change, HandAdded = new List<string>() }
                .Save(f.Game);
            LoaderSwitch.Off(f.Game, false);
            File.Delete(f.InGame("BepInEx/plugins/TestMod/TestMod.dll"));
            Assert.IsTrue(InPlaceHealth.MayRewrite(inst));

            var check = PlayInWindow(inst);

            Assert.IsTrue(check.CanPlay, string.Join(" ", f.User.Errors));
            Assert.IsTrue(File.Exists(f.InGame("BepInEx/plugins/TestMod/TestMod.dll")));
            StringAssert.StartsWith("CWAN was closed while it was changing your mods.", told.Single());
            Assert.IsFalse(InPlaceHealth.MayRewrite(inst), "or the window would go round again");
        }

        [Test]
        public void PlayInWindow_ToolkitGone_SaidWhyAndModsOff()
        {
            var inst = f.Modded();
            File.Delete(f.InGame("BepInEx/plugins/ModdingToolkit/ModdingToolkit.dll"));
            f.User.Answer = false;

            Assert.IsFalse(PlayInWindow(inst).CanPlay);

            // One dialog: why, and how to play anyway
            StringAssert.StartsWith("Your mods are off right now.", f.User.Questions.Single());
            StringAssert.EndsWith("To play without mods now, start the game from the Xbox app.",
                                  f.User.Questions.Single());
            Assert.IsEmpty(f.User.Errors);
            Assert.IsFalse(File.Exists(f.InGame("winhttp.dll")));
        }

        [Test]
        public void PlayInWindow_ToolkitGoneAndYes_RepairedAndGoesOn()
        {
            var inst = f.Modded();
            File.Delete(f.InGame("BepInEx/plugins/ModdingToolkit/ModdingToolkit.dll"));

            var check = PlayInWindow(inst);

            Assert.IsTrue(check.CanPlay, string.Join(" ", f.User.Errors));
            Assert.IsTrue(check.Repaired, "the window reads its list again");
            Assert.AreEqual("Done. Your mods work again.", told.Single());
            Assert.IsEmpty(f.User.Errors);
            InPlaceFixture.AssertInvariant(f.Root, null, "repaired");
        }

        /// <summary>The mods are on, so not now means play without that one</summary>
        [Test]
        public void PlayInWindow_OtherModsFilesGone_AskedOnceThenStarts()
        {
            var inst = f.Modded();
            File.Delete(f.InGame("BepInEx/plugins/TestMod/TestMod.dll"));
            f.User.Answer = false;

            var check = PlayInWindow(inst);

            Assert.IsTrue(check.CanPlay);
            Assert.IsFalse(check.Repaired);
            Assert.AreEqual(1, f.User.Questions.Count);
            Assert.IsTrue(PlayInWindow(inst).CanPlay);
            Assert.AreEqual(1, f.User.Questions.Count, "the same files, so not again");

            f.User.Answer = true;
            File.Delete(f.InGame("BepInEx/plugins/ModdingToolkit/ModdingToolkit.dll"));
            Assert.IsTrue(PlayInWindow(inst).CanPlay);
            Assert.AreEqual(2, f.User.Questions.Count);
            FileAssert.Exists(f.InGame("BepInEx/plugins/TestMod/TestMod.dll"));

            // Healthy, and then the same files go again
            PlayInWindow(inst);
            File.Delete(f.InGame("BepInEx/plugins/TestMod/TestMod.dll"));
            PlayInWindow(inst);
            Assert.AreEqual(3, f.User.Questions.Count);
        }

        /// <summary>A repair can't work now and the start neither, so no question</summary>
        [Test]
        public void PlayInWindow_Running_SaidBeforeAnyQuestion()
        {
            var inst = f.Modded();
            File.Delete(f.InGame("BepInEx/plugins/TestMod/TestMod.dll"));
            f.Running = true;

            Assert.IsFalse(PlayInWindow(inst).CanPlay);

            Assert.IsEmpty(f.User.Questions);
            StringAssert.StartsWith("Wobbly Life is running.", f.User.Errors.Single());
        }

        [Test]
        public void PlayInWindow_Cancelled_DoesNotGoOn()
        {
            var inst = f.Modded();

            var check = InPlaceHealth.PlayInWindow(f.Manager, inst, f.RepoData, f.User,
                                                   new RecordingAsker(f.User, (message, kept) => told.Add(message)),
                                                   f.Mirror, f.Repos,
                                                   cancelToken: new CancellationToken(true));

            Assert.IsFalse(check.CanPlay);
            Assert.IsEmpty(f.User.Errors);
        }

        /// <summary>From here a start would be a plain game's, through Steam</summary>
        [Test]
        public void NotStarted_WhenTheFolderIsNoLongerModdedInPlace()
        {
            var inst = f.Modded();
            File.Delete(CopyMetadata.PathIn(f.Game));

            // Its mirror knows it
            Assert.AreEqual(new Problem(ProblemCode.T12).Text,
                            InPlaceHealth.WhyNotStart(f.Manager, inst, f.RepoData, f.Mirror));
            // Nobody knows it. Windows doesn't delete the registry's lock while it's open
            RegistryManager.DisposeAll();
            Directory.Delete(f.InGame("CWAN"), true);
            var other = new InPlaceMirror(Path.Combine(f.Root, "nothing"), Path.Combine(f.Root, "nobody"));
            Assert.IsFalse(InPlaceHealth.MayLaunch(f.Manager, inst, f.RepoData, f.User, other));
            Assert.AreEqual(new Problem(ProblemCode.T34).Text, f.User.Errors.Single());
        }

        private readonly List<string> told = new List<string>();

        private CheckResult PlayInWindow(GameInstance inst)
            => InPlaceHealth.PlayInWindow(f.Manager, inst, f.RepoData, f.User,
                                          new RecordingAsker(f.User, (message, kept) => told.Add(message)),
                                          f.Mirror, f.Repos);

        private bool MayLaunch(GameInstance inst)
            => InPlaceHealth.MayLaunch(f.Manager, inst, f.RepoData, f.User, f.Mirror);

        private void UseFixtureCheck()
            => InPlaceHealth.AtLaunch = (inst, asker)
                => InPlaceHealth.MayLaunch(f.Manager, inst, f.RepoData, asker, f.Mirror);

        private void Uninstall(GameInstance inst, params string[] identifiers)
        {
            HashSet<string>? dirs = null;
            new ModuleInstaller(inst, f.Manager.Cache!, f.Config, f.User)
                .UninstallList(identifiers, ref dirs, f.Registry(inst), ConfirmPrompt: false);
        }

        private InPlaceFixture f = null!;
    }
}
