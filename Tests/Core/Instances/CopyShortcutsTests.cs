using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

using NUnit.Framework;

using CKAN;
using CKAN.Games.WobblyLife;
using CKAN.Instances;
using CKAN.IO;
using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork (D35): shortcuts that start a copy, written to temporary folders only
    /// </summary>
    [TestFixture]
    public class CopyShortcutsTests
    {
        [Test]
        public void SpecFor_Copy_StartsCwanPlayWithTheCopysFolder()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var inst = MakeCopy(steam, target, "Modded");

                var spec = CopyShortcuts.SpecFor(inst, "Wobbly Life (modded)");

                Assert.AreEqual("Wobbly Life (modded)", spec.Name);
                Assert.IsNotEmpty(spec.Exe);
                CollectionAssert.AreEqual(new string[] { "play", CopyShortcuts.FromShortcutOption,
                                                         Platform.FormatPath(inst.GameDir) },
                                          spec.Arguments.Skip(spec.Arguments.Length - 3));
                Assert.AreEqual(Platform.FormatPath(inst.GameDir), spec.WorkingDir);
                StringAssert.Contains("Modded", spec.Comment);
            }
        }

        [Test]
        public void Create_TwoCopies_SecondNamedAfterItsCopy()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            using (var desktop = new TemporaryDirectory())
            {
                var first   = MakeCopy(steam, target, "Modded");
                var second  = MakeCopy(steam, target, "Modded2");
                var folders = new string[] { desktop.Directory.FullName };

                var firstFiles  = CopyShortcuts.Create(first, folders);
                var secondFiles = CopyShortcuts.Create(second, folders);

                Assert.AreEqual(1, firstFiles.Count);
                Assert.AreEqual(1, secondFiles.Count);
                StringAssert.StartsWith("Wobbly Life (modded).",  Path.GetFileName(firstFiles[0]));
                StringAssert.StartsWith("Wobbly Life (Modded2).", Path.GetFileName(secondFiles[0]));
                CollectionAssert.AreEqual(firstFiles,  CopyMetadata.Load(first.GameDir)!.Shortcuts);
                CollectionAssert.AreEqual(secondFiles, CopyMetadata.Load(second.GameDir)!.Shortcuts);
                // "Modded" is a prefix of "Modded2", and must not match it
                Assert.IsTrue(CopyShortcuts.StartsCopy(firstFiles[0], first.GameDir));
                Assert.IsFalse(CopyShortcuts.StartsCopy(firstFiles[0], second.GameDir));
                Assert.IsFalse(CopyShortcuts.StartsCopy(secondFiles[0], first.GameDir));
            }
        }

        [Test]
        public void Create_SecondCopyNamedAfterTheGame_UsesItsOwnName()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            using (var desktop = new TemporaryDirectory())
            {
                var folders = new string[] { desktop.Directory.FullName };
                CopyShortcuts.Create(MakeCopy(steam, target, "Wobbly Life 1.2.0.0 (modded)"), folders);

                var second = CopyShortcuts.Create(MakeCopy(steam, target, "Wobbly Life 1.1.0.0 (modded)"), folders);

                StringAssert.StartsWith("Wobbly Life 1.1.0.0 (modded).", Path.GetFileName(second.Single()));
            }
        }

        [Test]
        public void Create_Again_ReusesItsOwnName()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            using (var desktop = new TemporaryDirectory())
            {
                var inst    = MakeCopy(steam, target, "Modded");
                var folders = new string[] { desktop.Directory.FullName };

                var once  = CopyShortcuts.Create(inst, folders);
                var twice = CopyShortcuts.Create(inst, folders);

                CollectionAssert.AreEqual(once, twice);
                Assert.AreEqual(1, Directory.GetFiles(desktop).Length);
                Assert.AreEqual(1, CopyMetadata.Load(inst.GameDir)!.Shortcuts!.Count);
            }
        }

        [Test]
        public void Remove_OwnAndForeignShortcuts_RemovesOnlyItsOwn()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            using (var desktop = new TemporaryDirectory())
            {
                var inst    = MakeCopy(steam, target, "Modded");
                var other   = MakeCopy(steam, target, "Other");
                var folders = new string[] { desktop.Directory.FullName };
                var own     = CopyShortcuts.Create(inst, folders).Single();
                var foreign = CopyShortcuts.Create(other, folders).Single();
                // The player has pointed this copy's shortcut at the other copy since
                var meta = CopyMetadata.Load(inst.GameDir)!;
                meta.Shortcuts!.Add(foreign);
                meta.Save(inst.GameDir);

                CopyShortcuts.Remove(inst.GameDir);

                FileAssert.DoesNotExist(own);
                FileAssert.Exists(foreign);
                Assert.IsNull(CopyMetadata.Load(inst.GameDir)!.Shortcuts);
            }
        }

        [Test]
        public void Refresh_CwanMoved_PointsTheShortcutAtThisCwan()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            using (var desktop = new TemporaryDirectory())
            {
                var inst = MakeCopy(steam, target, "Modded");
                var path = CopyShortcuts.Create(inst, new string[] { desktop.Directory.FullName }).Single();
                var spec = CopyShortcuts.SpecFor(inst, "Wobbly Life (modded)");
                var moved = new ShortcutFiles.Spec()
                {
                    Name       = spec.Name,
                    Comment    = spec.Comment,
                    Exe        = Path.Combine(target, "old place", "cwan.exe"),
                    Arguments  = spec.Arguments,
                    WorkingDir = spec.WorkingDir,
                };
                ShortcutFiles.Write(desktop, moved, false);
                Assert.AreEqual(ShortcutFiles.Command(moved), ShortcutFiles.ReadCommand(path));

                CopyShortcuts.Refresh(inst);

                Assert.AreEqual(ShortcutFiles.Command(spec), ShortcutFiles.ReadCommand(path));
            }
        }

        [Test]
        public void CloneInstance_CopyWithShortcuts_CloneHasNone()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            using (var desktop = new TemporaryDirectory())
            {
                var inst = MakeCopy(steam, target, "Modded");
                CopyShortcuts.Create(inst, new string[] { desktop.Directory.FullName });

                steam.Manager.CloneInstance(inst, "Clone", Path.Combine(target, "Clone"));

                Assert.IsNull(CopyMetadata.Load(Path.Combine(target, "Clone"))!.Shortcuts);
            }
        }

        private static GameInstance MakeCopy(SteamFixture steam, TemporaryDirectory target, string name)
            => steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), name,
                                            Path.Combine(target, name), null, CancellationToken.None);
    }
}
