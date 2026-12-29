#if NETFRAMEWORK || WINDOWS

using System.IO;

using NUnit.Framework;

using CKAN;
using CKAN.IO;
using CKAN.GUI;
using Tests.Data;

namespace Tests.GUI
{
    [TestFixture]
    public class GuiConfigurationTests
    {
        [Test]
        public void Save_ModListTiles_TableChoiceStays()
        {
            using (var inst = new DisposableKSP())
            {
                var steamLib = new SteamLibrary(null);
                var fresh = GUIConfiguration.LoadOrCreateConfiguration(inst.KSP, steamLib);
                Assert.IsTrue(fresh.ModListTiles);

                fresh.ModListTiles = false;
                fresh.Save(inst.KSP);

                Assert.IsFalse(GUIConfiguration.LoadOrCreateConfiguration(inst.KSP, steamLib).ModListTiles);
            }
        }

        // CWAN fork: tiles became the default, also for settings from before
        [TestCase("{}",                                                       true,  TestName = "OldFile_NoFields_Tiles"),
         TestCase(@"{ ""ModListTiles"": false }",                             true,  TestName = "OldFile_Table_MovedOnce"),
         TestCase(@"{ ""ModListTiles"": false, ""ModListTilesOffered"": true }", false, TestName = "TableChosen_Stays")]
        public void LoadOrCreateConfiguration_Tiles(string json, bool tiles)
        {
            using (var inst = new DisposableKSP())
            {
                File.WriteAllText(Path.Combine(inst.KSP.CkanDir, "GUIConfig.json"), json);

                var result = GUIConfiguration.LoadOrCreateConfiguration(inst.KSP, new SteamLibrary(null));

                Assert.AreEqual(tiles, result.ModListTiles);
                Assert.IsTrue(result.ModListTilesOffered);
            }
        }

        [Test]
        public void LoadOrCreateConfiguration_EmptyJSON_NoFirstStartQuestions()
        {
            // CWAN fork (D27): no refresh or update questions on first start
            using (var inst = new DisposableKSP())
            {
                File.WriteAllText(Path.Combine(inst.KSP.CkanDir, "GUIConfig.json"), "{}");
                var steamLib = new SteamLibrary(null);

                var result = GUIConfiguration.LoadOrCreateConfiguration(inst.KSP, steamLib);

                Assert.IsTrue(result.RefreshOnStartupNoNag);
                Assert.IsTrue(result.CheckForUpdatesOnLaunch);
                Assert.IsTrue(result.CheckForUpdatesOnLaunchNoNag);
            }
        }

        [Test]
        public void LoadOrCreateConfiguration_MalformedXMLFile_ThrowsKraken()
        {
            // Arrange
            using (var inst = new DisposableKSP())
            {
                var xmlPath = Path.Combine(inst.KSP.CkanDir, "GUIConfig.xml");
                using (var stream = new StreamWriter(Path.Combine(inst.KSP.CkanDir,
                                                                  "GUIConfig.xml")))
                {
                    stream.Write("This is not a valid XML file.");
                }
                var steamLib = new SteamLibrary(null);

                // Act / Assert
                Assert.Throws<Kraken>(() => GUIConfiguration.LoadOrCreateConfiguration(inst.KSP, steamLib));
                FileAssert.Exists(xmlPath);
            }
        }

        [Test]
        public void LoadOrCreateConfiguration_CorrectConfigurationFile_Loaded()
        {
            // Arrange
            using (var inst = new DisposableKSP())
            {
                var xmlPath  = Path.Combine(inst.KSP.CkanDir, "GUIConfig.xml");
                var jsonPath = Path.Combine(inst.KSP.CkanDir, "GUIConfig.json");
                using (var stream = new StreamWriter(xmlPath))
                {
                    stream.Write(TestData.ConfigurationFile());
                }
                var steamLib = new SteamLibrary(null);

                // Act
                var result = GUIConfiguration.LoadOrCreateConfiguration(inst.KSP, steamLib);

                // Assert
                Assert.IsNotNull(result);
                Assert.AreEqual(512, result.WindowLoc.X);
                Assert.AreEqual(136, result.WindowLoc.Y);
                FileAssert.DoesNotExist(xmlPath);
                FileAssert.Exists(jsonPath);
            }
        }

        [Test]
        public void LoadOrCreateConfiguration_NoConfigurationFile_DoesNotThrow()
        {
            // Arrange
            using (var inst = new DisposableKSP())
            {
                var steamLib = new SteamLibrary(null);

                // Act
                var result = GUIConfiguration.LoadOrCreateConfiguration(inst.KSP, steamLib);

                // Assert
                Assert.IsNotNull(result);
                Assert.AreEqual(-1, result.WindowLoc.X);
                Assert.AreEqual(-1, result.WindowLoc.Y);
            }
        }

        // CWAN fork (cwan.11)
        [Test]
        public void GeometryDpi_SavedAndLoaded()
        {
            using (var inst = new DisposableKSP())
            {
                new GUIConfiguration() { GeometryDpi = 288 }.Save(inst.KSP);

                var result = GUIConfiguration.LoadOrCreateConfiguration(inst.KSP, new SteamLibrary(null));

                Assert.AreEqual(288, result.GeometryDpi);
            }
        }

        // CWAN fork (cwan.11)
        [Test]
        public void LoadOrCreateConfiguration_OldFile_GeometryDpiZero()
        {
            using (var inst = new DisposableKSP())
            {
                File.WriteAllText(Path.Combine(inst.KSP.CkanDir, "GUIConfig.json"),
                                  @"{ ""PanelPosition"": 2717 }");

                var result = GUIConfiguration.LoadOrCreateConfiguration(inst.KSP, new SteamLibrary(null));

                Assert.AreEqual(2717, result.PanelPosition);
                Assert.AreEqual(0, result.GeometryDpi);
            }
        }

        // CWAN fork: two columns are hidden once
        [Test]
        public void LoadOrCreateConfiguration_OldFile_HidesTwoColumnsOnce()
        {
            using (var inst = new DisposableKSP())
            {
                File.WriteAllText(Path.Combine(inst.KSP.CkanDir, "GUIConfig.json"),
                                  @"{ ""HiddenColumnNames"": [ ""Author"" ] }");

                var result = GUIConfiguration.LoadOrCreateConfiguration(inst.KSP, new SteamLibrary(null));

                CollectionAssert.AreEquivalent(new string[] { "Author", "AutoInstalled", "GameCompatibility" },
                                               result.HiddenColumnNames);
                Assert.IsTrue(result.HidColumnsOnce);
            }
        }

        [Test]
        public void LoadOrCreateConfiguration_ShownAgain_StaysShown()
        {
            using (var inst = new DisposableKSP())
            {
                var config = GUIConfiguration.LoadOrCreateConfiguration(inst.KSP, new SteamLibrary(null));
                config.SetColumnVisibility("AutoInstalled", true);
                config.Save(inst.KSP);

                var result = GUIConfiguration.LoadOrCreateConfiguration(inst.KSP, new SteamLibrary(null));

                CollectionAssert.DoesNotContain(result.HiddenColumnNames, "AutoInstalled");
                CollectionAssert.Contains(result.HiddenColumnNames, "GameCompatibility");
            }
        }

        [Test]
        public void LoadOrCreateConfiguration_NoFile_HidesTwoColumns()
        {
            using (var inst = new DisposableKSP())
            {
                var result = GUIConfiguration.LoadOrCreateConfiguration(inst.KSP, new SteamLibrary(null));

                CollectionAssert.AreEquivalent(new string[] { "AutoInstalled", "GameCompatibility" },
                                               result.HiddenColumnNames);
                Assert.IsTrue(result.HidColumnsOnce);
            }
        }

        [Test]
        public void SetColumnVisibility_HideAndShow_Works()
        {
            // Arrange
            var cfg = new GUIConfiguration();

            // Act
            cfg.SetColumnVisibility("A", false);
            cfg.SetColumnVisibility("B", false);
            cfg.SetColumnVisibility("C", false);
            cfg.SetColumnVisibility("D", false);
            cfg.SetColumnVisibility("E", false);

            // Assert
            CollectionAssert.AreEquivalent(new string[] { "A", "B", "C", "D", "E" },
                                           cfg.HiddenColumnNames);

            // Act
            cfg.SetColumnVisibility("B", true);
            cfg.SetColumnVisibility("D", true);

            // Assert
            CollectionAssert.AreEquivalent(new string[] { "A", "C", "E" },
                                           cfg.HiddenColumnNames);
        }
    }
}

#endif
