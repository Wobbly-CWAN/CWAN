using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

using NUnit.Framework;

using CKAN;
using CKAN.Instances;
using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: the backup of the Steam worlds before a copy's first Play on a game version,
    /// with temporary folders only
    /// </summary>
    [TestFixture]
    public class SteamWorldsBackupTests
    {
        [SetUp]
        public void SetUp()
        {
            game     = new TemporaryDirectory();
            userData = new TemporaryDirectory();
            meta     = new CopyMetadata() { Version = "1.2.0.0", BuildHash = "e212af2372d" };
            meta.Save(game);
        }

        [TearDown]
        public void TearDown()
        {
            game.Dispose();
            userData.Dispose();
        }

        [Test]
        public void BeforeFirstPlay_MakesAnEqualCopy_AndOnlyReadsTheWorlds()
        {
            MakeWorlds();
            var before = Snapshot(Save);

            Backup();

            CollectionAssert.AreEqual(before, Snapshot(Target("1.2.0.0-e212af2372d")));
            CollectionAssert.AreEqual(before, Snapshot(Save));
            CollectionAssert.AreEqual(new string[] { "steam-worlds-1.2.0.0-e212af2372d" }, Backups());
        }

        [Test]
        public void BeforeFirstPlay_Again_LeavesTheOlderBackupAlone()
        {
            MakeWorlds();
            Backup();
            var first = Snapshot(Target("1.2.0.0-e212af2372d"));

            Backup();
            File.WriteAllText(World, "changed since");
            File.WriteAllText(Path.Combine(Save, "new.sav"), "new since");
            Backup();

            CollectionAssert.AreEqual(first, Snapshot(Target("1.2.0.0-e212af2372d")));
            CollectionAssert.AreEqual(new string[] { "steam-worlds-1.2.0.0-e212af2372d" }, Backups());
        }

        [Test]
        public void BeforeFirstPlay_NewGameVersion_MakesASecondBackup()
        {
            MakeWorlds();
            Backup();
            var first = Snapshot(Target("1.2.0.0-e212af2372d"));
            File.WriteAllText(World, "changed since");
            meta.Version   = "1.3.0.0";
            meta.BuildHash = "abcdef";
            meta.Save(game);

            Backup();

            CollectionAssert.AreEqual(first, Snapshot(Target("1.2.0.0-e212af2372d")));
            CollectionAssert.AreEqual(Snapshot(Save), Snapshot(Target("1.3.0.0-abcdef")));
        }

        [Test]
        public void BeforeFirstPlay_NoVersionOrHash_NamedUnknown()
        {
            MakeWorlds();
            meta.Version   = null;
            meta.BuildHash = null;
            meta.Save(game);

            Backup();

            CollectionAssert.AreEqual(new string[] { "steam-worlds-unknown-unknown" }, Backups());
        }

        [Test]
        public void BeforeFirstPlay_LeftoverHalfCopy_IsReplaced()
        {
            MakeWorlds();
            var partial = Target("1.2.0.0-e212af2372d") + ".partial";
            Directory.CreateDirectory(partial);
            File.WriteAllText(Path.Combine(partial, "half.sav"), "half");

            Backup();

            CollectionAssert.AreEqual(Snapshot(Save), Snapshot(Target("1.2.0.0-e212af2372d")));
            CollectionAssert.AreEqual(new string[] { "steam-worlds-1.2.0.0-e212af2372d" }, Backups());
        }

        [Test]
        public void BeforeFirstPlay_NoSaveFolder_NothingMade()
        {
            Backup();

            Assert.IsFalse(Directory.Exists(Path.Combine(userData, "CWAN")));
        }

        [Test]
        public void BeforeFirstPlay_EmptySaveFolder_NothingMade()
        {
            Directory.CreateDirectory(Path.Combine(Save, "76561190000000000", "SaveSlot_1"));

            Backup();

            Assert.IsFalse(Directory.Exists(Path.Combine(userData, "CWAN")));
        }

        [Test]
        public void BeforeFirstPlay_NotACopy_NothingMade()
        {
            MakeWorlds();
            File.Delete(CopyMetadata.PathIn(game));

            Backup();

            Assert.IsFalse(Directory.Exists(Path.Combine(userData, "CWAN")));
        }

        [Test]
        public void BeforeFirstPlay_NoUserDataFolder_NoException()
        {
            Assert.DoesNotThrow(() => SteamWorldsBackup.BeforeFirstPlay(game, null));
        }

        [Test]
        public void BeforeFirstPlay_TargetCannotBeWritten_NoException()
        {
            MakeWorlds();
            // A file where the backup's folder would go
            File.WriteAllText(Path.Combine(userData, "CWAN"), "in the way");

            Assert.DoesNotThrow(Backup);

            Assert.AreEqual("in the way", File.ReadAllText(Path.Combine(userData, "CWAN")));
        }

        [Test]
        public void BeforeFirstPlay_WorldCannotBeRead_NoException_AndTriedAgain()
        {
            Assume.That(Platform.IsUnix, "Takes the read permission away with chmod");
            MakeWorlds();
            Chmod("000", World);
            try
            {
                Assert.DoesNotThrow(Backup);
                // No backup under the real name, so the next Play tries again
                Assert.IsFalse(Directory.Exists(Target("1.2.0.0-e212af2372d")));
            }
            finally
            {
                Chmod("644", World);
            }

            Backup();

            CollectionAssert.AreEqual(Snapshot(Save), Snapshot(Target("1.2.0.0-e212af2372d")));
        }

        private string Save => Path.Combine(userData, "Save");

        private string World => Path.Combine(Save, "76561190000000000", "SaveSlot_1", "PlayerData.sav");

        private string Target(string version)
            => Path.Combine(CopySaves.CopyDataDir(userData, meta.Id), $"steam-worlds-{version}");

        private void Backup() => SteamWorldsBackup.BeforeFirstPlay(game, userData);

        private string[] Backups()
            => Directory.GetDirectories(CopySaves.CopyDataDir(userData, meta.Id))
                        .Select(d => Path.GetFileName(d))
                        .OrderBy(n => n, StringComparer.Ordinal)
                        .ToArray();

        private void MakeWorlds()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(World)!);
            File.WriteAllText(World, "the Steam world");
            Directory.CreateDirectory(Path.Combine(Save, "Backups"));
            File.WriteAllBytes(Path.Combine(Save, "Backups", "old.bak"), new byte[] { 1, 2, 3 });
        }

        private static List<string> Snapshot(string dir)
        {
            using (var sha = SHA256.Create())
            {
                return Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
                                .Select(f => $"{f.Substring(dir.Length + 1)} {Convert.ToBase64String(sha.ComputeHash(File.ReadAllBytes(f)))}")
                                .OrderBy(s => s, StringComparer.Ordinal)
                                .ToList();
            }
        }

        private static void Chmod(string mode, string path)
        {
            using (var proc = Process.Start("chmod", $"{mode} \"{path}\"")!)
            {
                proc.WaitForExit();
            }
        }

        private TemporaryDirectory game     = null!;
        private TemporaryDirectory userData = null!;
        private CopyMetadata       meta     = null!;
    }
}
