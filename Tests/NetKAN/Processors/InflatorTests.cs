using System;
using System.Linq;

using NUnit.Framework;
using Moq;

using CKAN;
using CKAN.Extensions;
using CKAN.Games.KerbalSpaceProgram;
using CKAN.NetKAN.Model;
using CKAN.NetKAN.Processors;
using CKAN.NetKAN.Services;
using CKAN.NetKAN.Transformers;
using Tests.Data;

namespace Tests.NetKAN.Processors
{
    [TestFixture]
    public class InflatorTests
    {
        [Test]
        public void Inflate_WithTestNetkan_Inflates()
        {
            // Arrange
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetFileCache(cacheDir))
            {
                var http     = new Mock<IHttpService>();
                var game     = new KerbalSpaceProgram();
                var modSvc   = new ModuleService(game);
                var fileSvc  = new FileService(cache);
                var sut      = new Inflator(null, null, null,
                                            game, cache, http.Object, modSvc, fileSvc);
                var filename = TestData.TestNetkanPath();
                var netkans  = YamlExtensions.Parse(TestData.TestNetkanContents())
                                             .Select(yaml => new Metadata(yaml))
                                             .ToArray();
                var opts     = new TransformOptions(1, 0, null, null, false, null);
                http.Setup(h => h.DownloadText(It.Is<Uri>(u => u.AbsolutePath.StartsWith("/repos/")
                                                               && !u.AbsolutePath.EndsWith("/releases")),
                                               It.IsAny<string?>(), It.IsAny<string?>()))
                    .Returns(@"{
                                 ""name"": ""Example Project"",
                                 ""owner"": {
                                     ""login"": ""authoruser"",
                                     ""type"":  ""User""
                                 },
                                 ""license"": {
                                     ""spdx_id"": ""GPL-3.0""
                                 },
                                 ""html_url"": ""https://github.com/ExampleAccount/ExampleProject"",
                             }");
                http.Setup(h => h.DownloadText(It.Is<Uri>(u => u.AbsolutePath.StartsWith("/repos/")
                                                               && u.AbsolutePath.EndsWith("/releases")),
                                               It.IsAny<string?>(), It.IsAny<string?>()))
                    .Returns(@"[
                                 {
                                     ""author"": {
                                         ""login"": ""ExampleProject""
                                     },
                                     ""tag_name"": ""1.0"",
                                     ""published_at"": ""2025-01-05T00:00:00Z"",
                                     ""assets"": [
                                         {
                                             ""name"":                 ""download.zip"",
                                             ""browser_download_url"": ""http://github.example/download/1.0""
                                         }
                                     ]
                                 }
                             ]");
                http.Setup(h => h.DownloadText(It.Is<Uri>(u => u.Host == "spacedock.info"),
                                               It.IsAny<string?>(), It.IsAny<string?>()))
                    .Returns(@"{""name"":""Doge Coin Flag"",""id"":1234,""game"":""Kerbal Space Program"",""game_id"":3102,""short_description"":""A fake mod for testing"",""downloads"":0,""followers"":0,""author"":""pjf"",""default_version_id"":1,""shared_authors"":[],""license"":""MIT"",""url"":""/mod/1234/DogeCoinFlag"",""versions"":[{""friendly_version"":""1.0"",""game_version"":""1.2.2"",""id"":1,""download_path"":""/mod/1234/DogeCoinFlag/download/1.0"",""downloads"":0}],""description"":""A fake mod for testing""}");

                http.Setup(h => h.DownloadModule(It.IsAny<Metadata>()))
                    .Returns(TestData.DogeCoinFlagImportableZip());

                // Act
                var metadatas = sut.Inflate(filename, netkans, opts)
                                   .ToArray();

                // Assert
                CollectionAssert.IsNotEmpty(metadatas);
            }
        }

        [Test]
        public void Inflate_OldGameVersionNames_WritesNewNames()
        {
            // Arrange
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetFileCache(cacheDir))
            {
                var http     = new Mock<IHttpService>();
                var game     = new KerbalSpaceProgram();
                var modSvc   = new ModuleService(game);
                var fileSvc  = new FileService(cache);
                var sut      = new Inflator(null, null, null,
                                            game, cache, http.Object, modSvc, fileSvc);
                var netkans  = YamlExtensions.Parse(@"
                                   identifier: DogeCoinFlag
                                   $kref: '#/ckan/github/testuser/testrepo'
                                   ksp_version_min: '1.8'
                                   ksp_version_max: '1.12'
                                   x_netkan_override:
                                     - version: '1.0'
                                       override:
                                         ksp_version_strict: true
                                   ")
                                             .Select(yaml => new Metadata(yaml))
                                             .ToArray();
                var opts     = new TransformOptions(1, 0, null, null, false, null);
                http.Setup(h => h.DownloadText(It.Is<Uri>(u => u.AbsolutePath.StartsWith("/repos/")
                                                               && !u.AbsolutePath.EndsWith("/releases")),
                                               It.IsAny<string?>(), It.IsAny<string?>()))
                    .Returns(@"{
                                 ""name"": ""Example Project"",
                                 ""owner"": {
                                     ""login"": ""authoruser"",
                                     ""type"":  ""User""
                                 },
                                 ""license"": {
                                     ""spdx_id"": ""GPL-3.0""
                                 },
                                 ""html_url"": ""https://github.com/ExampleAccount/ExampleProject"",
                             }");
                http.Setup(h => h.DownloadText(It.Is<Uri>(u => u.AbsolutePath.StartsWith("/repos/")
                                                               && u.AbsolutePath.EndsWith("/releases")),
                                               It.IsAny<string?>(), It.IsAny<string?>()))
                    .Returns(@"[
                                 {
                                     ""author"": {
                                         ""login"": ""ExampleProject""
                                     },
                                     ""tag_name"": ""1.0"",
                                     ""published_at"": ""2025-01-05T00:00:00Z"",
                                     ""assets"": [
                                         {
                                             ""name"":                 ""download.zip"",
                                             ""browser_download_url"": ""http://github.example/download/1.0""
                                         }
                                     ]
                                 }
                             ]");
                http.Setup(h => h.DownloadModule(It.IsAny<Metadata>()))
                    .Returns(TestData.DogeCoinFlagImportableZip());

                // Act
                var json = sut.Inflate("DogeCoinFlag.netkan", netkans, opts)
                              .Single()
                              .AllJson;

                // Assert
                CollectionAssert.IsEmpty(GameVersionProperties.Aliases.Keys.Where(json.ContainsKey),
                                         "No ksp_version* properties in the output");
                Assert.IsNotNull(json["game_version_min"]);
                Assert.AreEqual("1.12", (string?)json["game_version_max"]);
                Assert.AreEqual(true,   (bool?)json["game_version_strict"]);
                Assert.AreEqual("v1.37", (string?)json["spec_version"]);
            }
        }

        // CWAN fork: netkan writes the mark by itself
        [TestCase("CWAN/scripts",    "v1.38"),
         TestCase("BepInEx/plugins", "v1.37")]
        public void Inflate_InstallTarget_SetsSpecVersion(string installTo, string specVersion)
        {
            // Arrange
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetFileCache(cacheDir))
            {
                var http    = new Mock<IHttpService>();
                var game    = new CKAN.Games.WobblyLife.WobblyLife();
                var sut     = new Inflator(null, null, null, game, cache, http.Object,
                                           new ModuleService(game), new FileService(cache));
                var netkans = YamlExtensions.Parse($@"
                                  identifier: DogeCoinFlag
                                  $kref: '#/ckan/github/testuser/testrepo'
                                  abstract: A test mod
                                  game_version: '1.2'
                                  install:
                                    - find: DogeCoinFlag
                                      install_to: {installTo}
                                  ")
                                            .Select(yaml => new Metadata(yaml))
                                            .ToArray();
                var opts    = new TransformOptions(1, 0, null, null, false, null);
                http.Setup(h => h.DownloadText(It.Is<Uri>(u => u.AbsolutePath.StartsWith("/repos/")
                                                               && !u.AbsolutePath.EndsWith("/releases")),
                                               It.IsAny<string?>(), It.IsAny<string?>()))
                    .Returns(@"{
                                 ""name"": ""Example Project"",
                                 ""owner"": {
                                     ""login"": ""authoruser"",
                                     ""type"":  ""User""
                                 },
                                 ""license"": {
                                     ""spdx_id"": ""GPL-3.0""
                                 },
                                 ""html_url"": ""https://github.com/ExampleAccount/ExampleProject"",
                             }");
                http.Setup(h => h.DownloadText(It.Is<Uri>(u => u.AbsolutePath.StartsWith("/repos/")
                                                               && u.AbsolutePath.EndsWith("/releases")),
                                               It.IsAny<string?>(), It.IsAny<string?>()))
                    .Returns(@"[
                                 {
                                     ""author"": {
                                         ""login"": ""ExampleProject""
                                     },
                                     ""tag_name"": ""1.0"",
                                     ""published_at"": ""2025-01-05T00:00:00Z"",
                                     ""assets"": [
                                         {
                                             ""name"":                 ""download.zip"",
                                             ""browser_download_url"": ""http://github.example/download/1.0""
                                         }
                                     ]
                                 }
                             ]");
                http.Setup(h => h.DownloadModule(It.IsAny<Metadata>()))
                    .Returns(TestData.DogeCoinFlagImportableZip());

                // Act
                var json = sut.Inflate("DogeCoinFlag.netkan", netkans, opts)
                              .Single()
                              .AllJson;

                // Assert
                Assert.AreEqual(specVersion, (string?)json["spec_version"]);
            }
        }

        [Test]
        public void Inflate_BothGameVersionNames_Throws()
        {
            // Arrange
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetFileCache(cacheDir))
            {
                var http    = new Mock<IHttpService>();
                var game    = new KerbalSpaceProgram();
                var sut     = new Inflator(null, null, null, game, cache, http.Object,
                                           new ModuleService(game), new FileService(cache));
                var netkans = YamlExtensions.Parse(@"
                                  identifier: DogeCoinFlag
                                  $kref: '#/ckan/github/testuser/testrepo'
                                  game_version: '1.12'
                                  ksp_version: '1.11'
                                  ")
                                            .Select(yaml => new Metadata(yaml))
                                            .ToArray();
                var opts    = new TransformOptions(1, 0, null, null, false, null);

                // Act / Assert
                var exc = Assert.Throws<BadMetadataKraken>(() =>
                    sut.Inflate("DogeCoinFlag.netkan", netkans, opts).ToArray());
                StringAssert.Contains("ksp_version", exc?.Message);
            }
        }

        [Test]
        public void ValidateCkan_ValidModule_DoesNotThrow()
        {
            // Arrange
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetFileCache(cacheDir))
            {
                var game    = new KerbalSpaceProgram();
                var http    = new Mock<IHttpService>();
                var modSvc  = new ModuleService(game);
                var fileSvc = new FileService(cache);
                var sut     = new Inflator(null, null, null,
                                           game, cache, http.Object, modSvc, fileSvc);
                var ckans   = YamlExtensions.Parse(TestData.DogeCoinPlugin())
                                            .Select(yaml => new Metadata(yaml))
                                            .ToArray();
                http.Setup(h => h.DownloadModule(It.IsAny<Metadata>()))
                    .Returns(TestData.DogeCoinPluginZip());

                // Act / Assert
                Assert.DoesNotThrow(() => sut.ValidateCkan(ckans.Single()));
            }
        }
    }
}
