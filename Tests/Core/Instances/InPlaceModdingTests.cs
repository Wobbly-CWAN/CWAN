using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

using Newtonsoft.Json.Linq;
using NUnit.Framework;

using CKAN;
using CKAN.Instances;

using Tests.Core.Configuration;
using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>CWAN fork: turning modding on in the Xbox game, and removing it again</summary>
    [TestFixture]
    public class InPlaceModdingTests
    {
        private static readonly string[] Generated =
        {
            "BepInEx/interop/Game.dll",
            "BepInEx/interop/assembly-hash.txt",
            "BepInEx/unity-libs/UnityEngine.dll",
            "BepInEx/cache/chainloader_typeloader.dat",
            "BepInEx/config/cwan.moddingtoolkit.cfg",
            "BepInEx/LogOutput.log",
            "BepInEx/ErrorLog.log",
        };

        [Test]
        public void Enable_Fresh_PendingToolkitAndNoLoader()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Enable();

                Assert.AreEqual("Wobbly Life (Xbox)", inst.Name);
                Assert.AreSame(inst, f.Manager.Instances.Values.Single());
                var (state, meta) = CopyMetadata.Read(f.Game);
                Assert.AreEqual(FolderState.InPlace, state);
                Assert.IsTrue(meta!.PendingToolkitInstall);
                Assert.AreEqual(InPlaceFixture.Family, meta.PackageFamily);
                Assert.AreEqual("1.2.0.0", meta.Version);
                Assert.AreEqual("1.2.0.0|8192|4096", meta.GameFingerprint);
                Assert.AreEqual(meta.Id, f.Mirror.ReadSharedId(InPlaceFixture.Family));
                FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
                var files = GameFileList.Load(f.Game)!.Files.Select(e => e.Path).ToArray();
                CollectionAssert.Contains(files, "GameAssembly.dll");
                CollectionAssert.DoesNotContain(files, "CWAN/instance.json");
                Assert.AreEqual(LoaderState.NotFinished, LoaderSwitch.State(inst));
            }
        }

        [Test]
        public void EnableInstallUnmod_OnlyInstanceJsonLeft()
        {
            using (var f = new InPlaceFixture())
            {
                var before = f.GameFiles();
                var inst = f.Modded();
                foreach (var rel in Generated)
                {
                    InPlaceFixture.Write(f.InGame(rel), "generated");
                }
                // The DLC entry that UninstallList would throw on
                Assert.IsNotEmpty(f.Registry(inst).registry.InstalledDlc);

                var result = f.Modding.Unmod(inst);

                CollectionAssert.IsEmpty(result.Extras);
                var after = f.GameFiles();
                Assert.IsTrue(after.Remove("CWAN/instance.json"));
                CollectionAssert.AreEqual(before, after);
                Assert.AreEqual(FolderState.Unmodded, CopyMetadata.Read(f.Game).State);
                CollectionAssert.IsEmpty(f.Manager.Instances);
                DirectoryAssert.DoesNotExist(f.InGame("dotnet"));
                DirectoryAssert.DoesNotExist(f.InGame("BepInEx"));
                Assert.AreEqual(1, Directory.GetFiles(f.Mirror.DirFor(f.Id), "cwan.moddingtoolkit.cfg",
                                                      SearchOption.AllDirectories)
                                            .Length);
            }
        }

        [Test]
        public void Unmod_ModAgain_SameIdAndWorlds()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Modded();
                var id = f.Id;
                var world = CopySaves.SaveRoot(f.UserData, id);
                InPlaceFixture.AddWorld(world, "modded");

                f.Modding.Unmod(inst);
                f.Enable();

                Assert.AreEqual(id, f.Id);
                Assert.AreEqual(1, InPlaceFixture.Snapshot(world).Count);
                Assert.AreEqual(FolderState.InPlace, CopyMetadata.Read(f.Game).State);
            }
        }

        [Test]
        public void Unmod_HandAddedModsKeptAndExtrasLeftAlone()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Modded();
                InPlaceFixture.Write(f.InGame("BepInEx/plugins/Mine/Mine.dll"), "my mod");
                InPlaceFixture.Write(f.InGame("notes.txt"), "mine");

                var result = f.Modding.Unmod(inst);

                CollectionAssert.AreEqual(new[] { "notes.txt" }, result.Extras);
                FileAssert.Exists(f.InGame("notes.txt"));
                Assert.AreEqual("my mod",
                                File.ReadAllText(Directory.GetFiles(f.Mirror.DirFor(f.Id), "Mine.dll",
                                                                    SearchOption.AllDirectories)
                                                          .Single()));
            }
        }

        [Test]
        public void Unmod_RegistryUnreadable_StillRemovesEverything()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Modded();
                RegistryManager.DisposeAll();
                File.WriteAllText(f.InGame("CWAN/registry.json"), @"{ ""registry_version"": 999 }");

                f.Modding.Unmod(inst);

                DirectoryAssert.DoesNotExist(f.InGame("BepInEx"));
                FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
                FileAssert.DoesNotExist(f.InGame("CWAN/registry.json"));
                // Nobody knows who owns them then, so all are kept
                Assert.IsNotEmpty(Directory.GetFiles(f.Mirror.DirFor(f.Id), "TestMod.dll",
                                                     SearchOption.AllDirectories));
            }
        }

        [Test]
        public void Unmod_Crashes_InvariantHoldsAndItCanRunAgain()
        {
            using (var f = new InPlaceFixture())
            {
                var before = f.GameFiles();
                var inst = f.Modded();
                f.Install(inst, (GamePassCatalog.EarlyMod, "1.0"));
                InPlaceFixture.Write(f.InGame("BepInEx/plugins/Mine/Mine.dll"), "my mod");
                string[] modFiles(string game)
                    => InPlaceFixture.Snapshot(game).Keys.Where(k => !k.StartsWith("CWAN/")).ToArray();
                var whole = modFiles(f.Game);

                var crashes = f.Crashes(() => f.Modding.Unmod(inst));

                Assert.Greater(crashes.Count, 10);
                foreach (var (step, copy) in crashes)
                {
                    var root = copy.Directory.FullName;
                    InPlaceFixture.AssertInvariant(root, null, step);
                    Assert.IsTrue(Directory.EnumerateFiles(root, "Mine.dll", SearchOption.AllDirectories).Any(),
                                  $"{step}: the player's mod");
                    var game = InPlaceFixture.GameIn(root);
                    // With the loader on, no change may be under way: nothing is gone yet
                    if (File.Exists(Path.Combine(game, "winhttp.dll")))
                    {
                        CollectionAssert.AreEqual(whole, modFiles(game), step);
                    }
                    if (CopyMetadata.Read(game).State != FolderState.InPlace)
                    {
                        continue;
                    }
                    RegistryManager.DisposeAll();
                    using (var config  = new FakeConfiguration(new List<Tuple<string, string, string>>(), null,
                                                               Path.Combine(root, "downloads")))
                    using (var manager = f.NewManager(root, config))
                    {
                        var again = new CKAN.GameInstance(inst.Game, game, "again");
                        new InPlaceModding(manager, f.RepoData,
                                           new InPlaceMirror(Path.Combine(root, "appdata"),
                                                             Path.Combine(root, "shared")),
                                           f.Repos)
                            .Unmod(again);

                        var after = InPlaceFixture.Snapshot(game);
                        Assert.IsTrue(after.Remove("CWAN/instance.json"), step);
                        CollectionAssert.AreEqual(before, after, step);
                        RegistryManager.DisposeAll();
                    }
                }
            }
        }

        [Test]
        public void Unmod_CrashBeforeTheListIsSaved_EntryLeavesAndEnableFinishes()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Modded();
                f.Mirror.Write(inst);
                var id = f.Id;
                var (step, copy) = f.Crashes(() => f.Modding.Unmod(inst))
                                    .First(c => CopyMetadata.Read(InPlaceFixture.GameIn(c.root.Directory.FullName))
                                                            .State == FolderState.Unmodded);
                var root = copy.Directory.FullName;
                var game = InPlaceFixture.GameIn(root);
                FileAssert.Exists(ChangeJournal.PathIn(game), step);
                RegistryManager.DisposeAll();
                var mirror = new InPlaceMirror(Path.Combine(root, "appdata"), Path.Combine(root, "shared"));
                using (var config = new FakeConfiguration(
                           new List<Tuple<string, string, string>> { Tuple.Create("xbox", game, "WobblyLife") },
                           null, Path.Combine(root, "downloads")))
                using (var manager = f.NewManager(root, config))
                {
                    CollectionAssert.IsEmpty(manager.Instances);

                    var again = new InPlaceModding(manager, f.RepoData, mirror, f.Repos)
                                    .Enable(manager.FindSources().Single());

                    FileAssert.DoesNotExist(ChangeJournal.PathIn(game));
                    FileAssert.DoesNotExist(Path.Combine(mirror.DirFor(id), "registry.json"));
                    Assert.AreEqual(LoaderState.NotFinished, LoaderSwitch.State(again));
                }
            }
        }

        [TestCase(true), TestCase(false)]
        public void Enable_HandLoader_AskedAndKeptByteForByte(bool sameVolume)
        {
            using (var f = new InPlaceFixture())
            {
                InPlaceModding.SameVolume = sameVolume;
                var hand = f.AddHandLoader();

                f.Enable();

                CollectionAssert.Contains(f.User.Questions, CKAN.Properties.Resources.XboxHandModsQuestion);
                var kept = Directory.GetDirectories(Path.Combine(f.Mirror.DirFor(f.Id), "kept")).Single();
                foreach (var kvp in hand)
                {
                    var rel = kvp.Key == "winhttp.dll" ? "CWAN/winhttp.dll.off" : kvp.Key;
                    Assert.AreEqual(kvp.Value, File.ReadAllText(Path.Combine(kept, rel)), rel);
                    FileAssert.DoesNotExist(f.InGame(kvp.Key));
                }
                DirectoryAssert.DoesNotExist(f.InGame("BepInEx"));
                DirectoryAssert.DoesNotExist(f.InGame("dotnet"));
                CollectionAssert.DoesNotContain(GameFileList.Load(f.Game)!.Files.Select(e => e.Path),
                                                "winhttp.dll");
            }
        }

        [TestCase(true), TestCase(false)]
        public void Enable_HandLoaderCrashes_NeverLiveWithoutItsFiles(bool sameVolume)
        {
            using (var f = new InPlaceFixture())
            {
                InPlaceModding.SameVolume = sameVolume;
                var hand = f.AddHandLoader();
                InPlaceFixture.AddWorld(Path.Combine(f.UserData, "CWAN", "GamePass", "Save"), "modded world");
                var untouched = InPlaceFixture.HandState(f.Root);

                var crashes = f.Crashes(() => f.Enable());

                Assert.Greater(crashes.Count, hand.Count);
                foreach (var (step, copy) in crashes)
                {
                    var root = copy.Directory.FullName;
                    InPlaceFixture.AssertInvariant(root, untouched, step);
                    var contents = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                                            .Where(p => new FileInfo(p).Length < 100)
                                            .Select(File.ReadAllText)
                                            .ToHashSet();
                    foreach (var text in hand.Values.Append("modded world"))
                    {
                        Assert.IsTrue(contents.Contains(text), $"{step}: {text} is gone");
                    }
                }
            }
        }

        [TestCase("instance.json written"),
         TestCase("saves moved"),
         TestCase("file moved")]
        public void Enable_FailsWithHandLoader_EverythingBack(string at)
        {
            using (var f = new InPlaceFixture())
            {
                InPlaceModding.SameVolume = true;
                var hand = f.AddHandLoader();
                if (at == "saves moved")
                {
                    InPlaceFixture.AddWorld(Path.Combine(f.UserData, "CWAN", "GamePass", "Save"), "w");
                }
                var moved = 0;
                LoaderSwitch.Step = step =>
                {
                    if (step == at && (at != "file moved" || ++moved == 3))
                    {
                        throw new InvalidOperationException("boom");
                    }
                };

                Assert.Throws<InvalidOperationException>(() => f.Enable());

                foreach (var kvp in hand)
                {
                    Assert.AreEqual(kvp.Value, File.ReadAllText(f.InGame(kvp.Key)), kvp.Key);
                }
                FileAssert.DoesNotExist(f.InGame("CWAN/winhttp.dll.off"));
                CollectionAssert.IsEmpty(f.Manager.Instances);
                if (at != "saves moved")
                {
                    // The toolkit mustn't find a new id and use an empty folder
                    FileAssert.DoesNotExist(f.InGame("CWAN/instance.json"));
                }
            }
        }

        [Test]
        public void Enable_FailsWithoutHandLoader_InstanceJsonSaysUnmodded()
        {
            using (var f = new InPlaceFixture())
            {
                LoaderSwitch.Step = step =>
                {
                    if (step == "instance.json written")
                    {
                        LoaderSwitch.Step = null;
                        throw new InvalidOperationException("boom");
                    }
                };

                Assert.Throws<InvalidOperationException>(() => f.Enable());

                var (state, meta) = CopyMetadata.Read(f.Game);
                Assert.AreEqual(FolderState.Unmodded, state);
                Assert.AreEqual(f.Mirror.ReadSharedId(InPlaceFixture.Family), meta!.Id);
            }
        }

        [Test]
        public void Enable_HandLoaderNotWanted_NothingChanged()
        {
            using (var f = new InPlaceFixture())
            {
                f.AddHandLoader();
                var before = f.GameFiles();
                f.User.Answer = false;

                Assert.Throws<CancelledActionKraken>(() => f.Enable());

                CollectionAssert.AreEqual(before, f.GameFiles());
            }
        }

        [Test]
        public void Enable_ProxyCannotBeMoved_NothingChanged()
        {
            using (var f = new InPlaceFixture())
            {
                f.AddHandLoader();
                var before = f.GameFiles();
                LoaderSwitch.RenameFails = path => path.EndsWith("winhttp.dll");

                var kraken = Assert.Throws<InPlaceRefusedKraken>(() => f.Enable());

                Assert.AreEqual(ProblemCode.T12, kraken!.Problem.Code);
                CollectionAssert.AreEqual(before, f.GameFiles());
            }
        }

        [TestCase("other user"),
         TestCase("half installed"),
         TestCase("running"),
         TestCase("no toolkit"),
         TestCase("two installs"),
         TestCase("hand copy"),
         TestCase("updating"),
         TestCase("gone")]
        public void Enable_Refused_NothingWritten(string why)
        {
            using (var f = new InPlaceFixture())
            {
                var source = f.Source;
                string expected = "";
                switch (why)
                {
                    case "other user":
                        f.Xbox.FullName = null;
                        f.Manager.XboxSystem = f.Xbox;
                        expected = CKAN.Properties.Resources.XboxOtherUser;
                        break;
                    case "half installed":
                        File.Delete(f.InGame("UnityPlayer.dll"));
                        expected = CKAN.Properties.Resources.XboxStillInstalling;
                        break;
                    case "running":
                        f.Running = true;
                        expected = CKAN.Properties.Resources.XboxGameRunning;
                        break;
                    case "no toolkit":
                        // No toolkit for this game version
                        File.WriteAllText(f.InGame("MicrosoftGame.config"),
                                          WobblyLifeDirs.GameConfig("1.3.0.0"));
                        source = f.Source;
                        expected = CKAN.Properties.Resources.XboxNoToolkitYet;
                        break;
                    case "two installs":
                        FakeXboxSystem.Install(f.Drive, name: "Wobbly Life 2");
                        break;
                    case "hand copy":
                        var copy = Path.Combine(f.Root, "copy");
                        WobblyLifeDirs.MakeGamePass(copy);
                        source = new GameSource(source.Game, copy, GameSourceKind.Xbox);
                        expected = CKAN.Properties.Resources.XboxCopyOfGame;
                        break;
                    case "updating":
                        File.Delete(f.InGame("MicrosoftGame.config"));
                        expected = CKAN.Properties.Resources.XboxFileInUse;
                        break;
                    case "gone":
                        Directory.Delete(f.Game, true);
                        expected = CKAN.Properties.Resources.XboxFolderGone;
                        break;
                }
                var before = InPlaceFixture.Snapshot(f.Root);

                var kraken = Assert.Catch<Kraken>(() => f.Modding.Enable(source));

                if (why == "two installs")
                {
                    StringAssert.Contains("two places", kraken!.Message);
                }
                else
                {
                    StringAssert.StartsWith(expected, kraken!.Message);
                }
                CollectionAssert.AreEqual(before, InPlaceFixture.Snapshot(f.Root));
                DirectoryAssert.DoesNotExist(f.InGame("CWAN"));
            }
        }

        [TestCase("Enable"), TestCase("Unmod")]
        public void CantTellOrHandCopy_Refused(string what)
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Modded();
                var copy = Path.Combine(f.Root, "copy");
                InPlaceFixture.Copy(f.Game, copy);
                var handCopy = new CKAN.GameInstance(inst.Game, copy, "copy");
                File.Delete(f.InGame("MicrosoftGame.config"));
                var before = InPlaceFixture.Snapshot(f.Root);

                foreach (var target in new[] { inst, handCopy })
                {
                    Assert.Catch<Kraken>(() =>
                    {
                        if (what == "Unmod")
                        {
                            f.Modding.Unmod(target);
                        }
                        else
                        {
                            f.Modding.Enable(new GameSource((CKAN.Games.ICopyBasedGame)target.Game, target.GameDir,
                                                            GameSourceKind.Xbox));
                        }
                    });
                }

                CollectionAssert.AreEqual(before, InPlaceFixture.Snapshot(f.Root));
            }
        }

        [Test]
        public void Enable_PlainInstanceOfTheFolder_OneEntry()
        {
            using (var f = new InPlaceFixture())
            {
                // As cwan.5 to cwan.7 let players add it
                f.Manager.AddInstance(new CKAN.GameInstance(f.Source.Game, f.Game, "My game"));

                f.Enable();

                Assert.AreEqual("Wobbly Life (Xbox)", f.Manager.Instances.Keys.Single());
            }
        }

        [Test]
        public void Enable_Twice_SameInstance()
        {
            using (var f = new InPlaceFixture())
            {
                var first = f.Enable();
                var id = f.Id;

                Assert.AreSame(first, f.Enable());

                Assert.AreEqual(id, f.Id);
            }
        }

        [Test]
        public void Enable_DamagedInstanceJson_KeptAndSharedIdUsed()
        {
            using (var f = new InPlaceFixture())
            {
                var id = Guid.NewGuid();
                f.Mirror.WriteSharedId(InPlaceFixture.Family, id);
                InPlaceFixture.Write(f.InGame("CWAN/instance.json"), "{ cut off");

                f.Enable();

                Assert.AreEqual(id, f.Id);
                Assert.AreEqual("{ cut off",
                                File.ReadAllText(Directory.GetFiles(f.Mirror.DirFor(id), "instance.json",
                                                                    SearchOption.AllDirectories)
                                                          .Single()));
            }
        }

        [Test]
        public void Enable_UnreadableInstanceJson_Refused()
        {
            using (var f = new InPlaceFixture())
            {
                var json = f.InGame("CWAN/instance.json");
                InPlaceFixture.Write(json, "secret");
                using (new Permissions(json, "000", "644"))
                {
                    var kraken = Assert.Throws<InPlaceRefusedKraken>(() => f.Enable());

                    Assert.AreEqual(ProblemCode.T12, kraken!.Problem.Code);
                }
                Assert.AreEqual("secret", File.ReadAllText(json));
            }
        }

        [Test]
        public void Enable_ReadOnlyFolder_NotAllowedAndNothingLeft()
        {
            using (var f = new InPlaceFixture())
            {
                var before = f.GameFiles();
                using (new Permissions(f.Game, "555", "755"))
                {
                    var kraken = Assert.Throws<InPlaceRefusedKraken>(() => f.Enable());

                    Assert.AreEqual(ProblemCode.T5, kraken!.Problem.Code);
                }
                CollectionAssert.AreEqual(before, f.GameFiles());
                CollectionAssert.IsEmpty(Directory.GetDirectories(f.Game, "cwan-write-test-*"));
            }
        }

        [Test]
        public void UnmodAndAdoptSaves_SteamCopy_ThrowAndLeaveItAlone()
        {
            using (var f = new InPlaceFixture())
            {
                var dir = Path.Combine(f.Root, "steamcopy");
                WobblyLifeDirs.Make(dir);
                InPlaceFixture.Write(CopyMetadata.PathIn(dir), $@"{{ ""id"": ""{Guid.NewGuid()}"" }}");
                var inst = new CKAN.GameInstance(f.Source.Game, dir, "copy");
                var before = InPlaceFixture.Snapshot(f.Root);

                Assert.Throws<Kraken>(() => f.Modding.Unmod(inst));
                Assert.Throws<Kraken>(() => f.Modding.AdoptSaves(inst));

                CollectionAssert.AreEqual(before, InPlaceFixture.Snapshot(f.Root));
            }
        }

        [Test]
        public void Unmod_NotConfirmedOrRunning_NothingChanged()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Modded();
                var before = f.GameFiles();

                f.User.Answer = false;
                Assert.Throws<CancelledActionKraken>(() => f.Modding.Unmod(inst));
                f.User.Answer = true;
                f.Running = true;
                var kraken = Assert.Throws<InPlaceRefusedKraken>(() => f.Modding.Unmod(inst));

                Assert.AreEqual(ProblemCode.T7, kraken!.Problem.Code);
                CollectionAssert.AreEqual(before, f.GameFiles());
            }
        }

        [Test]
        public void NoCloudAccess_InTheSource()
        {
            var repo = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (repo != null && !Directory.Exists(Path.Combine(repo.FullName, "Core", "Instances")))
            {
                repo = repo.Parent;
            }
            Assume.That(repo, Is.Not.Null);
            var offenders = new[] { "Core", "GUI", "Cmdline", "ConsoleUI" }
                .SelectMany(d => Directory.GetFiles(Path.Combine(repo!.FullName, d), "*.cs",
                                                    SearchOption.AllDirectories))
                .Where(file => File.ReadAllText(file) is var text
                               && (text.Contains("wgs") || text.Contains("SystemAppData")));
            CollectionAssert.IsEmpty(offenders);
        }

        /// <summary>Change a file's permissions for a while; Linux only</summary>
        private sealed class Permissions : IDisposable
        {
            public Permissions(string path, string mode, string restore)
            {
                Assume.That(Platform.IsWindows, Is.False);
                this.path    = path;
                this.restore = restore;
                Chmod(mode);
            }

            public void Dispose() => Chmod(restore);

            private void Chmod(string mode)
            {
                using (var proc = Process.Start("chmod", $"{mode} \"{path}\""))
                {
                    proc!.WaitForExit();
                }
            }

            private readonly string path;
            private readonly string restore;
        }
    }
}
