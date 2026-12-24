using NUnit.Framework;

using CKAN.Instances;
using CKAN.Versioning;
using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: whether a copy's toolkit supports a game version
    /// </summary>
    [TestFixture]
    public class CopyToolkitTests
    {
        [TestCase("1.2.0.0")]
        [TestCase("1.2.1.0")]
        public void Fit_InstalledForTheVersionOrItsHotfix_Fits(string game)
        {
            using (var cat = new ToolkitCatalog(game, ("0.2.0", "1.2", "1.2")))
            {
                cat.Install("0.2.0", "1.2", "1.2");

                Assert.AreEqual(ToolkitFit.Fits, Fit(cat, game));
            }
        }

        [Test]
        public void Fit_CatalogWidenedTheStoredEntry_Fits()
        {
            using (var cat = new ToolkitCatalog("1.3.0.0", ("0.2.0", "1.2", "1.3")))
            {
                cat.Install("0.2.0", "1.2", "1.2");

                Assert.AreEqual(ToolkitFit.Fits, Fit(cat, "1.3.0.0"));
            }
        }

        [Test]
        public void Fit_CatalogNarrowedTheStoredEntry_NotReady()
        {
            using (var cat = new ToolkitCatalog("1.3.0.0", ("0.2.0", "1.2", "1.2")))
            {
                cat.Install("0.2.0", "1.2", "1.3");

                Assert.AreEqual(ToolkitFit.NotReady, Fit(cat, "1.3.0.0"));
            }
        }

        [Test]
        public void Fit_NewerReleaseInTheCatalog_UpdateFirstUntilItsInstalled()
        {
            using (var cat = new ToolkitCatalog("1.3.0.0", ("0.2.0", "1.2", "1.2"), ("0.3.0", "1.2", "1.3")))
            {
                cat.Install("0.2.0", "1.2", "1.2");
                Assert.AreEqual(ToolkitFit.UpdateFirst, Fit(cat, "1.3.0.0"));

                cat.Registry.DeregisterModule(cat.Instance, "ModdingToolkit");
                cat.Register("0.3.0", "1.2", "1.3");

                Assert.AreEqual(ToolkitFit.Fits, Fit(cat, "1.3.0.0"));
            }
        }

        [Test]
        public void Fit_OnlyTheSameVersionInTheCatalog_NotReadyNotUpdateFirst()
        {
            using (var cat = new ToolkitCatalog("1.3.0.0", ("0.2.0", "1.2", "1.2")))
            {
                cat.Install("0.2.0", "1.2", "1.2");

                Assert.AreEqual(ToolkitFit.NotReady, Fit(cat, "1.3.0.0"));
            }
        }

        [Test]
        public void Fit_OnlyAnOlderReleaseFits_NotReadyNotUpdateFirst()
        {
            using (var cat = new ToolkitCatalog("1.3.0.0", ("0.2.0", "1.2", "1.3")))
            {
                cat.Install("0.3.0", "1.2", "1.2");

                Assert.AreEqual(ToolkitFit.NotReady, Fit(cat, "1.3.0.0"));
            }
        }

        [Test]
        public void Fit_EmptyCatalog_StoredEntryCounts()
        {
            using (var cat = new ToolkitCatalog("1.2.0.0"))
            {
                cat.Install("0.2.0", "1.2", "1.2");

                Assert.AreEqual(ToolkitFit.Fits, Fit(cat, "1.2.0.0"));
            }
        }

        [Test]
        public void Fit_NotInstalled_JudgedByTheCatalog()
        {
            using (var empty = new ToolkitCatalog("1.3.0.0"))
            {
                Assert.AreEqual(ToolkitFit.Fits, Fit(empty, "1.3.0.0"));
            }
            using (var old = new ToolkitCatalog("1.3.0.0", ("0.2.0", "1.2", "1.2")))
            {
                Assert.AreEqual(ToolkitFit.NotReady, Fit(old, "1.3.0.0"));
            }
            using (var has = new ToolkitCatalog("1.3.0.0", ("0.2.0", "1.2", "1.3")))
            {
                Assert.AreEqual(ToolkitFit.Fits, Fit(has, "1.3.0.0"));
            }
        }

        [Test]
        public void Fit_NoRegistryOrNotACopy_Fits()
        {
            using (var cat = new ToolkitCatalog("1.3.0.0", ("0.2.0", "1.2", "1.2")))
            {
                Assert.AreEqual(ToolkitFit.Fits,
                                CopyToolkit.Fit(cat.Instance, null, GameVersion.Parse("1.3.0.0")));

                System.IO.File.Delete(CopyMetadata.PathIn(cat.Dir));

                Assert.AreEqual(ToolkitFit.Fits, Fit(cat, "1.3.0.0"));
            }
        }

        private static ToolkitFit Fit(ToolkitCatalog cat, string version)
            => CopyToolkit.Fit(cat.Instance, cat.Registry, GameVersion.Parse(version));
    }
}
