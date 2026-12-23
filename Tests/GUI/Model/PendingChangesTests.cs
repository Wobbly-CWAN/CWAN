#if NETFRAMEWORK || WINDOWS

using System;
using System.Linq;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN;
using CKAN.GUI;
using Tests.Core.Configuration;
using Tests.Data;

namespace Tests.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class PendingChangesTests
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
        public void UserRequested_DropsAutoRemovals_KeepsRequested()
        {
            var auto      = new ModChange(Module("Auto"), GUIModChangeType.Remove,
                                          new SelectionReason.NoLongerUsed(), config!);
            var requested = new ModChange(Module("Requested"), GUIModChangeType.Install,
                                          new SelectionReason[]
                                          {
                                              new SelectionReason.Depends(Module("Other")),
                                              new SelectionReason.UserRequested(),
                                          },
                                          config!);

            CollectionAssert.AreEqual(new ModChange[] { requested },
                                      PendingChanges.UserRequested(new ModChange[] { auto, requested }));
        }

        [Test]
        public void Describe_OnlyInstalls_ListsNamesSorted()
        {
            var changes = new ModChange[] { Change("Beta", GUIModChangeType.Install),
                                            Change("Alpha", GUIModChangeType.Install) };

            Assert.IsTrue(PendingChanges.OnlyInstalls(changes));
            Assert.AreEqual(string.Join(Environment.NewLine, "  - Alpha", "  - Beta"),
                            PendingChanges.Describe(changes));
        }

        [Test]
        public void Describe_MixedChanges_SaysWhatHappens()
        {
            var changes = new ModChange[] { Change("Beta", GUIModChangeType.Install),
                                            Change("Alpha", GUIModChangeType.Remove) };

            Assert.IsFalse(PendingChanges.OnlyInstalls(changes));
            Assert.AreEqual(string.Join(Environment.NewLine, "  - Remove: Alpha", "  - Install: Beta"),
                            PendingChanges.Describe(changes));
        }

        [Test]
        public void Describe_TwelveChanges_CountsTheRest()
        {
            var changes = Enumerable.Range(10, 12)
                                    .Select(i => Change($"Mod{i}", GUIModChangeType.Install))
                                    .ToArray();

            var lines = PendingChanges.Describe(changes)
                                      .Split(new string[] { Environment.NewLine }, StringSplitOptions.None);

            Assert.AreEqual(11, lines.Length);
            Assert.AreEqual("  - Mod19", lines[9]);
            Assert.AreEqual("and 2 more", lines[10]);
        }

        [Test]
        public void Removes_PlainRemoval_ReturnsModule()
        {
            var remove = Change("Toolkit", GUIModChangeType.Remove);

            Assert.AreEqual(remove.Mod, PendingChanges.Removes(new ModChange[] { remove }, "Toolkit"));
        }

        [Test]
        public void Removes_VersionChange_ReturnsNull()
        {
            var changes = new ModChange[] { Change("Toolkit", GUIModChangeType.Remove),
                                            Change("Toolkit", GUIModChangeType.Install) };

            Assert.IsNull(PendingChanges.Removes(changes, "Toolkit"));
        }

        [Test]
        public void Removes_OtherMod_ReturnsNull()
        {
            Assert.IsNull(PendingChanges.Removes(new ModChange[] { Change("Other", GUIModChangeType.Remove) },
                                                 "Toolkit"));
        }

        private ModChange Change(string identifier, GUIModChangeType type)
            => new ModChange(Module(identifier), type, config!);

        private static CkanModule Module(string identifier)
            => CkanModule.FromJson($@"{{
                   ""spec_version"": 1,
                   ""identifier"":   ""{identifier}"",
                   ""name"":         ""{identifier}"",
                   ""author"":       ""test"",
                   ""version"":      ""1.0"",
                   ""license"":      ""MIT"",
                   ""download"":     ""https://example.com/{identifier}.zip""
               }}");
    }
}

#endif
