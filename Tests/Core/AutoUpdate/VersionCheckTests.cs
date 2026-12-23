using System;
using System.IO;
using System.Net;
using Encoding = System.Text.Encoding;
using System.Threading;
using System.Threading.Tasks;

using ICSharpCode.SharpZipLib.GZip;
using ICSharpCode.SharpZipLib.Tar;
using NUnit.Framework;

using CKAN;
using CKAN.Games.WobblyLife;
using Tests.Data;

namespace Tests.Core.ClientReleases
{
    /// <summary>
    /// CWAN fork: client-version.json and the version the player has skipped
    /// </summary>
    [TestFixture]
    public class VersionCheckTests
    {
        private TemporaryDirectory? tmp;
        private string?             json;
        private int                 downloads;

        [SetUp]
        public void SetUp()
        {
            tmp       = new TemporaryDirectory();
            json      = null;
            downloads = 0;
        }

        [TearDown]
        public void TearDown()
        {
            tmp?.Dispose();
        }

        private static string FileJson(string version  = "v1.36.5-cwan.9",
                                       string whatsNew = "It's better.",
                                       string page     = "https://example.com/get",
                                       string? fixedIn = null,
                                       string problem  = "Your version can lose saves.")
            => "{\"spec\": 1, "
                + $"\"version\": \"{version}\", \"whats_new\": \"{whatsNew}\", \"page\": \"{page}\""
                + (fixedIn == null
                    ? ""
                    : $", \"serious\": {{\"fixed_in\": \"{fixedIn}\", \"problem\": \"{problem}\"}}")
                + "}";

        private string CachePath   => Path.Combine(tmp!, "client-version.json");
        private string SkippedPath => Path.Combine(tmp!, "client-version-skipped.txt");

        private VersionCheck Check(string? running = "v1.36.5-cwan.8")
            => new VersionCheck(CachePath, SkippedPath, ClientRelease.Parse(running),
                                () =>
                                {
                                    ++downloads;
                                    return json ?? throw new WebException("404");
                                });

        private VersionCheck Refreshed(string contents, string? running = "v1.36.5-cwan.8")
        {
            json = contents;
            var check = Check(running);
            Assert.IsTrue(check.Refresh(force: true));
            return check;
        }

        [Test]
        public void Available_Newer_EveryField()
        {
            var check = Refreshed(FileJson());

            var notice = check.Available!;
            Assert.AreEqual("v1.36.5-cwan.9", notice.Version.ToString());
            Assert.AreEqual("It's better.", notice.Text);
            Assert.AreEqual("https://example.com/get", notice.Page.OriginalString);
            Assert.IsFalse(notice.Serious);
            Assert.IsNotNull(check.Notice);
            Assert.AreEqual("v1.36.5-cwan.9", check.Latest!.ToString());
            Assert.AreEqual("https://example.com/get", check.Page.OriginalString);
        }

        [TestCase("v1.36.5-cwan.9")]
        [TestCase("v1.36.5-cwan.10")]
        // cwan.8 against cwan.10 compares numbers, not text
        [TestCase("v1.38.0-cwan.1")]
        public void Available_SameOrOlderFile_Null(string running)
        {
            var check = Refreshed(FileJson(fixedIn: "v1.36.5-cwan.9"), running);

            Assert.IsNull(check.Available);
            Assert.IsNull(check.Notice);
            Assert.IsNotNull(check.Latest);
        }

        [TestCase("v1.36.5-cwan.10", "v1.36.5-cwan.8")]
        [TestCase("v1.38.0-cwan.1",  "v1.36.5-cwan.10")]
        public void Available_HigherNumbersOrUpstreamVersion_Newer(string latest, string running)
        {
            Assert.IsNotNull(Refreshed(FileJson(latest), running).Notice);
        }

        [Test]
        public void Available_DevelopmentBuild_NeverButLatestKnown()
        {
            var check = Refreshed(FileJson(fixedIn: "v1.36.5-cwan.9"), running: null);

            Assert.IsNull(check.Available);
            Assert.IsNull(check.Notice);
            Assert.AreEqual("v1.36.5-cwan.9", check.Latest!.ToString());
        }

        [Test]
        public void Skip_HidesThatVersion_NotTheNext()
        {
            var check = Refreshed(FileJson());

            check.Skip(check.Notice!);

            Assert.IsNull(check.Notice);
            Assert.IsNotNull(check.Available);
            Assert.IsNull(Check().Notice, "Still skipped after a restart");
            Assert.AreEqual("v1.36.5-cwan.10",
                            Refreshed(FileJson("v1.36.5-cwan.10")).Notice!.Version.ToString());
        }

        [Test]
        public void Skip_SeriousAnnouncedLater_ShownAnyway()
        {
            var check = Refreshed(FileJson());
            check.Skip(check.Notice!);

            var after = Refreshed(FileJson(fixedIn: "v1.36.5-cwan.9"));

            Assert.IsTrue(after.Notice!.Serious);
        }

        [TestCase("v1.36.5-cwan.7", true)]
        [TestCase("v1.36.5-cwan.8", false)]
        [TestCase("v1.36.5-cwan.9", false)]
        public void Available_Serious_OnlyBelowFixedIn(string running, bool serious)
        {
            // version has moved on since the fix
            var notice = Refreshed(FileJson("v1.36.5-cwan.11", fixedIn: "v1.36.5-cwan.8"),
                                   running)
                             .Available!;

            Assert.AreEqual(serious, notice.Serious);
            Assert.AreEqual(serious ? "Your version can lose saves." : "It's better.", notice.Text);
        }

        [Test]
        public void Available_FixedInAboveVersion_NotSerious()
        {
            var notice = Refreshed(FileJson(fixedIn: "v1.36.5-cwan.10")).Available!;

            Assert.IsFalse(notice.Serious);
        }

        [Test]
        public void Available_EmptyProblem_UsesWhatsNew()
        {
            var notice = Refreshed(FileJson(fixedIn: "v1.36.5-cwan.9", problem: "")).Available!;

            Assert.IsTrue(notice.Serious);
            Assert.AreEqual("It's better.", notice.Text);
        }

        [TestCase(null)]
        [TestCase("{\"spec\": 1, \"version\": ")]
        [TestCase("<html>404</html>")]
        [TestCase("[1]")]
        [TestCase("{\"spec\": 2, \"version\": \"v1.36.5-cwan.12\"}")]
        [TestCase("{\"spec\": 1, \"version\": \"v1.36.5\"}")]
        [TestCase("{\"spec\": 1, \"version\": 12}")]
        public void Refresh_Unusable_KeepsOldContents(string? contents)
        {
            var check = Refreshed(FileJson());
            json = contents;

            Assert.IsFalse(check.Refresh(force: true));

            Assert.AreEqual("v1.36.5-cwan.9", check.Notice!.Version.ToString());
            Assert.AreEqual("v1.36.5-cwan.9", Check().Notice!.Version.ToString());
        }

        [Test]
        public void Notice_BrokenCache_NothingKnown()
        {
            File.WriteAllText(CachePath,   "{\"spec\": 1, ");
            File.WriteAllText(SkippedPath, "rubbish");
            var check = Check();

            Assert.IsNull(check.Notice);
            Assert.IsNull(check.Latest);
            Assert.AreEqual(CKAN.AutoUpdate.ReleasesURL, check.Page.OriginalString);
        }

        [Test]
        public void Refresh_CacheCantBeWritten_DownloadStillUsed()
        {
            Directory.CreateDirectory(CachePath);
            var check = Refreshed(FileJson());

            Assert.IsNotNull(check.Notice);
            Assert.DoesNotThrow(() =>
            {
                Directory.CreateDirectory(SkippedPath);
                check.Skip(check.Notice!);
            });
            Assert.IsNull(check.Notice);
        }

        [Test]
        public void Refresh_Again_OnlyWhenForced()
        {
            var check = Refreshed(FileJson());

            Assert.IsTrue(check.Refresh());
            Assert.AreEqual(1, downloads);
            Assert.IsTrue(check.Refresh(force: true));
            Assert.AreEqual(2, downloads);
        }

        [Test]
        public void Refresh_AfterFailure_TriesAgain()
        {
            var check = Check();

            Assert.IsFalse(check.Refresh());
            Assert.IsFalse(check.Refresh());

            Assert.AreEqual(2, downloads);
        }

        [Test]
        public void Properties_DuringDownload_DontWait()
        {
            using (var release = new ManualResetEventSlim())
            {
                var check = new VersionCheck(CachePath, SkippedPath,
                                             ClientRelease.Parse("v1.36.5-cwan.8"),
                                             () =>
                                             {
                                                 release.Wait(TimeSpan.FromSeconds(30));
                                                 return FileJson();
                                             });
                var refresh = Task.Run(() => check.Refresh());

                var read = Task.Run(() => check.Notice);
                Assert.IsTrue(read.Wait(TimeSpan.FromSeconds(10)));

                release.Set();
                Assert.IsTrue(refresh.Result);
                Assert.IsNotNull(check.Notice);
            }
        }

        [TestCase("http://example.com/get")]
        [TestCase("file:///etc/passwd")]
        [TestCase("get")]
        [TestCase("")]
        public void Page_NotHttps_ReleasesPage(string page)
        {
            var check = Refreshed(FileJson(page: page));

            Assert.AreEqual(CKAN.AutoUpdate.ReleasesURL, check.Notice!.Page.OriginalString);
        }

        [Test]
        public void Refresh_MinimalFileWithUnknownFields_Accepted()
        {
            var check = Refreshed("{\"spec\": 1, \"version\": \"v1.36.5-cwan.9\", \"files\": [1]}");

            Assert.AreEqual("", check.Notice!.Text);
            Assert.AreEqual(CKAN.AutoUpdate.ReleasesURL, check.Page.OriginalString);
        }

        [Test]
        public void Text_LongAndMultiLine_FlattenedAndCut()
        {
            var check = Refreshed(FileJson(whatsNew: "  One\\r\\ntwo\\nthree " + new string('x', 300)));

            var text = check.Notice!.Text;
            Assert.AreEqual(200, text.Length);
            StringAssert.StartsWith("One two three xxx", text);
        }

        [Test]
        public void Notice_AnnouncementTakenBack_Gone()
        {
            var check = Refreshed(FileJson());
            json = FileJson("v1.36.5-cwan.8");

            Assert.IsTrue(check.Refresh(force: true));

            Assert.IsNull(check.Notice);
        }

        [Test]
        public void RepositoryData_CatalogWithClientVersionJson_StillLoads()
        {
            var path = Path.Combine(tmp!, "catalog.tar.gz");
            using (var outStream = File.Create(path))
            using (var gzip      = new GZipOutputStream(outStream))
            using (var tar       = new TarOutputStream(gzip, Encoding.UTF8))
            {
                AddTarFile(tar, "CWAN-meta-main/builds.json", "[\"1.1.0.0\", \"1.2.0.0\"]");
                AddTarFile(tar, "CWAN-meta-main/client-version.json", FileJson());
                AddTarFile(tar, "CWAN-meta-main/TestMod/TestMod-1.0.ckan",
                           @"{ ""spec_version"": 1, ""identifier"": ""TestMod"", ""name"": ""Test mod"",
                               ""abstract"": ""A test"", ""author"": ""Tester"", ""version"": ""1.0"",
                               ""license"": ""MIT"", ""download"": ""https://example.com/TestMod.zip"" }");
                tar.Finish();
            }

            using (var stream = File.OpenRead(path))
            {
                var data = RepositoryData.FromStream(stream, new WobblyLife(), new Progress<long>());

                CollectionAssert.AreEquivalent(new string[] { "TestMod" }, data.AvailableModules!.Keys);
                Assert.AreEqual(2, data.KnownGameVersions!.Length);
            }
        }

        private static void AddTarFile(TarOutputStream tar, string name, string contents)
        {
            var bytes = Encoding.UTF8.GetBytes(contents);
            var entry = TarEntry.CreateTarEntry(name);
            entry.Size = bytes.Length;
            tar.PutNextEntry(entry);
            tar.Write(bytes, 0, bytes.Length);
            tar.CloseEntry();
        }
    }
}
