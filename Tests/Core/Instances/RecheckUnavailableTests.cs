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
    /// CWAN fork: "Look again" for the entries whose folder was gone when CWAN started
    /// </summary>
    [TestFixture]
    public class RecheckUnavailableTests
    {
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
        public void DriveBack_ListedWithModsOnAndNothingWritten()
        {
            var manager = StartedWithoutTheDrive();
            Plug();
            var before = f.GameFiles();

            LookAgain(manager);

            CollectionAssert.IsEmpty(manager.Unavailable);
            var row = GameListModel.Rows(manager, f.RepoData).Single();
            Assert.AreEqual(GameRowKind.InPlace,  row.Kind);
            Assert.AreEqual(GameRowAction.Open,   row.Primary);
            Assert.AreEqual(LoaderState.On,       LoaderSwitch.State(row.Instance!));
            CollectionAssert.AreEqual(before, f.GameFiles());
        }

        [Test]
        public void DriveStillGone_KeptAndNoFolderMade()
        {
            var manager = StartedWithoutTheDrive();
            var entry   = manager.Unavailable.Single();

            LookAgain(manager);

            Assert.AreEqual(entry, manager.Unavailable.Single());
            CollectionAssert.IsEmpty(manager.Instances);
            DirectoryAssert.DoesNotExist(f.Drive);
        }

        [Test]
        public void NothingInTheListUntilTheResultIsApplied()
        {
            var manager = StartedWithoutTheDrive();
            Plug();
            manager.LookAgain();
            manager.FindSources();

            var putBack = manager.RecheckUnavailable();

            Assert.AreEqual(1, manager.Unavailable.Count);
            CollectionAssert.IsEmpty(manager.Instances);
            putBack();
            Assert.AreEqual(1, manager.Instances.Count);
        }

        /// <summary>The rule of 4.1, at every write</summary>
        [TestCase("toolkit"), TestCase("instance.json"), TestCase("registry"), TestCase("reinstalled")]
        public void DriveBackWithDamage_SwitchedOffNeverOn(string damage)
        {
            var manager = StartedWithoutTheDrive();
            Plug();
            switch (damage)
            {
                case "toolkit":
                    File.Delete(f.InGame("BepInEx/plugins/ModdingToolkit/ModdingToolkit.dll"));
                    break;
                case "instance.json":
                    File.Delete(f.InGame("CWAN/instance.json"));
                    break;
                case "registry":
                    File.Delete(f.InGame("CWAN/registry.json"));
                    break;
                case "reinstalled":
                    Directory.Delete(f.Game, true);
                    FakeXboxSystem.Install(f.Drive);
                    break;
            }

            var steps = f.Crashes(() => LookAgain(manager));

            foreach (var (step, root) in steps.Skip(1))
            {
                InPlaceFixture.AssertInvariant(root, null, step);
            }
            InPlaceFixture.AssertInvariant(f.Root, null, "after");
            FileAssert.DoesNotExist(f.InGame(LoaderSwitch.Proxy));
            CollectionAssert.IsEmpty(manager.Unavailable);
            Assert.AreEqual(GameRowKind.InPlace,
                            GameListModel.Rows(manager, f.RepoData).Single().Kind);
        }

        [Test]
        public void GameBeingUpdated_KeptUntilItIsWhole()
        {
            f.Modded();
            RegistryManager.DisposeAll();
            var aside = Path.Combine(f.Root, "aside");
            Directory.CreateDirectory(aside);
            var own = Directory.EnumerateFiles(f.Game)
                               .Select(p => Path.GetFileName(p)!)
                               .Where(n => n != LoaderSwitch.Proxy && n != "doorstop_config.ini")
                               .ToArray();
            foreach (var name in own)
            {
                File.Move(f.InGame(name), Path.Combine(aside, name));
            }
            Directory.Move(f.InGame("Wobbly Life_Data"), Path.Combine(aside, "Wobbly Life_Data"));
            if (File.Exists(f.InGame("GameAssembly.dll")))
            {
                Assert.Fail("still there");
            }
            var manager = f.NewManager(f.Root, f.Config);
            toDispose.Add(manager);
            Assert.AreEqual(1, manager.Unavailable.Count);

            LookAgain(manager);
            Assert.AreEqual(1, manager.Unavailable.Count);

            foreach (var name in own)
            {
                File.Move(Path.Combine(aside, name), f.InGame(name));
            }
            Directory.Move(Path.Combine(aside, "Wobbly Life_Data"), f.InGame("Wobbly Life_Data"));
            LookAgain(manager);

            CollectionAssert.IsEmpty(manager.Unavailable);
            Assert.AreEqual(1, manager.Instances.Count);
        }

        [Test]
        public void OtherGames_NotTouched()
        {
            var manager = StartedWithoutTheDrive();
            var copy    = MakeCopy("copy");
            manager.AddInstance(copy);
            Directory.Delete(Path.Combine(copy.GameDir, "CWAN", "history"));
            Plug();

            LookAgain(manager);

            Assert.AreEqual(2, manager.Instances.Count);
            Assert.AreSame(copy, manager.Instances["copy"]);
            DirectoryAssert.DoesNotExist(Path.Combine(copy.GameDir, "CWAN", "history"));
        }

        [Test]
        public void CopyOnAnUnpluggedDrive_ListedForgettableAndBackWithItsId()
        {
            var (manager, copy, id) = StartedWithoutACopy();
            var row = GameListModel.Rows(manager, f.RepoData).Single(r => r.Kind == GameRowKind.Unavailable);
            Assert.IsTrue(row.CanForget);
            Assert.AreEqual(CKAN.Properties.Resources.GameRowFolderGone, row.Status);
            Assert.AreEqual(GameRowAction.LookAgain, row.Primary);
            DirectoryAssert.DoesNotExist(copy, "starting CWAN made the folder again");

            LookAgain(manager);
            DirectoryAssert.DoesNotExist(copy);
            Directory.Move(copy + "-unplugged", copy);
            LookAgain(manager);

            CollectionAssert.IsEmpty(manager.Unavailable);
            Assert.AreEqual(copy, manager.Instances["copy"].GameDir);
            Assert.AreEqual(id, CopyMetadata.Load(copy)!.Id);
        }

        [Test]
        public void FolderBackWithoutTheGame_NothingWrittenIntoIt()
        {
            var (manager, copy, _) = StartedWithoutACopy();
            Directory.CreateDirectory(copy);

            LookAgain(manager);

            Assert.AreEqual(1, manager.Unavailable.Count);
            CollectionAssert.IsEmpty(Directory.EnumerateFileSystemEntries(copy));
        }

        [Test]
        public void CopyMadeAgainInTheSameFolder_OneEntry()
        {
            var (manager, copy, _) = StartedWithoutACopy();
            Directory.Move(copy + "-unplugged", copy);

            manager.AddInstance(new CKAN.GameInstance(f.Source.Game, copy, "again"));

            CollectionAssert.IsEmpty(manager.Unavailable);
            CollectionAssert.AreEqual(new[] { "again" }, f.Config.GetInstances().Select(i => i.Item1));
        }

        [Test]
        public void GameMovedByTheXboxApp_ListedInItsNewFolderAndSaved()
        {
            var manager = StartedWithoutTheDrive();
            Plug();
            var library = Path.Combine(f.Drive, "XboxGames");
            Directory.Move(Path.Combine(library, "Wobbly Life"), Path.Combine(library, "Moved"));

            LookAgain(manager);

            var dir = CKANPathUtils.NormalizePath(Path.Combine(library, "Moved", "Content"));
            Assert.AreEqual(dir, manager.Instances.Values.Single().GameDir);
            Assert.AreEqual(dir, f.Config.GetInstances().Single().Item2);
        }

        private GameInstanceManager StartedWithoutTheDrive()
        {
            f.Modded();
            RegistryManager.DisposeAll();
            Directory.Move(f.Drive, f.Drive + "-unplugged");
            var manager = f.NewManager(f.Root, f.Config);
            toDispose.Add(manager);
            Assert.AreEqual(1, manager.Unavailable.Count);
            return manager;
        }

        private void Plug()
            => Directory.Move(f.Drive + "-unplugged", f.Drive);

        private CKAN.GameInstance MakeCopy(string name)
        {
            var dir = CKANPathUtils.NormalizePath(Path.Combine(f.Root, name));
            WobblyLifeDirs.Make(dir);
            Directory.CreateDirectory(Path.Combine(dir, "CWAN"));
            new CopyMetadata() { SourcePath = "/steam", Version = "1.2.0.0" }.Save(dir);
            return new CKAN.GameInstance(new CKAN.Games.WobblyLife.WobblyLife(), dir, name);
        }

        private (GameInstanceManager manager, string copy, Guid id) StartedWithoutACopy()
        {
            var inst = MakeCopy("copy");
            var id   = CopyMetadata.Load(inst.GameDir)!.Id;
            f.Manager.AddInstance(inst);
            RegistryManager.DisposeAll();
            Directory.Move(inst.GameDir, inst.GameDir + "-unplugged");
            var manager = f.NewManager(f.Root, f.Config);
            toDispose.Add(manager);
            Assert.AreEqual(1, manager.Unavailable.Count);
            return (manager, inst.GameDir, id);
        }

        /// <summary>What the button does</summary>
        private static void LookAgain(GameInstanceManager manager)
        {
            manager.LookAgain();
            manager.FindSources();
            manager.RecheckUnavailable()();
        }

        private          InPlaceFixture    f         = null!;
        private readonly List<IDisposable> toDispose = new List<IDisposable>();
    }
}
