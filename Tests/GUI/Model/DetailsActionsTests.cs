#if NETFRAMEWORK || WINDOWS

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
    // CWAN fork: what the details page offers for a mod
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class DetailsActionsTests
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
        public void For_NotInstalledWithBox_Install()
        {
            var a = DetailsActions.For(false, true, false, "1.2", null);

            Assert.AreEqual(DetailsActionKind.Install, a.Kind);
            Assert.AreEqual("", a.Status);
            Assert.IsNull(a.Undo);
            Assert.IsFalse(a.Conflict);
        }

        [Test]
        public void For_InstalledWithUpdateButton_UpdateAndRemove()
        {
            var a = DetailsActions.For(true, true, true, "1.2", null);

            Assert.AreEqual(DetailsActionKind.UpdateAndRemove, a.Kind);
            StringAssert.Contains("1.2", a.UpdateText);
        }

        [Test]
        public void For_InstalledNoUpdate_Remove()
            => Assert.AreEqual(DetailsActionKind.Remove,
                               DetailsActions.For(true, true, false, "1.2", null).Kind);

        [TestCase(true), TestCase(false)]
        public void For_NoBox_None(bool installed)
            => Assert.AreEqual(DetailsActionKind.None,
                               DetailsActions.For(installed, false, false, "1.2", null).Kind);

        [Test]
        public void For_QueuedOwn_QueuedWithUndoAndActionText()
        {
            var change = Change();

            var a = DetailsActions.For(false, true, false, "1.2", Row(true, null, change));

            Assert.AreEqual(DetailsActionKind.Queued, a.Kind);
            Assert.AreEqual("Queued: Install 1.2", a.Status);
            Assert.AreSame(change, a.Undo);
            Assert.IsFalse(a.Conflict);
        }

        [Test]
        public void For_QueuedOwnNoUndoChange_QueuedNoUndo()
        {
            var a = DetailsActions.For(false, true, false, "1.2", Row(true, null, null));

            Assert.AreEqual(DetailsActionKind.Queued, a.Kind);
            Assert.IsNull(a.Undo);
        }

        [Test]
        public void For_QueuedAlong_ComesAlongNoUndo()
        {
            var a = DetailsActions.For(false, true, false, "1.2", Row(false, null, Change()));

            Assert.AreEqual(DetailsActionKind.ComesAlong, a.Kind);
            Assert.AreEqual("Comes along with another change", a.Status);
            Assert.IsNull(a.Undo);
        }

        [TestCase(true), TestCase(false)]
        public void For_QueuedWithConflict_ConflictSet(bool own)
            => Assert.IsTrue(DetailsActions.For(false, true, false, "1.2",
                                                Row(own, "Conflicts with Other", null))
                                           .Conflict);

        private ModChange Change()
            => new ModChange(CkanModule.FromJson(TestData.DogeCoinFlag_101()),
                             GUIModChangeType.Install, config!);

        private static QueueRow Row(bool own, string? conflict, ModChange? undo)
            => new QueueRow("Mod", "Mod", "Install 1.2", null, conflict, own, undo);
    }
}

#endif
