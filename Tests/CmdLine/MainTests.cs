using System.Diagnostics;
using System.IO;

using NUnit.Framework;

using CKAN;
using CKAN.CmdLine;
using Tests.Data;
using Tests.Core.Configuration;

namespace Tests.CmdLine
{
    [TestFixture]
    public class MainTests
    {
        [Test]
        public void Execute_Version_Works()
        {
            // Arrange
            var user = new CapturingUser(false, q => true, (msg, objs) => 0);
            using (var inst    = new DisposableKSP())
            using (var config  = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var manager = new GameInstanceManager(user, config))
            {
                var opts = new CommonOptions();
                var args = new string[] { "version" };

                // Act
                MainClass.Execute(manager, opts, args, user);

                // Assert
                CollectionAssert.AreEqual(new string[] { Meta.ReleaseVersion.ToString() },
                                          user.RaisedMessages);
            }
        }

        [Test]
        public void Execute_Scan_FindsDLLsAndDLCs()
        {
            // Arrange
            var user = new CapturingUser(false, q => true, (msg, objs) => 0);
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var manager  = new GameInstanceManager(user, config))
            using (var repo     = new TemporaryRepository())
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            {
                var dll = new FileInfo(Path.Combine(inst.KSP.Game.PrimaryModDirectory(inst.KSP),
                                                    "ModuleManager.1.2.3.dll"));
                var dlc = new FileInfo(Path.Combine(inst.KSP.Game.PrimaryModDirectory(inst.KSP),
                                                    "SquadExpansion", "MakingHistory",
                                                    "readme.txt"));
                var opts = new CommonOptions();
                var args = new string[] { "scan" };

                // Act
                dll.Directory?.Create();
                dll.Create().Dispose();
                dlc.Directory?.Create();
                File.WriteAllText(dlc.FullName, "Version 1.0.0");
                MainClass.Execute(manager, opts, args, user);

                // Assert
                CollectionAssert.AreEquivalent(new string[] { "ModuleManager" },
                                               regMgr.registry.InstalledDlls);
                CollectionAssert.AreEquivalent(new string[] { "MakingHistory-DLC" },
                                               regMgr.registry.InstalledDlc.Keys);
            }
        }

        // CWAN fork: every command that opens a game's registry, while another CWAN has it
        [TestCase("list"),
         TestCase("show", "x"),
         TestCase("search", "x"),
         TestCase("available"),
         TestCase("scan"),
         TestCase("install", "x"),
         TestCase("remove", "x"),
         TestCase("upgrade", "--all"),
         TestCase("import", "f.zip"),
         TestCase("repo", "list"),
         TestCase("mark", "auto", "x"),
         TestCase("repair", "registry")]
        public void Execute_GameHeld_SaysSo(params string[] args)
        {
            var user = new CapturingUser(false, q => true, (msg, objs) => 0);
            using (var inst    = new DisposableKSP())
            using (var config  = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var manager = new GameInstanceManager(user, config))
            using (var dir     = new TemporaryDirectory(Path.Combine(Path.GetTempPath(),
                                                                     Path.GetRandomFileName())))
            {
                if (args[0] == "import")
                {
                    var file = Path.Combine(dir, args[1]);
                    File.WriteAllText(file, "");
                    args = new string[] { args[0], file };
                }
                RegistryManager.DisposeAll();
                Directory.CreateDirectory(inst.KSP.CkanDir);
                var path = Path.Combine(inst.KSP.CkanDir, "registry.locked");

                // Held
                using (var held = RegistryLock.Acquire(path))
                {
                    AssertSaid(manager, user, args, "CWAN is already open");
                }

                // A living program's number, as cwan.10 and older leave it
                user.RaisedErrors.Clear();
                File.WriteAllText(path, Process.GetCurrentProcess().Id.ToString());
                AssertSaid(manager, user, args, "CWAN can't tell");
                StringAssert.EndsWith("Open this game in CWAN's window: it asks you what to do.",
                                      user.RaisedErrors[0]);
                FileAssert.Exists(path);
            }
        }

        private static void AssertSaid(GameInstanceManager manager, CapturingUser user,
                                       string[] args, string start)
        {
            var exit = MainClass.Execute(manager, new CommonOptions(), args, user);

            Assert.AreEqual(Exit.ERROR, exit);
            Assert.AreEqual(1, user.RaisedErrors.Count, string.Join(" | ", user.RaisedErrors));
            StringAssert.StartsWith(start, user.RaisedErrors[0]);
            StringAssert.DoesNotContain("delete", user.RaisedErrors[0]);
        }

        [Test]
        public void Execute_Clean_PurgesCache()
        {
            // Arrange
            var user = new CapturingUser(false, q => true, (msg, objs) => 0);
            using (var inst    = new DisposableKSP())
            using (var config  = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var manager = new GameInstanceManager(user, config))
            {
                var module = TestData.DogeCoinFlag_101_module();
                var opts   = new CommonOptions();
                var args   = new string[] { "clean" };

                // Act
                manager.Cache?.Store(module, TestData.DogeCoinFlagZip(), null);
                Assert.IsNotNull(manager.Cache?.GetCachedFilename(module));
                MainClass.Execute(manager, opts, args, user);

                // Assert
                Assert.IsNull(manager.Cache?.GetCachedFilename(module));
            }
        }
    }
}
