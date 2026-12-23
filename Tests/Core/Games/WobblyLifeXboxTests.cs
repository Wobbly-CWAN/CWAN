using System.IO;

using NUnit.Framework;

using CKAN.Games.WobblyLife;
using CKAN.Instances;
using CKAN.Versioning;

using Tests.Data;

namespace Tests.Core.Games
{
    /// <summary>
    /// CWAN fork: what differs for the Xbox app's IL2CPP version of the game
    /// </summary>
    [TestFixture]
    public class WobblyLifeXboxTests
    {
        [TestCase("1.2.0.0"),
         TestCase("1.1.5.0"),
         TestCase("1.3.0.0")]
        public void DetectVersion_NoVersionTxt_FromTheGameConfig(string version)
        {
            using (var dir = new TemporaryDirectory())
            {
                WobblyLifeDirs.MakeGamePass(dir, version);

                Assert.AreEqual(GameVersion.Parse(version),
                                new WobblyLife().DetectVersion(dir.Directory));
                Assert.AreEqual(GameVersion.Parse(version),
                                new GameSource(new WobblyLife(), dir, GameSourceKind.Added).Version);
            }
        }

        [Test]
        public void IsXboxFolder_OurPackageOnly()
        {
            using (var dir = new TemporaryDirectory())
            {
                var config = Path.Combine(dir, "MicrosoftGame.config");
                Assert.IsFalse(WobblyLife.IsXboxFolder(dir));

                File.WriteAllText(config, WobblyLifeDirs.GameConfig());
                Assert.IsTrue(WobblyLife.IsXboxFolder(dir));

                File.WriteAllText(config, WobblyLifeDirs.GameConfig(name: "Some.OtherGame"));
                Assert.IsFalse(WobblyLife.IsXboxFolder(dir));

                File.WriteAllText(config, "<Game><Identity Name=");
                Assert.IsFalse(WobblyLife.IsXboxFolder(dir));

                File.WriteAllText(config,
                                  @"<!DOCTYPE Game [<!ENTITY n ""10192RubberBandGames.WobblyLife"">]>"
                                  + @"<Game><Identity Name=""&n;"" /></Game>");
                Assert.IsFalse(WobblyLife.IsXboxFolder(dir));
            }
        }

        [Test]
        public void RequiredMod_DependsOnTheEdition()
        {
            using (var steam = new TemporaryDirectory())
            using (var xbox  = new TemporaryDirectory())
            {
                WobblyLifeDirs.Make(steam);
                WobblyLifeDirs.MakeGamePass(xbox);

                Assert.IsFalse(WobblyLife.IsIl2Cpp(steam));
                Assert.IsTrue(WobblyLife.IsIl2Cpp(xbox));
                Assert.AreEqual(("ModdingToolkit", new ModuleVersion("0.2.0")),
                                new WobblyLife().RequiredMod(steam));
                Assert.AreEqual(("ModdingToolkit-IL2CPP", new ModuleVersion("0.4.10")),
                                new WobblyLife().RequiredMod(xbox));
            }
        }

        [Test]
        public void PlayProblem_Il2Cpp_NeedsItsLoaderAndToolkit()
        {
            using (var catalog = new GamePassCatalog())
            using (var dir     = new TemporaryDirectory())
            {
                WobblyLifeDirs.MakeGamePass(dir);
                var game = new WobblyLife();
                foreach (var f in new[]
                                  {
                                      "winhttp.dll",
                                      "doorstop_config.ini",
                                      "BepInEx/core/BepInEx.Unity.IL2CPP.dll",
                                      "dotnet/coreclr.dll",
                                  })
                {
                    StringAssert.Contains(f, game.PlayProblem(dir));
                    var path = Path.Combine(dir, f);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllText(path, "");
                }
                var toolkit = Path.Combine(dir, "BepInEx", "plugins", "ModdingToolkit");
                Directory.CreateDirectory(toolkit);

                Extract(catalog, "0.4.9", toolkit);
                StringAssert.Contains("ModdingToolkit-IL2CPP 0.4.10", game.PlayProblem(dir));
                Extract(catalog, "0.4.10", toolkit);
                Assert.IsNull(game.PlayProblem(dir));
            }
        }

        private static void Extract(GamePassCatalog catalog, string version, string into)
        {
            using (var zip = new ICSharpCode.SharpZipLib.Zip.ZipFile(
                                 catalog.Zip(catalog.Module(GamePassCatalog.Toolkit, version))))
            using (var from = zip.GetInputStream(zip.GetEntry("ModdingToolkit/ModdingToolkit.dll")))
            using (var to   = File.Create(Path.Combine(into, "ModdingToolkit.dll")))
            {
                from.CopyTo(to);
            }
        }
    }
}
