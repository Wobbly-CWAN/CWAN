using System;
using System.Threading;

using Moq;
using NUnit.Framework;

using CKAN;
using CKAN.Instances;

using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>CWAN fork: the words about changed normal worlds, and saying them once</summary>
    [TestFixture]
    public class SteamWorldsTextTests
    {
        private const string Older = "After you closed the game, some of your normal worlds were replaced by older ones. This was probably Steam Cloud. The worlds in your modded instance are not affected.";
        private const string Gone = "After you closed the game, some of your normal worlds are missing. This was probably Steam Cloud. If you deleted them yourself, there's nothing to do. The worlds in your modded instance are not affected.";
        private const string Since = "Since you last played with mods, some of your normal worlds were replaced by older ones or are missing. This was probably Steam Cloud. If you did this yourself, there's nothing to do.";
        private const string Mixed = "Some of your normal worlds are now a mix of older and newer parts. Some progress may be missing. This was probably Steam Cloud. If you did this yourself, there's nothing to do. The worlds in your modded instance are not affected.";
        private const string Advice = "To get these worlds back, read the steps first. Until then, don't start Wobbly Life from Steam.";

        [SetUp]
        public void SetUp() => fix = new WorldsWatchFixture();

        [TearDown]
        public void TearDown() => fix.Dispose();

        [Test]
        public void Message_AfterExit_Older_AllWords()
        {
            var backup = fix.Play();
            fix.Older();
            var news = SteamWorldsWatch.AfterExit(fix.Inst, CancellationToken.None, fix.Timing)!;
            var nl   = Environment.NewLine;

            Assert.AreEqual("Your normal worlds have changed" + nl + nl
                            + Older + nl + nl
                            + "CWAN made a backup before you played. CWAN won't delete it. It's here:\n"
                            + Platform.FormatPath(backup) + nl + nl
                            + Advice + nl
                            + "The steps are here: https://wobbly-cwan.github.io/steam-cloud/",
                            // the .resx is checked out with Windows line ends
                            SteamWorldsText.Message(news).Replace("here:\r\n", "here:\n"));
        }

        [Test]
        public void Message_AfterAFailedBackup_SaysItIsOlder()
        {
            var backup = fix.Play();
            fix.Missed();
            fix.Older();
            var news = SteamWorldsWatch.AfterExit(fix.Inst, CancellationToken.None, fix.Timing)!;

            Assert.IsTrue(news.Missed);
            var message = SteamWorldsText.Message(news).Replace("here:\r\n", "here:\n");
            StringAssert.Contains("CWAN couldn't back up your worlds the last time you played. This is an older backup, so your latest changes may be missing. CWAN won't delete it. It's here:\n"
                                  + Platform.FormatPath(backup), message);
            StringAssert.DoesNotContain("CWAN made a backup", message);
        }

        [Test]
        public void Backup_PathWithBothSlashes_ShownWithTheSystemsOwn()
        {
            var shown = SteamWorldsText.Backup(Platform.IsWindows
                                                   ? @"C:\LocalLow\RubberBandGames/Wobbly Life\CWAN\x"
                                                   : "/LocalLow/RubberBandGames/Wobbly Life/CWAN/x",
                                               false);

            StringAssert.EndsWith(Platform.IsWindows
                                      ? @"C:\LocalLow\RubberBandGames\Wobbly Life\CWAN\x"
                                      : "/LocalLow/RubberBandGames/Wobbly Life/CWAN/x",
                                  shown);
        }

        [Test]
        public void What_Gone_AndSinceLastPlayed()
        {
            fix.Play();
            fix.Gone();

            Assert.AreEqual(Gone, SteamWorldsText.What(
                SteamWorldsWatch.AfterExit(fix.Inst, CancellationToken.None, fix.Timing)!));
            Assert.AreEqual(Since, SteamWorldsText.What(
                SteamWorldsWatch.AtOpen(fix.Inst, fix.Timing)!));
        }

        [Test]
        public void What_Mixed_TheSameAtOpen()
        {
            fix.Mixed(() => fix.Play());

            Assert.AreEqual(Mixed, SteamWorldsText.What(
                SteamWorldsWatch.AtOpen(fix.Inst, fix.Timing)!));
            Assert.AreEqual(Mixed, SteamWorldsText.What(
                SteamWorldsWatch.AfterExit(fix.Inst, CancellationToken.None, fix.Timing)!));
        }

        [Test]
        public void Tell_Mixed_Told()
        {
            fix.Mixed(() => fix.Play());
            var user = new Mock<IUser>();

            SteamWorldsText.Tell(fix.Inst, user.Object, CancellationToken.None, fix.Timing);

            user.Verify(u => u.RaiseError("{0}", It.Is<object[]>(a => ((string)a[0]).Contains(Mixed))),
                        Times.Once);
        }

        /// <summary>Compared with nothing, all worlds would look new, with a backup that isn't there</summary>
        [Test]
        public void BackupDeletedByHand_NoNews()
        {
            fix.DeleteBackup(fix.Play());

            Assert.IsNull(SteamWorldsWatch.AfterExit(fix.Inst, CancellationToken.None, fix.Timing));
            Assert.IsNull(SteamWorldsWatch.AtOpen(fix.Inst, fix.Timing));
        }

        [Test]
        public void Tell_Older_OnceOnly()
        {
            fix.Play();
            fix.Older();
            var user = new Mock<IUser>();

            SteamWorldsText.Tell(fix.Inst, user.Object, CancellationToken.None, fix.Timing);
            SteamWorldsText.Tell(fix.Inst, user.Object, CancellationToken.None, fix.Timing);

            user.Verify(u => u.RaiseError("{0}", It.Is<object[]>(a => ((string)a[0]).Contains(Older))),
                        Times.Once);
            Assert.IsTrue(fix.Told);
        }

        [Test]
        public void Tell_NewerOrSame_Silent([Values] bool newer)
        {
            fix.Play();
            if (newer)
            {
                fix.Newer();
            }
            var user = new Mock<IUser>(MockBehavior.Strict);

            SteamWorldsText.Tell(fix.Inst, user.Object, CancellationToken.None, fix.Timing);

            Assert.IsFalse(fix.Told);
        }

        [Test]
        public void Watching_OnlyWithAWatch()
        {
            Assert.IsFalse(SteamWorldsText.Watching(fix.Inst, fix.Timing));
            fix.Play();
            Assert.IsTrue(SteamWorldsText.Watching(fix.Inst, fix.Timing));
        }

        [Test]
        public void SteamCloudPage()
            => Assert.AreEqual("https://wobbly-cwan.github.io/steam-cloud/", HelpURLs.SteamCloud);

        private WorldsWatchFixture fix = null!;
    }
}
