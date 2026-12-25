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
        /// Write the files that make a folder look like the Xbox app's Wobbly Life:
        /// an IL2CPP build with no version.txt
        /// </summary>
        public static void MakeGamePass(string dir, string version = Version)
        {
            var metadata = Path.Combine(dir, "Wobbly Life_Data", "il2cpp_data", "Metadata");
            Directory.CreateDirectory(metadata);
            File.WriteAllBytes(Path.Combine(metadata, "global-metadata.dat"), new byte[4096]);
            File.WriteAllBytes(Path.Combine(dir, "Wobbly Life.exe"), new byte[1024]);
            File.WriteAllBytes(Path.Combine(dir, "gamelaunchhelper.exe"), new byte[1024]);
            File.WriteAllBytes(Path.Combine(dir, "GameAssembly.dll"), new byte[8192]);
            File.WriteAllBytes(Path.Combine(dir, "UnityPlayer.dll"), new byte[2048]);
            File.WriteAllText(Path.Combine(dir, "MicrosoftGame.config"), GameConfig(version));
        }

        /// <summary>
        /// The MicrosoftGame.config of the test laptop's install, with the name and version given
        /// </summary>
        public static string GameConfig(string version = Version,
                                        string name    = "10192RubberBandGames.WobblyLife")
            => $@"<?xml version=""1.0"" encoding=""utf-8""?>
<Game xmlns:xsd=""http://www.w3.org/2001/XMLSchema"" xmlns:xsi=""http://www.w3.org/2001/XMLSchema-instance""
  configVersion=""1"">
  <Identity
    Name=""{name}""
    Publisher=""CN=387DEE76-217F-4471-80F9-8F30A24E35F2""
    Version=""{version}"" />
  <ShellVisuals
    DefaultDisplayName=""Wobbly Life""
    PublisherDisplayName=""RubberBandGames""
    StoreLogo=""StoreLogo.png""
    Square150x150Logo=""Square150x150Logo.png""
    Square44x44Logo=""Square44x44Logo.png""
    Square480x480Logo=""Square480x480Logo.png""
    Description=""ms-resource:PackageDescription""
    ForegroundText=""light""
    SplashScreenImage=""SplashScreenImage.png"" />
  <Resources>
    <Resource
      Language=""en-US"" />
  </Resources>
  <ExecutableList>
    <Executable
      Name=""Wobbly Life.exe""
      Id=""Game"" />
  </ExecutableList>
  <StoreId>9NS86BQ33SPX</StoreId>
  <VirtualMachine>
    <SMTEnabled>true</SMTEnabled>
  </VirtualMachine>
  <TitleId>68d51b74</TitleId>
  <ExtendedAttributeList>
    <ExtendedAttribute
      Name=""SandboxIds""
      Value=""FQZDKM.0,FQZDKM.1"" />
    <ExtendedAttribute
      Name=""Scid""
      Value=""00000000-0000-0000-0000-000068d51b74"" />
  </ExtendedAttributeList>
  <DesktopRegistration>
    <DependencyList>
      <KnownDependency
        Name=""VC14"" />
    </DependencyList>
    <MultiplayerProtocol>true</MultiplayerProtocol>
  </DesktopRegistration>
  <DevelopmentOnly />
</Game>
";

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
