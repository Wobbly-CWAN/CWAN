using System;
using System.IO;
using System.Linq;

using NUnit.Framework;

using CKAN.IO;

using Tests.Data;

namespace Tests.Core.IO
{
    /// <summary>
    /// CWAN fork: starting a copy under Proton the way spike S2 did (route A)
    /// </summary>
    [TestFixture]
    public class ProtonLauncherTests
    {
        [Test]
        public void Find_FakeSteamWithProtonAndRuntime_StartInfoLikeSteams()
        {
            using (var steamDir = new TemporarySteamDirectory(
                                      new (string acfFileName, int appId, string appName)[]
                                      {
                                          (acfFileName: "appmanifest_1211020.acf",
                                           appId:       1211020,
                                           appName:     "Wobbly Life"),
                                      },
                                      Array.Empty<(string name, string absPath)>()))
            using (var copyDir = new TemporaryDirectory())
            {
                var apps   = steamDir.AppsDirectory.FullName;
                var proton = Path.Combine(apps, "common", "Proton - Experimental");
                var rt     = Path.Combine(apps, "common", "SteamLinuxRuntime_4");
                Directory.CreateDirectory(proton);
                Directory.CreateDirectory(rt);
                File.WriteAllText(Path.Combine(proton, "proton"), "#!/usr/bin/env python3");
                File.WriteAllText(Path.Combine(proton, "toolmanifest.vdf"),
                                  "\"manifest\"\n{\n  \"version\" \"2\"\n  \"commandline\" \"/proton %verb%\"\n  \"require_tool_appid\" \"4183110\"\n}\n");
                File.WriteAllText(Path.Combine(rt, "_v2-entry-point"), "#!/bin/sh");
                File.WriteAllText(Path.Combine(apps, "appmanifest_4183110.acf"),
                                  "\"AppState\"\n{\n\t\"appid\"\t\t\"4183110\"\n\t\"installdir\"\t\t\"SteamLinuxRuntime_4\"\n}\n");
                var compat = Path.Combine(apps, "compatdata", "1211020");
                Directory.CreateDirectory(Path.Combine(compat, "pfx"));
                File.WriteAllLines(Path.Combine(compat, "config_info"),
                                   new string[]
                                   {
                                       "10.0-100",
                                       $"{proton}/files/share/fonts/",
                                       $"{proton}/files/lib/",
                                   });
                var steam = new SteamLibrary(steamDir);

                var setup = ProtonLauncher.Find(steam, 1211020, out string? problem);

                Assert.IsNull(problem);
                Assert.IsNotNull(setup);
                Assert.AreEqual(proton, setup!.ProtonDir);
                Assert.AreEqual(rt, setup.RuntimeDir);
                Assert.AreEqual(compat, setup.CompatDataPath);
                var exe = Path.Combine(copyDir, "Wobbly Life_EOS.exe");
                var psi = ProtonLauncher.StartInfo(setup, copyDir, exe, "-arg");
                Assert.AreEqual(Path.Combine(rt, "_v2-entry-point"), psi.FileName);
                StringAssert.StartsWith("--verb=waitforexitandrun -- ", psi.Arguments);
                StringAssert.Contains($"\"{Path.Combine(proton, "proton")}\" waitforexitandrun \"{exe}\" -arg",
                                      psi.Arguments);
                Assert.AreEqual(copyDir.Directory.FullName, psi.WorkingDirectory);
                Assert.AreEqual("winhttp=n,b", psi.Environment["WINEDLLOVERRIDES"]);
                Assert.AreEqual(compat, psi.Environment["STEAM_COMPAT_DATA_PATH"]);
                Assert.AreEqual("1211020", psi.Environment["SteamAppId"]);
                Assert.AreEqual(copyDir.Directory.FullName, psi.Environment["STEAM_COMPAT_INSTALL_PATH"]);
                Assert.AreEqual($"{proton}:{rt}", psi.Environment["STEAM_COMPAT_TOOL_PATHS"]);
                Assert.IsFalse(psi.UseShellExecute);
            }
        }

        [Test]
        public void Find_NeverRunUnderProton_ExplainsWhy()
        {
            using (var steamDir = new TemporarySteamDirectory(
                                      Array.Empty<(string acfFileName, int appId, string appName)>(),
                                      Array.Empty<(string name, string absPath)>()))
            {
                var setup = ProtonLauncher.Find(new SteamLibrary(steamDir), 1211020, out string? problem);

                Assert.IsNull(setup);
                StringAssert.Contains("Start it once from Steam", problem);
            }
        }
    }
}
