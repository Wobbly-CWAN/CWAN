using System;
using System.IO;
using System.Linq;

using NUnit.Framework;

using CKAN;
using CKAN.Instances;
using CKAN.IO;

using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>CWAN fork: what the games window asks of Core</summary>
    [TestFixture]
    public class GamesWindowCoreTests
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
            f.Dispose();
        }

        [Test]
        public void Prepare_NoToolkit_RefusedAndNothingWritten()
        {
            File.WriteAllText(f.InGame("MicrosoftGame.config"), WobblyLifeDirs.GameConfig("1.3.0.0"));
            var before = f.GameFiles();

            var exc = Assert.Throws<Kraken>(() => f.Modding.Prepare(f.Source, f.User, null));

            Assert.AreEqual(CKAN.Properties.Resources.XboxNoToolkitYet, exc!.Message);
            CollectionAssert.AreEqual(before, f.GameFiles());
            DirectoryAssert.DoesNotExist(f.InGame("CWAN"));
        }

        [Test]
        public void Prepare_ToolkitThere_NothingWrittenAndNoFailure()
        {
            var before = f.GameFiles();

            var failed = f.Modding.Prepare(f.Source, f.User, null);

            Assert.IsNull(failed);
            CollectionAssert.AreEqual(before, f.GameFiles());
        }

        /// <summary>Section 4.4: a crash before instance.json leaves a source with a parked loader</summary>
        [Test]
        public void ParkedLoaderAfterAnEarlyCrash_AddModsEndsNormally()
        {
            f.AddHandLoader();
            Assert.AreEqual(OffResult.Parked, LoaderSwitch.Off(f.Game, false));

            var row = GameListModel.Rows(f.Manager, f.RepoData).Single();
            Assert.AreEqual(GameRowKind.Source, row.Kind);
            Assert.AreEqual(GameRowAction.ModInPlace, row.Primary);
            Assert.AreEqual("No mods, version 1.2.0.0", row.Status);

            var inst = f.Modding.Enable(row.Source!);
            f.Install(inst, (GamePassCatalog.Loader,  "6.0.0-be.2"),
                            (GamePassCatalog.Toolkit, "0.4.10"));
            CopyToolkit.MarkDone(inst);
            Assert.IsNull(LoaderSwitch.TryOn(inst, f.Registry(inst).registry, false));

            Assert.AreEqual(LoaderState.On, LoaderSwitch.State(inst));
            FileAssert.DoesNotExist(f.InGame(LoaderSwitch.ParkedPath));
            InPlaceFixture.AssertInvariant(f.Root, null, "after adding mods again");
        }

        [Test]
        public void XboxScanned_AndLookAgain()
        {
            var manager = f.NewManager(f.Root, f.Config);
            using (manager)
            {
                var libraries = 0;
                manager.NewSteamLibrary = () =>
                {
                    ++libraries;
                    return new CKAN.IO.SteamLibrary(Path.Combine(f.Root, "no steam"));
                };
                manager.ForgetXboxInstalls();
                Assert.IsFalse(manager.XboxScanned);
                Assert.AreEqual(1, manager.FindSources().Count);
                Assert.IsTrue(manager.XboxScanned);
                manager.LookAgain();

                Assert.IsFalse(manager.XboxScanned);
                manager.FindSources();
                Assert.AreEqual(2, libraries);
            }
        }

        [Test]
        public void SkipXboxScan_NoXboxInstalls()
        {
            f.Manager.ForgetXboxInstalls();

            f.Manager.SkipXboxScan();

            Assert.IsTrue(f.Manager.XboxScanned);
            Assert.IsEmpty(f.Manager.FindSources());
        }

        [Test]
        public void GoneEntryOfASource_ListedUnderIt()
        {
            f.Modded();
            var dir = f.Game;
            RegistryManager.DisposeAll();
            Directory.Move(f.Drive, f.Drive + "-unplugged");
            var manager = f.NewManager(f.Root, f.Config);
            using (manager)
            {
                Directory.Move(f.Drive + "-unplugged", f.Drive);
                manager.LookAgain();

                var row = GameListModel.Rows(manager, f.RepoData).Single();

                Assert.AreEqual(GameRowKind.Unavailable, row.Kind);
                Assert.AreEqual(dir, row.Source?.GameDir);
                Assert.AreEqual(GameRowAction.LookAgain, row.Primary);
            }
        }

        private InPlaceFixture f = null!;
    }
}
