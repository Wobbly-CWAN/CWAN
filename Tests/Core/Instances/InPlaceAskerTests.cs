using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using NUnit.Framework;

using CKAN;
using CKAN.Instances;

using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: which dialog a window shows while it opens or starts a game modded in
    /// place, and what each button does
    /// </summary>
    [TestFixture]
    public class InPlaceAskerTests
    {
        private const string Toolkit = "BepInEx/plugins/ModdingToolkit/ModdingToolkit.dll";
        private const string TestDll = "BepInEx/plugins/TestMod/TestMod.dll";

        [SetUp]
        public void SetUp()
        {
            f     = new InPlaceFixture();
            asker = new RecordingAsker(f.User);
            // NUnit keeps the fixture from test to test
            last  = default;
        }

        [TearDown]
        public void TearDown()
        {
            XboxConstants.ToolkitMinOverride = null;
            RegistryManager.DisposeAll();
            foreach (var disposable in Enumerable.Reverse(toDispose))
            {
                disposable.Dispose();
            }
            toDispose.Clear();
            f.Dispose();
        }

        [Test]
        public void Open_ToolkitGone_NotNowIsTheEnd()
        {
            Broken(Toolkit);
            f.User.Answer = false;

            var opened = Open();

            CollectionAssert.AreEqual(new[] { "PutRight PutModsBack" }, asker.Calls);
            Assert.IsNotNull(opened.RegMgr);
            Assert.IsEmpty(f.User.Errors, "no second message");
        }

        [Test]
        public void Open_OldToolkit_AskedToUpdate()
        {
            f.Modded();
            XboxConstants.ToolkitMinOverride = new CKAN.Versioning.ModuleVersion("0.4.11");
            KeepTheCatalogsAddress();
            f.User.Answer = false;

            Open();

            CollectionAssert.AreEqual(new[] { "PutRight UpdateToolkit" }, asker.Calls);
        }

        [Test]
        public void Open_OtherModsFilesGone_PutRightOnly()
        {
            Broken(TestDll);
            f.User.Answer = false;

            Open();

            CollectionAssert.AreEqual(new[] { "PutRight PutModsBack" }, asker.Calls);
        }

        [TestCase(ModsOffChoice.NotNow, "open")]
        [TestCase(ModsOffChoice.TryAgain, "open")]
        public void Open_RepairFails_ModsOffDialog(ModsOffChoice choice, string when)
        {
            Broken(Toolkit, offline: true);
            asker.Choices.Enqueue(choice);
            asker.Choices.Enqueue(ModsOffChoice.NotNow);

            InPlaceOpened opened;
            using (f.Catalog.Offline())
            {
                opened = Open();
            }

            var expected = new List<string> { "PutRight PutModsBack", $"ModsOff R1 PutModsBack {when}" };
            if (choice == ModsOffChoice.TryAgain)
            {
                expected.Add($"ModsOff R1 PutModsBack {when}");
            }
            CollectionAssert.AreEqual(expected, asker.Calls);
            Assert.IsEmpty(f.User.Errors, "the dialog says it");
            Assert.IsNotNull(opened.RegMgr);
        }

        /// <summary>As often as the player asks, and the last one works</summary>
        [Test]
        public void Open_TryAgainTwice_ThenItWorks()
        {
            Broken(Toolkit, offline: true);
            asker.Choices.Enqueue(ModsOffChoice.TryAgain);
            asker.Choices.Enqueue(ModsOffChoice.TryAgain);
            var offline = f.Catalog.Offline();
            var seen    = 0;
            var back    = new BackAfter(asker, () =>
            {
                if (++seen == 2)
                {
                    offline.Dispose();
                }
            });

            var (manager, inst) = last;
            var opened = InPlaceHealth.OpenInWindow(manager, inst, f.RepoData, f.User, back,
                                                    f.Mirror, f.Repos);

            CollectionAssert.AreEqual(new[]
                                      {
                                          "PutRight PutModsBack",
                                          "ModsOff R1 PutModsBack open",
                                          "ModsOff R1 PutModsBack open",
                                          "Tell",
                                      },
                                      asker.Calls);
            Assert.IsNull(opened.Check.Problem);
            FileAssert.Exists(f.InGame("winhttp.dll"));
            InPlaceFixture.AssertInvariant(f.Root, null, "tried again");
        }

        [Test]
        public void Open_TwiceFailed_StraightToModsOff()
        {
            TwiceFailed();
            f.User.Answer = false;

            Open();

            Assert.AreEqual(1, asker.Calls.Count, string.Join(", ", asker.Calls));
            StringAssert.StartsWith("ModsOff ", asker.Calls[0]);
            Assert.IsEmpty(f.User.Errors);
        }

        /// <summary>It needs no internet and no registry</summary>
        [TestCase(false), TestCase(true)]
        public void Open_RemoveAll_WorksOfflineAndWithoutRegistry(bool registryGone)
        {
            TwiceFailed();
            var (manager, inst) = Load();
            if (registryGone)
            {
                RegistryManager.DisposeAll();
                File.WriteAllText(f.InGame("CWAN/registry.json"), "{ cut");
                File.Delete(Path.Combine(f.Mirror.DirFor(f.Id), "registry.json"));
            }
            InPlaceModdingTests.AddPacks(f);
            asker.Choices.Enqueue(ModsOffChoice.RemoveAll);

            InPlaceOpened opened;
            using (f.Catalog.Offline())
            {
                opened = OpenInWindow(manager, inst);
            }

            Assert.IsTrue(opened.Check.Unmodded, string.Join(", ", asker.Calls.Concat(f.User.Errors)));
            Assert.IsNull(opened.RegMgr);
            Assert.IsNull(opened.Check.Problem);
            CollectionAssert.AreEqual(new[] { "RemoveAll", "Tell" }, asker.Calls.Skip(1));
            StringAssert.StartsWith("The mods are gone and the game is back to normal.",
                                    asker.Told.Single().message);
            StringAssert.Contains(Platform.FormatPath(Path.Combine(f.Game, "CWAN/scripts")),
                                  asker.Told.Single().message);
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
            DirectoryAssert.DoesNotExist(f.InGame("BepInEx"));
            Assert.IsEmpty(f.User.Errors);
        }

        /// <summary>The player's own files stay, and a button shows them</summary>
        [Test]
        public void Open_RemoveAll_ExtrasShown()
        {
            TwiceFailed();
            InPlaceFixture.Write(f.InGame("mine.txt"), "mine");
            asker.Choices.Enqueue(ModsOffChoice.RemoveAll);

            Open();

            var (message, keptDir) = asker.Told.Single();
            StringAssert.Contains("CWAN left alone what it didn't put there (files: 1)", message);
            Assert.AreEqual(f.Game, keptDir);
        }

        [Test]
        public void Open_RemoveAll_SaidNoToTheConfirm_AskedAgain()
        {
            TwiceFailed();
            asker.Choices.Enqueue(ModsOffChoice.RemoveAll);
            asker.Removals.Enqueue(false);
            asker.Choices.Enqueue(ModsOffChoice.NotNow);

            var opened = Open();

            Assert.AreEqual(3, asker.Calls.Count, string.Join(", ", asker.Calls));
            Assert.AreEqual(asker.Calls[0], asker.Calls[2]);
            Assert.IsFalse(opened.Check.Unmodded);
            DirectoryAssert.Exists(f.InGame("BepInEx"));
        }

        [Test]
        public void Open_RemoveAll_Refused_SaysWhy()
        {
            TwiceFailed();
            var (manager, inst) = Load();
            asker.Choices.Enqueue(ModsOffChoice.RemoveAll);
            f.Running = true;

            OpenInWindow(manager, inst);

            CollectionAssert.AreEqual(new[] { CKAN.Properties.Resources.XboxGameRunning },
                                      f.User.Errors);
            DirectoryAssert.Exists(f.InGame("BepInEx"));
        }

        [TestCase(false), TestCase(true)]
        public void Play_ToolkitGone_OneDialog(bool yes)
        {
            Broken(Toolkit);
            f.User.Answer = yes;

            var check = Play();

            Assert.AreEqual(yes, check.CanPlay, string.Join(" ", f.User.Errors));
            Assert.AreEqual(yes ? "ModsOff R8 PutModsBack play,Tell" : "ModsOff R8 PutModsBack play",
                            string.Join(",", asker.Calls));
            Assert.IsEmpty(f.User.Errors);
        }

        [Test]
        public void Play_RemoveAll_DoesNotStart()
        {
            Broken(Toolkit);
            asker.Choices.Enqueue(ModsOffChoice.RemoveAll);

            var check = Play();

            Assert.IsTrue(check.Unmodded);
            Assert.IsFalse(check.CanPlay);
            Assert.AreEqual("ModsOff R8 PutModsBack play,RemoveAll,Tell",
                            string.Join(",", asker.Calls));
            Assert.IsEmpty(f.User.Errors);
        }

        /// <summary>
        /// A healthy first setup: the window goes on to the install, so it isn't an error.
        /// ConsoleUI doesn't, and has to say it.
        /// </summary>
        [TestCase(true), TestCase(false)]
        public void Open_FirstInstallNotDone_NoErrorIfItComesNext(bool installsToolkit)
        {
            f.Enable();
            var (manager, inst) = Load();

            var opened = InPlaceHealth.OpenInWindow(manager, inst, f.RepoData, f.User, asker,
                                                    f.Mirror, f.Repos, installsToolkit: installsToolkit);

            Assert.IsNotNull(opened.RegMgr);
            Assert.AreEqual(ProblemCode.T24, opened.Check.Problem?.Code);
            Assert.IsFalse(opened.Check.CanPlay);
            Assert.IsEmpty(asker.Calls);
            const string text = "Almost ready: CWAN still has to download Modding Toolkit.";
            CollectionAssert.AreEqual(installsToolkit ? Array.Empty<string>() : new[] { text },
                                      f.User.Errors);
            Assert.AreEqual(installsToolkit, f.User.Messages.Contains(text));
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
            InPlaceFixture.AssertInvariant(f.Root, null, "opened");
        }

        [Test]
        public void Play_FirstInstallNotDone_ModsOff()
        {
            f.Enable();
            f.User.Answer = false;

            var check = Play();

            Assert.IsFalse(check.CanPlay);
            Assert.AreEqual("ModsOff T24 None play", string.Join(",", asker.Calls));
        }

        [Test]
        public void Play_OtherModsFilesGone_RepairFails_OneDialogEach()
        {
            Broken(TestDll, offline: true);

            CheckResult check;
            using (f.Catalog.Offline())
            {
                check = Play();
            }

            // The toolkit is fine, so the game starts with the mods on
            Assert.IsTrue(check.CanPlay, string.Join(" ", f.User.Errors));
            CollectionAssert.AreEqual(new[] { "PutRight PutModsBack" },
                                      asker.Calls.Where(c => c != "Tell"));
        }

        #region The window's Turn on, Try again and Remove all mods

        [Test]
        public void RepairInWindow_PutsTheModsBack()
        {
            Broken(Toolkit);
            var (manager, inst) = last;
            LoaderSwitch.Off(f.Game, true);

            var check = InPlaceHealth.RepairInWindow(manager, inst, f.RepoData, f.User, asker,
                                                     f.Mirror, f.Repos);

            Assert.IsFalse(check.Unmodded);
            CollectionAssert.AreEqual(new[] { "Tell" }, asker.Calls);
            FileAssert.Exists(f.InGame(Toolkit));
            FileAssert.Exists(f.InGame("winhttp.dll"));
            InPlaceFixture.AssertInvariant(f.Root, null, "turned on");
        }

        [Test]
        public void RepairInWindow_Fails_SaysSoOnce()
        {
            Broken(Toolkit, offline: true);
            var (manager, inst) = last;
            LoaderSwitch.Off(f.Game, true);
            f.User.Answer = false;

            CheckResult check;
            using (f.Catalog.Offline())
            {
                check = InPlaceHealth.RepairInWindow(manager, inst, f.RepoData, f.User, asker,
                                                     f.Mirror, f.Repos);
            }

            CollectionAssert.AreEqual(new[] { "ModsOff R1 None open" }, asker.Calls);
            Assert.IsFalse(check.Unmodded);
            Assert.IsEmpty(f.User.Errors, "the dialog says it");
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
        }

        [Test]
        public void RemoveAllInWindow_RemovesWithoutAskingAgain()
        {
            f.Modded();
            var (manager, inst) = Load();

            var check = InPlaceHealth.RemoveAllInWindow(manager, inst, f.RepoData, f.User, asker,
                                                        f.Mirror, f.Repos);

            Assert.IsTrue(check.Unmodded, string.Join(" ", f.User.Errors));
            CollectionAssert.AreEqual(new[] { "Tell" }, asker.Calls);
            DirectoryAssert.DoesNotExist(f.InGame("BepInEx"));
        }

        [Test]
        public void RemoveAllInWindow_GameRunning_Refused()
        {
            f.Modded();
            var (manager, inst) = Load();
            f.Running = true;

            var check = InPlaceHealth.RemoveAllInWindow(manager, inst, f.RepoData, f.User, asker,
                                                        f.Mirror, f.Repos);

            Assert.IsFalse(check.Unmodded);
            CollectionAssert.AreEqual(new[] { CKAN.Properties.Resources.XboxGameRunning },
                                      f.User.Errors);
            DirectoryAssert.Exists(f.InGame("BepInEx"));
        }

        #endregion

        /// <summary>A change cut short, and its repair fails twice offline</summary>
        private void TwiceFailed()
        {
            Broken(Toolkit, offline: true);
            new ChangeJournal() { Operation = ChangeOperation.Change, Attempts = 2 }.Save(f.Game);
            LoaderSwitch.Off(f.Game, true);
        }

        private void Broken(string file, bool offline = false)
        {
            f.Modded();
            KeepTheCatalogsAddress();
            last = Load();
            File.Delete(f.InGame(file));
            if (offline)
            {
                foreach (var download in Directory.EnumerateFiles(Path.Combine(f.Root, "downloads"),
                                                                  "*", SearchOption.AllDirectories))
                {
                    File.Delete(download);
                }
            }
        }

        private void KeepTheCatalogsAddress()
        {
            RegistryManager.DisposeAll();
            var path     = f.InGame("CWAN/registry.json");
            var registry = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path));
            foreach (var repo in ((Newtonsoft.Json.Linq.JObject)registry["sorted_repositories"]!).Properties())
            {
                repo.Value["uri"] = f.Repos[0].uri.AbsoluteUri;
            }
            File.WriteAllText(path, registry.ToString());
        }

        private (GameInstanceManager manager, CKAN.GameInstance inst) Load()
        {
            RegistryManager.DisposeAll();
            var manager = f.NewManager(f.Root, f.Config);
            toDispose.Add(manager);
            return (manager, manager.Instances.Values.First(i => i.GameDir == f.Game));
        }

        private InPlaceOpened Open()
        {
            var (manager, inst) = last.manager != null ? last : Load();
            return OpenInWindow(manager, inst);
        }

        private InPlaceOpened OpenInWindow(GameInstanceManager manager, CKAN.GameInstance inst)
            => InPlaceHealth.OpenInWindow(manager, inst, f.RepoData, f.User, asker,
                                          f.Mirror, f.Repos);

        private CheckResult Play()
        {
            var (manager, inst) = last.manager != null ? last : Load();
            return InPlaceHealth.PlayInWindow(manager, inst, f.RepoData, f.User, asker,
                                              f.Mirror, f.Repos);
        }

        /// <summary>Something happens each time the dialog is shown</summary>
        private sealed class BackAfter : IInPlaceAsker
        {
            public BackAfter(RecordingAsker inner, Action shown)
            {
                this.inner = inner;
                this.shown = shown;
            }

            public void Tell(string message, string? keptDir) => inner.Tell(message, keptDir);
            public bool PutRight(CheckQuestion question, string text) => inner.PutRight(question, text);
            public bool RemoveAll() => inner.RemoveAll();

            public ModsOffChoice ModsOff(Problem problem, CheckQuestion question, bool atPlay)
            {
                shown();
                return inner.ModsOff(problem, question, atPlay);
            }

            private readonly RecordingAsker inner;
            private readonly Action         shown;
        }

        private          InPlaceFixture                                        f     = null!;
        private          RecordingAsker                                        asker = null!;
        private          (GameInstanceManager manager, CKAN.GameInstance inst) last;
        private readonly List<IDisposable>                                     toDispose
            = new List<IDisposable>();
    }
}
