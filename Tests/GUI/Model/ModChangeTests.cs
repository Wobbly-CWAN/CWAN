#if NETFRAMEWORK || WINDOWS

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using System.Linq;

using NUnit.Framework;

using CKAN;
using CKAN.GUI;
using Tests.Core.Configuration;
using Tests.Data;

namespace Tests.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class ModChangeTests
    {
        // CWAN fork: the status line after a change. A capital letter is a library.
        [TestCase("",                   0, "Your mods are installed."),
         TestCase("-a",                 0, "a was removed. No other mods are installed."),
         TestCase("-a",                 1, "a was removed. 1 other mod is still installed."),
         TestCase("-a",                 3, "a was removed. 3 other mods are still installed."),
         TestCase("-a,-L",              0, "a was removed. No other mods are installed."),
         TestCase("-L",                 2, "L was removed. 2 other mods are still installed."),
         TestCase("-a,-b",              0, "The mods were removed. No other mods are installed."),
         TestCase("-a,-b",              2, "The mods were removed. Mods still installed: 2."),
         TestCase("+a",                 1, "Your mods are installed."),
         TestCase("+a,+L",              1, "Your mods are installed."),
         TestCase("^a",                 1, "Your mods are installed."),
         TestCase("-a,+b",              1, "Your mods are installed."),
         TestCase("+L",                 1, "Your mods are installed."),
         TestCase("+L,+M",              0, "Wobbly Life is ready for mods. Choose the ones you want."),
         TestCase("^L",                 0, "Wobbly Life is ready for mods. Choose the ones you want."),
         TestCase("+L,^M",              0, "Wobbly Life is ready for mods. Choose the ones you want.")]
        public void DoneText_SaysWhatHappenedAndWhatIsLeft(string changes, int left, string expected)
        {
            using (var inst   = new DisposableKSP())
            using (var config = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            {
                var done = changes.Split(new char[] { ',' }, System.StringSplitOptions.RemoveEmptyEntries)
                                  .Select(c => new ModChange(Module(c.Substring(1)),
                                                             c[0] == '-' ? GUIModChangeType.Remove
                                                             : c[0] == '+' ? GUIModChangeType.Install
                                                             : GUIModChangeType.Update,
                                                             config))
                                  .ToList();

                Assert.AreEqual(expected, Main.DoneText(done, left));
            }
        }

        private static CkanModule Module(string name)
            => CkanModule.FromJson($@"{{""spec_version"": 1, ""identifier"": ""{name}"", ""name"": ""{name}"",
                                        ""abstract"": ""A mod"", ""author"": ""x"", ""license"": ""MIT"",
                                        ""version"": ""1"", ""download"": ""https://example.org/{name}.zip"",
                                        ""tags"": [{(char.IsUpper(name[0]) ? @"""library""" : @"""plugin""")}]}}");

        [Test]
        public void AllProperties_InstallingMM_Correct()
        {
            // Arrange
            var user = new NullUser();
            using (var inst    = new DisposableKSP())
            using (var config  = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var manager = new GameInstanceManager(user, config))
            {

                // Act
                var sut = new ModChange(TestData.ModuleManagerModule(),
                                        GUIModChangeType.Install,
                                        config);

                // Assert
                Assert.IsTrue(sut.IsUserRequested);
                Assert.AreEqual("Requested by user", sut.Description);
                Assert.AreEqual("Install ModuleManager 2.5.1 (Requested by user)", sut.ToString());
                Assert.AreEqual(new ModChange(TestData.ModuleManagerModule(),
                                              GUIModChangeType.Install,
                                              config),
                                sut);
                Assert.AreNotEqual(new ModChange(TestData.ModuleManagerModule(),
                                                 GUIModChangeType.Update,
                                                 config),
                                   sut);
                Assert.AreNotEqual(new ModChange(TestData.BurnControllerModule(),
                                                 GUIModChangeType.Install,
                                                 config),
                                   sut);
            }
        }

        [Test]
        public void AllProperties_Upgrade_Correct()
        {
            // Arrange
            var user = new NullUser();
            using (var inst    = new DisposableKSP())
            using (var config  = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var manager = new GameInstanceManager(user, config))
            {

                // Act
                var sut = new ModUpgrade(TestData.ModuleManagerModule(),
                                         TestData.ModuleManagerModule(),
                                         config);

                // Assert
                Assert.IsTrue(sut.IsUserRequested);
                Assert.AreEqual("Update to version 2.5.1.", sut.Description);
                Assert.AreEqual("Update ModuleManager 2.5.1 (Update to version 2.5.1.)", sut.ToString());
                Assert.AreEqual(new ModUpgrade(TestData.ModuleManagerModule(),
                                               TestData.ModuleManagerModule(),
                                               config),
                                sut);
                Assert.AreNotEqual(new ModChange(TestData.BurnControllerModule(),
                                                 GUIModChangeType.Update,
                                                 config),
                                   sut);
                Assert.AreNotEqual(new ModChange(TestData.ModuleManagerModule(),
                                                 GUIModChangeType.Install,
                                                 config),
                                   sut);
            }
        }

        [TestCase(false, false, false, "Re-install (missing folders or files)"),
         TestCase(false, true,  false, "Re-install (metadata changed)"),
         TestCase(false, true,  true,  "Re-install (metadata changed)"),
         TestCase(true,  false, false, "Re-install (user requested)"),
         TestCase(true,  true,  false, "Re-install (user requested)")]
        public void AllProperties_Reinstall_Correct(bool   userReinstall,
                                                    bool   metadataChanged,
                                                    bool   reinstallFiles,
                                                    string reason)
        {
            // Arrange
            var user = new NullUser();
            using (var inst    = new DisposableKSP())
            using (var config  = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var manager = new GameInstanceManager(user, config))
            {

                // Act
                var sut = new ModReinstall(TestData.ModuleManagerModule(),
                                           userReinstall, metadataChanged, reinstallFiles,
                                           config);

                // Assert
                Assert.IsTrue(sut.IsUserRequested);
                Assert.AreEqual(!userReinstall && metadataChanged && !reinstallFiles,
                                sut.SkipReinstallingFiles);
                Assert.AreEqual(reason, sut.Description);
                Assert.AreEqual($"Update ModuleManager 2.5.1 ({reason})",
                                sut.ToString());
                Assert.AreEqual(new ModReinstall(TestData.ModuleManagerModule(),
                                                 userReinstall, metadataChanged, false,
                                                 config),
                                sut);
                Assert.AreNotEqual(new ModReinstall(TestData.BurnControllerModule(),
                                                    userReinstall, metadataChanged, false,
                                                    config),
                                   sut);
            }
        }
    }
}

#endif
