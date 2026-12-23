using System;
using System.IO;
using System.Net;

using NUnit.Framework;

using CKAN;
using CKAN.CmdLine;
using Tests.Data;

namespace Tests.CmdLine
{
    /// <summary>
    /// CWAN fork: what the command line says about new releases
    /// </summary>
    [TestFixture]
    public class VersionNewsTests
    {
        private TemporaryDirectory? tmp;
        private int                 downloads;

        [SetUp]
        public void SetUp()
        {
            tmp       = new TemporaryDirectory();
            downloads = 0;
        }

        [TearDown]
        public void TearDown()
        {
            tmp?.Dispose();
        }

        private VersionCheck Check(string? json, string? running = "v1.36.5-cwan.8")
            => new VersionCheck(Path.Combine(tmp!, "client-version.json"),
                                Path.Combine(tmp!, "client-version-skipped.txt"),
                                ClientRelease.Parse(running),
                                () =>
                                {
                                    ++downloads;
                                    return json ?? throw new WebException("404");
                                });

        private static string FileJson(bool serious = false, string whatsNew = "It's better {now}.")
            => "{\"spec\": 1, \"version\": \"v1.36.5-cwan.9\", "
                + $"\"whats_new\": \"{whatsNew}\", \"page\": \"https://example.com/get\""
                + (serious
                    ? ", \"serious\": {\"fixed_in\": \"v1.36.5-cwan.9\", \"problem\": \"Saves can get lost.\"}"
                    : "")
                + "}";

        private static CapturingUser User(bool headless = false)
            => new CapturingUser(headless, q => true, (msg, objs) => 0);

        private static string FileName => Platform.IsWindows ? "cwan-windows.exe" : "cwan-mono.exe";

        [TestCase(false, "A new CWAN is out: v1.36.5-cwan.9. It's better {now}.")]
        [TestCase(true,  "Please update CWAN to v1.36.5-cwan.9. Saves can get lost.")]
        public void Upgrade_Newer_SaysHowToGetIt(bool serious, string first)
        {
            var user = User();

            var result = VersionNews.Upgrade(Check(FileJson(serious)), user);

            Assert.AreEqual(Exit.ERROR, result);
            CollectionAssert.AreEqual(new string[]
                {
                    first,
                    "Get it here: https://example.com/get",
                    $"CWAN can't update itself yet. Download {FileName} from that page and use it instead of the old file.",
                },
                user.RaisedMessages);
        }

        [Test]
        public void Upgrade_Newest_Ok()
        {
            var user = User();

            var result = VersionNews.Upgrade(Check(FileJson(), "v1.36.5-cwan.9"), user);

            Assert.AreEqual(Exit.OK, result);
            CollectionAssert.AreEqual(new string[] { "You have the newest CWAN, v1.36.5-cwan.9." },
                                      user.RaisedMessages);
        }

        [Test]
        public void Upgrade_CantCheck_SaysWhereTheReleasesAre()
        {
            var user = User();

            var result = VersionNews.Upgrade(Check(null), user);

            Assert.AreEqual(Exit.ERROR, result);
            CollectionAssert.AreEqual(new string[]
                {
                    $"Couldn't check for a new CWAN. Releases are here: {CKAN.AutoUpdate.ReleasesURL}",
                },
                user.RaisedMessages);
        }

        [Test]
        public void Upgrade_DevelopmentBuild_NoDownload()
        {
            var user = User();

            var result = VersionNews.Upgrade(Check(FileJson(), running: null), user);

            Assert.AreEqual(Exit.ERROR, result);
            Assert.AreEqual(0, downloads);
            CollectionAssert.AreEqual(new string[]
                {
                    "This is a development build, so it isn't compared with releases. "
                        + $"Releases are here: {CKAN.AutoUpdate.ReleasesURL}",
                },
                user.RaisedMessages);
        }

        [TestCase(false, "A new CWAN is out: v1.36.5-cwan.9. It's better {now}.")]
        [TestCase(true,  "Please update CWAN to v1.36.5-cwan.9. Saves can get lost.")]
        public void AfterUpdate_Newer_TwoLines(bool serious, string first)
        {
            var user = User();

            VersionNews.AfterUpdate(Check(FileJson(serious)), user);

            CollectionAssert.AreEqual(new string[] { first, "Get it here: https://example.com/get" },
                                      user.RaisedMessages);
        }

        [Test]
        public void AfterUpdate_NoSentence_NoTrailingSpace()
        {
            var user = User();

            VersionNews.AfterUpdate(Check(FileJson(whatsNew: "")), user);

            Assert.AreEqual("A new CWAN is out: v1.36.5-cwan.9.", user.RaisedMessages[0]);
        }

        [Test]
        public void AfterUpdate_SkippedInTheWindow_StillSaid()
        {
            var check = Check(FileJson());
            check.Refresh();
            check.Skip(check.Notice!);
            var user = User();

            VersionNews.AfterUpdate(check, user);

            Assert.AreEqual(2, user.RaisedMessages.Count);
        }

        [TestCase("v1.36.5-cwan.9")]
        [TestCase("v1.38.0-cwan.1")]
        public void AfterUpdate_NotNewer_Nothing(string running)
        {
            var user = User();

            VersionNews.AfterUpdate(Check(FileJson(), running), user);

            CollectionAssert.IsEmpty(user.RaisedMessages);
        }

        [Test]
        public void AfterUpdate_CantCheck_Nothing()
        {
            var user = User();

            VersionNews.AfterUpdate(Check(null), user);

            CollectionAssert.IsEmpty(user.RaisedMessages);
        }

        [TestCase(true,  "v1.36.5-cwan.8")]
        [TestCase(false, null)]
        public void AfterUpdate_HeadlessOrDevelopmentBuild_NoDownload(bool headless, string? running)
        {
            var user = User(headless);

            VersionNews.AfterUpdate(Check(FileJson(), running), user);

            Assert.AreEqual(0, downloads);
            CollectionAssert.IsEmpty(user.RaisedMessages);
        }
    }
}
