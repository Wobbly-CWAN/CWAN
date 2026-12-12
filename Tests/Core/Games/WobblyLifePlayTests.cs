using System.IO;

using NUnit.Framework;

using CKAN.Games.WobblyLife;
using Tests.Data;

namespace Tests.Core.Games
{
    /// <summary>
    /// CWAN fork (D35): the file check "cwan play" runs before starting a copy,
    /// which mustn't need the registry another CWAN may hold
    /// </summary>
    [TestFixture]
    public class WobblyLifePlayTests
    {
        [Test]
        public void PlayProblem_NoModLoader_NamesTheMissingFile()
        {
            using (var dir = new TemporaryDirectory())
            {
                WobblyLifeDirs.Make(dir);

                StringAssert.Contains("winhttp.dll", new WobblyLife().PlayProblem(dir));
            }
        }

        [Test]
        public void PlayProblem_LoaderWithoutToolkit_NamesTheToolkit()
        {
            using (var dir = new TemporaryDirectory())
            {
                MakeLoader(dir);

                StringAssert.Contains("ModdingToolkit 0.2.0", new WobblyLife().PlayProblem(dir));
            }
        }

        [Test]
        public void PlayProblem_ToolkitNotAnAssembly_NamesTheToolkit()
        {
            using (var dir = new TemporaryDirectory())
            {
                MakeLoader(dir);
                File.WriteAllText(ToolkitDll(dir), "not a DLL");

                StringAssert.Contains("ModdingToolkit", new WobblyLife().PlayProblem(dir));
            }
        }

        [Test]
        public void PlayProblem_ToolkitNewEnough_Ready()
        {
            using (var dir = new TemporaryDirectory())
            {
                MakeLoader(dir);
                // Any assembly versioned 0.2.0 or later will do
                File.Copy(typeof(Assert).Assembly.Location, ToolkitDll(dir));

                Assert.IsNull(new WobblyLife().PlayProblem(dir));
            }
        }

        private static void MakeLoader(string dir)
        {
            WobblyLifeDirs.Make(dir);
            WobblyLifeDirs.AddModLoader(dir);
            Directory.CreateDirectory(Path.Combine(dir, "BepInEx", "core"));
            File.WriteAllText(Path.Combine(dir, "BepInEx", "core", "BepInEx.Preloader.dll"), "preloader");
            Directory.CreateDirectory(Path.GetDirectoryName(ToolkitDll(dir))!);
        }

        private static string ToolkitDll(string dir)
            => Path.Combine(dir, "BepInEx", "plugins", "ModdingToolkit", "ModdingToolkit.dll");
    }
}
