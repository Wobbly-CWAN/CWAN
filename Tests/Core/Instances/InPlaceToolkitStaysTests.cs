using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using NUnit.Framework;

using CKAN;
using CKAN.CmdLine;
using CKAN.Instances;
using CKAN.IO;

using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: no change leaves mods in a game modded in place without the mod that
    /// keeps the Xbox worlds apart. A refused change changes nothing.
    /// </summary>
    [TestFixture]
    public class InPlaceToolkitStaysTests
    {
        [SetUp]
        public void SetUp()
        {
            f = new InPlaceFixture();
        }

        [TearDown]
        public void TearDown()
        {
            f.Dispose();
        }

        [TestCase("remove the toolkit"),
         TestCase("downgrade the toolkit"),
         TestCase("replace the toolkit by a loose mod")]
        public void ModdedGame_LeftWithoutToolkit_RefusedAndNothingChanged(string what)
        {
            var inst = f.Modded();
            f.Install(inst, (GamePassCatalog.LooseMod, "1.0"));
            var before = f.GameFiles();
            var reg    = f.Registry(inst);

            var crashes = f.Crashes(() => Refused(() =>
            {
                HashSet<string>? dirs = null;
                switch (what)
                {
                    case "remove the toolkit":
                        Installer(inst).UninstallList(new[] { GamePassCatalog.Toolkit },
                                                      ref dirs, reg, false);
                        break;

                    case "downgrade the toolkit":
                        f.Upgrade(inst, GamePassCatalog.Toolkit, "0.4.9");
                        break;

                    default:
                        Installer(inst).Replace(
                            new[]
                            {
                                new ModuleReplacement(
                                    reg.registry.InstalledModule(GamePassCatalog.Toolkit)!.Module,
                                    f.Catalog.Module(GamePassCatalog.LooseMod, "1.0")),
                            },
                            new RelationshipResolverOptions(inst.StabilityToleranceConfig),
                            new NetAsyncModulesDownloader(f.User, f.Manager.Cache!), ref dirs,
                            reg, null, false);
                        break;
                }
            }));

            CollectionAssert.IsEmpty(crashes.Select(c => c.step), "nothing was written");
            CollectionAssert.AreEqual(before, f.GameFiles());
        }

        /// <summary>The rule behind T8, and the question before removing the toolkit</summary>
        [TestCase("toolkit alone", ToolkitEffect.ToolkitStays, ""),
         TestCase("toolkit with everything", ToolkitEffect.RemovesAll, "LooseMod,TestMod"),
         TestCase("toolkit and loader, no other mods", ToolkitEffect.RemovesAll, ""),
         TestCase("only the loader would stay", ToolkitEffect.ToolkitStays, ""),
         TestCase("toolkit swapped for a newer one", ToolkitEffect.Fine, ""),
         TestCase("a mod that needs no toolkit stays", ToolkitEffect.ToolkitStays, ""),
         TestCase("a mod goes", ToolkitEffect.Fine, "")]
        public void Effect(string change, ToolkitEffect effect, string names)
        {
            var inst = f.Modded();
            var reg  = f.Registry(inst);
            if (change == "toolkit and loader, no other mods")
            {
                HashSet<string>? dirs = null;
                Installer(inst).UninstallList(new[] { GamePassCatalog.TestMod }, ref dirs, reg, false);
            }
            else
            {
                f.Install(inst, (GamePassCatalog.LooseMod, "1.0"));
            }
            var installed = reg.registry.InstalledModules.Where(m => !m.Module.IsDLC)
                                                         .ToDictionary(m => m.identifier,
                                                                       m => m.Module.name);
            var removing  = change switch
            {
                "toolkit alone" or "toolkit swapped for a newer one"
                    => new[] { GamePassCatalog.Toolkit },
                "toolkit with everything" or "toolkit and loader, no other mods"
                    => installed.Keys.ToArray(),
                "only the loader would stay"
                    => installed.Keys.Where(m => m != GamePassCatalog.Loader).ToArray(),
                "a mod that needs no toolkit stays"
                    => installed.Keys.Where(m => m != GamePassCatalog.LooseMod).ToArray(),
                _   => new[] { GamePassCatalog.TestMod },
            };
            var adding = change == "toolkit swapped for a newer one"
                             ? new[] { f.Catalog.Module(GamePassCatalog.Toolkit, "0.4.10") }
                             : Array.Empty<CkanModule>();

            var result = InPlaceRules.Effect(inst, reg.registry, adding, removing);

            Assert.AreEqual(effect, result.Effect);
            CollectionAssert.AreEqual(names == ""
                                          ? Array.Empty<string>()
                                          : names.Split(',').Select(n => installed[$"{n}-IL2CPP"]),
                                      result.OtherMods);
        }

        [TestCase(GamePassCatalog.LooseMod), TestCase(GamePassCatalog.Loader)]
        public void PendingGame_WithoutToolkit_RefusedAndNothingChanged(string identifier)
        {
            var inst   = f.Enable();
            var before = f.GameFiles();
            var version = identifier == GamePassCatalog.Loader ? "6.0.0-be.2" : "1.0";

            Refused(() => f.Install(inst, (identifier, version)));

            CollectionAssert.AreEqual(before, f.GameFiles());
        }

        [Test]
        public void RemovingEverything_Passes()
        {
            var inst = f.Modded();
            HashSet<string>? dirs = null;

            Installer(inst).UninstallList(new[] { GamePassCatalog.TestMod, GamePassCatalog.Toolkit,
                                                  GamePassCatalog.Loader },
                                          ref dirs, f.Registry(inst), false);

            Assert.AreEqual(LoaderState.NoMods, LoaderSwitch.State(inst));
        }

        /// <summary>As the window does it: remove and install in one change</summary>
        [Test]
        public void ToolkitRemovedAndAddedInOneChange_Passes()
        {
            var inst = f.Modded();
            var reg  = f.Registry(inst);
            var back = new[] { f.Catalog.Module(GamePassCatalog.Toolkit, "0.4.11") };

            using (var guard = LoaderGuard.Begin(inst, reg, GuardOperation.Change, f.Mirror))
            {
                using (var transaction = CkanTransaction.CreateTransactionScope())
                {
                    HashSet<string>? dirs = null;
                    Installer(inst).UninstallList(new[] { GamePassCatalog.Toolkit }, ref dirs, reg,
                                                  false, back);
                    f.Install(inst, (GamePassCatalog.Toolkit, "0.4.11"));
                    transaction.Complete();
                }
                guard.Complete();
            }

            Assert.AreEqual(LoaderState.On, LoaderSwitch.State(inst));
            InPlaceFixture.AssertInvariant(f.Root, null, "after");
        }

        /// <summary>A game that is broken already says so, not that the toolkit must stay</summary>
        [Test]
        public void TooOldToolkit_SaysModsAreOff()
        {
            var inst = f.Modded();
            var dll  = f.InGame("BepInEx/plugins/ModdingToolkit/ModdingToolkit.dll");
            File.WriteAllText(dll, "not the toolkit");
            LoaderSwitch.Off(f.Game, false);
            HashSet<string>? dirs = null;

            var kraken = Assert.Throws<InPlaceRefusedKraken>(
                () => Installer(inst).UninstallList(new[] { GamePassCatalog.Toolkit },
                                                    ref dirs, f.Registry(inst), false));

            Assert.AreEqual(ProblemCode.T23, kraken!.Problem.Code);
        }

        [Test]
        public void CmdlineRemove_SaysHowToRemoveAllMods()
        {
            var inst = f.Modded();
            f.Install(inst, (GamePassCatalog.LooseMod, "1.0"));
            var before = f.GameFiles();
            ICommand remove = new Remove(f.Manager, f.RepoData, f.User);

            Assert.AreEqual(Exit.ERROR, remove.RunCommand(inst, new RemoveOptions()
            {
                modules = new List<string> { GamePassCatalog.Toolkit },
            }));

            CollectionAssert.AreEqual(
                new[]
                {
                    new Problem(ProblemCode.T8).Text,
                    "To remove all mods: cwan instance unmod",
                },
                f.User.Errors);
            CollectionAssert.AreEqual(before, f.GameFiles());
        }

        private ModuleInstaller Installer(CKAN.GameInstance inst)
            => new ModuleInstaller(inst, f.Manager.Cache!, f.Config, f.User);

        private static void Refused(TestDelegate change)
        {
            var kraken = Assert.Throws<InPlaceRefusedKraken>(change);
            Assert.AreEqual(ProblemCode.T8, kraken!.Problem.Code);
        }

        private InPlaceFixture f = null!;
    }
}
