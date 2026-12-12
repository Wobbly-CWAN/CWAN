using System;
using System.Collections.Generic;
using System.Linq;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

using CKAN;

namespace Tests.Core.Types
{
    /// <summary>
    /// The game version properties were renamed from ksp_version* to game_version* in spec v1.37.
    /// The old names are read as aliases, only the new names are written,
    /// and a module that has both names of a property is rejected.
    /// </summary>
    [TestFixture]
    public class GameVersionPropertiesTests
    {
        [Test]
        public void Normalize_OldNames_RenamedInPlace()
        {
            // Arrange
            var json = JObject.Parse(@"{
                ""identifier"":         ""Mod"",
                ""ksp_version_min"":    ""1.0"",
                ""version"":            ""1.0"",
                ""ksp_version_max"":    ""1.2.0.0"",
                ""ksp_version_strict"": true,
                ""license"":            ""MIT""
            }");

            // Act
            GameVersionProperties.Normalize(json);

            // Assert
            CollectionAssert.AreEqual(new string[]
                                      {
                                          "identifier", "game_version_min", "version",
                                          "game_version_max", "game_version_strict", "license",
                                      },
                                      json.Properties().Select(p => p.Name));
            Assert.AreEqual("1.0",     (string?)json["game_version_min"]);
            Assert.AreEqual("1.2.0.0", (string?)json["game_version_max"]);
            Assert.AreEqual(true,      (bool?)json["game_version_strict"]);
        }

        [TestCase(@"{ ""game_version"": ""1.2"" }"),
         TestCase(@"{ ""game_version_min"": ""1.0"", ""ksp_version_max"": ""1.2"" }")]
        public void Normalize_NoConflict_DoesNotThrow(string json)
        {
            var obj = JObject.Parse(json);
            Assert.DoesNotThrow(() => GameVersionProperties.Normalize(obj));
            CollectionAssert.IsEmpty(GameVersionProperties.Aliases.Keys.Where(obj.ContainsKey));
        }

        [TestCase(@"{ ""game_version"": ""1.2"", ""ksp_version"": ""1.2"" }"),
         TestCase(@"{ ""ksp_version"": ""1.1"", ""game_version"": ""1.2"" }"),
         TestCase(@"{ ""game_version_min"": ""1.0"", ""ksp_version_min"": ""1.1"" }"),
         TestCase(@"{ ""game_version_max"": ""1.2"", ""ksp_version_max"": ""1.3"" }"),
         TestCase(@"{ ""game_version_strict"": false, ""ksp_version_strict"": true }")]
        public void Normalize_BothNames_Throws(string json)
        {
            var exc = Assert.Throws<BadMetadataKraken>(() => GameVersionProperties.Normalize(JObject.Parse(json)));
            StringAssert.Contains("old name", exc?.Message);
        }

        [Test]
        public void Normalize_Dictionary_Renames()
        {
            // Arrange
            var dict = new Dictionary<string, JToken>
            {
                { "author",      "Someone" },
                { "ksp_version", "1.2"     },
            };

            // Act
            GameVersionProperties.Normalize(dict);

            // Assert
            CollectionAssert.AreEquivalent(new string[] { "author", "game_version" }, dict.Keys);
            Assert.AreEqual("1.2", (string?)dict["game_version"]);
        }

        [Test]
        public void Normalize_DictionaryWithBothNames_Throws()
        {
            var dict = new Dictionary<string, JToken>
            {
                { "game_version_max", "1.2" },
                { "ksp_version_max",  "1.3" },
            };
            Assert.Throws<BadMetadataKraken>(() => GameVersionProperties.Normalize(dict));
        }

        [TestCase("ksp_version",        ExpectedResult = "game_version"),
         TestCase("ksp_version_min",    ExpectedResult = "game_version_min"),
         TestCase("ksp_version_max",    ExpectedResult = "game_version_max"),
         TestCase("ksp_version_strict", ExpectedResult = "game_version_strict"),
         TestCase("game_version",       ExpectedResult = "game_version"),
         TestCase("author",             ExpectedResult = "author")]
        public string CurrentName_Works(string name)
            => GameVersionProperties.CurrentName(name);

        [TestCase(@"""ksp_version"": ""1.2.0.0"", ""ksp_version_strict"": true",
                  "1.2.0.0", null, null, true),
         TestCase(@"""game_version"": ""1.2.0.0"", ""game_version_strict"": true",
                  "1.2.0.0", null, null, true),
         TestCase(@"""ksp_version_min"": ""1.0"", ""ksp_version_max"": ""1.2""",
                  null, "1.0", "1.2", false),
         TestCase(@"""game_version_min"": ""1.0"", ""game_version_max"": ""1.2""",
                  null, "1.0", "1.2", false),
         TestCase(@"""game_version_min"": ""1.0"", ""ksp_version_max"": ""1.2""",
                  null, "1.0", "1.2", false),
         TestCase(@"""ksp_version_strict"": true",
                  null, null, null, true),
         TestCase(@"""game_version_strict"": false",
                  null, null, null, false),
         TestCase(@"""ksp_version_strict"": false",
                  null, null, null, false)]
        public void CkanModule_EitherName_ReadAndWrittenWithNewName(string  compatJson,
                                                                    string? version,
                                                                    string? min,
                                                                    string? max,
                                                                    bool    strict)
        {
            var json = ModuleJson(compatJson);
            // FromJson populates an object, registry.json and repository data use the constructor
            foreach (var module in new CkanModule?[]
                                   {
                                       CkanModule.FromJson(json),
                                       JsonConvert.DeserializeObject<CkanModule>(json),
                                       JObject.Parse(json).ToObject<CkanModule>(),
                                   })
            {
                Assert.IsNotNull(module);
                AssertVersions(module!, version, min, max, strict);

                var written = JObject.Parse(module!.ToJson());
                CollectionAssert.IsEmpty(GameVersionProperties.Aliases.Keys.Where(written.ContainsKey),
                                         "Old names are not written");
                Assert.AreEqual(version, (string?)written["game_version"]);
                Assert.AreEqual(min,     (string?)written["game_version_min"]);
                Assert.AreEqual(max,     (string?)written["game_version_max"]);
                // false is the default and is left out
                Assert.AreEqual(strict ? true : null, (bool?)written["game_version_strict"]);

                // Round trip
                AssertVersions(CkanModule.FromJson(module.ToJson()), version, min, max, strict);
            }
        }

        [TestCase(@"""game_version"": ""1.2"", ""ksp_version"": ""1.2"""),
         TestCase(@"""ksp_version"": ""1.1"", ""game_version"": ""1.2"""),
         TestCase(@"""game_version_min"": ""1.0"", ""ksp_version_min"": ""1.1"""),
         TestCase(@"""ksp_version_max"": ""1.3"", ""game_version_max"": ""1.2"""),
         TestCase(@"""game_version_strict"": false, ""ksp_version_strict"": true"),
         TestCase(@"""ksp_version_strict"": false, ""game_version_strict"": false")]
        public void CkanModule_BothNames_Throws(string compatJson)
        {
            var json = ModuleJson(compatJson);
            AssertBadMetadata(() => CkanModule.FromJson(json));
            AssertBadMetadata(() => JsonConvert.DeserializeObject<CkanModule>(json));
        }

        [Test]
        public void CkanModule_GameVersionWithOldMin_Throws()
        {
            // The old names feed the existing rule against mixing game_version with min/max
            var json = ModuleJson(@"""game_version"": ""1.2"", ""ksp_version_min"": ""1.0""");
            Assert.That(() => CkanModule.FromJson(json),
                        Throws.Exception.With.InnerException.TypeOf<InvalidModuleAttributesKraken>());
        }

        [TestCase(@"""game_version"": ""1.2.0.0"""),
         TestCase(@"""game_version_min"": ""1.0"", ""game_version_max"": ""1.2"""),
         TestCase(@"""game_version_strict"": true"),
         TestCase(@"""ksp_version"": ""1.2.0.0"""),
         TestCase(@"""ksp_version_min"": ""1.0"", ""ksp_version_max"": ""1.2"""),
         TestCase(@"""ksp_version_strict"": true"),
         TestCase(@"""game_version_min"": ""1.0"", ""ksp_version_max"": ""1.2""")]
        public void Schema_EitherName_Valid(string compatJson)
        {
            var errors = CKANSchema.schema!.Validate(ModuleJson(compatJson));
            CollectionAssert.IsEmpty(errors, string.Join(Environment.NewLine, errors));
        }

        [TestCase(@"""game_version"": ""1.2.x"""),
         TestCase(@"""game_version_min"": ""latest"""),
         TestCase(@"""game_version_max"": 1.2"),
         TestCase(@"""game_version_strict"": ""yes"""),
         TestCase(@"""game_version"": ""1.2"", ""ksp_version"": ""1.2"""),
         TestCase(@"""game_version_min"": ""1.0"", ""ksp_version_min"": ""1.0"""),
         TestCase(@"""game_version_max"": ""1.2"", ""ksp_version_max"": ""1.2"""),
         TestCase(@"""game_version_strict"": true, ""ksp_version_strict"": true")]
        public void Schema_BadValueOrBothNames_Invalid(string compatJson)
        {
            CollectionAssert.IsNotEmpty(CKANSchema.schema!.Validate(ModuleJson(compatJson)));
        }

        private static void AssertVersions(CkanModule module,
                                           string?    version,
                                           string?    min,
                                           string?    max,
                                           bool       strict)
        {
            Assert.AreEqual(version, module.ksp_version?.ToString());
            Assert.AreEqual(min,     module.ksp_version_min?.ToString());
            Assert.AreEqual(max,     module.ksp_version_max?.ToString());
            Assert.AreEqual(strict,  module.ksp_version_strict);
        }

        private static void AssertBadMetadata(TestDelegate code)
        {
            // Json.NET wraps exceptions from [OnDeserialized] methods
            Assert.That(code,
                        Throws.TypeOf<BadMetadataKraken>()
                              .Or.InnerException.TypeOf<BadMetadataKraken>());
        }

        private static string ModuleJson(string compatJson)
            => $@"{{
                ""spec_version"": ""v1.37"",
                ""identifier"":   ""GameVersionMod"",
                ""name"":         ""Game Version Mod"",
                ""abstract"":     ""A module with game versions"",
                ""author"":       ""Someone"",
                ""version"":      ""1.0.0"",
                ""license"":      ""MIT"",
                ""download"":     ""https://example.com/GameVersionMod.zip"",
                {compatJson}
            }}";
    }
}
