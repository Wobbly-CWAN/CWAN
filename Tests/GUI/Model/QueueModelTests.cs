#if NETFRAMEWORK || WINDOWS

using System;
using System.Collections.Generic;
using System.Linq;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN;
using CKAN.GUI;
using CKAN.Versioning;
using Tests.Core.Configuration;
using Tests.Data;

namespace Tests.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class QueueModelTests
    {
        private DisposableKSP?     inst;
        private FakeConfiguration? config;

        [OneTimeSetUp]
        public void SetUp()
        {
            inst   = new DisposableKSP();
            config = new FakeConfiguration(inst.KSP, inst.KSP.Name);
        }

        [OneTimeTearDown]
        public void TearDown()
        {
            config?.Dispose();
            inst?.Dispose();
        }

        [Test]
        public void Build_NullOrEmpty_NoRowsCannotApply()
        {
            foreach (var changes in new ModChange[]?[] { null, Array.Empty<ModChange>() })
            {
                var model = Build(changes);

                Assert.IsEmpty(model.Own);
                Assert.IsEmpty(model.Along);
                Assert.IsEmpty(model.OtherConflicts);
                Assert.AreEqual(0, model.DownloadBytes);
                Assert.IsFalse(model.Deletes);
                Assert.IsFalse(model.HasConflicts);
                Assert.IsFalse(model.CanApply);
            }
        }

        [Test]
        public void Build_Update_FromTo()
        {
            var change = new ModUpgrade(Module("Mod", "1.0"), Module("Mod", "2.0"), config!);

            var model = Build(new ModChange[] { change }, installed: "1.0");

            var row = model.Own.Single();
            Assert.AreEqual("Update 1.0 to 2.0", row.Action);
            Assert.IsNull(row.Detail);
            Assert.AreSame(change, row.UndoChange);
            Assert.IsEmpty(model.Along);
            Assert.IsTrue(model.Deletes);
            Assert.IsTrue(model.CanApply);
        }

        [Test]
        public void Build_NeededUpdate_Along()
        {
            var mod = Module("Mod", "2.0");
            var model = Build(new ModChange[]
            {
                new ModUpgrade(Module("Mod", "1.0"), mod, config!),
                new ModUpgrade(Module("Kit", "1.0"), Module("Kit", "2.0"),
                               new CkanModule[] { mod }, config!),
            });

            var row = model.Along.Single();
            Assert.AreEqual("Kit", row.Identifier);
            Assert.AreEqual("Mod needs it", row.Detail);
            Assert.IsNull(row.UndoChange);
        }

        [Test]
        public void Build_NeededByTwo_Plural()
        {
            var model = Build(new ModChange[]
            {
                new ModChange(Module("Kit", "1.0"), GUIModChangeType.Install,
                              new SelectionReason[]
                              {
                                  new SelectionReason.Depends(Module("Two", "1.0")),
                                  new SelectionReason.Depends(Module("One", "1.0")),
                              },
                              config!),
            });

            Assert.AreEqual("One, Two need it", model.Along.Single().Detail);
            Assert.AreEqual("Install 1.0", model.Along.Single().Action);
        }

        [TestCase("0.3.0", "0.2.0", "Go back from 0.3.0 to 0.2.0"),
         TestCase("0.2.0", "0.3.0", "Update 0.2.0 to 0.3.0"),
         TestCase("0.2.0", "0.2.0", "Reinstall 0.2.0")]
        public void Build_RemoveAndInstall_OneRow(string old, string picked, string action)
        {
            var remove = new ModChange(Module("Mod", old), GUIModChangeType.Remove, config!);

            var model = Build(new ModChange[]
                              {
                                  new ModChange(Module("Mod", picked), GUIModChangeType.Install, config!),
                                  remove,
                              },
                              installed: old);

            var row = model.Own.Single();
            Assert.AreEqual(action, row.Action);
            Assert.AreSame(remove, row.UndoChange);
            Assert.IsEmpty(model.Along);
        }

        [Test]
        public void Build_OwnAndNeeded_OwnWithoutUndo()
        {
            var model = Build(new ModChange[]
            {
                new ModChange(Module("Kit", "1.0"), GUIModChangeType.Install,
                              new SelectionReason[]
                              {
                                  new SelectionReason.UserRequested(),
                                  new SelectionReason.Depends(Module("Mod", "1.0")),
                              },
                              config!),
            });

            Assert.IsNull(model.Own.Single().UndoChange);
            Assert.IsEmpty(model.Along);
        }

        [Test]
        public void Build_AutoRemoval_AlongWithUndo()
        {
            var change = new ModChange(Module("Kit", "1.0"), GUIModChangeType.Remove,
                                       new SelectionReason.NoLongerUsed(), config!);

            var model = Build(new ModChange[] { change });

            var row = model.Along.Single();
            Assert.AreEqual(CKAN.GUI.Properties.Resources.ChangeTypeRemove, row.Action);
            Assert.AreEqual(change.Description, row.Detail);
            Assert.AreSame(change, row.UndoChange);
            Assert.IsTrue(model.Deletes);
        }

        [Test]
        public void Build_Note_InDetail()
        {
            var model = Build(new ModChange[]
            {
                new ModChange(Module("Mod", "1.0"), GUIModChangeType.Install, config!)
                {
                    Note = "because of a hold",
                },
            });

            Assert.AreEqual("because of a hold", model.Own.Single().Detail);
            Assert.IsFalse(model.Deletes);
        }

        [Test]
        public void Build_AlertLabel_InFrontOfDetail()
        {
            var label = new ModuleLabel("Beware") { AlertOnInstall = true };
            label.Add(inst!.KSP.Game, "Mod");

            var model = QueueModel.Build(
                new ModChange[]
                {
                    new ModChange(Module("Mod", "1.0"), GUIModChangeType.Install, config!)
                    {
                        Note = "a note",
                    },
                },
                null, new ModuleLabel[] { label }, inst.KSP.Game, ident => null, m => false);

            Assert.AreEqual(string.Format(CKAN.GUI.Properties.Resources
                                              .MainChangesetWarningInstallingModuleWithLabel,
                                          "Beware", "a note"),
                            model.Own.Single().Detail);
        }

        [Test]
        public void Build_Conflict_RowMarkedCannotApply()
        {
            var mod = Module("Mod", "2.0");

            var model = Build(new ModChange[]
                              {
                                  new ModUpgrade(Module("Mod", "1.0"), mod, config!),
                              },
                              // Of the version it becomes
                              new Dictionary<CkanModule, string>() { { mod, "Mod conflicts" } });

            Assert.AreEqual("Mod conflicts", model.Own.Single().Conflict);
            Assert.IsEmpty(model.OtherConflicts);
            Assert.IsTrue(model.HasConflicts);
            Assert.IsFalse(model.CanApply);
        }

        [Test]
        public void Build_ConflictWithoutRow_InOtherConflicts()
        {
            var model = Build(new ModChange[]
                              {
                                  new ModChange(Module("Mod", "1.0"), GUIModChangeType.Install, config!),
                              },
                              new Dictionary<CkanModule, string>()
                              {
                                  { Module("One", "1.0"), "They conflict" },
                                  { Module("Two", "1.0"), "They conflict" },
                              });

            Assert.IsNull(model.Own.Single().Conflict);
            CollectionAssert.AreEqual(new string[] { "They conflict" }, model.OtherConflicts);
            Assert.IsFalse(model.CanApply);
        }

        [Test]
        public void Build_DownloadBytes_CachedLeftOut()
        {
            var cached = Module("Cached", "1.0", 1000);
            var meta   = Module("Meta", "1.0", 500);
            meta.kind  = ModuleKind.metapackage;

            var model = QueueModel.Build(
                new ModChange[]
                {
                    new ModUpgrade(Module("Mod", "1.0", 7), Module("Mod", "2.0", 20), config!),
                    new ModChange(Module("New", "1.0", 3), GUIModChangeType.Install, config!),
                    new ModChange(Module("Gone", "1.0", 100), GUIModChangeType.Remove, config!),
                    new ModChange(cached, GUIModChangeType.Install, config!),
                    new ModChange(meta, GUIModChangeType.Install, config!),
                },
                null, Array.Empty<ModuleLabel>(), null, ident => null,
                m => m.identifier == "Cached");

            Assert.AreEqual(23, model.DownloadBytes);
        }

        [Test]
        public void Build_AnyInputOrder_SortedByName()
        {
            var changes = new string[] { "Cee", "Aye", "Bee" }
                          .Select(n => new ModChange(Module(n, "1.0"), GUIModChangeType.Install,
                                                     config!))
                          .ToArray();

            foreach (var input in new ModChange[][] { changes, changes.Reverse().ToArray() })
            {
                CollectionAssert.AreEqual(new string[] { "Aye", "Bee", "Cee" },
                                          Build(input).Own.Select(r => r.Name));
            }
        }

        private static QueueModel Build(ModChange[]?                    changes,
                                        Dictionary<CkanModule, string>? conflicts = null,
                                        string?                         installed = null)
            => QueueModel.Build(changes, conflicts, Array.Empty<ModuleLabel>(), null,
                                ident => installed == null ? null : new ModuleVersion(installed),
                                m => false);

        private static CkanModule Module(string identifier, string version, long size = 0)
            => CkanModule.FromJson($@"{{
                   ""spec_version"":  1,
                   ""identifier"":    ""{identifier}"",
                   ""name"":          ""{identifier}"",
                   ""abstract"":      ""x"",
                   ""author"":        ""x"",
                   ""version"":       ""{version}"",
                   ""license"":       ""MIT"",
                   ""download"":      ""https://example.com/{identifier}-{version}.zip"",
                   ""download_size"": {size}
               }}");
    }
}

#endif
