using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using NUnit.Framework;

using CKAN;
using CKAN.Instances;
using CKAN.Versioning;

using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>CWAN fork: what each row of the games list says and does</summary>
    [TestFixture]
    public class GameListModelTests
    {
        private const string Toolkit = "BepInEx/plugins/ModdingToolkit/ModdingToolkit.dll";

        [SetUp]
        public void SetUp()
        {
            f = new InPlaceFixture();
            f.Manager.XboxSystem = f.Xbox;
        }

        [TearDown]
        public void TearDown()
        {
            GameListModel.BeforeRow  = null;
            LoaderSwitch.RenameFails = null;
            RegistryManager.DisposeAll();
            foreach (var disposable in Enumerable.Reverse(toDispose))
            {
                disposable.Dispose();
            }
            toDispose.Clear();
            f.Dispose();
        }

        [Test]
        public void XboxSource_Ready_AddMods()
        {
            var row = Rows().Single();

            Assert.AreEqual(GameRowKind.Source, row.Kind);
            Assert.AreEqual("Wobbly Life (Xbox app)", row.Title);
            Assert.AreEqual("1.2.0.0", row.Version);
            Assert.AreEqual("No mods, version 1.2.0.0", row.Status);
            Assert.AreEqual(GameRowAction.ModInPlace, row.Primary);
            Assert.AreEqual(f.Game, row.Folder);
            Assert.IsNotNull(row.Source);
            Assert.IsNull(row.Instance);
            AssertNothing(row);
        }

        [Test]
        public void XboxSource_StillInstalling_LookAgain()
        {
            File.Delete(f.InGame("GameAssembly.dll"));
            f.Manager.ForgetXboxInstalls();

            var row = Rows().Single();

            Assert.AreEqual("Wobbly Life is still installing or updating. Wait until the Xbox app says it's done, then press Look again.",
                            row.Status);
            Assert.AreEqual(GameRowAction.LookAgain, row.Primary);
        }

        [Test]
        public void XboxSource_SomeoneElses_LookAgain()
        {
            f.Xbox.FullName = null;
            f.Manager.ForgetXboxInstalls();

            var row = Rows().Single();

            Assert.AreEqual(CKAN.Properties.Resources.XboxOtherUser, row.Status);
            Assert.AreEqual(GameRowAction.LookAgain, row.Primary);
        }

        [Test]
        public void XboxSource_PickedByHand_NeverAddedByYou()
        {
            f.Manager.AddSource(f.Game);

            var row = Rows().Single();

            Assert.AreEqual("Wobbly Life (Xbox app)", row.Title);
        }

        /// <summary>Old CWAN let players add the folder as a plain instance</summary>
        [Test]
        public void XboxSource_WithAPlainEntry_OneRow()
        {
            f.Manager.AddInstance(new CKAN.GameInstance(f.Source.Game, f.Game, "added by hand"));

            var row = Rows().Single();

            Assert.AreEqual(GameRowAction.ModInPlace, row.Primary);
        }

        [TestCase("one mod", "On: 1 mod, version 1.2.0.0", GameRowAction.Open, true),
         TestCase("two mods", "On: 2 mods, version 1.2.0.0", GameRowAction.Open, true),
         TestCase("no mods", "No mods, version 1.2.0.0", GameRowAction.Open, true),
         TestCase("first install", "Almost ready: CWAN still has to download Modding Toolkit.",
                  GameRowAction.Finish, true),
         TestCase("interrupted", "Mods are off. Press Finish to turn them back on.",
                  GameRowAction.Finish, true),
         TestCase("unmodding", "CWAN hasn't finished removing the mods. The game already works normally.",
                  GameRowAction.Finish, false),
         TestCase("broken", "Mods are off. Open the game here to turn them back on.",
                  GameRowAction.Open, true),
         TestCase("stuck", "Please don't start the game yet. Open it here to see why.",
                  GameRowAction.Open, false)]
        public void InPlace_EachState(string state, string status, GameRowAction primary, bool unmod)
        {
            Make(state);

            var row = Rows().Single();

            Assert.AreEqual(GameRowKind.InPlace, row.Kind);
            Assert.AreEqual(status, row.Status);
            Assert.AreEqual(primary, row.Primary);
            Assert.AreEqual(unmod, row.CanUnmod);
            Assert.IsTrue(row.CanRename);
            Assert.IsFalse(row.CanForget, "nobody would look after the mods");
            Assert.AreEqual("1.2.0.0", row.Version);
            Assert.AreEqual(f.Game, row.Folder);
            Assert.IsNotNull(row.Instance);
            Assert.IsNotNull(row.Source, "it takes its source's place");
            Assert.IsNotNull(row.Meta);
        }

        [Test]
        public void Rows_WriteNothingAndTakeNoLock()
        {
            Make("one mod");
            RegistryManager.DisposeAll();
            var before = f.GameFiles();

            Rows();

            CollectionAssert.AreEqual(before, f.GameFiles());
            FileAssert.DoesNotExist(f.InGame("CWAN/registry.locked"));
        }

        [Test]
        public void InPlace_RegistryCantBeRead_OnlyThatRowSaysSo()
        {
            Make("one mod");
            using (var steam = new SteamFixture())
            {
                f.Manager.AddSource(steam.GameDir);
                RegistryManager.DisposeAll();
                File.WriteAllText(f.InGame("CWAN/registry.json"), "{ cut");

                var rows = Rows();

                Assert.AreEqual(2, rows.Count);
                Assert.AreEqual("Mods are off. Open the game here to turn them back on.",
                                rows[0].Status);
                Assert.AreEqual(GameRowAction.Open, rows[0].Primary);
                Assert.AreEqual(GameRowAction.MakeCopy, rows[1].Primary);
            }
        }

        [TestCase(true), TestCase(false)]
        public void Row_Fails_OnlyThatRowSaysSo(bool instance)
        {
            if (instance)
            {
                Make("one mod");
            }
            using (var steam = new SteamFixture())
            {
                f.Manager.AddSource(steam.GameDir);
                GameListModel.BeforeRow = dir =>
                {
                    if (dir == f.Game)
                    {
                        throw new IOException("nobody can tell");
                    }
                };

                var rows = Rows();

                Assert.AreEqual(2, rows.Count);
                Assert.AreEqual("Windows is using a file CWAN needs.", rows[0].Status);
                Assert.AreEqual(GameRowAction.Open, rows[0].Primary);
                Assert.IsFalse(rows[0].CanForget);
                Assert.AreEqual("Original game, not modded", rows[1].Status);
            }
        }

        [Test]
        public void HandCopy_NoButton()
        {
            var copy = Path.Combine(f.Root, "elsewhere");
            InPlaceFixture.Copy(f.Game, copy);
            f.Manager.AddSource(copy);

            var rows = Rows();

            Assert.AreEqual(2, rows.Count);
            Assert.AreEqual("Wobbly Life (added)", rows[1].Title);
            Assert.AreEqual(CKAN.Properties.Resources.XboxCopyOfGame, rows[1].Status);
            Assert.AreEqual(GameRowAction.None, rows[1].Primary);
        }

        /// <summary>As made by an older CWAN, which didn't know the Xbox game</summary>
        [Test]
        public void CopyWithTheXboxFile_NoButton()
        {
            var copy = Path.Combine(f.Root, "elsewhere");
            InPlaceFixture.Copy(f.Game, copy);
            Directory.CreateDirectory(Path.Combine(copy, "CWAN"));
            new CopyMetadata() { SourcePath = f.Game, Version = "1.2.0.0" }.Save(copy);
            f.Manager.AddInstance(new CKAN.GameInstance(f.Source.Game, copy, "old copy"));

            var rows = Rows();

            var row = rows.Single(r => r.Folder != f.Game);
            Assert.AreEqual(GameRowKind.Copy, row.Kind);
            Assert.AreEqual(CKAN.Properties.Resources.XboxCopyOfGame, row.Status);
            Assert.AreEqual(GameRowAction.None, row.Primary);
            Assert.IsTrue(row.CanForget);
            Assert.IsFalse(row.CanUnmod);
        }

        [TestCase(false), TestCase(true)]
        public void Unavailable_KeptAndLookAgain(bool mirrored)
        {
            f.Modded();
            var id = f.Id;
            RegistryManager.DisposeAll();
            Directory.Move(f.Drive, f.Drive + "-unplugged");
            var manager = f.NewManager(f.Root, f.Config);
            toDispose.Add(manager);
            if (!mirrored)
            {
                Directory.Delete(f.Mirror.DirFor(id), true);
            }

            var row = GameListModel.Rows(manager, f.RepoData).Single();

            Assert.AreEqual(GameRowKind.Unavailable, row.Kind);
            Assert.AreEqual(mirrored ? CKAN.Properties.Resources.XboxFolderGoneRemoved
                                     : CKAN.Properties.Resources.GameRowFolderGone,
                            row.Status);
            Assert.AreEqual(GameRowAction.LookAgain, row.Primary);
            Assert.IsFalse(row.CanUnmod);
            Assert.IsFalse(row.CanRename);
            // Only what is known as a game modded in place is kept from being forgotten
            Assert.AreEqual(!mirrored, row.CanForget);
        }

        [Test]
        public void SteamOnly_AsBefore()
        {
            using (var steam = new SteamFixture())
            {
                var game   = steam.Manager.FindSources().Single().Game;
                var copies = new[] { "b copy", "a copy" }.Select(name =>
                {
                    var dir = Path.Combine(f.Root, name);
                    InPlaceFixture.Copy(steam.GameDir, dir);
                    Directory.CreateDirectory(Path.Combine(dir, "CWAN"));
                    new CopyMetadata()
                    {
                        SourcePath            = steam.GameDir,
                        Version               = name == "a copy" ? "1.2.0.0" : "1.1.0.0",
                        BuildHash             = WobblyLifeDirs.BuildHash,
                        PendingToolkitInstall = name == "b copy",
                    }.Save(dir);
                    var inst = new CKAN.GameInstance(game, dir, name);
                    steam.Manager.AddInstance(inst);
                    return inst;
                }).ToArray();

                var rows = GameListModel.Rows(steam.Manager, f.RepoData);

                CollectionAssert.AreEqual(new[] { "Wobbly Life (Steam)", "a copy", "b copy" },
                                          rows.Select(r => r.Title));
                CollectionAssert.AreEqual(new[]
                                          {
                                              "Original game, not modded",
                                              "Same version as the original",
                                              "Update available: 1.2.0.0 (build e212af2372d); ModdingToolkit not installed yet",
                                          },
                                          rows.Select(r => r.Status));
                CollectionAssert.AreEqual(new[]
                                          {
                                              "1.2.0.0 (build e212af2372d)",
                                              "1.2.0.0 (build e212af2372d)",
                                              "1.1.0.0 (build e212af2372d)",
                                          },
                                          rows.Select(r => r.Version));
                CollectionAssert.AreEqual(new[] { GameRowAction.MakeCopy, GameRowAction.Open, GameRowAction.Open },
                                          rows.Select(r => r.Primary));
                Assert.IsTrue(rows.Skip(1).All(r => r.Source != null && r.CanForget && r.CanRename
                                                    && !r.CanUnmod && r.Kind == GameRowKind.Copy));
                RegistryManager.DisposeAll();
            }
        }

        private static void AssertNothing(GameRow row)
        {
            Assert.IsFalse(row.CanUnmod);
            Assert.IsFalse(row.CanRename);
            Assert.IsFalse(row.CanForget);
        }

        private void Make(string state)
        {
            switch (state)
            {
                case "first install":
                    f.Enable();
                    break;

                case "no mods":
                    CopyToolkit.MarkDone(f.Enable());
                    break;

                default:
                    var inst = f.Modded();
                    switch (state)
                    {
                        case "two mods":
                            f.Install(inst, (GamePassCatalog.LooseMod, "1.0"));
                            break;

                        case "interrupted":
                            new ChangeJournal() { Operation = ChangeOperation.Change }.Save(f.Game);
                            break;

                        case "unmodding":
                            new ChangeJournal() { Operation = ChangeOperation.Unmod }.Save(f.Game);
                            break;

                        case "broken":
                            File.Delete(f.InGame(Toolkit));
                            break;

                        case "stuck":
                            File.Delete(f.InGame(Toolkit));
                            LoaderSwitch.RenameFails = _ => true;
                            Assert.AreEqual(OffResult.Stuck, LoaderSwitch.Off(f.Game, true));
                            break;
                    }
                    break;
            }
        }

        private IReadOnlyList<GameRow> Rows()
            => GameListModel.Rows(f.Manager, f.RepoData);

        private          InPlaceFixture    f         = null!;
        private readonly List<IDisposable> toDispose = new List<IDisposable>();
    }
}
