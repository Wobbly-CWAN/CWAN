#if NETFRAMEWORK || WINDOWS

using System;
using System.Linq;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using Newtonsoft.Json.Linq;
using NUnit.Framework;

using CKAN;
using CKAN.GUI;

using Tests.Data;

namespace Tests.GUI
{
    /// <summary>
    /// CWAN fork: which mods go when the player skips a download that failed
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class SkippedDownloadTests
    {
        // The player's own pick: the pack stays, and is asked about again
        [TestCase("Pack One",          "Pack One Lib",      "One",       "One")]
        // CWAN picked without a question: the next round would pick the same, so the pack goes
        [TestCase("Pack",              "Pack One Lib",      "One",       "One Pack")]
        // The pick was made one level above what's skipped
        [TestCase("Pack One",          "Pack One Lib",      "Lib",       "Lib One")]
        // A pick that only provides what's needed counts as well
        [TestCase("VPack Provider1",   "VPack Provider1",   "Provider1", "Provider1")]
        [TestCase("VPack",             "VPack Provider1",   "Provider1", "Provider1 VPack")]
        public void CanChooseAgain_SkippedDownload_RemovesExpected(string picked,
                                                                   string changeset,
                                                                   string skipped,
                                                                   string expected)
        {
            static string Provider(string identifier)
            {
                var json = JObject.Parse(EditionCatalog.Mod(identifier, "1.0"));
                json.Add("provides", new JArray("Virtual"));
                return json.ToString();
            }
            var user = new NullUser();
            var mods = new string[]
            {
                EditionCatalog.Mod("Lib",   "1.0"),
                EditionCatalog.Mod("One",   "1.0", EditionCatalog.Need("Lib")),
                EditionCatalog.Mod("Two",   "1.0"),
                EditionCatalog.Mod("Pack",  "1.0", new JObject()
                {
                    { "any_of", new JArray(EditionCatalog.Need("One"), EditionCatalog.Need("Two")) },
                }),
                Provider("Provider1"),
                Provider("Provider2"),
                EditionCatalog.Mod("VPack", "1.0", EditionCatalog.Need("Virtual")),
            };
            using (var gameDir  = new TemporaryDirectory())
            using (var repo     = new TemporaryRepository(mods))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                EditionCatalog.MakeInstall(gameDir, false);
                var inst = new CKAN.GameInstance(new CKAN.Games.WobblyLife.WobblyLife(), gameDir, "skipped");
                try
                {
                    using (var regMgr = RegistryManager.Instance(inst, repoData.Manager,
                                                                 new Repository[] { repo.repo }))
                    {
                        var registry  = regMgr.registry;
                        var stability = inst.StabilityToleranceConfig;
                        var crit      = inst.VersionCriteria();
                        CkanModule[] Modules(string names)
                            => names.Split(' ')
                                    .Select(name => registry.LatestAvailable(name, stability, crit)!)
                                    .ToArray();
                        var toInstall = Modules(picked);

                        // Act, as the window does it
                        var gone = Registry.FindReverseDependencies(
                                       new string[] { skipped },
                                       Array.Empty<CkanModule>(),
                                       Modules(changeset),
                                       registry.InstalledDlls, registry.InstalledDlc,
                                       rel => Main.CanChooseAgain(rel, toInstall, registry, stability, crit));

                        // Assert
                        CollectionAssert.AreEquivalent(expected.Split(' '), gone.ToArray());
                    }
                }
                finally
                {
                    RegistryManager.DisposeInstance(inst);
                }
            }
        }
    }
}

#endif
