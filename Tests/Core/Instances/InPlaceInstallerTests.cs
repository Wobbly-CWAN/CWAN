using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Transactions;

using NUnit.Framework;

using CKAN;
using CKAN.CmdLine;
using CKAN.IO;
using CKAN.Instances;

using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: the installer on a game modded in place. Every crash test stops after
    /// every change on disk and checks the rule on a copy of what was there.
    /// </summary>
    [TestFixture]
    public class InPlaceInstallerTests
    {
        [Test]
        public void FirstInstall_Crashes_NeverLiveWithoutProtection()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Enable();

                var crashes = f.Crashes(() => Assert.IsTrue(Toolkit(f, inst)));

                Check(crashes, "file written", "module installed", "registry saved",
                               "change done", "instance.json written", "record written",
                               "renamed to winhttp.dll", "journal deleted", "mirror registry written",
                               "mirror record written", "mirror state written");
                AssertOn(f, inst);
                Assert.IsFalse(CopyMetadata.Load(f.Game)!.PendingToolkitInstall);
                CollectionAssert.Contains(Installed(f, inst), $"{GamePassCatalog.Toolkit} 0.4.11");
                FileAssert.Exists(Path.Combine(f.Mirror.DirFor(f.Id), "registry.json"));
                // The registry says where the file belongs, not where it was written
                Assert.AreEqual(GamePassCatalog.Loader,
                                f.Registry(inst).registry.FileOwner("winhttp.dll")!.identifier);
                Assert.IsNull(f.Registry(inst).registry.FileOwner(LoaderSwitch.ParkedPath));
            }
        }

        [Test]
        public void InstallAndRemove_Il2CppLoader_DotnetFolderComesAndGoes()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Enable();

                f.Install(inst, (GamePassCatalog.Toolkit, "0.4.10"));
                FileAssert.Exists(f.InGame("dotnet/coreclr.dll"));
                Do(f, inst, "remove everything");

                DirectoryAssert.DoesNotExist(f.InGame("dotnet"));
            }
        }

        [TestCase("install"),
         TestCase("update a mod"),
         TestCase("update toolkit and loader"),
         TestCase("replace"),
         TestCase("remove a mod"),
         TestCase("remove everything")]
        public void Change_Crashes_NeverLiveWithoutProtection(string what)
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Enable();
                f.Install(inst, (GamePassCatalog.Loader,  "6.0.0-be.1"),
                                (GamePassCatalog.Toolkit, "0.4.10"),
                                (GamePassCatalog.TestMod, "1.0"));
                AssertOn(f, inst);
                var proxy = File.ReadAllText(f.InGame("winhttp.dll"));

                var crashes = f.Crashes(() => Do(f, inst, what));

                // The loader is off from the first change to the last
                var off = crashes.FindIndex(c => c.step.EndsWith("renamed to winhttp.dll.off"));
                Assert.GreaterOrEqual(off, 0);
                foreach (var (step, copy) in crashes.Skip(off)
                                                    .TakeWhile(c => !c.step.EndsWith("renamed to winhttp.dll")))
                {
                    FileAssert.DoesNotExist(Path.Combine(InPlaceFixture.GameIn(copy.Directory.FullName),
                                                         "winhttp.dll"),
                                            step);
                }
                Check(crashes, "registry saved", "change done");
                var installed = Installed(f, inst);
                if (what == "remove everything")
                {
                    CollectionAssert.IsEmpty(installed);
                    FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
                    FileAssert.DoesNotExist(f.InGame(LoaderSwitch.ParkedPath));
                    Assert.AreEqual(LoaderState.NoMods, LoaderSwitch.State(inst));
                    FileAssert.DoesNotExist(Path.Combine(f.Mirror.DirFor(f.Id), "protection.json"));
                }
                else
                {
                    AssertOn(f, inst);
                }
                if (what == "update toolkit and loader")
                {
                    Assert.AreNotEqual(proxy, File.ReadAllText(f.InGame("winhttp.dll")));
                    CollectionAssert.Contains(installed, $"{GamePassCatalog.Toolkit} 0.4.11");
                    CollectionAssert.Contains(installed, $"{GamePassCatalog.Loader} 6.0.0-be.2");
                }
            }
        }

        // CWAN fork: a new mod that needs a newer loader brings it along
        [Test]
        public void Install_NewModNeedsNewerLoader_BringsItAlong()
        {
            using (var f = new InPlaceFixture("6.0.0-be.2"))
            {
                var inst = f.Enable();
                f.Install(inst, (GamePassCatalog.Loader,  "6.0.0-be.1"),
                                (GamePassCatalog.Toolkit, "0.4.10"));
                var regMgr = f.Registry(inst);
                var module = regMgr.registry.AvailableByIdentifier(GamePassCatalog.TestMod)
                                            .First(m => m.version.ToString() == "1.1");
                HashSet<string>? dirs = null;

                Installer(f, inst).InstallWithNeededUpdates(
                    new[] { module },
                    RelationshipResolverOptions.DependsOnlyOpts(inst.StabilityToleranceConfig),
                    regMgr, ref dirs);

                AssertOn(f, inst);
                CollectionAssert.AreEquivalent(
                    new[]
                    {
                        $"{GamePassCatalog.Loader} 6.0.0-be.2",
                        $"{GamePassCatalog.Toolkit} 0.4.10",
                        $"{GamePassCatalog.TestMod} 1.1",
                    },
                    Installed(f, inst));
            }
        }

        // CWAN fork: the window tries again with the same sets after a failed download.
        // What the first try installed and rolled back must not be skipped then.
        [TestCase(GamePassCatalog.TestMod,  "1.1", GamePassCatalog.Loader,  "6.0.0-be.2"),
         TestCase(GamePassCatalog.TestMod,  "1.1", GamePassCatalog.LooseMod, "1.0"),
         TestCase(GamePassCatalog.LooseMod, "1.0", GamePassCatalog.Loader,  "6.0.0-be.2")]
        public void Upgrade_AgainAfterFailedDownload_NothingSkipped(string failing, string failingVersion,
                                                                    string other,   string otherVersion)
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Enable();
                f.Install(inst, (GamePassCatalog.Loader,  "6.0.0-be.1"),
                                (GamePassCatalog.Toolkit, "0.4.10"),
                                (GamePassCatalog.TestMod, "1.0"));
                var regMgr    = f.Registry(inst);
                var fails     = f.Catalog.Module(failing, failingVersion);
                var mods      = new[] { fails, f.Catalog.Module(other, otherVersion) };
                var skipFiles = new HashSet<CkanModule>();
                HashSet<string>? dirs = null;
                void Upgrade() => Installer(f, inst).Upgrade(
                                      mods, new NetAsyncModulesDownloader(f.User, f.Manager.Cache!),
                                      ref dirs, regMgr, skipFiles: skipFiles, ConfirmPrompt: false);
                f.Manager.Cache!.Purge(fails);
                using (f.Catalog.Offline(failing))
                {
                    Assert.Throws<ModuleDownloadErrorsKraken>(Upgrade);
                }
                f.Manager.Cache!.Store(fails, f.Catalog.Zip(fails), null);

                Upgrade();

                AssertOn(f, inst);
                CollectionAssert.IsEmpty(skipFiles);
                CollectionAssert.IsSubsetOf(mods.Select(m => m.ToString()), Installed(f, inst));
                Assert.AreEqual(mods.Any(m => m.identifier == GamePassCatalog.Loader)
                                    ? "loader 6.0.0-be.2"
                                    : "loader 6.0.0-be.1",
                                File.ReadAllText(f.InGame("BepInEx/core/BepInEx.Unity.IL2CPP.dll")));
            }
        }

        // CWAN fork: the installed loader is good enough and stays, although there's a newer one
        [TestCase(false), TestCase(true)]
        public void Upgrade_AutoInstalledLoaderStays_DownloadedModInstalled(bool cached)
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Enable();
                f.Install(inst, (GamePassCatalog.Loader,  "6.0.0-be.1"),
                                (GamePassCatalog.Toolkit, "0.4.10"));
                var regMgr  = f.Registry(inst);
                var toolkit = f.Catalog.Module(GamePassCatalog.Toolkit, "0.4.11");
                regMgr.registry.InstalledModule(GamePassCatalog.Loader)!.AutoInstalled = true;
                if (!cached)
                {
                    f.Manager.Cache!.Purge(toolkit);
                }
                HashSet<string>? dirs = null;

                Installer(f, inst).Upgrade(new[] { toolkit },
                                           new NetAsyncModulesDownloader(f.User, f.Manager.Cache!),
                                           ref dirs, regMgr, ConfirmPrompt: false);

                AssertOn(f, inst);
                CollectionAssert.AreEquivalent(new[]
                                               {
                                                   $"{GamePassCatalog.Loader} 6.0.0-be.1",
                                                   $"{GamePassCatalog.Toolkit} 0.4.11",
                                               },
                                               Installed(f, inst));
            }
        }

        // CWAN fork: a mod whose new version needs a newer loader brings it along
        [Test]
        public void Update_ModNeedsNewerLoader_BringsItAlong()
        {
            using (var f = new InPlaceFixture("6.0.0-be.2"))
            {
                var inst = f.Enable();
                f.Install(inst, (GamePassCatalog.Loader,  "6.0.0-be.1"),
                                (GamePassCatalog.Toolkit, "0.4.10"),
                                (GamePassCatalog.TestMod, "1.0"));
                var proxy  = File.ReadAllText(f.InGame("winhttp.dll"));
                var regMgr = f.Registry(inst);

                var updates = regMgr.registry.UpgradeableModulesWithNeeded(
                                  inst, new[] { GamePassCatalog.TestMod }, new HashSet<string>());

                // Toolkit 0.4.11 is there too, but nothing needs it
                CollectionAssert.AreEquivalent(
                    new[]
                    {
                        $"{GamePassCatalog.TestMod} 1.1 <- ",
                        $"{GamePassCatalog.Loader} 6.0.0-be.2 <- {GamePassCatalog.TestMod} 1.1",
                    },
                    updates.Select(t => $"{t.module} <- {string.Join(", ", t.neededBy.Select(m => m.ToString()))}"));
                HashSet<string>? dirs = null;
                Installer(f, inst).Upgrade(updates.Select(t => t.module).ToArray(),
                                           new NetAsyncModulesDownloader(f.User, f.Manager.Cache!),
                                           ref dirs, regMgr, ConfirmPrompt: false);

                AssertOn(f, inst);
                Assert.AreNotEqual(proxy, File.ReadAllText(f.InGame("winhttp.dll")));
                CollectionAssert.AreEquivalent(
                    new[]
                    {
                        $"{GamePassCatalog.Loader} 6.0.0-be.2",
                        $"{GamePassCatalog.Toolkit} 0.4.10",
                        $"{GamePassCatalog.TestMod} 1.1",
                    },
                    Installed(f, inst));
            }
        }

        [Test]
        public void Cancelled_OnAgainWithTheOldFiles()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Modded();
                var before = ModFiles(f);
                using (var cancel = new CancellationTokenSource())
                {
                    var installer = Installer(f, inst, cancel.Token);
                    installer.OneComplete += m => cancel.Cancel();
                    HashSet<string>? dirs = null;

                    var crashes = f.Crashes(() => Assert.Throws<CancelledActionKraken>(() =>
                        installer.InstallList(new[] { f.Catalog.Module(GamePassCatalog.LooseMod, "1.0"),
                                                      f.Catalog.Module(GamePassCatalog.EarlyMod, "1.0") },
                                              new RelationshipResolverOptions(inst.StabilityToleranceConfig),
                                              f.Registry(inst), ref dirs, ConfirmPrompt: false)));

                    Check(crashes, "file written", "change done");
                }
                AssertOn(f, inst);
                CollectionAssert.AreEqual(before, ModFiles(f));
            }
        }

        [Test]
        public void OuterTransactionRollsBack_OnAgainWithTheOldVersions()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Modded();
                var before = ModFiles(f);

                var crashes = f.Crashes(() =>
                {
                    // As the window, cwan upgrade and ConsoleUI do it
                    using var guard = LoaderGuard.Begin(inst, f.Registry(inst), GuardOperation.Change,
                                                        f.Mirror);
                    using (var transaction = CkanTransaction.CreateTransactionScope())
                    {
                        f.Upgrade(inst, GamePassCatalog.Toolkit, "0.4.11");
                        f.Install(inst, (GamePassCatalog.LooseMod, "1.0"));
                        // Still off: the transaction can roll back
                        FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
                    }
                });

                Check(crashes, "file written", "file deleted", "change done", "renamed to winhttp.dll");
                AssertOn(f, inst);
                CollectionAssert.AreEqual(before, ModFiles(f));
                CollectionAssert.Contains(Installed(f, inst), $"{GamePassCatalog.Toolkit} 0.4.10");
            }
        }

        [Test]
        public void CmdlineUpgrade_Crashes_NeverLiveWithoutProtection()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Modded();
                // It has a transaction of its own around the installer
                ICommand upgrade = new Upgrade(f.Manager, f.RepoData, f.User);

                var crashes = f.Crashes(() => upgrade.RunCommand(inst, new UpgradeOptions()
                {
                    modules = new List<string> { $"{GamePassCatalog.TestMod}=1.1" },
                }));

                CollectionAssert.IsEmpty(f.User.Errors);
                Check(crashes, "file written", "file deleted", "change done", "renamed to winhttp.dll");
                AssertOn(f, inst);
                CollectionAssert.Contains(Installed(f, inst), $"{GamePassCatalog.TestMod} 1.1");
            }
        }

        [Test]
        public void CmdlineModInPlace_Crashes_InstallsTheToolkit()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Enable();
                // The test catalog instead of the real one
                f.Registry(inst);
                var command = new CKAN.CmdLine.GameInstance(f.Manager, f.User);
                var exit = -1;

                var crashes = f.Crashes(() => exit = command.InstallInPlaceToolkit(inst, f.RepoData));

                Assert.AreEqual(Exit.OK, exit);
                Check(crashes, "file written", "change done", "renamed to winhttp.dll");
                AssertOn(f, inst);
            }
        }

        [Test]
        public void CmdlineModInPlace_Fails_SaysToRunAgainAndThatFinishes()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Enable();
                // The test catalog instead of the real one
                f.Registry(inst);
                var command = new CKAN.CmdLine.GameInstance(f.Manager, f.User);
                f.Running = true;

                Assert.AreEqual(Exit.ERROR, command.InstallInPlaceToolkit(inst, f.RepoData));
                CollectionAssert.AreEqual(new[] { CKAN.Properties.Resources.XboxGameRunning,
                                                  "Run this command again to finish." },
                                          f.User.Errors);
                FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
                f.Running = false;

                Assert.AreEqual(Exit.OK, command.InstallInPlaceToolkit(f.Enable(), f.RepoData));
                AssertOn(f, inst);
            }
        }

        [Test]
        public void OuterTransactionWithoutGuard_Throws()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Modded();
                var before = f.GameFiles();
                using (var transaction = CkanTransaction.CreateTransactionScope())
                {
                    Assert.Throws<InvalidOperationException>(
                        () => f.Install(inst, (GamePassCatalog.LooseMod, "1.0")));
                    Assert.Throws<InvalidOperationException>(
                        () => Do(f, inst, "remove a mod"));
                    Assert.Throws<InvalidOperationException>(
                        () => Do(f, inst, "update a mod"));
                }
                CollectionAssert.AreEqual(before, f.GameFiles());
            }
        }

        [Test]
        public void GameStartedBetweenTheChecks_RefusedAndPutBack()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Modded();
                var before = f.GameFiles();
                var looks = 0;
                LoaderGuard.RunningCheck = dir => ++looks > 1;

                var kraken = Assert.Throws<InPlaceRefusedKraken>(
                    () => f.Install(inst, (GamePassCatalog.LooseMod, "1.0")));

                Assert.AreEqual(ProblemCode.T7, kraken!.Problem.Code);
                CollectionAssert.AreEqual(before, f.GameFiles());
            }
        }

        [Test]
        public void ParkedProxy_CountsAsPresent()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Modded();
                Assert.AreEqual(OffResult.Parked, LoaderSwitch.Off(f.Game, false));

                Assert.IsTrue(f.Registry(inst).registry.InstalledModule(GamePassCatalog.Loader)!
                               .AllFilesExist(inst, new HashSet<string>()));
            }
        }

        private static void Do(InPlaceFixture f, CKAN.GameInstance inst, string what)
        {
            var regMgr = f.Registry(inst);
            HashSet<string>? dirs = null;
            switch (what)
            {
                case "install":
                    f.Install(inst, (GamePassCatalog.LooseMod, "1.0"));
                    break;
                case "update a mod":
                    f.Upgrade(inst, GamePassCatalog.TestMod, "1.1");
                    break;
                case "update toolkit and loader":
                    Installer(f, inst).Upgrade(new[] { f.Catalog.Module(GamePassCatalog.Loader,  "6.0.0-be.2"),
                                                       f.Catalog.Module(GamePassCatalog.Toolkit, "0.4.11") },
                                               new NetAsyncModulesDownloader(f.User, f.Manager.Cache!),
                                               ref dirs, regMgr, ConfirmPrompt: false);
                    break;
                case "replace":
                    Installer(f, inst).Replace(
                        new[] { new ModuleReplacement(f.Catalog.Module(GamePassCatalog.TestMod,  "1.0"),
                                                      f.Catalog.Module(GamePassCatalog.LooseMod, "1.0")) },
                        new RelationshipResolverOptions(inst.StabilityToleranceConfig),
                        new NetAsyncModulesDownloader(f.User, f.Manager.Cache!), ref dirs, regMgr);
                    break;
                case "remove a mod":
                    Installer(f, inst).UninstallList(new[] { GamePassCatalog.TestMod }, ref dirs, regMgr, false);
                    break;
                case "remove everything":
                    Installer(f, inst).UninstallList(regMgr.registry.InstalledModules
                                                                    .Where(m => !m.Module.IsDLC)
                                                                    .Select(m => m.identifier)
                                                                    .ToArray(),
                                                     ref dirs, regMgr, false);
                    break;
            }
        }

        private static bool Toolkit(InPlaceFixture f, CKAN.GameInstance inst)
            => CopyToolkit.Install(inst, f.Registry(inst), f.Manager.Cache!, f.Config, f.User,
                                   null, null);

        private static ModuleInstaller Installer(InPlaceFixture f, CKAN.GameInstance inst,
                                                 CancellationToken token = default)
            => new ModuleInstaller(inst, f.Manager.Cache!, f.Config, f.User, token);

        /// <summary>The rule at every step, and that the steps meant are among them</summary>
        private static void Check(List<(string step, TemporaryDirectory root)> crashes,
                                  params string[]                              expected)
        {
            foreach (var what in expected)
            {
                Assert.IsTrue(crashes.Any(c => c.step.EndsWith($": {what}")), $"no step \"{what}\"");
            }
            foreach (var (step, copy) in crashes)
            {
                InPlaceFixture.AssertInvariant(copy.Directory.FullName, null, step);
            }
        }

        private static void AssertOn(InPlaceFixture f, CKAN.GameInstance inst)
        {
            FileAssert.Exists(f.InGame("winhttp.dll"));
            FileAssert.DoesNotExist(f.InGame(LoaderSwitch.ParkedPath));
            FileAssert.DoesNotExist(ChangeJournal.PathIn(f.Game));
            Assert.AreEqual(LoaderState.On, LoaderSwitch.State(inst));
            InPlaceFixture.AssertInvariant(f.Root, null, "end");
        }

        private static string[] Installed(InPlaceFixture f, CKAN.GameInstance inst)
            => f.Registry(inst).registry.InstalledModules
                .Where(m => !m.Module.IsDLC)
                .Select(m => $"{m.identifier} {m.Module.version}")
                .ToArray();

        private static KeyValuePair<string, string>[] ModFiles(InPlaceFixture f)
            => f.GameFiles().Where(kv => !kv.Key.StartsWith("CWAN/")).ToArray();
    }
}
