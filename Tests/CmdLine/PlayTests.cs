using System.IO;
using System.Linq;
using System.Threading;

using NUnit.Framework;

using CKAN;
using CKAN.CmdLine;
using CKAN.Games;
using CKAN.Instances;
using Tests.Data;

namespace Tests.CmdLine
{
    /// <summary>
    /// CWAN fork (D35): "cwan play" starts what the copy's Play button would
    /// </summary>
    [TestFixture]
    public class PlayTests
    {
        [Test]
        public void CommandLines_NoSavedList_GameDefaults()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var inst = MakeCopy(steam, target);

                var cmds = Play.CommandLines(inst, steam.Manager.SteamLibrary).ToArray();

                CollectionAssert.AreEqual(inst.Game.DefaultCommandLines(steam.Manager.SteamLibrary,
                                                                        new DirectoryInfo(inst.GameDir)),
                                          cmds);
                // Crossplay first, and never Steam's own launch of the unmodded game
                StringAssert.Contains("Wobbly Life_EOS.exe", cmds.First());
                Assert.IsFalse(cmds.Any(c => c.Contains("steam://")));
            }
        }

        [Test]
        public void CommandLines_SavedList_PlayersOrderWithoutBlanks()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var inst = MakeCopy(steam, target);
                File.WriteAllText(Path.Combine(inst.CkanDir, "GUIConfig.json"),
                                  @"{ ""CommandLines"": [ ""\""Wobbly Life.exe\"""", ""  "", ""other"" ] }");

                CollectionAssert.AreEqual(new string[] { "\"Wobbly Life.exe\"", "other" },
                                          Play.CommandLines(inst, steam.Manager.SteamLibrary));
            }
        }

        [Test]
        public void CommandLines_UnreadableSavedList_GameDefaults()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var inst = MakeCopy(steam, target);
                File.WriteAllText(Path.Combine(inst.CkanDir, "GUIConfig.json"), "{ not json");

                CollectionAssert.AreEqual(inst.Game.DefaultCommandLines(steam.Manager.SteamLibrary,
                                                                        new DirectoryInfo(inst.GameDir)),
                                          Play.CommandLines(inst, steam.Manager.SteamLibrary));
            }
        }

        [Test]
        public void ProblemWith_InterruptedUpgrade_SaysOpenCwan()
        {
            using (var steam = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var inst = MakeCopy(steam, target);
                var game = (ICopyBasedGame)inst.Game;
                Assert.AreEqual(game.PlayProblem(inst.GameDir), Play.ProblemWith(inst, game));

                new UpgradeJournal() { Phase = UpgradePhase.Filling }.Save(inst.GameDir);

                StringAssert.Contains("Open CWAN", Play.ProblemWith(inst, game));
                UpgradeJournal.Delete(inst.GameDir);
                Assert.AreEqual(game.PlayProblem(inst.GameDir), Play.ProblemWith(inst, game));
            }
        }

        private static CKAN.GameInstance MakeCopy(SteamFixture steam, TemporaryDirectory target)
            => steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                            Path.Combine(target, "Modded"), null, CancellationToken.None);
    }
}
