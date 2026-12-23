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
    /// CWAN fork: a player's BepInEx.cfg in a game modded in place is never lost, and one
    /// the player didn't change follows the loader
    /// </summary>
    [TestFixture]
    public class InPlaceSettingsTests
    {
        private const string Old = "6.0.0-be.2";
        private const string New = "6.0.0-be.1";

        private static readonly string Mine =
            GamePassCatalog.LoaderCfg(Old).Replace("Enabled = false", "Enabled = true");

        [SetUp]
        public void SetUp()
        {
            f    = new InPlaceFixture();
            inst = f.Modded();
        }

        [TearDown]
        public void TearDown()
        {
            f.Dispose();
        }

        private string Cfg    => f.InGame("BepInEx/config/BepInEx.cfg");
        private string Player => f.InGame("CWAN/BepInEx.cfg.player");
        private string Kept   => Path.Combine(f.Mirror.DirFor(f.Id), "kept");

        private IEnumerable<string> KeptFiles()
            => Directory.Exists(Kept)
                   ? Directory.EnumerateFiles(Kept, "*", SearchOption.AllDirectories)
                   : Enumerable.Empty<string>();

        [Test]
        public void Changed_LoaderUpdated_PlayersFileStays()
        {
            File.WriteAllText(Cfg, Mine);

            f.Upgrade(inst, GamePassCatalog.Loader, New);

            Assert.AreEqual(Mine, File.ReadAllText(Cfg));
            FileAssert.DoesNotExist(Player);
            Assert.AreEqual(LoaderState.On, LoaderSwitch.State(inst));

            // The shipped file is the new one now, so this still counts as changed
            f.Upgrade(inst, GamePassCatalog.Loader, Old);
            Assert.AreEqual(Mine, File.ReadAllText(Cfg));
        }

        [TestCase(false), TestCase(true)]
        public void Unchanged_LoaderUpdated_Replaced(bool rewrittenByBepInEx)
        {
            if (rewrittenByBepInEx)
            {
                File.WriteAllText(Cfg, "## Settings file was created by BepInEx\n\n"
                                       + File.ReadAllText(Cfg)
                                       + "\n[Preloader]\n\n## Comment\n# Setting type: String\n"
                                       + "# Default value: MonoBehaviour\nType = MonoBehaviour\n");
            }

            f.Upgrade(inst, GamePassCatalog.Loader, New);

            Assert.AreEqual(GamePassCatalog.LoaderCfg(New), File.ReadAllText(Cfg));
            FileAssert.DoesNotExist(Player);
        }

        [Test]
        public void EntryBepInExAdded_NotAtItsDefault_Kept()
        {
            var mine = File.ReadAllText(Cfg)
                       + "\n[Preloader]\n\n# Default value: MonoBehaviour\nType = Camera\n";
            File.WriteAllText(Cfg, mine);

            f.Upgrade(inst, GamePassCatalog.Loader, New);

            Assert.AreEqual(mine, File.ReadAllText(Cfg));
        }

        /// <summary>E.g. an Xbox repair: without it nobody can tell what was shipped</summary>
        [Test]
        public void ShippedFileLost_PlayersFileNeverTakenForIt()
        {
            File.Delete(f.InGame("CWAN/BepInEx.cfg.shipped"));
            File.WriteAllText(Cfg, Mine);

            f.Install(inst, (GamePassCatalog.LooseMod, "1.0"));
            f.Upgrade(inst, GamePassCatalog.Loader, New);

            Assert.AreEqual(Mine, File.ReadAllText(Cfg));
        }

        [Test]
        public void Changed_AllRemovedAndInstalledAgain_PlayersFileBack()
        {
            File.WriteAllText(Cfg, Mine);
            HashSet<string>? dirs = null;
            new ModuleInstaller(inst, f.Manager.Cache!, f.Config, f.User)
                .UninstallList(new[] { GamePassCatalog.TestMod, GamePassCatalog.Toolkit,
                                       GamePassCatalog.Loader },
                               ref dirs, f.Registry(inst), false);
            Assert.AreEqual(Mine, File.ReadAllText(Player));

            f.Install(inst, (GamePassCatalog.Loader, New), (GamePassCatalog.Toolkit, "0.4.10"));

            Assert.AreEqual(Mine, File.ReadAllText(Cfg));
            FileAssert.DoesNotExist(Player);
        }

        [Test]
        public void RolledBack_PlayersFileAndShippedAsBefore()
        {
            File.WriteAllText(Cfg, Mine);
            var shipped = File.ReadAllText(f.InGame("CWAN/BepInEx.cfg.shipped"));

            using (LoaderGuard.Begin(inst, f.Registry(inst), GuardOperation.Change, f.Mirror))
            using (CkanTransaction.CreateTransactionScope())
            {
                f.Upgrade(inst, GamePassCatalog.Loader, New);
            }

            Assert.AreEqual(Mine, File.ReadAllText(Cfg));
            FileAssert.DoesNotExist(Player);
            Assert.AreEqual(shipped, File.ReadAllText(f.InGame("CWAN/BepInEx.cfg.shipped")));
        }

        /// <summary>
        /// The rule: after a crash at any step the player's file is there, or its copy,
        /// and the next guard puts it back
        /// </summary>
        [Test]
        public void Changed_LoaderUpdateCrashes_NeverLost()
        {
            File.WriteAllText(Cfg, Mine);

            var crashes = f.Crashes(() => f.Upgrade(inst, GamePassCatalog.Loader, New));

            foreach (var what in new[] { "settings set aside", "shipped settings stored",
                                         "settings put back", "settings copy deleted" })
            {
                Assert.IsTrue(crashes.Any(c => c.step.EndsWith(what)), what);
            }
            foreach (var (step, copy) in crashes)
            {
                var root = copy.Directory.FullName;
                var game = InPlaceFixture.GameIn(root);
                string?  read(string rel) => File.Exists(Path.Combine(game, rel))
                                                 ? File.ReadAllText(Path.Combine(game, rel))
                                                 : null;
                Assert.IsTrue(read("CWAN/BepInEx.cfg.player") == Mine
                              || read("BepInEx/config/BepInEx.cfg") == Mine, step);

                using (var config = new FakeConfiguration(new List<Tuple<string, string, string>>(),
                                                          null, Path.Combine(root, "downloads")))
                using (var manager = f.NewManager(root, config))
                {
                    var after = new CKAN.GameInstance(inst.Game, game, "after");
                    var reg   = RegistryManager.Instance(after, f.RepoData, f.Repos);
                    using (LoaderGuard.Begin(after, reg, GuardOperation.Recover, f.Mirror))
                    {
                    }
                    if (LoaderSettings.Loader(reg.registry) != null)
                    {
                        Assert.AreEqual(Mine, read("BepInEx/config/BepInEx.cfg"), step);
                    }
                    else
                    {
                        Assert.AreEqual(Mine, read("CWAN/BepInEx.cfg.player"), step);
                    }
                    reg.Dispose();
                }
            }
        }

        /// <summary>A copy left by an unfinished change, and newer edits</summary>
        [Test]
        public void CopyThereAndFileChangedSince_BothKept()
        {
            File.WriteAllText(Player, Mine);
            var newer = Mine.Replace("Enabled = true", "Enabled = maybe");
            File.WriteAllText(Cfg, newer);

            f.Install(inst, (GamePassCatalog.LooseMod, "1.0"));

            Assert.AreEqual(Mine, File.ReadAllText(Cfg));
            CollectionAssert.AreEqual(new[] { newer }, KeptFiles().Select(File.ReadAllText));
        }

        [Test]
        public void CopyCantBeMade_ChangeRefusedAndNothingChanged()
        {
            File.WriteAllText(Cfg, Mine);
            Directory.CreateDirectory(Player);
            var before = f.GameFiles();
            before.Remove("CWAN/BepInEx.cfg.player.tmp");

            var kraken = Assert.Throws<InPlaceRefusedKraken>(
                () => f.Upgrade(inst, GamePassCatalog.Loader, New));

            Assert.Contains(kraken!.Problem.Code, new[] { ProblemCode.T5, ProblemCode.T12 });
            var after = f.GameFiles();
            after.Remove("CWAN/BepInEx.cfg.player.tmp");
            CollectionAssert.AreEqual(before, after);
        }

        [TestCase(false), TestCase(true)]
        public void Unmod_PlayersFileKept(bool copyThere)
        {
            var shipped = File.ReadAllText(Cfg);
            File.WriteAllText(copyThere ? Player : Cfg, Mine);
            var kept = Kept;
            RegistryManager.DisposeAll();

            f.Modding.Unmod(inst);

            var found = Directory.EnumerateFiles(kept, "BepInEx.cfg*", SearchOption.AllDirectories)
                                 .ToDictionary(p => Path.GetFileName(p), File.ReadAllText);
            Assert.AreEqual(Mine, found["BepInEx.cfg"]);
            Assert.AreEqual(1, found.Count, "the shipped file isn't the player's");
            Assert.AreNotEqual(shipped, Mine);
        }

        [Test]
        public void Unmod_CopyAndNewerEdits_BothKept()
        {
            var newer = Mine.Replace("Enabled = true", "Enabled = maybe");
            File.WriteAllText(Player, Mine);
            File.WriteAllText(Cfg, newer);
            var kept = Kept;
            RegistryManager.DisposeAll();

            f.Modding.Unmod(inst);

            var found = Directory.EnumerateFiles(kept, "BepInEx.cfg*", SearchOption.AllDirectories)
                                 .ToDictionary(p => Path.GetFileName(p), File.ReadAllText);
            Assert.AreEqual(Mine, found["BepInEx.cfg"]);
            Assert.AreEqual(newer, found["BepInEx.cfg.newer"]);
        }

        private InPlaceFixture    f    = null!;
        private CKAN.GameInstance inst = null!;
    }
}
