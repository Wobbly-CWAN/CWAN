using System;
using System.Linq;

using CKAN;
using CKAN.Games.WobblyLife;
using CKAN.Instances;

namespace Tests.Data
{
    /// <summary>
    /// CWAN fork: a modded copy with its loader, and a catalog of BepInEx and toolkit releases
    /// </summary>
    public sealed class ToolkitCatalog : IDisposable
    {
        /// <param name="gameVersion">The copy's game version</param>
        /// <param name="releases">The toolkit releases the catalog has</param>
        public ToolkitCatalog(string gameVersion, params (string version, string min, string max)[] releases)
        {
            WobblyLifeDirs.MakeLoader(copy);
            WobblyLifeDirs.Make(copy, gameVersion);
            new CopyMetadata() { Version = gameVersion }.Save(copy);
            Instance = new GameInstance(new WobblyLife(), copy, "Modded");
            repo     = new TemporaryRepository(
                           releases.Select(r => ToolkitJson(r.version, r.min, r.max))
                                   .Prepend(BepInExJson)
                                   .ToArray());
            repoData = new TemporaryRepositoryData(new NullUser(), repo.repo);
            regMgr   = RegistryManager.Instance(Instance, repoData.Manager, new[] { repo.repo });
        }

        public GameInstance Instance { get; }
        public Registry     Registry => regMgr.registry;
        public string       Dir      => copy;

        /// <summary>
        /// Install the loader and the toolkit as CWAN records them, files included.
        /// The stored entry may differ from the catalog's.
        /// </summary>
        public void Install(string version, string min, string max)
        {
            Registry.RegisterModule(CkanModule.FromJson(BepInExJson), Array.Empty<string>(),
                                    Instance, false);
            Register(version, min, max);
            WobblyLifeDirs.AddToolkit(copy);
        }

        public void Register(string version, string min, string max)
            => Registry.RegisterModule(CkanModule.FromJson(ToolkitJson(version, min, max)),
                                       Array.Empty<string>(), Instance, false);

        public void Dispose()
        {
            regMgr.Dispose();
            repoData.Dispose();
            repo.Dispose();
            copy.Dispose();
        }

        private const string BepInExJson =
            @"{""spec_version"": ""v1.4"", ""identifier"": ""BepInEx"", ""version"": ""5.4.0"",
               ""download"": ""https://example.invalid/b.zip""}";

        private static string ToolkitJson(string version, string min, string max)
            => $@"{{""spec_version"": ""v1.4"", ""identifier"": ""ModdingToolkit"", ""version"": ""{version}"",
                   ""ksp_version_min"": ""{min}"", ""ksp_version_max"": ""{max}"",
                   ""depends"": [{{""name"": ""BepInEx""}}],
                   ""download"": ""https://example.invalid/t-{version}.zip""}}";

        private readonly TemporaryDirectory      copy = new TemporaryDirectory();
        private readonly TemporaryRepository     repo;
        private readonly TemporaryRepositoryData repoData;
        private readonly RegistryManager         regMgr;
    }
}
