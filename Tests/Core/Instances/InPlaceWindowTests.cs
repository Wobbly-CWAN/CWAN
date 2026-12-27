using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

using Mono.Cecil;
using Mono.Cecil.Cil;
using log4net;
using log4net.Appender;
using log4net.Core;
using log4net.Repository.Hierarchy;
using NUnit.Framework;

using CKAN;
using CKAN.Instances;
using CKAN.IO;

using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: what the window does to open a game modded in place. The look comes
    /// first and the registry last, and nothing claims success that didn't happen.
    /// </summary>
    [TestFixture]
    public class InPlaceWindowTests : MonoCecilAnalysisBase
    {
        private const string Toolkit = "BepInEx/plugins/ModdingToolkit/ModdingToolkit.dll";
        private const string TestDll = "BepInEx/plugins/TestMod/TestMod.dll";

        [SetUp]
        public void SetUp()
        {
            f = new InPlaceFixture();
            told.Clear();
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
        public void Healthy_OpenedAndNothingSaid()
        {
            f.Modded();
            var (manager, inst) = Open();

            var opened = OpenInWindow(manager, inst);

            Assert.IsNotNull(opened.RegMgr);
            Assert.IsEmpty(told);
            Assert.IsEmpty(f.User.Errors);
            Assert.IsEmpty(f.User.Questions);
        }

        /// <summary>The order: opened first, a lost list would be an empty one by now</summary>
        [TestCase(false), TestCase(true)]
        public void RegistryLost_RestoredBeforeItIsOpened(bool damaged)
        {
            f.Modded();
            var mods = Mods();
            var (manager, inst) = Open();
            if (damaged)
            {
                File.WriteAllText(f.InGame("CWAN/registry.json"), "{ cut");
            }
            else
            {
                File.Delete(f.InGame("CWAN/registry.json"));
            }

            var log    = new MemoryAppender();
            var logger = (Logger)LogManager.GetLogger(typeof(RegistryManager)).Logger;
            var level  = logger.Level;
            logger.Level = Level.Info;
            logger.Hierarchy!.Configured = true;
            logger.AddAppender(log);
            InPlaceOpened opened;
            try
            {
                opened = OpenInWindow(manager, inst);
            }
            finally
            {
                logger.RemoveAppender(log);
                logger.Level = level;
            }

            var said = log.GetEvents().Select(e => e.RenderedMessage ?? "").ToArray();
            // An empty list is never made, not even one that is thrown away again
            Assert.IsEmpty(said.Where(m => m.StartsWith("Creating new CKAN registry")));
            CollectionAssert.AreEquivalent(
                mods,
                opened.RegMgr!.registry.InstalledModules
                                                        .Select(m => m.identifier));
            Assert.IsNull(opened.RegMgr.previousCorruptedMessage);
            InPlaceFixture.AssertInvariant(f.Root, null, "after opening");
        }

        [Test]
        public void RegistryCantBeRestored_NotOpenedAtAll()
        {
            f.Modded();
            var (manager, inst) = Open();
            File.Delete(f.InGame("CWAN/registry.json"));
            // A folder in its way: the mirror's copy can't be written
            Directory.CreateDirectory(f.InGame("CWAN/registry.json"));

            var opened = OpenInWindow(manager, inst);

            Assert.IsNull(opened.RegMgr);
            Assert.AreEqual(ProblemCode.T12, opened.Check.Problem?.Code);
            CollectionAssert.AreEqual(new[] { opened.Check.Problem!.Text }, f.User.Errors);
            FileAssert.DoesNotExist(f.InGame("CWAN/registry.locked"));
        }

        [Test]
        public void UnfinishedUnmod_SaidAndNotOpened()
        {
            f.Modded();
            var (manager, inst) = Open();
            new ChangeJournal() { Operation = ChangeOperation.Unmod }.Save(f.Game);

            var opened = OpenInWindow(manager, inst);

            Assert.IsNull(opened.RegMgr);
            Assert.IsTrue(opened.Check.Unmodded);
            StringAssert.StartsWith("The mods are gone", told.Single().message);
            FileAssert.DoesNotExist(f.InGame("CWAN/registry.json"));
            FileAssert.DoesNotExist(f.InGame("CWAN/registry.locked"));
        }

        [Test]
        public void FilesMissing_YesRepairsAndSaysSo()
        {
            f.Modded();
            var (manager, inst) = Open();
            File.Delete(f.InGame(Toolkit));

            var opened = OpenInWindow(manager, inst);

            Assert.IsNotNull(opened.RegMgr);
            // Its buttons say what yes does
            Assert.AreEqual(opened.Check.QuestionText, f.User.Questions.Single());
            Assert.AreEqual("Done. Your mods work again.", told.Single().message);
            Assert.IsNull(told.Single().keptDir);
            Assert.IsEmpty(f.User.Errors);
            FileAssert.Exists(f.InGame("winhttp.dll"));
            InPlaceFixture.AssertInvariant(f.Root, null, "repaired");
        }

        [Test]
        public void FilesMissing_NoLeavesTheModsOff()
        {
            f.Modded();
            var (manager, inst) = Open();
            File.Delete(f.InGame(Toolkit));
            f.User.Answer = false;

            var opened = OpenInWindow(manager, inst);

            Assert.IsNotNull(opened.RegMgr);
            Assert.AreEqual(1, f.User.Questions.Count);
            Assert.IsEmpty(told);
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
            FileAssert.DoesNotExist(f.InGame(Toolkit));
            Assert.AreEqual(ProblemCode.T23,
                            InPlaceHealth.ModsOff(inst, opened.RegMgr!.registry)?.Code);
        }

        [Test]
        public void RepairStops_NoSuccessClaimed()
        {
            f.Modded();
            KeepTheCatalogsAddress();
            var (manager, inst) = Open();
            File.Delete(f.InGame(Toolkit));
            foreach (var file in Directory.EnumerateFiles(Path.Combine(f.Root, "downloads"),
                                                          "*", SearchOption.AllDirectories))
            {
                File.Delete(file);
            }

            InPlaceOpened opened;
            using (f.Catalog.Offline())
            {
                opened = OpenInWindow(manager, inst);
            }

            Assert.IsNotNull(opened.RegMgr);
            Assert.IsEmpty(told.Where(t => t.message.Contains("Done")
                                           || t.message.Contains("put everything right")));
            StringAssert.StartsWith("Your mods are off right now. ", f.User.Questions.Last());
            StringAssert.Contains("CWAN needs the internet", f.User.Questions.Last());
            Assert.IsEmpty(f.User.Errors, "the dialog says it");
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
        }

        [Test]
        public void FilesMovedAside_ToldWhere()
        {
            f.Modded();
            var (manager, inst) = Open();
            File.Delete(f.InGame(Toolkit));
            InPlaceFixture.Write(f.InGame("BepInEx/core/Leftover.dll"), "not the registry's");

            var opened = OpenInWindow(manager, inst);

            Assert.IsNotNull(opened.RegMgr);
            var (message, keptDir) = told.Single();
            DirectoryAssert.Exists(keptDir);
            // A button opens the folder: its path tells a child nothing
            Assert.AreEqual("Done. Your mods work again.", message);
        }

        [Test]
        public void SteamGame_JustOpened()
        {
            f.Modded();
            var dir = Path.Combine(f.Root, "steam", "Wobbly Life");
            InPlaceFixture.Write(Path.Combine(dir, "Wobbly Life.exe"), "exe");
            InPlaceFixture.Write(Path.Combine(dir, "Wobbly Life_Data", "globalgamemanagers"), "data");
            var (manager, _) = Open();
            var inst = Keep(new CKAN.GameInstance(new CKAN.Games.WobblyLife.WobblyLife(), dir, "Steam"));

            var opened = OpenInWindow(manager, inst);

            Assert.IsNotNull(opened.RegMgr);
            Assert.IsEmpty(told);
        }

        [Test]
        public void AnotherCwanHasIt_NothingTouched()
        {
            f.Modded();
            var (manager, inst) = Open();
            var before = File.ReadAllText(f.InGame("CWAN/registry.json"));
            File.WriteAllText(f.InGame("CWAN/registry.locked"),
                              System.Diagnostics.Process.GetCurrentProcess().Id.ToString());

            var kraken = Assert.Throws<RegistryInUseKraken>(() => OpenInWindow(manager, inst));

            StringAssert.StartsWith("CWAN is already open", kraken!.Message);
            Assert.AreEqual(before, File.ReadAllText(f.InGame("CWAN/registry.json")));
        }

        /// <summary>
        /// The rule: a file goes while CWAN is open, the next change is refused, and the
        /// loader mustn't stay on
        /// </summary>
        [TestCase(GuardOperation.Change,  false)]
        [TestCase(GuardOperation.Change,  true)]
        [TestCase(GuardOperation.Recover, true)]
        [TestCase(GuardOperation.Unmod,   true)]
        public void FileGoneWhileOpen_RefusedOrNot_LoaderOff(GuardOperation operation, bool running)
        {
            var inst = f.Modded();
            var reg  = f.Registry(inst);
            Assert.IsNull(InPlaceHealth.SwitchOffIfBroken(inst));
            FileAssert.Exists(f.InGame("winhttp.dll"));
            File.Delete(f.InGame(Toolkit));
            f.Running = running;

            var refused = Assert.Throws<InPlaceRefusedKraken>(
                () => LoaderGuard.Begin(inst, reg, operation, f.Mirror))!;

            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
            InPlaceFixture.AssertInvariant(f.Root, null, "after the refusal");
            if (!running)
            {
                // The reason is the one after switching off, not "a file is in use"
                Assert.AreEqual(ProblemCode.T23, refused.Problem.Code);
                StringAssert.DoesNotContain("Windows is using", refused.Message);
            }
            Assert.AreEqual(ProblemCode.T23, InPlaceHealth.ModsOff(inst, reg.registry)?.Code);
        }

        [Test]
        public void JsonGoneWhileOpen_RefusedChange_LoaderOff()
        {
            var inst = f.Modded();
            var reg  = f.Registry(inst);
            File.WriteAllText(CopyMetadata.PathIn(f.Game), "{");

            Assert.Throws<InPlaceRefusedKraken>(
                () => LoaderGuard.Begin(inst, reg, GuardOperation.Change, f.Mirror));

            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
        }

        [Test]
        public void FileGoneWhileOpen_CannotSwitchOff_SaysDontStart()
        {
            var inst = f.Modded();
            var reg  = f.Registry(inst);
            File.Delete(f.InGame(Toolkit));
            LoaderSwitch.RenameFails = _ => true;
            try
            {
                Assert.AreEqual(ProblemCode.T30,
                                Assert.Throws<InPlaceRefusedKraken>(
                                    () => LoaderGuard.Begin(inst, reg, GuardOperation.Change, f.Mirror))!
                                      .Problem.Code);
            }
            finally
            {
                LoaderSwitch.RenameFails = null;
            }
        }

        /// <summary>The window stays usable while Play repairs</summary>
        [Test]
        public void OtherThreadAtWork_ChangeRepairAndPlayRefused()
        {
            var inst = f.Modded();
            var reg  = f.Registry(inst);
            using (LoaderGuard.Begin(inst, reg, GuardOperation.Change, f.Mirror))
            {
                var before = f.GameFiles();
                var other  = System.Threading.Tasks.Task.Run(() =>
                {
                    Assert.AreEqual(ProblemCode.T25,
                                    Assert.Throws<InPlaceRefusedKraken>(
                                        () => LoaderGuard.Begin(inst, reg, GuardOperation.Change, f.Mirror))!
                                          .Problem.Code);
                    var play = InPlaceHealth.BeforePlay(f.Manager, inst, f.RepoData, f.User, f.Mirror, f.Repos);
                    Assert.AreEqual(ProblemCode.T25, play.Problem?.Code);
                    Assert.IsFalse(play.CanPlay);
                });
                Finish(other);
                CollectionAssert.AreEqual(before, f.GameFiles());
                // The same thread's inner guard is fine, and doesn't switch anything on
                using (LoaderGuard.Begin(inst, reg, GuardOperation.Change, f.Mirror)) { }
                FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
            }
            FileAssert.Exists(f.InGame("winhttp.dll"));
            // Over: another thread may work on it now
            Finish(System.Threading.Tasks.Task.Run(() =>
            {
                using (LoaderGuard.Begin(inst, reg, GuardOperation.Change, f.Mirror)) { }
            }));
        }

        [Test]
        public void ToolkitBusyForAMoment_LoaderStaysOn()
        {
            var inst  = f.Modded();
            var bytes = File.ReadAllBytes(f.InGame(Toolkit));
            File.Delete(f.InGame(Toolkit));
            InPlaceHealth.BeforeSecondLook = () => File.WriteAllBytes(f.InGame(Toolkit), bytes);
            try
            {
                Assert.IsNull(InPlaceHealth.SwitchOffIfBroken(inst));
            }
            finally
            {
                InPlaceHealth.BeforeSecondLook = null;
            }
            FileAssert.Exists(f.InGame("winhttp.dll"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SwitchOffIfBroken_Copy_OnlyWithTheXboxAppsFile(bool xboxConfig)
        {
            var inst = f.Modded();
            var meta = CopyMetadata.LoadActive(f.Game)!;
            meta.InPlace = false;
            meta.Save(f.Game);
            if (!xboxConfig)
            {
                File.Delete(f.InGame("MicrosoftGame.config"));
            }
            Assert.AreEqual(xboxConfig, InPlaceHealth.SwitchOffIfBroken(inst) != null);
            Assert.AreEqual(!xboxConfig, File.Exists(f.InGame("winhttp.dll")));
        }

        [Test]
        public void ModsOff_OnlyWhileTheyAre()
        {
            var inst = f.Modded();
            var reg  = f.Registry(inst).registry;
            Assert.IsNull(InPlaceHealth.ModsOff(inst, reg));

            // The window marks the first install done only after its next refresh
            var meta = CopyMetadata.LoadActive(f.Game)!;
            meta.PendingToolkitInstall = true;
            meta.Save(f.Game);
            Assert.IsNull(InPlaceHealth.ModsOff(inst, reg));

            LoaderSwitch.Off(f.Game, false);
            Assert.AreEqual(ProblemCode.T24, InPlaceHealth.ModsOff(inst, reg)?.Code);
        }

        #if NETFRAMEWORK || WINDOWS
        /// <summary>
        /// The window can't run in a test, so check in its code that switching to a game,
        /// at the start or later, never opens a registry without asking whether to look first
        /// </summary>
        [Test]
        public void Window_OpensNoRegistryBeforeTheLook()
        {
            var methods = Window();
            const string open    = "RegistryManager.Instance";
            const string unless  = "Main.OpenRegistryUnlessInPlace";

            // OnShown's background work is a lambda of its own
            var startup = methods.Where(m => m.Name.Contains("<OnShown>")
                                             && CallsOf(m).Contains("InstanceUpgrader.ResolveUnfinished"))
                                 .ToArray();
            var switching = methods.Where(m => m.Name == "CurrentInstanceUpdated").ToArray();
            Assert.AreEqual(1, startup.Length);
            Assert.AreEqual(1, switching.Length);
            foreach (var method in startup.Concat(switching))
            {
                CollectionAssert.Contains(CallsOf(method), unless, method.Name);
                CollectionAssert.DoesNotContain(CallsOf(method), open, method.Name);
            }

            var helper = CallsOf(methods.Single(m => m.Name == "OpenRegistryUnlessInPlace"));
            Assert.Less(Array.IndexOf(helper, "InPlaceHealth.Applies"), Array.IndexOf(helper, open));
            CollectionAssert.Contains(helper, "InPlaceHealth.Applies");
            var look = CallsOf(methods.Single(m => m.Name == "LookAtInPlaceGame"));
            CollectionAssert.Contains(look, "InPlaceHealth.OpenInWindow");
            CollectionAssert.DoesNotContain(look, open);
        }

        /// <summary>After an install the window says when the mods are off, not success</summary>
        [Test]
        public void Window_SaysWhenTheModsAreOff()
        {
            var post = Window().Single(m => m.Name == "PostInstallMods");

            // Once for a failed change and once for one that went through
            Assert.AreEqual(2, CallsOf(post).Count(c => c == "Main.ModsOffProblem"));
            // Once to leave it to its own case, and once for that case
            Assert.AreEqual(2, post.Body.Instructions.Count(
                i => i.OpCode.Code == Code.Isinst
                     && i.Operand is TypeReference { Name: nameof(InPlaceRefusedKraken) }));
            CollectionAssert.Contains(CallsOf(post), "Main.SwitchedOffBrokenLoader");
            CollectionAssert.Contains(CallsOf(Window().Single(m => m.Name == "SwitchedOffBrokenLoader")),
                                      "InPlaceHealth.SwitchOffIfBroken");
            CollectionAssert.Contains(CallsOf(Window().Single(m => m.Name == "ModsOffProblem")),
                                      "ModsOffStrip.Problem");
        }

        /// <summary>
        /// After a game that couldn't be opened nothing is saved into it, and nothing in
        /// the window or tray opens it meanwhile
        /// </summary>
        [Test]
        public void Window_LeavesTheGameAlone()
        {
            var il    = Window().Single(m => m.Name == "LeaveGame").Body.Instructions.ToList();
            var leave = il.FindIndex(i => i.Operand is MethodReference { Name: "SetCurrentInstance" });
            foreach (var field in new[] { "configuration", "needRegistrySave" })
            {
                var cleared = il.FindIndex(i => i.OpCode.Code == Code.Stfld
                                                && i.Operand is FieldReference f && f.Name == field);
                Assert.That(cleared, Is.InRange(0, leave), field);
            }
            foreach (var name in new[] { "openGameToolStripMenuItem_Click",
                                         "cKANSettingsToolStripMenuItem1_Click",
                                         "OnRefreshTimer" })
            {
                CollectionAssert.Contains(CallsOf(Window().Single(m => m.Name == name)),
                                          "Control.get_Enabled",
                                          name);
            }
        }

        private static MethodDefinition[] Window()
            => ModuleDefinition.ReadModule(typeof(CKAN.GUI.Main).Assembly.Location)
                               .Types
                               .SelectMany(GetAllNestedTypes)
                               .SelectMany(t => t.Methods)
                               .Where(m => m.HasBody)
                               .ToArray();

        private static string[] CallsOf(MethodDefinition m)
            => m.Body.Instructions
                     .Where(i => i.OpCode.FlowControl == FlowControl.Call)
                     .Select(i => i.Operand)
                     .OfType<MethodReference>()
                     .Select(c => $"{c.DeclaringType.Name}.{c.Name}")
                     .ToArray();
        #endif

        /// <summary>
        /// The test catalog's address doesn't survive the registry: it's saved as a path,
        /// which reads back as a relative one on Linux
        /// </summary>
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

        private string[] Mods()
            => ((Newtonsoft.Json.Linq.JObject)Newtonsoft.Json.Linq.JObject.Parse(
                    File.ReadAllText(f.InGame("CWAN/registry.json")))["installed_modules"]!)
               .Properties()
               .Select(p => p.Name)
               .ToArray();

        /// <summary>The game as a new start of CWAN finds it</summary>
        private (GameInstanceManager manager, CKAN.GameInstance inst) Open()
        {
            RegistryManager.DisposeAll();
            var manager = Keep(f.NewManager(f.Root, f.Config));
            return (manager, manager.Instances.Values.First(i => i.GameDir == f.Game));
        }

        private static void Finish(System.Threading.Tasks.Task task)
        {
            Assert.AreEqual(0, System.Threading.Tasks.Task.WaitAny(new[] { task }, TimeSpan.FromMinutes(1)),
                            "Still waiting");
            task.GetAwaiter().GetResult();
        }

        private T Keep<T>(T instance)
        {
            if (instance is IDisposable disposable)
            {
                toDispose.Add(disposable);
            }
            return instance;
        }

        private InPlaceOpened OpenInWindow(GameInstanceManager manager, CKAN.GameInstance inst)
            => InPlaceHealth.OpenInWindow(manager, inst, f.RepoData, f.User,
                                          new RecordingAsker(f.User, (message, keptDir) => told.Add((message, keptDir))),
                                          f.Mirror, f.Repos);

        private          InPlaceFixture                           f         = null!;
        private readonly List<IDisposable>                        toDispose = new List<IDisposable>();
        private readonly List<(string message, string? keptDir)> told      = new List<(string, string?)>();
    }
}
