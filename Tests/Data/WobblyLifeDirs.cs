using System.IO;

using NUnit.Framework;

namespace Tests.Data
{
    /// <summary>
    /// CWAN fork: fake Wobbly Life installs for tests
    /// </summary>
    public static class WobblyLifeDirs
    {
        public const string Version   = "1.2.0.0";
        public const string BuildHash = "e212af2372d";

        /// <summary>
        /// Write the files that make a folder look like a Wobbly Life install
        /// </summary>
        public static void Make(string dir, string version = Version, string buildHash = BuildHash)
        {
            Directory.CreateDirectory(Path.Combine(dir, "Wobbly Life_Data", "Managed"));
            File.WriteAllBytes(Path.Combine(dir, "Wobbly Life.exe"), new byte[1024]);
            File.WriteAllBytes(Path.Combine(dir, "Wobbly Life_EOS.exe"), new byte[1024]);
            File.WriteAllText(Path.Combine(dir, "version.txt"),
                              $"STANDALONEWINDOWS64_{version}-{buildHash}\r\n");
            File.WriteAllText(Path.Combine(dir, "steam_appid.txt"), "1211020");
            // Bigger than the 128 KiB hard-link threshold of upstream's clone
            File.WriteAllBytes(Path.Combine(dir, "Wobbly Life_Data", "sharedassets0.assets"),
                               new byte[256 * 1024]);
            File.WriteAllBytes(Path.Combine(dir, "Wobbly Life_Data", "Managed", "Game.dll"),
                               new byte[2048]);
        }

        /// <summary>
        /// Add BepInEx's loader files and a mod, as if the folder had been modded in place
        /// </summary>
        public static void AddModLoader(string dir)
        {
            Directory.CreateDirectory(Path.Combine(dir, "BepInEx", "plugins", "SomeMod"));
            File.WriteAllText(Path.Combine(dir, "BepInEx", "plugins", "SomeMod", "SomeMod.dll"), "mod");
            File.WriteAllText(Path.Combine(dir, "winhttp.dll"), "doorstop");
            File.WriteAllText(Path.Combine(dir, "doorstop_config.ini"), "[General]");
            File.WriteAllText(Path.Combine(dir, ".doorstop_version"), "4.3.0");
        }

        /// <summary>
        /// A folder with BepInEx's loader files complete and room for the toolkit
        /// </summary>
        public static void MakeLoader(string dir)
        {
            Make(dir);
            AddModLoader(dir);
            Directory.CreateDirectory(Path.Combine(dir, "BepInEx", "core"));
            File.WriteAllText(Path.Combine(dir, "BepInEx", "core", "BepInEx.Preloader.dll"), "preloader");
            Directory.CreateDirectory(Path.GetDirectoryName(ToolkitDll(dir))!);
        }

        public static string ToolkitDll(string dir)
            => Path.Combine(dir, "BepInEx", "plugins", "ModdingToolkit", "ModdingToolkit.dll");

        /// <summary>
        /// Any assembly versioned 0.2.0 or later will do
        /// </summary>
        public static void AddToolkit(string dir)
            => File.Copy(typeof(Assert).Assembly.Location, ToolkitDll(dir));

        /// <summary>
        /// An appmanifest for the game like the one Steam writes
        /// </summary>
        public static void WriteAppManifest(string steamAppsDir, int stateFlags = 4,
                                            ulong buildId = 26808143,
                                            string manifest = "4367422623285986484")
            => File.WriteAllLines(Path.Combine(steamAppsDir, "appmanifest_1211020.acf"),
                                  new string[]
                                  {
                                      @"""AppState""",
                                      "{",
                                      @"	""appid""		""1211020""",
                                      @"	""name""		""Wobbly Life""",
                                      @"	""installdir""		""Wobbly Life""",
                                      $@"	""StateFlags""		""{stateFlags}""",
                                      $@"	""buildid""		""{buildId}""",
                                      @"	""InstalledDepots""",
                                      "	{",
                                      @"		""1211023""",
                                      "		{",
                                      $@"			""manifest""		""{manifest}""",
                                      @"			""size""		""2534113394""",
                                      "		}",
                                      "	}",
                                      "}",
                                      "",
                                  });
    }
}
