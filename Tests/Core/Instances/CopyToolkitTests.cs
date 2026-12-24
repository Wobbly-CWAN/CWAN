using NUnit.Framework;

using CKAN;
using CKAN.Games.WobblyLife;
using CKAN.Instances;
using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: the file check every Play button runs on a copy, so it can't start
    /// without the files that keep its worlds apart from the Steam worlds
    /// </summary>
    [TestFixture]
    public class CopyToolkitTests
    {
        [Test]
        public void FileProblem_NotACopy_Null()
        {
            using (var dir = new TemporaryDirectory())
            {
                WobblyLifeDirs.Make(dir);
                var inst = new GameInstance(new WobblyLife(), dir, "Modded");

                Assert.IsNull(CopyToolkit.FileProblem(inst));
            }
        }

        [Test]
        public void FileProblem_InterruptedUpgrade_SaysOpenCwan()
        {
            using (var dir = new TemporaryDirectory())
            {
                var inst = MakeCopy(dir);
                WobblyLifeDirs.AddToolkit(dir);
                new UpgradeJournal() { Phase = UpgradePhase.Filling }.Save(dir);

                StringAssert.Contains("Open CWAN", CopyToolkit.FileProblem(inst));
                StringAssert.Contains("Modded", CopyToolkit.FileProblem(inst));
            }
        }

        [Test]
        public void FileProblem_NoModLoader_NamesTheMissingFile()
        {
            using (var dir = new TemporaryDirectory())
            {
                var inst = MakeCopy(dir);
                WobblyLifeDirs.AddToolkit(dir);
                System.IO.File.Delete(System.IO.Path.Combine(dir, "winhttp.dll"));

                StringAssert.Contains("winhttp.dll", CopyToolkit.FileProblem(inst));
            }
        }

        [Test]
        public void FileProblem_LoaderWithoutToolkit_NamesTheToolkit()
        {
            using (var dir = new TemporaryDirectory())
            {
                var inst = MakeCopy(dir);

                StringAssert.Contains("ModdingToolkit", CopyToolkit.FileProblem(inst));
            }
        }

        [Test]
        public void FileProblem_CompleteCopy_Null()
        {
            using (var dir = new TemporaryDirectory())
            {
                var inst = MakeCopy(dir);
                WobblyLifeDirs.AddToolkit(dir);

                Assert.IsNull(CopyToolkit.FileProblem(inst));
            }
        }

        /// <summary>A copy with the loader but no toolkit yet</summary>
        private static GameInstance MakeCopy(string dir)
        {
            WobblyLifeDirs.MakeLoader(dir);
            new CopyMetadata().Save(dir);
            return new GameInstance(new WobblyLife(), dir, "Modded");
        }
    }
}
