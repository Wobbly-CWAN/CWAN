using System;
using System.IO;
using System.Linq;

using NUnit.Framework;
using Moq;

using CKAN;
using CKAN.Games;
using CKAN.Versioning;
using Tests.Data;

namespace Tests.Core.Repositories
{
    [TestFixture]
    public class RepositoryDataManagerTests
    {
        // CWAN fork
        [Test]
        public void OwnReposDir_WithOlderCache_CopiesCatalogWithoutETagsOnce()
        {
            using (var dir = new TemporaryDirectory())
            {
                var old = Path.Combine(dir, "repos");
                Directory.CreateDirectory(old);
                File.WriteAllText(Path.Combine(old, "1234-default.json"), "first");
                File.WriteAllText(Path.Combine(old, "etags.json"), "{}");

                var own = RepositoryDataManager.OwnReposDir(dir);
                File.WriteAllText(Path.Combine(old, "1234-default.json"), "second");

                Assert.AreNotEqual(old, own);
                Assert.AreEqual(own, RepositoryDataManager.OwnReposDir(dir));
                CollectionAssert.AreEquivalent(new string[] { "1234-default.json" },
                                               Directory.EnumerateFiles(own).Select(Path.GetFileName));
                Assert.AreEqual("first", File.ReadAllText(Path.Combine(own, "1234-default.json")));
            }
        }

        [Test]
        public void UpdateRegistryTarGz()
        {
            // Arrange
            var user     = new NullUser();
            var testRepo = new Repository("testRepo", TestData.TestKANTarGz());
            using (var repoData = new TemporaryRepositoryData(user, testRepo))
            {
                var crit = new GameVersionCriteria(GameVersion.Parse("0.25.0"));

                // Act
                var versions = repoData.Manager.GetAvailableModules(Enumerable.Repeat(testRepo, 1),
                                                                    "FerramAerospaceResearch")
                                               .Select(am => am.Latest(ReleaseStatus.stable, crit)?.version.ToString())
                                               .ToArray();

                // Assert
                CollectionAssert.AreEquivalent(new string[] { "v0.14.3.2" },
                                               versions);
            }
        }

        [Test]
        public void UpdateRegistryZip()
        {
            // Arrange
            var user     = new NullUser();
            var testRepo = new Repository("testRepo", TestData.TestKANZip());
            using (var repoData = new TemporaryRepositoryData(user, testRepo))
            {
                var crit = new GameVersionCriteria(GameVersion.Parse("0.25.0"));

                // Act
                var versions = repoData.Manager.GetAvailableModules(Enumerable.Repeat(testRepo, 1),
                                                                    "FerramAerospaceResearch")
                                               .Select(am => am.Latest(ReleaseStatus.stable, crit)?.version.ToString())
                                               .ToArray();

                // Assert
                CollectionAssert.AreEquivalent(new string[] { "v0.14.3.2" },
                                               versions);
            }
        }

        [Test]
        public void BadKanTarGz()
        {
            Assert.DoesNotThrow(delegate
            {
                var user = new NullUser();
                var badRepo = new Repository("badRepo", TestData.BadKANTarGz());
                using (var repoData = new TemporaryRepositoryData(user, badRepo))
                {
                }
            });
        }

        [Test]
        public void BadKanZip()
        {
            Assert.DoesNotThrow(delegate
            {
                var user = new NullUser();
                var badRepo = new Repository("badRepo", TestData.BadKANZip());
                using (var repoData = new TemporaryRepositoryData(user, badRepo))
                {
                }
            });
        }

        [Test]
        public void Prepopulate_PreviouslyLoadedDir_LoadsMetadata()
        {
            // Arrange
            var game  = new Mock<IGame>();
            var user  = new NullUser();
            var repos = new Repository[] { new Repository("TestRepo", TestData.TestKANTarGz()) };
            using (var reposDir = new TemporaryDirectory())
            {
                var prev  = new RepositoryDataManager(reposDir);
                prev.Update(repos, game.Object, true,
                            new NetAsyncDownloader(user, () => null ), user);
                var sut = new RepositoryDataManager(reposDir);

                // Act
                sut.Prepopulate(repos, null);

                // Assert
                CollectionAssert.IsNotEmpty(sut.GetAllAvailableModules(repos));
            }
        }

        // CWAN fork (cwan.11): how old the saved list is, without asking the server
        [Test]
        public void SavedListTime_NoFile_Null()
        {
            using (var reposDir = new TemporaryDirectory())
            {
                var repos = new Repository[] { new Repository("TestRepo", TestData.TestKANTarGz()) };

                Assert.IsNull(new RepositoryDataManager(reposDir).SavedListTime(repos));
            }
        }

        [Test]
        public void SavedListTime_TwoRepos_Oldest()
        {
            var game  = new Mock<IGame>();
            var user  = new NullUser();
            var repos = new Repository[]
            {
                new Repository("One", TestData.TestKANTarGz()),
                new Repository("Two", TestData.TestKANZip()),
            };
            using (var reposDir = new TemporaryDirectory())
            {
                var sut = new RepositoryDataManager(reposDir);
                sut.Update(repos, game.Object, true,
                           new NetAsyncDownloader(user, () => null), user);
                var older = DateTime.Now - TimeSpan.FromDays(9);
                var files = Directory.GetFiles(reposDir)
                                     .Where(f => Path.GetFileName(f) != "etags.json")
                                     .ToArray();
                Assert.AreEqual(2, files.Length);
                File.SetLastWriteTime(files[0], DateTime.Now - TimeSpan.FromDays(2));
                File.SetLastWriteTime(files[1], older);

                var time = sut.SavedListTime(repos);

                Assert.IsNotNull(time);
                Assert.Less((time!.Value - older).Duration(), TimeSpan.FromSeconds(2));
            }
        }
    }
}
