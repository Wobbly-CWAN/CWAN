using System;
using System.IO;

using NUnit.Framework;

using CKAN;
using CKAN.Games.WobblyLife;
using CKAN.Instances;
using CKAN.IO;

namespace Tests.Core.Instances
{
    [TestFixture]
    public class CopyLocationTests
    {
        [SetUp]
        public void SetUp()
        {
            root    = Path.Combine(Path.GetTempPath(), "cwan-copyloc-" + Guid.NewGuid().ToString("N"));
            appData = Path.Combine(root, "home", "appdata", "CWAN");
            Directory.CreateDirectory(appData);
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(root, true);
        }

        [Test]
        public void Candidate_SteamSource_CwanFolderBesideTheLibrary()
        {
            // D:\Games\Steam\steamapps\common\Wobbly Life -> D:\Games\CWAN
            var source = SteamSource(Path.Combine(root, "Games", "Steam"));

            Assert.AreEqual(Norm(Path.Combine(root, "Games", "CWAN")),
                            Norm(CopyLocation.Candidate(source, appData)!));
        }

        [Test]
        public void Candidate_SteamAppsWithCapitalLetters_SameFolder()
        {
            var library = Path.Combine(root, "Games", "Steam");
            var source  = new GameSource(new WobblyLife(),
                                         Path.Combine(library, "SteamApps", "common", "Wobbly Life"),
                                         GameSourceKind.Steam,
                                         Path.Combine(library, "SteamApps") + Path.DirectorySeparatorChar);

            Assert.AreEqual(Norm(Path.Combine(root, "Games", "CWAN")),
                            Norm(CopyLocation.Candidate(source, appData)!));
        }

        [Test]
        public void Candidate_AddedSource_CwanFolderBesideTheGameFolder()
        {
            var source = new GameSource(new WobblyLife(),
                                        Path.Combine(root, "MyGames", "Wobbly Life"),
                                        GameSourceKind.Added);

            Assert.AreEqual(Norm(Path.Combine(root, "MyGames", "CWAN")),
                            Norm(CopyLocation.Candidate(source, appData)!));
        }

        [Test]
        public void Candidate_LibraryBesideCwansDataFolder_None()
        {
            // ~/.local/share/Steam next to ~/.local/share/CWAN
            var source = SteamSource(Path.Combine(root, "home", "appdata", "Steam"));

            Assert.IsNull(CopyLocation.Candidate(source, appData));
        }

        [Test]
        public void Candidate_HiddenFolder_NoneOutsideWindows()
        {
            var source = SteamSource(Path.Combine(root, "home", ".var", "app", "com.valvesoftware.Steam", "Steam"));

            var candidate = CopyLocation.Candidate(source, appData);

            if (Platform.IsWindows)
            {
                Assert.IsNotNull(candidate);
            }
            else
            {
                Assert.IsNull(candidate);
            }
        }

        [Test]
        public void DefaultFolder_WritableWithRoom_Candidate()
        {
            var source = SteamSource(Path.Combine(root, "Games", "Steam"));

            var folder = CopyLocation.DefaultFolder(source, 1000, AppDataFolder, appData,
                                                    dir => true, dir => 5000);

            Assert.AreEqual(Norm(Path.Combine(root, "Games", "CWAN")), Norm(folder));
        }

        [Test]
        public void DefaultFolder_ProbesTheNearestExistingFolder()
        {
            var source = SteamSource(Path.Combine(root, "Games", "Steam"));
            string? probed = null;

            CopyLocation.DefaultFolder(source, 1000, AppDataFolder, appData,
                                       dir => { probed = dir; return true; }, dir => null);

            // Games\CWAN doesn't exist yet; Games does
            Assert.AreEqual(Norm(Path.Combine(root, "Games")), Norm(probed!));
        }

        [Test]
        public void DefaultFolder_NotWritable_AppData()
        {
            var source = SteamSource(Path.Combine(root, "Games", "Steam"));

            Assert.AreEqual(AppDataFolder,
                            CopyLocation.DefaultFolder(source, 1000, AppDataFolder, appData,
                                                       dir => false, dir => 5000));
        }

        [TestCase(1050, ExpectedResult = false)]
        [TestCase(1100, ExpectedResult = true)]
        [TestCase(null, ExpectedResult = true)]
        public bool DefaultFolder_FreeSpace_CandidateOnlyWithRoomToSpare(long? free)
        {
            var source = SteamSource(Path.Combine(root, "Games", "Steam"));

            return CopyLocation.DefaultFolder(source, 1000, AppDataFolder, appData,
                                              dir => true, dir => free)
                   != AppDataFolder;
        }

        [Test]
        public void DefaultFolder_NoSource_AppData()
        {
            Assert.AreEqual(AppDataFolder,
                            CopyLocation.DefaultFolder(null, 1000, AppDataFolder, appData,
                                                       dir => true, dir => 5000));
        }

        [Test]
        public void CanWrite_WritableFolder_TrueAndLeavesNothing()
        {
            Assert.IsTrue(CopyLocation.CanWrite(root));
            CollectionAssert.AreEquivalent(new string[] { Path.Combine(root, "home") },
                                           Directory.GetDirectories(root));
        }

        private GameSource SteamSource(string library)
        {
            var gameDir = Path.Combine(library, "steamapps", "common", "Wobbly Life");
            Directory.CreateDirectory(gameDir);
            return new GameSource(new WobblyLife(), gameDir, GameSourceKind.Steam,
                                  Path.Combine(library, "steamapps"));
        }

        private static string Norm(string path)
            => CKANPathUtils.NormalizePath(Path.GetFullPath(path));

        private string AppDataFolder => Path.Combine(appData, "instances");

        private string root    = "";
        private string appData = "";
    }
}
