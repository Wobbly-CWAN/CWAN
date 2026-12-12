using Newtonsoft.Json.Linq;
using NUnit.Framework;
using CKAN.NetKAN.Model;
using CKAN.NetKAN.Validators;

namespace Tests.NetKAN.Validators
{
    [TestFixture]
    public sealed class VersionStrictValidatorTests
    {
        [Test,
            TestCase("v1.2",  false),
            TestCase("v1.16", true),
        ]
        public void Validate_GoodStrictVersion_DoesNotThrow(string spec_version, bool strict)
        {
            Assert.DoesNotThrow(() => TryVersionStrict(spec_version, strict));
        }

        [Test,
            TestCase("v1.15", true),
        ]
        public void Validate_BadStrictVersion_Throws(string spec_version, bool strict)
        {
            Assert.Throws<CKAN.Kraken>(() => TryVersionStrict(spec_version, strict));
        }

        [TestCase("ksp_version",     "1.2.0.0"),
         TestCase("ksp_version_min", "1.0.0.4"),
         TestCase("ksp_version_max", "1.0.0.5")]
        public void Validate_FourPartGameVersion_OnlyThrowsBeforeV1p37(string property, string version)
        {
            Assert.Throws<CKAN.Kraken>(() => TryGameVersion("v1.36", property, version));
            Assert.DoesNotThrow(() => TryGameVersion("v1.37", property, version));
        }

        [TestCase("ksp_version",     "1.2.0"),
         TestCase("ksp_version",     "any"),
         TestCase("ksp_version_min", "1.0")]
        public void Validate_ThreePartGameVersion_DoesNotThrow(string property, string version)
        {
            Assert.DoesNotThrow(() => TryGameVersion("v1.2", property, version));
        }

        [TestCase("game_version",     "1.2.0"),
         TestCase("game_version",     "1.2.0.0"),
         TestCase("game_version_min", "1.0"),
         TestCase("game_version_max", "1.12")]
        public void Validate_NewGameVersionName_OnlyThrowsBeforeV1p37(string property, string version)
        {
            Assert.Throws<CKAN.Kraken>(() => TryGameVersion("v1.36", property, version));
            Assert.DoesNotThrow(() => TryGameVersion("v1.37", property, version));
        }

        [Test]
        public void Validate_NewStrictName_OnlyThrowsBeforeV1p37()
        {
            Assert.Throws<CKAN.Kraken>(() => TryVersionStrict("v1.36", true, "game_version_strict"));
            Assert.DoesNotThrow(() => TryVersionStrict("v1.37", true, "game_version_strict"));
        }

        private static void TryGameVersion(string spec_version, string property, string version)
        {
            var json = new JObject()
            {
                { "spec_version", spec_version },
                { "identifier",   "AwesomeMod" },
                { property,       version      },
            };
            new VersionStrictValidator().Validate(new Metadata(json));
        }

        private static void TryVersionStrict(string spec_version, bool strict,
                                             string property = "ksp_version_strict")
        {
            // Arrange
            var json = new JObject();
            json["spec_version"] = spec_version;
            json["identifier"]   = "AwesomeMod";
            if (strict)
            {
                json[property] = true;
            }

            // Act
            var val = new VersionStrictValidator();
            val.Validate(new Metadata(json));
        }
    }
}
