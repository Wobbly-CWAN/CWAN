using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using NUnit.Framework;

using CKAN;
using CKAN.Instances;
using CKAN.IO;

using Tests.Core.Configuration;
using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: the look at the games while the list is loaded. It switches damaged ones
    /// off, puts back what an Xbox repair deleted, and never switches the mods on.
    /// </summary>
    [TestFixture]
    public class InPlaceLoadTests
    {
        private const string Toolkit = "BepInEx/plugins/ModdingToolkit/ModdingToolkit.dll";

        [SetUp]
        public void SetUp()
        {
            f    = new InPlaceFixture();
            inst = f.Modded();
            id   = f.Id;
            name = inst.Name;
            RegistryManager.DisposeAll();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var disposable in toDispose)
            {
                disposable.Dispose();
            }
            toDispose.Clear();
            f.Dispose();
        }

        [Test]
        public void WholeGame_NothingTouchedAndStaysOn()
        {
            var before = f.GameFiles();

            var manager = Load();

            Assert.AreEqual(f.Game, manager.Instances[name].GameDir);
            CollectionAssert.AreEqual(before, f.GameFiles());
        }

        /// <summary>
        /// The rule: whatever an outsider broke, the first thing written is the switch, so
        /// no later step leaves a live loader without the whole protection
        /// </summary>
        [TestCase("toolkit deleted"), TestCase("toolkit cut off"), TestCase("loader deleted"),
         TestCase("instance.json empty"), TestCase("CWAN deleted"), TestCase("registry cut off"),
         TestCase("registry deleted"), TestCase("record deleted"),
         TestCase("registry lost for good")]
        public void Damaged_Crashes_OffBeforeAnythingElse(string damage)
        {
            Damage(damage);

            var crashes = f.Crashes(() => Load());

            foreach (var (step, copy) in crashes)
            {
                InPlaceFixture.AssertInvariant(copy.Directory.FullName, null, step);
            }
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
            Assert.AreEqual(id, f.Id);
            Assert.AreEqual(FolderState.InPlace, CopyMetadata.Read(f.Game).State);
        }

        [TestCase("instance.json empty"), TestCase("CWAN deleted"), TestCase("registry cut off"),
         TestCase("registry deleted"), TestCase("record deleted")]
        public void Damaged_Restored(string damage)
        {
            var registry = File.ReadAllText(f.InGame("CWAN/registry.json"));
            var record   = File.ReadAllText(ProtectionRecord.PathIn(f.Game));
            Damage(damage);

            Load();

            Assert.AreEqual(registry, File.ReadAllText(f.InGame("CWAN/registry.json")));
            if (damage != "record deleted")
            {
                Assert.AreEqual(record, File.ReadAllText(ProtectionRecord.PathIn(f.Game)));
            }
            Assert.AreEqual(id, f.Id);
        }

        [Test]
        public void RegistryLostForGood_StartsOverOnceAndKeepsTheOldOne()
        {
            Damage("registry lost for good");

            Load();
            Load();

            var journal = ChangeJournal.Read(f.Game)!;
            Assert.IsTrue(journal.RegistryLost);
            Assert.IsNull(journal.HandAdded);
            Assert.IsTrue(CopyMetadata.Load(f.Game)!.PendingToolkitInstall);
            FileAssert.DoesNotExist(ProtectionRecord.PathIn(f.Game));
            FileAssert.DoesNotExist(f.InGame("CWAN/registry.json"));
            Assert.AreEqual("{ cut",
                            File.ReadAllText(Directory.GetFiles(f.InGame("CWAN"),
                                                                "registry.json_CORRUPTED_*").Single()));
        }

        [Test]
        public void CantSwitchOff_NothingRestored()
        {
            Damage("CWAN deleted");
            LoaderSwitch.RenameFails = path => true;

            Load();

            FileAssert.DoesNotExist(f.InGame("CWAN/instance.json"));
            FileAssert.DoesNotExist(f.InGame("CWAN/registry.json"));
        }

        [Test]
        public void AnotherCwanHasIt_OnlySwitchedOff()
        {
            Damage("registry lost for good");
            File.WriteAllText(f.InGame("CWAN/registry.locked"),
                              System.Diagnostics.Process.GetCurrentProcess().Id.ToString());

            Load();

            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
            FileAssert.DoesNotExist(f.InGame("CWAN/change.json"));
            FileAssert.Exists(ProtectionRecord.PathIn(f.Game));
            Assert.IsFalse(CopyMetadata.Load(f.Game)!.PendingToolkitInstall);
        }

        [TestCase("hand copy"), TestCase("being updated")]
        public void NotSurelyTheGame_LoaderOffRowKeptNothingElseTouched(string what)
        {
            var dir = f.Game;
            if (what == "hand copy")
            {
                dir = CKANPathUtils.NormalizePath(Path.Combine(f.Root, "hand", "Content"));
                InPlaceFixture.Copy(f.Game, dir);
                f.Config.Instances.Add(Tuple.Create("Copied", dir, "WobblyLife"));
            }
            else
            {
                File.WriteAllText(Path.Combine(dir, "MicrosoftGame.config"), "<Game");
            }
            File.Delete(Path.Combine(dir, Toolkit));
            var json   = File.ReadAllText(Path.Combine(dir, "CWAN", "instance.json"));
            var record = Path.Combine(dir, "CWAN", "protection.json");
            File.Delete(record);

            var manager = Load();

            var row = what == "hand copy" ? "Copied" : name;
            Assert.IsTrue(manager.Instances.ContainsKey(row));
            FileAssert.DoesNotExist(Path.Combine(dir, "winhttp.dll"));
            Assert.AreEqual(json, File.ReadAllText(Path.Combine(dir, "CWAN", "instance.json")));
            FileAssert.DoesNotExist(record);
        }

        [Test]
        public void FolderGone_EntryKeptAndNothingCreated_ComesBack()
        {
            var away = f.Drive + "-unplugged";
            Directory.Move(f.Drive, away);
            var entry = f.Config.Instances.Single();

            var manager = Load();
            manager.RemoveInstance("something else");

            Assert.IsFalse(manager.Instances.ContainsKey(name));
            Assert.IsTrue(manager.HasInstance(name), "the name is taken");
            Assert.AreEqual(entry, manager.Unavailable.Single());
            Assert.AreEqual(entry, f.Config.Instances.Single());
            DirectoryAssert.DoesNotExist(f.Drive);

            manager.RenameInstance(name, "Renamed");
            Assert.AreEqual(Tuple.Create("Renamed", entry.Item2, entry.Item3), f.Config.Instances.Single());

            Directory.Move(away, f.Drive);
            Assert.IsTrue(Load().Instances.ContainsKey("Renamed"));
        }

        [Test]
        public void GameMovedByTheXboxApp_EntryFollows()
        {
            var drive2 = Path.Combine(f.Root, "drive2");
            var moved  = CKANPathUtils.NormalizePath(Path.Combine(drive2, "XboxGames", "Wobbly Life",
                                                                  "Content"));
            Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
            Directory.Move(f.Game, moved);

            var manager = Load(new FakeXboxSystem(f.Drive, drive2));

            Assert.AreEqual(moved, manager.Instances[name].GameDir);
            Assert.AreEqual(moved, f.Config.Instances.Single().Item2);
            Assert.AreEqual(1, f.Config.Instances.Count);
            DirectoryAssert.DoesNotExist(f.Game);
        }

        [Test]
        public void SecondUser_GameListedWithoutAQuestion()
        {
            var config = SecondUser();
            config.Instances.Add(Tuple.Create("Wobbly Life (Xbox)", f.Root, "WobblyLife"));
            var before = f.GameFiles();

            var manager = Load(config: config);

            Assert.AreEqual(f.Game, manager.Instances["Wobbly Life (Xbox) 2"].GameDir);
            Assert.IsTrue(config.Instances.Any(i => i.Item2 == f.Game), "saved");
            CollectionAssert.IsEmpty(f.User.Questions.Skip(1));
            CollectionAssert.AreEqual(before, f.GameFiles());
        }

        [Test]
        public void SecondUser_DamagedGameNotInTheList_OnlySwitchedOff()
        {
            var config = SecondUser();
            File.Delete(f.InGame(Toolkit));
            File.Delete(f.InGame("CWAN/protection.json"));

            Load(config: config);

            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
            FileAssert.DoesNotExist(ProtectionRecord.PathIn(f.Game));
        }

        [Test]
        public void SecondUser_GameNotInTheList_NothingRestored()
        {
            var config = SecondUser();
            File.WriteAllText(f.InGame("CWAN/instance.json"), "");

            var manager = Load(config: config);

            Assert.AreEqual("", File.ReadAllText(f.InGame("CWAN/instance.json")));
            CollectionAssert.IsEmpty(manager.Instances);
        }

        /// <summary>A registry lost while all mods are being removed is no reason to start over</summary>
        [Test]
        public void UnmodUnderWay_RegistryGone_JournalLeftAlone()
        {
            new ChangeJournal() { Operation = ChangeOperation.Unmod }.Save(f.Game);
            Damage("registry lost for good");

            Load();

            Assert.AreEqual(ChangeOperation.Unmod, ChangeJournal.Read(f.Game)!.Operation);
            Assert.IsFalse(ChangeJournal.Read(f.Game)!.RegistryLost);
            Assert.IsFalse(CopyMetadata.Load(f.Game)!.PendingToolkitInstall);
            FileAssert.Exists(ProtectionRecord.PathIn(f.Game));
        }

        /// <summary>H7: the second user has no mirror, but all share the id</summary>
        [Test]
        public void SecondUser_DamagedInstanceJson_TheSharedId()
        {
            var config = SecondUser();
            config.Instances.Add(Tuple.Create(name, f.Game, "WobblyLife"));
            File.WriteAllText(f.InGame("CWAN/instance.json"), "");

            Load(config: config);

            Assert.AreEqual(id, f.Id);
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
        }

        [Test]
        public void Unmodded_LaterHandInstallLeftAlone()
        {
            var config = SecondUser();
            config.Instances.Add(Tuple.Create(name, f.Game, "WobblyLife"));
            InPlaceMirror.DefaultOverride = f.Mirror;
            f.Modding.Unmod(f.Manager.Instances[name]);
            var hand = f.AddHandLoader();

            var manager = Load();
            var second  = Load(config: config);

            CollectionAssert.IsEmpty(manager.Instances);
            CollectionAssert.IsEmpty(second.Instances);
            foreach (var file in hand.Keys)
            {
                Assert.AreEqual(hand[file], File.ReadAllText(f.InGame(file)), file);
            }
        }

        [Test]
        public void ModdedAgain_CrashBeforeTheRegistry_OldModsStayAway()
        {
            f.Modding.Unmod(f.Manager.Instances[name]);
            f.Modding.Enable(f.Source);
            RegistryManager.DisposeAll();
            File.Delete(f.InGame("CWAN/registry.json"));

            Load();

            FileAssert.DoesNotExist(f.InGame("CWAN/registry.json"));
            FileAssert.DoesNotExist(f.InGame("CWAN/change.json"));
        }

        /// <summary>Removing all mods takes things apart: nothing is brought back</summary>
        [Test]
        public void UnmodCrashes_NothingRestoredOrStartedOver()
        {
            var crashes = f.Crashes(() => f.Modding.Unmod(f.Manager.Instances[name]));

            var checkedCopies = 0;
            foreach (var (step, copy) in crashes)
            {
                var root = copy.Directory.FullName;
                var game = InPlaceFixture.GameIn(root);
                if (ChangeJournal.Read(game) is not { Operation: ChangeOperation.Unmod }
                    || CopyMetadata.Read(game).State != FolderState.InPlace)
                {
                    continue;
                }
                ++checkedCopies;
                var hadRegistry = File.Exists(Path.Combine(game, "CWAN", "registry.json"));
                var config = NewConfig();
                config.Instances.Add(Tuple.Create(name, CKANPathUtils.NormalizePath(game), "WobblyLife"));
                InPlaceMirror.DefaultOverride = new InPlaceMirror(Path.Combine(root, "appdata"),
                                                                  Path.Combine(root, "shared"));

                Keep(f.NewManager(root, config));

                Assert.AreEqual(hadRegistry, File.Exists(Path.Combine(game, "CWAN", "registry.json")), step);
                Assert.IsFalse(ChangeJournal.Read(game)!.RegistryLost, step);
                Assert.IsFalse(CopyMetadata.Load(game)!.PendingToolkitInstall, step);
                FileAssert.DoesNotExist(Path.Combine(game, "winhttp.dll"), step);
                RegistryManager.DisposeAll();
            }
            Assert.Greater(checkedCopies, 5);
        }

        private void Damage(string what)
        {
            switch (what)
            {
                case "toolkit deleted":
                    File.Delete(f.InGame(Toolkit));
                    break;

                case "toolkit cut off":
                    File.WriteAllText(f.InGame(Toolkit), "MZ");
                    break;

                case "loader deleted":
                    File.Delete(f.InGame(LoaderSwitch.LoaderDll));
                    break;

                case "instance.json empty":
                    File.WriteAllText(f.InGame("CWAN/instance.json"), "");
                    break;

                case "CWAN deleted":
                    Directory.Delete(f.InGame("CWAN"), true);
                    break;

                case "registry cut off":
                    File.WriteAllText(f.InGame("CWAN/registry.json"), "{ cut");
                    break;

                case "registry deleted":
                    File.Delete(f.InGame("CWAN/registry.json"));
                    break;

                case "record deleted":
                    File.Delete(f.InGame("CWAN/protection.json"));
                    break;

                case "registry lost for good":
                    File.WriteAllText(f.InGame("CWAN/registry.json"), "{ cut");
                    File.Delete(Path.Combine(f.Mirror.DirFor(id), "registry.json"));
                    break;

                default:
                    throw new ArgumentException(what);
            }
        }

        private FakeConfiguration NewConfig()
        {
            var config = new FakeConfiguration(new List<Tuple<string, string, string>>(), null, null);
            toDispose.Add(config);
            return config;
        }

        /// <summary>Another Windows user: an own mirror and list, the same shared folder</summary>
        private FakeConfiguration SecondUser()
        {
            InPlaceMirror.DefaultOverride = new InPlaceMirror(Path.Combine(f.Root, "appdata2"),
                                                              Path.Combine(f.Root, "shared"));
            return NewConfig();
        }

        private GameInstanceManager Keep(GameInstanceManager manager)
        {
            toDispose.Add(manager);
            return manager;
        }

        /// <summary>Start CWAN again</summary>
        private GameInstanceManager Load(IXboxSystem?       system = null,
                                         FakeConfiguration? config = null)
        {
            RegistryManager.DisposeAll();
            return Keep(new GameInstanceManager(f.User, config ?? f.Config, null,
                                                system ?? new FakeXboxSystem(f.Drive)));
        }

        private InPlaceFixture    f    = null!;
        private CKAN.GameInstance inst = null!;
        private Guid              id;
        private string            name = null!;
        private readonly List<IDisposable> toDispose = new List<IDisposable>();
    }
}
