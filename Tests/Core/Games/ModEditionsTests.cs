using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

using CKAN;
using CKAN.Games.WobblyLife;
using Tests.Core.Relationships;
using Tests.Data;

namespace Tests.Core.Games
{
    [TestFixture]
    public class ModEditionsTests
    {
        private static ModEdition? Of(string identifier, params string[] extra)
        {
            var all = RelationshipResolverTests.MergeWithDefaults(EditionMods.Json.Concat(extra).ToArray())
                                               .Select(CkanModule.FromJson)
                                               .ToDictionary(m => m.identifier);
            return ModEditions.Of(all[identifier],
                                  id => all.TryGetValue(id, out var m) ? m : null);
        }

        [TestCase("BepInEx",               ModEdition.Steam),
         TestCase("ModdingToolkit",        ModEdition.Steam),
         TestCase("MapOverlay",            ModEdition.Steam),
         TestCase("BepInEx-IL2CPP",        ModEdition.GamePass),
         TestCase("ModdingToolkit-IL2CPP", ModEdition.GamePass),
         TestCase("MapOverlay-IL2CPP",     ModEdition.GamePass),
         TestCase("Either",                null)]
        public void Of_CatalogEntries(string identifier, ModEdition? expected)
            => Assert.AreEqual(expected, Of(identifier));

        [TestCase(@"""depends"": [ { ""any_of"": [ { ""name"": ""ModdingToolkit"" },
                                                 { ""name"": ""ModdingToolkit-IL2CPP"" } ] } ]"),
         TestCase(@"""depends"": [ { ""name"": ""BepInEx"" }, { ""name"": ""BepInEx-IL2CPP"" } ]"),
         TestCase(@"""depends"": [ { ""name"": ""NotInTheCatalog"" } ]")]
        public void Of_NoOneEdition_Null(string depends)
            => Assert.IsNull(Of("X", $@"{{ ""identifier"": ""X"", ""version"": ""1.0"", {depends} }}"));

        [Test]
        public void Of_Cycle_EndsWithNull()
            => Assert.IsNull(Of("A",
                                @"{ ""identifier"": ""A"", ""version"": ""1.0"", ""depends"": [ { ""name"": ""B"" } ] }",
                                @"{ ""identifier"": ""B"", ""version"": ""1.0"", ""depends"": [ { ""name"": ""A"" } ] }"));

        [TestCase(new string[] { "WobblyLife-Mono" },   ModEdition.Steam),
         TestCase(new string[] { "WobblyLife-IL2CPP" }, ModEdition.GamePass),
         TestCase(new string[] { },                     null),
         TestCase(new string[] { "WobblyLife-Mono", "WobblyLife-IL2CPP" }, null)]
        public void OfInstance_Flavours(string[] dlcs, ModEdition? expected)
            => Assert.AreEqual(expected, ModEditions.OfInstance(new List<string>(dlcs)));
    }
}
