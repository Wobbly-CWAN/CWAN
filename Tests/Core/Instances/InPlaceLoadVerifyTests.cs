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
    /// CWAN fork: loading the list on a computer with several Windows users, after the Xbox
    /// app moved or removed the game, and for games that have nothing to do with it
    /// </summary>
    [TestFixture]
    public class InPlaceLoadVerifyTests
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

        #region Several Windows users, a moved or removed game

        [Test]
        public void SecondUser_FolderGone_EntryKeptAndNothingCreated()
        {
            var config = NewConfig();
            Load(Second, config);
            var entry = config.Instances.Single();
            Directory.Move(f.Drive, f.Drive + "-unplugged");

            var manager = Load(Second, config);

            Assert.AreEqual(entry, manager.Unavailable.Single());
            Assert.AreEqual(entry, config.Instances.Single());
            DirectoryAssert.DoesNotExist(f.Drive);
        }

        [Test]
        public void GameMoved_BothUsersFollow_TwiceInARow()
        {
            var config = NewConfig();
            Load(Second, config);
            var from = f.Game;
            foreach (var drive in new[] { "drive2", "drive3" })
            {
                var to = GameOn(drive);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                Directory.Move(from, to);
                var system = new FakeXboxSystem(f.Drive, Path.Combine(f.Root, "drive2"),
                                                Path.Combine(f.Root, "drive3"));

                Assert.AreEqual(to, Load(Second, config, system).Instances.Values.Single().GameDir);
                Assert.AreEqual(to, Load(f.Mirror, f.Config, system).Instances.Values.Single().GameDir);
                Assert.AreEqual(to, config.Instances.Single().Item2);
                DirectoryAssert.DoesNotExist(from);
                Assert.AreEqual(LoaderState.On,
                                LoaderSwitch.State(Load(f.Mirror, f.Config, system).Instances[name]));
                from = to;
            }
        }

        /// <summary>The Xbox app moves its own files and may leave everything CWAN added</summary>
        [TestCase(true), TestCase(false)]
        public void GameMoved_ModFilesLeftBehind_EntryFollows(bool onlyEmptyFolder)
        {
            var to = GameOn("drive2");
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            if (onlyEmptyFolder)
            {
                Directory.Delete(f.Game, true);
                Directory.CreateDirectory(f.InGame("CWAN/history"));
            }
            else
            {
                RemoveGameFiles(f.Game);
            }
            FakeXboxSystem.Install(Path.Combine(f.Root, "drive2"));

            var manager = Load(f.Mirror, f.Config,
                               new FakeXboxSystem(f.Drive, Path.Combine(f.Root, "drive2")));

            Assert.AreEqual(to, manager.Instances[name].GameDir);
            Assert.AreEqual(id, CopyMetadata.Load(to)!.Id);
            FileAssert.Exists(Path.Combine(to, "CWAN", "registry.json"));
            FileAssert.DoesNotExist(Path.Combine(to, "winhttp.dll"));
            Assert.AreEqual(!onlyEmptyFolder, File.Exists(f.InGame(Toolkit)), "nothing deleted");
        }

        [Test]
        public void GameMoved_NewFolderListedAlready_OneEntryLeft()
        {
            var to = GameOn("drive2");
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            Directory.Move(f.Game, to);
            f.Config.Instances.Add(Tuple.Create("New", to, "WobblyLife"));

            var manager = Load(f.Mirror, f.Config,
                               new FakeXboxSystem(f.Drive, Path.Combine(f.Root, "drive2")));

            CollectionAssert.AreEqual(new[] { "New" }, manager.Instances.Keys);
            CollectionAssert.IsEmpty(manager.Unavailable);
            Assert.AreEqual("New", f.Config.Instances.Single().Item1);
        }

        [Test]
        public void GameRemoved_ModFilesLeftBehind_OffAndUnavailable_ThenInstalledAgain()
        {
            RemoveGameFiles(f.Game);
            File.Delete(f.InGame(Toolkit));

            var manager = Load(f.Mirror, f.Config);

            Assert.AreEqual(name, manager.Unavailable.Single().Item1);
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));

            FakeXboxSystem.Install(f.Drive);

            Assert.AreEqual(f.Game, Load(f.Mirror, f.Config).Instances[name].GameDir);
            Assert.AreEqual(id, f.Id);
        }

        /// <summary>One user removes the mods; the other's mirror must not bring them back</summary>
        [Test]
        public void UnmodSeenByAnotherUser_HisMirrorForgetsTheMods()
        {
            var config = NewConfig();
            Load(Second, config);
            Second.Write(Load(Second, config).Instances.Values.Single());
            InPlaceMirror.DefaultOverride = f.Mirror;
            f.Modding.Unmod(Load(f.Mirror, f.Config).Instances[name]);
            Load(Second, config);
            Directory.Delete(f.InGame("CWAN"), true);

            var manager = Load(Second, config);

            CollectionAssert.IsEmpty(manager.Instances);
            FileAssert.DoesNotExist(f.InGame("CWAN/instance.json"));
        }

        [Test]
        public void SecondUser_NotInTheList_DamagedInstanceJson_RestoredAndListed()
        {
            var config = NewConfig();
            File.WriteAllText(f.InGame("CWAN/instance.json"), "");

            var manager = Load(Second, config);

            Assert.AreEqual(id, f.Id);
            Assert.AreEqual(f.Game, manager.Instances.Values.Single().GameDir);
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
        }

        /// <summary>Only an id is left of a game without mods: that isn't modding</summary>
        [Test]
        public void SecondUser_NotInTheList_DamagedAfterUnmod_StaysAPlainGame()
        {
            f.Modding.Unmod(Load(f.Mirror, f.Config).Instances[name]);
            File.WriteAllText(f.InGame("CWAN/instance.json"), "");

            var manager = Load(Second, NewConfig());

            CollectionAssert.IsEmpty(manager.Instances);
            Assert.AreEqual("", File.ReadAllText(f.InGame("CWAN/instance.json")));
        }

        /// <summary>Everything of CWAN's is gone, so only his mirror knows the loader is CWAN's</summary>
        [Test]
        public void SecondUser_CwanFolderDeleted_LoaderOff()
        {
            var config = NewConfig();
            Load(Second, config);
            Directory.Delete(f.InGame("CWAN"), true);
            File.Delete(f.InGame(Toolkit));

            Load(Second, config);

            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
        }

        #endregion

        #region The switch doesn't wait for anything, and only for damage

        [Test]
        public void SwitchedOffBeforeTheDrivesAreScanned()
        {
            File.Delete(f.InGame(Toolkit));
            var system = new WatchingSystem(f.Drive, () => File.Exists(f.InGame("winhttp.dll")));

            Load(f.Mirror, f.Config, system);

            Assert.IsNotEmpty(system.Seen);
            CollectionAssert.DoesNotContain(system.Seen, true);
        }

        /// <summary>Another program has the file for a moment, that's no damage</summary>
        [Test]
        public void WholeGame_RegistryCantBeRead_StaysOn()
        {
            using (new FileStream(f.InGame("CWAN/registry.json"), FileMode.Open,
                                  FileAccess.ReadWrite, FileShare.None))
            {
                Load(f.Mirror, f.Config);
            }

            FileAssert.Exists(f.InGame("winhttp.dll"));
        }

        /// <summary>A second CWAN looks while the first one replaces a file</summary>
        [Test]
        public void WholeGame_FileMissingForAMoment_StaysOn()
        {
            var registry = f.InGame("CWAN/registry.json");
            File.Move(registry, registry + ".away");
            InPlaceHealth.BeforeSecondLook = () => File.Move(registry + ".away", registry);
            try
            {
                Load(f.Mirror, f.Config);
            }
            finally
            {
                InPlaceHealth.BeforeSecondLook = null;
            }

            FileAssert.Exists(f.InGame("winhttp.dll"));
        }

        #endregion

        #region Other games

        [Test]
        public void NobodyModdedAnXboxGame_DrivesNotScanned()
        {
            var system = new FakeXboxSystem(f.Drive) { FullName = null };
            var steam  = Path.Combine(f.Root, "steam");
            WobblyLifeDirs.Make(steam);
            var config = NewConfig();
            config.Instances.Add(Tuple.Create("Steam", steam, "WobblyLife"));
            var empty = new InPlaceMirror(Path.Combine(f.Root, "none"), Path.Combine(f.Root, "none2"));

            var manager = Load(empty, config, system);

            Assert.AreEqual(1, manager.Instances.Count);
            Assert.AreEqual(0, system.Scans);
        }

        /// <summary>A copy on an unplugged drive must survive the list being saved at the start</summary>
        [Test]
        public void SteamCopyThatCantBeLoaded_EntrySurvives()
        {
            var file = Path.Combine(f.Root, "not a folder");
            File.WriteAllText(file, "");
            var config = NewConfig();
            var entry  = Tuple.Create("Copy", Path.Combine(file, "copy"), "WobblyLife");
            config.Instances.Add(entry);

            var manager = Load(Second, config);

            Assert.AreEqual(2, config.Instances.Count, "the Xbox game was added and saved");
            CollectionAssert.Contains(config.Instances, entry);
            Assert.AreEqual(entry, manager.Unavailable.Single());
            Assert.Throws<NotGameDirKraken>(() => manager.SetAutoStart("Copy"));
            Assert.IsNull(manager.GetPreferredInstance(), "never another game without asking");
        }

        [Test]
        public void SteamCopyOfAnIl2CppBuild_NotSwitchedOff()
        {
            var dir = Path.Combine(f.Root, "il2cpp copy");
            InPlaceFixture.Copy(f.Game, dir);
            File.Delete(Path.Combine(dir, "MicrosoftGame.config"));
            new CopyMetadata() { SourceKind = GameSourceKind.Steam }.Save(dir);
            File.Delete(Path.Combine(dir, "CWAN", "protection.json"));
            f.Config.Instances.Add(Tuple.Create("Copy", dir, "WobblyLife"));

            Load(f.Mirror, f.Config);

            FileAssert.Exists(Path.Combine(dir, "winhttp.dll"));
        }

        /// <summary>Decision 1: a copy of the Xbox game is switched off, whatever is in it</summary>
        [Test]
        public void OldCopyOfTheXboxGame_SwitchedOffAndNothingElseTouched()
        {
            var dir = Path.Combine(f.Root, "old copy");
            InPlaceFixture.Copy(f.Game, dir);
            new CopyMetadata() { SourceKind = GameSourceKind.Added }.Save(dir);
            var before = InPlaceFixture.Snapshot(dir);
            f.Config.Instances.Add(Tuple.Create("Copy", dir, "WobblyLife"));

            var manager = Load(f.Mirror, f.Config);

            Assert.IsTrue(manager.Instances.ContainsKey("Copy"));
            var after = InPlaceFixture.Snapshot(dir);
            Assert.AreEqual(before["winhttp.dll"], after["CWAN/winhttp.dll.off"]);
            before.Remove("winhttp.dll");
            after.Remove("CWAN/winhttp.dll.off");
            CollectionAssert.IsSubsetOf(before, after);
        }

        #endregion

        /// <summary>The toolkit came along with a mod: removing that mod must not take it away</summary>
        [Test]
        public void AutoInstalledToolkit_StaysWhenItsModGoes()
        {
            var manager = Load(f.Mirror, f.Config);
            inst = manager.Instances[name];
            var reg = f.Registry(inst);
            reg.registry.InstalledModule(GamePassCatalog.Toolkit)!.AutoInstalled = true;
            f.Install(inst, (GamePassCatalog.LooseMod, "1.0"));

            HashSet<string>? dirs = null;
            new ModuleInstaller(inst, f.Manager.Cache!, f.Config, f.User)
                .UninstallList(new[] { GamePassCatalog.TestMod }, ref dirs, reg, false);

            Assert.IsNull(reg.registry.InstalledModule(GamePassCatalog.TestMod));
            Assert.AreEqual(LoaderState.On, LoaderSwitch.State(inst));
            InPlaceFixture.AssertInvariant(f.Root, null, "after");
        }

        /// <summary>Notes whether the loader is live each time the drives are listed</summary>
        private sealed class WatchingSystem : IXboxSystem
        {
            public WatchingSystem(string drive, Func<bool> live)
            {
                inner     = new FakeXboxSystem(drive);
                this.live = live;
            }

            public readonly List<bool> Seen = new List<bool>();

            public IEnumerable<string> DriveRoots()
            {
                Seen.Add(live());
                return inner.DriveRoots();
            }

            public byte[]? ReadGamingRoot(string driveRoot) => inner.ReadGamingRoot(driveRoot);

            public bool PackageRegisteredForUser(string packageName, out string? familyName)
                => inner.PackageRegisteredForUser(packageName, out familyName);

            private readonly FakeXboxSystem inner;
            private readonly Func<bool>     live;
        }

        private static void RemoveGameFiles(string dir)
        {
            foreach (var file in new[] { "GameAssembly.dll", "UnityPlayer.dll", "MicrosoftGame.config",
                                         "gamelaunchhelper.exe", "Wobbly Life.exe" })
            {
                File.Delete(Path.Combine(dir, file));
            }
            Directory.Delete(Path.Combine(dir, "Wobbly Life_Data"), true);
        }

        private string GameOn(string drive)
            => CKANPathUtils.NormalizePath(Path.Combine(f.Root, drive, "XboxGames", "Wobbly Life",
                                                        "Content"));

        /// <summary>Another Windows user's: an own folder, the same shared one</summary>
        private InPlaceMirror Second => new InPlaceMirror(Path.Combine(f.Root, "appdata2"),
                                                          Path.Combine(f.Root, "shared"));

        private FakeConfiguration NewConfig()
        {
            var config = new FakeConfiguration(new List<Tuple<string, string, string>>(), null, null);
            toDispose.Add(config);
            return config;
        }

        /// <summary>A Windows user starts CWAN</summary>
        private GameInstanceManager Load(InPlaceMirror mirror, FakeConfiguration config,
                                         IXboxSystem? system = null)
        {
            RegistryManager.DisposeAll();
            InPlaceMirror.DefaultOverride = mirror;
            var manager = new GameInstanceManager(f.User, config, null,
                                                  system ?? new FakeXboxSystem(f.Drive));
            toDispose.Add(manager);
            return manager;
        }

        private InPlaceFixture    f    = null!;
        private CKAN.GameInstance inst = null!;
        private Guid              id;
        private string            name = null!;
        private readonly List<IDisposable> toDispose = new List<IDisposable>();
    }
}
