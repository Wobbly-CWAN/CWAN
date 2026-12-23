using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Newtonsoft.Json.Linq;
using NUnit.Framework;

using CKAN;
using CKAN.CmdLine;
using CKAN.IO;
using CKAN.Instances;

using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>CWAN fork: the gaps the review of the installer's guard found</summary>
    [TestFixture]
    public class InPlaceGuardVerifyTests
    {
        [SetUp]
        public void SetUp()
        {
            fix = new InPlaceFixture();
        }

        [TearDown]
        public void TearDown()
        {
            fix.Dispose();
        }

        /// <summary>
        /// The rule's second half, without looking at how the guard does it: whenever the
        /// mods are on, the game is as it was before the change or as it is after it.
        /// </summary>
        [TestCase("install"), TestCase("update"), TestCase("remove")]
        public void Change_Crashes_LiveOnlyBeforeOrAfter(string what)
        {
            var inst   = fix.Modded();
            var before = Mods(fix.Root);

            var crashes = fix.Crashes(() => Change(inst, what));

            var after = Mods(fix.Root);
            CollectionAssert.AreNotEqual(before, after);
            foreach (var (step, copy) in crashes)
            {
                var root = copy.Directory.FullName;
                if (File.Exists(Path.Combine(InPlaceFixture.GameIn(root), "winhttp.dll")))
                {
                    var now = Mods(root);
                    Assert.IsTrue(now.SequenceEqual(before) || now.SequenceEqual(after), step);
                }
            }
        }

        [Test]
        public void CmdlineUpgrade_FailsAfterTheInstaller_OnWithTheOldFiles()
        {
            var inst   = fix.Modded();
            var before = Mods(fix.Root);
            fix.User.OnProgress = msg =>
            {
                if (msg == CKAN.Properties.Resources.ModuleInstallerDone)
                {
                    throw new IOException("after the installer, before the outer commit");
                }
            };

            ICommand upgrade = new Upgrade(fix.Manager, fix.RepoData, fix.User);
            Assert.AreEqual(Exit.ERROR, upgrade.RunCommand(inst, new UpgradeOptions()
            {
                modules = new List<string> { $"{GamePassCatalog.Toolkit}=0.4.11" },
            }));

            CollectionAssert.AreEqual(before, Mods(fix.Root));
            Assert.AreEqual(LoaderState.On, LoaderSwitch.State(inst));
            InPlaceFixture.AssertInvariant(fix.Root, null, "end");
        }

        [TestCase(false, ExpectedResult = true),
         TestCase(true,  ExpectedResult = false)]
        public bool MetadataUpdate_DamagedLoader_NotRecordedAsGood(bool damaged)
        {
            var inst   = fix.Modded();
            var dll    = fix.InGame(LoaderSwitch.LoaderDll);
            var loader = fix.Catalog.Module(GamePassCatalog.Loader, "6.0.0-be.2");
            if (damaged)
            {
                // Same size, so only the hash tells
                File.WriteAllBytes(dll, new byte[new FileInfo(dll).Length]);
            }
            HashSet<string>? dirs = null;

            // The window does this when only a mod's metadata changed
            Installer(inst).Upgrade(new[] { loader },
                                    new NetAsyncModulesDownloader(fix.User, fix.Manager.Cache!),
                                    ref dirs, fix.Registry(inst),
                                    skipFiles: new HashSet<CkanModule> { loader }, ConfirmPrompt: false);

            return LoaderSwitch.IsInPlace(fix.Game);
        }

        [TestCase(false), TestCase(true)]
        public void RegistrySaved_ModsOn_OldFileNeverHalfWritten(bool transaction)
        {
            var inst     = fix.Modded();
            var regMgr   = fix.Registry(inst);
            var registry = fix.InGame("CWAN/registry.json");
            var link     = Path.Combine(fix.Root, "old-registry");
            var old      = File.ReadAllText(registry);
            // Writing into the old file would change it under this name too
            HardLink.Create(registry, link);
            regMgr.registry.InstalledModule(GamePassCatalog.TestMod)!.AutoInstalled = true;

            using (var tx = transaction ? CkanTransaction.CreateTransactionScope() : null)
            {
                regMgr.Save(false);
                tx?.Complete();
            }

            Assert.AreEqual(old, File.ReadAllText(link));
            Assert.AreNotEqual(old, File.ReadAllText(registry));
            Assert.AreEqual((byte)'{', File.ReadAllBytes(registry)[0], "no byte order mark");
        }

        [Test]
        public void RegistrySaved_TransactionFails_OldOneBack()
        {
            var inst     = fix.Modded();
            var regMgr   = fix.Registry(inst);
            var registry = fix.InGame("CWAN/registry.json");
            var old      = File.ReadAllText(registry);
            regMgr.registry.InstalledModule(GamePassCatalog.TestMod)!.AutoInstalled = true;

            using (CkanTransaction.CreateTransactionScope())
            {
                regMgr.Save(false);
                Assert.AreNotEqual(old, File.ReadAllText(registry));
            }

            Assert.AreEqual(old, File.ReadAllText(registry));
        }

        [TestCase(true), TestCase(false)]
        public void OwnFileInTheWay_KeptOrRefused(bool answer)
        {
            var inst = fix.Modded();
            var mine = fix.InGame("BepInEx/plugins/LooseMod/LooseMod.dll");
            InPlaceFixture.Write(mine, "mine");
            fix.User.Headless = false;
            fix.User.Answer   = answer;

            if (answer)
            {
                fix.Install(inst, (GamePassCatalog.LooseMod, "1.0"));
                Assert.AreNotEqual("mine", File.ReadAllText(mine));
                Assert.AreEqual("mine", File.ReadAllText(Kept("LooseMod.dll")));
            }
            else
            {
                Assert.Throws<CancelledActionKraken>(
                    () => fix.Install(inst, (GamePassCatalog.LooseMod, "1.0")));
                Assert.AreEqual("mine", File.ReadAllText(mine));
            }
            StringAssert.Contains("safe folder", fix.User.Questions.Last());
            Assert.AreEqual(LoaderState.On, LoaderSwitch.State(inst));
        }

        /// <summary>A window has its own buttons for this question (T35)</summary>
        [TestCase(true), TestCase(false)]
        public void OwnFileInTheWay_AWindowAsksWithItsButtons(bool move)
        {
            var inst = fix.Modded();
            var mine = fix.InGame("BepInEx/plugins/LooseMod/LooseMod.dll");
            InPlaceFixture.Write(mine, "mine");
            var user = new Mover(move);
            var installer = new ModuleInstaller(inst, fix.Manager.Cache!, fix.Config, user);
            void install()
            {
                HashSet<string>? dirs = null;
                installer.InstallList(new[] { fix.Catalog.Module(GamePassCatalog.LooseMod, "1.0") },
                                      new RelationshipResolverOptions(inst.StabilityToleranceConfig),
                                      fix.Registry(inst), ref dirs, ConfirmPrompt: false);
            }

            if (move)
            {
                install();
            }
            else
            {
                Assert.Throws<CancelledActionKraken>(install);
                Assert.AreEqual("mine", File.ReadAllText(mine));
            }

            StringAssert.Contains("safe folder", user.Moves.Single());
            Assert.IsEmpty(user.Plain, "not the plain yes/no question");
        }

        private sealed class Mover : IUser, IMoveFilesAsker
        {
            public Mover(bool answer) => this.answer = answer;

            public readonly List<string> Moves = new List<string>();
            public readonly List<string> Plain = new List<string>();

            public bool MoveFiles(string question)
            {
                Moves.Add(question);
                return answer;
            }

            public bool Headless => false;
            public bool RaiseYesNoDialog(string question)
            {
                Plain.Add(question);
                return false;
            }
            public int RaiseSelectionDialog(string message, params object[] args) => 0;
            public void RaiseError(string message, params object[] args) { }
            public void RaiseProgress(string message, int percent) { }
            public void RaiseProgress(ByteRateCounter rateCounter) { }
            public void RaiseMessage(string message, params object[] args) { }

            private readonly bool answer;
        }

        [Test]
        public void OwnFileInTheWay_Crashes_NeverGone()
        {
            var inst = fix.Modded();
            InPlaceFixture.Write(fix.InGame("BepInEx/plugins/LooseMod/LooseMod.dll"), "mine");
            fix.User.Headless = false;

            foreach (var (step, copy) in fix.Crashes(
                         () => fix.Install(inst, (GamePassCatalog.LooseMod, "1.0"))))
            {
                Assert.IsTrue(Directory.GetFiles(copy.Directory.FullName, "LooseMod.dll",
                                                 SearchOption.AllDirectories)
                                       .Any(f => File.ReadAllText(f) == "mine"),
                              step);
            }
        }

        [Test]
        public void OwnDllOfTheSameMod_Kept()
        {
            var inst = fix.Modded();
            InPlaceFixture.Write(fix.InGame("BepInEx/plugins/ManualMod/ManualMod.dll"), "mine");
            fix.Registry(inst).ScanUnmanagedFiles();
            Assert.IsNotNull(fix.Registry(inst).registry.DllPath(GamePassCatalog.ManualMod));

            fix.Install(inst, (GamePassCatalog.ManualMod, "1.0"));

            Assert.AreEqual("mine", File.ReadAllText(Kept("ManualMod.dll")));
        }

        [Test]
        public void ChangedSettingsOfAMod_Removed_Kept()
        {
            var inst = fix.Modded();
            fix.Install(inst, (GamePassCatalog.SettingsMod, "1.0"));
            File.WriteAllText(fix.InGame("BepInEx/config/settings.cfg"), "volume = 2");
            HashSet<string>? dirs = null;

            Installer(inst).UninstallList(new[] { GamePassCatalog.SettingsMod }, ref dirs,
                                          fix.Registry(inst), false);

            Assert.AreEqual("volume = 2", File.ReadAllText(Kept("settings.cfg")));
        }

        [Test]
        public void JournalCantBeWritten_RefusedAndNothingChanged()
        {
            var inst = fix.Modded();
            // Writing the temporary file fails
            Directory.CreateDirectory(ChangeJournal.PathIn(fix.Game) + ".tmp");
            var before = fix.GameFiles();

            var kraken = Assert.Throws<InPlaceRefusedKraken>(
                () => fix.Install(inst, (GamePassCatalog.LooseMod, "1.0")));

            StringAssert.Contains("Nothing was changed", kraken!.Message);
            CollectionAssert.AreEqual(before, fix.GameFiles());
        }

        [TestCase("missing",   ProblemCode.T34),
         TestCase("unmodded",  ProblemCode.T34),
         TestCase("damaged",   ProblemCode.T23),
         TestCase("hand copy", ProblemCode.T28),
         TestCase("no answer", ProblemCode.T12)]
        public void NotTheModdedGame_EveryChangeRefused(string what, ProblemCode expected)
        {
            var inst = fix.Modded();
            var json = CopyMetadata.PathIn(fix.Game);
            switch (what)
            {
                case "missing":
                    File.Delete(json);
                    break;
                case "unmodded":
                    var meta = CopyMetadata.Load(fix.Game)!;
                    meta.Unmodded = true;
                    meta.Save(fix.Game);
                    break;
                case "damaged":
                    File.WriteAllText(json, "{");
                    break;
                case "hand copy":
                    fix.Manager.XboxSystem = new FakeXboxSystem();
                    break;
                case "no answer":
                    InPlaceRules.FolderAt = null;
                    break;
            }
            var before = fix.GameFiles();

            foreach (var change in new[] { "install", "update", "remove" })
            {
                Assert.AreEqual(expected,
                                Assert.Throws<InPlaceRefusedKraken>(() => Change(inst, change))!.Problem.Code,
                                change);
            }
            if (what is "missing" or "damaged")
            {
                // Without its instance.json the protection isn't whole, so the mods are
                // switched off, as at CWAN's next start. Nothing else changes.
                before[LoaderSwitch.ParkedPath] = before["winhttp.dll"];
                before.Remove("winhttp.dll");
            }
            CollectionAssert.AreEqual(before, fix.GameFiles());
        }

        [TestCase("winhttp.dll "), TestCase("winhttp.dll.")]
        public void PathFor_NameThatWindowsTrims_Parked(string name)
        {
            var inst = fix.Enable();
            StringAssert.EndsWith(LoaderSwitch.ParkedPath, LoaderSwitch.PathFor(inst, name));
        }

        private void Change(CKAN.GameInstance inst, string what)
        {
            HashSet<string>? dirs = null;
            switch (what)
            {
                case "install":
                    fix.Install(inst, (GamePassCatalog.LooseMod, "1.0"));
                    break;
                case "update":
                    fix.Upgrade(inst, GamePassCatalog.TestMod, "1.1");
                    break;
                case "remove":
                    Installer(inst).UninstallList(new[] { GamePassCatalog.TestMod }, ref dirs,
                                                  fix.Registry(inst), false);
                    break;
            }
        }

        private ModuleInstaller Installer(CKAN.GameInstance inst)
            => new ModuleInstaller(inst, fix.Manager.Cache!, fix.Config, fix.User);

        private string Kept(string name)
            => Directory.GetFiles(Path.Combine(fix.Mirror.DirFor(fix.Id), "kept"), name,
                                  SearchOption.AllDirectories).Single();

        /// <summary>The mods' files and what the registry on disk says is installed</summary>
        private static string[] Mods(string root)
        {
            var game = InPlaceFixture.GameIn(root);
            return InPlaceFixture.Snapshot(game)
                       .Where(kv => !kv.Key.StartsWith("CWAN/"))
                       .Select(kv => $"{kv.Key} {kv.Value}")
                       .Concat(((JObject)JObject.Parse(File.ReadAllText(Path.Combine(game, "CWAN", "registry.json")))
                                    ["installed_modules"]!)
                                   .Properties()
                                   .Select(p => $"{p.Name} {p.Value["source_module"]?["version"]}"))
                       .ToArray();
        }

        private InPlaceFixture fix = null!;
    }
}
