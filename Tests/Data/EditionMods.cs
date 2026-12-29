using System;
using System.Collections.Generic;
using System.Linq;

using CKAN;
using CKAN.Games.WobblyLife;
using CKAN.Versioning;
using Tests.Core.Relationships;

namespace Tests.Data
{
    /// <summary>
    /// CWAN fork: entries with the depends of the real catalog's Steam and PC Game Pass mods,
    /// and a Wobbly Life instance to look at them from
    /// </summary>
    public static class EditionMods
    {
        public static readonly string[] Json = new string[]
        {
            @"{ ""identifier"": ""BepInEx"", ""name"": ""BepInEx"", ""version"": ""5.4.23.6"",
                ""depends"": [ { ""name"": ""WobblyLife-Mono"" } ] }",
            @"{ ""identifier"": ""BepInEx-IL2CPP"", ""name"": ""BepInEx 6"", ""version"": ""6.0.0-be.794-cwan.2"",
                ""depends"": [ { ""name"": ""WobblyLife-IL2CPP"" } ], ""conflicts"": [ { ""name"": ""BepInEx"" } ] }",
            @"{ ""identifier"": ""ModdingToolkit"", ""name"": ""Modding Toolkit"", ""version"": ""0.7.0"",
                ""depends"": [ { ""name"": ""BepInEx"" } ] }",
            @"{ ""identifier"": ""ModdingToolkit-IL2CPP"", ""name"": ""Modding Toolkit"", ""version"": ""0.7.0"",
                ""depends"": [ { ""name"": ""BepInEx-IL2CPP"", ""min_version"": ""6.0.0-be.794-cwan.2"" },
                               { ""name"": ""WobblyLife-IL2CPP"" } ] }",
            @"{ ""identifier"": ""MapOverlay"", ""name"": ""Map Overlay"", ""version"": ""0.2.0"",
                ""depends"": [ { ""name"": ""BepInEx"" },
                               { ""name"": ""ModdingToolkit"", ""min_version"": ""0.7.0"" } ] }",
            @"{ ""identifier"": ""MapOverlay-IL2CPP"", ""name"": ""Map Overlay"", ""version"": ""0.2.0"",
                ""depends"": [ { ""name"": ""BepInEx-IL2CPP"", ""min_version"": ""6.0.0-be.794-cwan.2"" },
                               { ""name"": ""ModdingToolkit-IL2CPP"", ""min_version"": ""0.7.0"" },
                               { ""name"": ""WobblyLife-IL2CPP"" } ] }",
            @"{ ""identifier"": ""Either"", ""name"": ""Either"", ""version"": ""1.0"" }",
        };

        public static CkanModule Module(string identifier)
            => RelationshipResolverTests.MergeWithDefaults(Json)
                                        .Select(CkanModule.FromJson)
                                        .First(m => m.identifier == identifier);

        /// <param name="flavour">The installed pseudo-module, or null for a folder that says nothing</param>
        /// <param name="test">The registry has all the entries of Json</param>
        public static void With(string? flavour,
                                Action<CKAN.Registry, GameInstance, RepositoryDataManager> test)
        {
            var user = new NullUser();
            using (var dir = new TemporaryDirectory())
            using (var repo = new TemporaryRepository(RelationshipResolverTests.MergeWithDefaults(Json)
                                                                              .ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                WobblyLifeDirs.Make(dir);
                var inst     = new GameInstance(new WobblyLife(), dir, "Editions");
                var registry = new CKAN.Registry(repoData.Manager, repo.repo);
                if (flavour != null)
                {
                    registry.SetDlcs(new Dictionary<string, UnmanagedModuleVersion>()
                    {
                        { flavour, new UnmanagedModuleVersion("1.0") },
                    });
                }
                test(registry, inst, repoData.Manager);
            }
        }
    }
}
