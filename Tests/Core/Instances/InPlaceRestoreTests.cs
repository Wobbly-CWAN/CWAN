using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using NUnit.Framework;

using CKAN;
using CKAN.Instances;

using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>CWAN fork: putting back from the mirror what an Xbox repair deleted</summary>
    [TestFixture]
    public class InPlaceRestoreTests
    {
        private static readonly string[] CkanFiles =
        {
            "CWAN/instance.json", "CWAN/registry.json", "CWAN/protection.json",
        };

        [SetUp]
        public void SetUp()
        {
            f    = new InPlaceFixture();
            inst = f.Modded();
            id   = f.Id;
            // The game is off, and no CWAN has it
            RegistryManager.DisposeAll();
            Assert.AreEqual(OffResult.Parked, LoaderSwitch.Off(f.Game, false));
        }

        [TearDown]
        public void TearDown()
        {
            f.Dispose();
        }

        [Test]
        public void EverythingGone_Crashes_SameIdAndNeverSwitchedOn()
        {
            var registry = File.ReadAllText(f.InGame("CWAN/registry.json"));
            var record   = File.ReadAllText(ProtectionRecord.PathIn(f.Game));
            Directory.Delete(f.InGame("CWAN"), true);

            var crashes = f.Crashes(() => Assert.IsTrue(Restore()));

            foreach (var what in new[] { "instance.json restored", "registry restored", "record restored" })
            {
                Assert.IsTrue(crashes.Any(c => c.step.EndsWith(what)), what);
            }
            foreach (var (step, copy) in crashes)
            {
                InPlaceFixture.AssertInvariant(copy.Directory.FullName, null, step);
                FileAssert.DoesNotExist(Path.Combine(InPlaceFixture.GameIn(copy.Directory.FullName),
                                                     "winhttp.dll"),
                                        step);
            }
            Assert.AreEqual(id, f.Id);
            Assert.AreEqual(FolderState.InPlace, CopyMetadata.Read(f.Game).State);
            Assert.AreEqual(registry, File.ReadAllText(f.InGame("CWAN/registry.json")));
            Assert.AreEqual(record, File.ReadAllText(ProtectionRecord.PathIn(f.Game)));
            Assert.IsFalse(Restore(), "nothing left to do");
        }

        [Test]
        public void Damaged_SetAsideAndRestored()
        {
            foreach (var file in CkanFiles.Take(2))
            {
                File.WriteAllText(f.InGame(file), "{ cut off");
            }

            var crashes = f.Crashes(() => Assert.IsTrue(Restore()));

            foreach (var (step, copy) in crashes)
            {
                InPlaceFixture.AssertInvariant(copy.Directory.FullName, null, step);
                FileAssert.DoesNotExist(Path.Combine(InPlaceFixture.GameIn(copy.Directory.FullName),
                                                     "winhttp.dll"),
                                        step);
            }
            Assert.AreEqual(id, f.Id);
            Assert.AreEqual(2, Directory.GetFiles(f.InGame("CWAN"), "*_CORRUPTED_*")
                                        .Count(p => File.ReadAllText(p) == "{ cut off"));
        }

        [Test]
        public void AfterUnmod_Refused()
        {
            var kept = Path.Combine(f.Mirror.DirFor(id), "registry.json");
            var mods = File.ReadAllText(kept);
            f.Mirror.Forget(id);
            // As after a crash between the flag and the deletion
            File.WriteAllText(kept, mods);
            Directory.Delete(f.InGame("CWAN"), true);

            Assert.IsFalse(Restore());

            DirectoryAssert.DoesNotExist(f.InGame("CWAN"));
        }

        [Test]
        public void FirstInstallPending_RegistryNotRestored()
        {
            var meta = CopyMetadata.Load(f.Game)!;
            meta.PendingToolkitInstall = true;
            meta.Save(f.Game);
            File.Delete(f.InGame("CWAN/registry.json"));

            Assert.IsFalse(Restore());

            FileAssert.DoesNotExist(f.InGame("CWAN/registry.json"));
        }

        [Test]
        public void AnotherCwanHasIt_Untouched()
        {
            File.Delete(f.InGame("CWAN/protection.json"));
            File.WriteAllText(f.InGame("CWAN/registry.locked"),
                              System.Diagnostics.Process.GetCurrentProcess().Id.ToString());

            Assert.IsFalse(Restore());

            FileAssert.DoesNotExist(f.InGame("CWAN/protection.json"));
        }

        [Test]
        public void NoMirrorOfMods_PlainFolderStaysPlain()
        {
            Directory.Delete(f.InGame("CWAN"), true);
            File.Delete(Path.Combine(f.Mirror.DirFor(id), "registry.json"));

            Assert.IsFalse(Restore());

            DirectoryAssert.DoesNotExist(f.InGame("CWAN"));
        }

        private bool Restore()
            => f.Mirror.RestoreMissing(f.Game, InPlaceFixture.Family);

        private InPlaceFixture    f    = null!;
        private CKAN.GameInstance inst = null!;
        private Guid              id;
    }
}
