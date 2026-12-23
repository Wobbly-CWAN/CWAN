using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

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
    public class InPlaceWindowTests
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

            var opened = OpenInWindow(manager, inst);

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
            StringAssert.StartsWith("Your mods are off right now. ", f.User.Errors.Single());
            StringAssert.Contains("CWAN needs the internet", f.User.Errors.Single());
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
            StringAssert.Contains($"Files CWAN moved out of the way are in: {keptDir}", message);
            StringAssert.StartsWith("Done. Your mods work again.", message);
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
                                          (message, keptDir) => told.Add((message, keptDir)),
                                          f.Mirror, f.Repos);

        private          InPlaceFixture                           f         = null!;
        private readonly List<IDisposable>                        toDispose = new List<IDisposable>();
        private readonly List<(string message, string? keptDir)> told      = new List<(string, string?)>();
    }
}
