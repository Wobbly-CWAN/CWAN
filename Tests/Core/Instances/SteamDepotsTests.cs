using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Encoding = System.Text.Encoding;

using ICSharpCode.SharpZipLib.GZip;
using ICSharpCode.SharpZipLib.Tar;
using ICSharpCode.SharpZipLib.Zip;
using NUnit.Framework;

using CKAN;
using CKAN.Games.WobblyLife;
using CKAN.Instances;
using CKAN.IO;

using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork (D32): copies of older game builds, downloaded from Steam
    /// </summary>
    [TestFixture]
    public class SteamDepotsTests
    {
        private const string Depots = @"[
            { ""version"": ""1.2.0.0"", ""buildHash"": ""e212af2372d"", ""steamBuildId"": 26808143,
              ""depots"": { ""1211023"": ""4367422623285986484"" }, ""saveIsolation"": true },
            { ""version"": ""1.1.0.0"", ""buildHash"": ""aaaa1111aaa"",
              ""depots"": { ""1211023"": ""1111111111111111111"" }, ""saveIsolation"": true },
            { ""version"": ""0.9.4.0"",
              ""depots"": { ""1211023"": ""2222222222222222222"" }, ""saveIsolation"": false },
            { ""version"": ""1.0.0.5"",
              ""depots"": { ""9999999"": ""3333333333333333333"" }, ""saveIsolation"": true }
        ]";

        [Test]
        public void Offered_MixedList_OnlyBuildsWithSeparateSavesInTheGamesDepotNewestFirst()
        {
            var offered = SteamDepots.Offered(SteamDepots.Parse(Depots), new WobblyLife());

            CollectionAssert.AreEqual(new string?[] { "1.2.0.0", "1.1.0.0" },
                                      offered.Select(b => b.Version).ToArray());
            Assert.AreEqual("4367422623285986484", offered[0].ManifestFor("1211023"));
            // Manifest ids are bigger than a double can hold exactly; they must stay strings
            Assert.AreEqual("1111111111111111111", offered[1].ManifestFor("1211023"));
        }

        [TestCase("1.2.0.0", "e212af2372d", null,                  ExpectedResult = true)]
        [TestCase(null,      null,          "4367422623285986484", ExpectedResult = true)]
        [TestCase("1.2.0.0", "0000000000a", null,                  ExpectedResult = false)]
        [TestCase("1.0.0.0", "cccc3333ccc", null,                  ExpectedResult = false)]
        [TestCase(null,      null,          "9999",                ExpectedResult = false)]
        [TestCase(null,      null,          "2222222222222222222", ExpectedResult = false)]
        public bool Redownloadable_Rollback_OnlyOfferedBuilds(string? version, string? hash, string? manifest)
            => SteamDepots.Redownloadable(SteamDepots.Parse(Depots), new WobblyLife())(
                   new RollbackInfo() { Version = version, BuildHash = hash, SteamManifest = manifest });

        [TestCase("")]
        [TestCase("{\"not\": \"a list\"}")]
        [TestCase("[ { \"version\": ")]
        public void Parse_Malformed_EmptyList(string json)
        {
            CollectionAssert.IsEmpty(SteamDepots.Parse(json));
        }

        [Test]
        public void RepositoryData_CatalogWithSteamDepotsJson_StillLoads()
        {
            // The catalog parser routes files by name suffix: an object-shaped file
            // ending in builds.json would break every client's refresh
            using (var tmp = new TemporaryDirectory())
            {
                var path = Path.Combine(tmp, "catalog.tar.gz");
                using (var outStream = File.Create(path))
                using (var gzip      = new GZipOutputStream(outStream))
                using (var tar       = new TarOutputStream(gzip, Encoding.UTF8))
                {
                    AddTarFile(tar, "CWAN-meta-main/builds.json", "[\"1.1.0.0\", \"1.2.0.0\"]");
                    AddTarFile(tar, "CWAN-meta-main/steam-depots.json", Depots);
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
        }

        [Test]
        public void DownloadArguments_Always_QrLoginNeverReused()
        {
            var args = DepotDownloaderTool.DownloadArguments(1211020, 1211023, "4367422623285986484", "/copies/old");

            CollectionAssert.Contains(args, "-qr");
            CollectionAssert.DoesNotContain(args, "-remember-password");
            CollectionAssert.DoesNotContain(args, "-username");
            CollectionAssert.DoesNotContain(args, "-password");
            CollectionAssert.IsSubsetOf(new string[] { "-app", "1211020", "-depot", "1211023",
                                                       "-manifest", "4367422623285986484",
                                                       "-os", "windows", "-dir", "/copies/old" },
                                        args);
        }

        // DepotDownloader on an English Windows writes the QR code in code page 437,
        // one byte 0xDB per block character (seen on the kids' PC, 2026-12-12)
        private static byte[] Cp437(string row)
            => row.Select(c => c == '\u2588' ? (byte)0xDB : (byte)c).ToArray();

        [TestCase("Logging in with QR code...")]
        [TestCase("\u2588\u2588  \u2588\u2588")]
        public void DecodeLine_Utf8_Unchanged(string line)
        {
            Assert.AreEqual(line, DepotDownloaderTool.DecodeLine(System.Text.Encoding.UTF8.GetBytes(line), null));
        }

        [Test]
        public void DecodeLine_Cp437BlocksWithoutTheCodePage_BlocksAndAscii()
        {
            Assert.AreEqual("\u2588\u2588  \u2588\u2588 ok",
                            DepotDownloaderTool.DecodeLine(Cp437("\u2588\u2588  \u2588\u2588 ok"), null));
        }

        #if NET5_0_OR_GREATER
        [Test]
        public void DecodeLine_Cp437BlocksWithTheCodePage_Blocks()
        {
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            Assert.AreEqual("\u2588\u2588  \u2588\u2588",
                            DepotDownloaderTool.DecodeLine(Cp437("\u2588\u2588  \u2588\u2588"),
                                                           System.Text.Encoding.GetEncoding(437)));
        }
        #endif

        [Test]
        public void OutputParser_WindowsCodePageQrCode_Raised()
        {
            var parser = new DepotDownloaderTool.OutputParser();
            bool[,]? qr = null;
            parser.QrCode += m => qr = m;

            foreach (var line in new string[] { "Use the Steam Mobile App to sign in with this QR code:",
                                                "\u2588\u2588  \u2588\u2588",
                                                "  \u2588\u2588\u2588\u2588",
                                                "\u2588\u2588    " })
            {
                parser.Line(DepotDownloaderTool.DecodeLine(Cp437(line), null));
            }

            Assert.IsNotNull(qr);
            Assert.AreEqual(3, qr!.GetLength(0));
            CollectionAssert.IsEmpty(parser.LastLines.Where(l => l.Contains('\u2588')));
        }

        [Test]
        public void OutputParser_QrCodeThenLoginThenProgress_RaisesEachInOrder()
        {
            var parser = new DepotDownloaderTool.OutputParser();
            var events = new List<string>();
            bool[,]? qr = null;
            parser.QrCode   += m => { qr = m; events.Add("qr"); };
            parser.LoggedIn += ()  => events.Add("login");
            parser.Progress += p  => events.Add($"progress {p:0.00}");

            parser.Line("Connecting to Steam3... Done!");
            parser.Line("Logging in with QR code...");
            parser.Line("Use the Steam Mobile App to sign in with this QR code:");
            parser.Line("██  ██");
            parser.Line("  ████");
            parser.Line("██    ");
            parser.Line("Success! Next time you can login with -username someone -remember-password instead of -qr.");
            parser.Line(" 12.34% Wobbly Life_Data/sharedassets0.assets");
            parser.Line("100,00% version.txt");

            CollectionAssert.AreEqual(new string[] { "qr", "login", "progress 12.34", "progress 100.00" },
                                      events);
            Assert.IsNotNull(qr);
            Assert.AreEqual(3, qr!.GetLength(0));
            CollectionAssert.AreEqual(new bool[,] { { true,  false, true  },
                                                    { false, true,  true  },
                                                    { true,  false, false } },
                                      qr);
            Assert.IsFalse(parser.AskedForInput);
        }

        [Test]
        public void OutputParser_QrCodeRefreshed_RaisesTheNewCode()
        {
            var parser = new DepotDownloaderTool.OutputParser();
            var codes = new List<bool[,]>();
            parser.QrCode += codes.Add;

            foreach (var line in new string[]
                     {
                         "Use the Steam Mobile App to sign in with this QR code:", "██  ", "  ██",
                         "", "The QR code has changed:",
                         "Use the Steam Mobile App to sign in with this QR code:", "  ██", "██  ",
                     })
            {
                parser.Line(line);
            }

            Assert.AreEqual(2, codes.Count);
            Assert.IsFalse(codes[1][0, 0]);
            Assert.IsTrue(codes[1][1, 0]);
        }

        [Test]
        public void OutputParser_LoginWithoutNewGuardData_LoggedInOnceFromTheLicenseLine()
        {
            var parser = new DepotDownloaderTool.OutputParser();
            var logins = 0;
            parser.LoggedIn += () => ++logins;

            parser.Line("Success! Next time you can login with -username someone -remember-password instead of -qr.");
            parser.Line("Got 412 licenses for account!");
            var second = new DepotDownloaderTool.OutputParser();
            second.LoggedIn += () => ++logins;
            second.Line("Got 412 licenses for account!");

            Assert.AreEqual(2, logins);
        }

        [Test]
        public void OutputParser_SteamDroppedTheConnectionDuringTheScan_LoginFailedWithTheReasonAndNoQrRows()
        {
            // Output of a real run (spike S3): Steam said TryAnotherCM while waiting for the scan,
            // and DepotDownloader's reconnect gave up. The reason went to standard error.
            var parser = new DepotDownloaderTool.OutputParser();

            parser.Line("Use the Steam Mobile App to sign in with this QR code:");
            parser.Line("    ");
            parser.Line("██  ");
            parser.Line("  ██");
            parser.Line("    ");
            parser.Line("    ");
            parser.Line("Retrying Steam3 connection (TryAnotherCM)...Lost connection to Steam. Reconnecting");
            parser.Line(" Done!");
            parser.ErrorLine("Failed to authenticate with Steam: some reason");
            parser.Line("Disconnected from Steam");
            parser.Line("Unable to get steam3 credentials.");
            parser.Line("Error: InitializeSteam failed");

            Assert.IsTrue(parser.LoginFailed);
            CollectionAssert.AreEqual(new string[]
                                      {
                                          "Use the Steam Mobile App to sign in with this QR code:",
                                          "Retrying Steam3 connection (TryAnotherCM)...Lost connection to Steam. Reconnecting",
                                          " Done!",
                                          "Failed to authenticate with Steam: some reason",
                                          "Disconnected from Steam",
                                          "Unable to get steam3 credentials.",
                                          "Error: InitializeSteam failed",
                                      },
                                      parser.LastLines);
        }

        [Test]
        public void OutputParser_FailureAfterLogin_NotALoginFailure()
        {
            var parser = new DepotDownloaderTool.OutputParser();

            parser.Line("Got 412 licenses for account!");
            parser.ErrorLine("Failed to authenticate with Steam: later");

            Assert.IsFalse(parser.LoginFailed);
        }

        [TestCase("Enter account password for \"someone\": ")]
        [TestCase("Please enter your 2 factor auth code from your authenticator app: ")]
        [TestCase("Please enter the authentication code sent to your email address: ")]
        [TestCase("This account is protected by Steam Guard.")]
        public void OutputParser_AskedForPasswordOrCode_Flagged(string line)
        {
            var parser = new DepotDownloaderTool.OutputParser();

            parser.Line(line);

            Assert.IsTrue(parser.AskedForInput);
        }

        [Test]
        public void Install_RightHash_UnpacksTheTopFilesOnly()
        {
            using (var tmp = new TemporaryDirectory())
            {
                var zip = MakeZip(tmp, ("DepotDownloader", "elf"), ("LICENSE", "GPL"),
                                       ("../escape", "no"), ("sub/inner", "no"));
                var dir = Path.Combine(tmp, "tools", "DepotDownloader-3.4.0");

                DepotDownloaderTool.Install(zip, Sha256(zip), dir, "DepotDownloader");

                CollectionAssert.AreEquivalent(new string[] { "DepotDownloader", "LICENSE" },
                                               Directory.EnumerateFileSystemEntries(dir)
                                                        .Select(Path.GetFileName));
                FileAssert.DoesNotExist(Path.Combine(tmp, "tools", "escape"));
            }
        }

        [Test]
        public void Install_WrongHash_RefusesAndUnpacksNothing()
        {
            using (var tmp = new TemporaryDirectory())
            {
                var zip = MakeZip(tmp, ("DepotDownloader", "something else"));
                var dir = Path.Combine(tmp, "tools", "DepotDownloader-3.4.0");

                Assert.Throws<Kraken>(() => DepotDownloaderTool.Install(zip, new string('0', 64), dir,
                                                                        "DepotDownloader"));
                DirectoryAssert.DoesNotExist(dir);
            }
        }

        [Test]
        public void CopyFromSteamDepot_DownloadedBuild_CopyUnderTheSteamSourceWithItsOwnSaves()
        {
            using (var steam  = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                Directory.CreateDirectory(Path.Combine(steam.UserData, "Save", "76561190000000001"));
                File.WriteAllText(Path.Combine(steam.UserData, "Save", "76561190000000001", "world.sav"), "world");
                var source = steam.Manager.FindSources().Single();
                var build  = SteamDepots.Offered(SteamDepots.Parse(Depots), new WobblyLife())
                                        .Single(b => b.Version == "1.1.0.0");
                var path = Path.Combine(target, "old");
                string? downloadedTo = null;

                var copy = steam.Manager.CopyFromSteamDepot(source, build, "Old", path, dir =>
                {
                    downloadedTo = dir;
                    WobblyLifeDirs.Make(dir, "1.1.0.0", "aaaa1111aaa");
                    Directory.CreateDirectory(Path.Combine(dir, DepotDownloaderTool.StateFolder));
                });

                Assert.AreEqual(path, downloadedTo);
                DirectoryAssert.DoesNotExist(Path.Combine(path, DepotDownloaderTool.StateFolder));
                var meta = CopyMetadata.Load(copy.GameDir)!;
                Assert.AreEqual(GameSourceKind.SteamDepot, meta.SourceKind);
                Assert.AreEqual(source.GameDir, meta.SourcePath);
                Assert.AreEqual("1.1.0.0", meta.Version);
                Assert.AreEqual("aaaa1111aaa", meta.BuildHash);
                Assert.AreEqual("1111111111111111111", meta.SteamManifest);
                Assert.IsTrue(meta.PendingToolkitInstall);
                Assert.AreEqual("1.1.0.0", copy.Version()?.ToString());
                FileAssert.Exists(Path.Combine(CopySaves.SaveRoot(steam.UserData, meta.Id),
                                               "76561190000000001", "world.sav"));
                Assert.IsTrue(steam.Manager.HasInstance("Old"));
            }
        }

        [Test]
        public void CopyFromSteamDepot_SteamSentAnotherBuild_RemovesTheDownloadAndRegistersNothing()
        {
            using (var steam  = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var source = steam.Manager.FindSources().Single();
                var build  = SteamDepots.Offered(SteamDepots.Parse(Depots), new WobblyLife())
                                        .Single(b => b.Version == "1.1.0.0");
                var path = Path.Combine(target, "old");

                Assert.Throws<Kraken>(() => steam.Manager.CopyFromSteamDepot(
                                                source, build, "Old", path,
                                                dir => WobblyLifeDirs.Make(dir, "1.2.0.0", "e212af2372d")));

                DirectoryAssert.DoesNotExist(path);
                Assert.IsFalse(steam.Manager.HasInstance("Old"));
                DirectoryAssert.DoesNotExist(Path.Combine(steam.UserData, "CWAN"));
            }
        }

        [Test]
        public void CopyFromSteamDepot_BuildWithoutSeparateSaves_RefusedBeforeDownloading()
        {
            using (var steam  = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var source = steam.Manager.FindSources().Single();
                var build  = SteamDepots.Parse(Depots).Single(b => b.Version == "0.9.4.0");
                var downloaded = false;

                Assert.Throws<Kraken>(() => steam.Manager.CopyFromSteamDepot(
                                                source, build, "Old", Path.Combine(target, "old"),
                                                dir => downloaded = true));

                Assert.IsFalse(downloaded);
            }
        }

        [Test]
        public void CopyFromSteamDepot_TargetNotEmpty_RefusedAndLeftAlone()
        {
            using (var steam  = new SteamFixture())
            using (var target = new TemporaryDirectory())
            {
                var source = steam.Manager.FindSources().Single();
                var build  = SteamDepots.Offered(SteamDepots.Parse(Depots), new WobblyLife())
                                        .Single(b => b.Version == "1.1.0.0");
                File.WriteAllText(Path.Combine(target, "mine.txt"), "keep me");

                Assert.Throws<PathErrorKraken>(() => steam.Manager.CopyFromSteamDepot(
                                                         source, build, "Old", target.Directory.FullName,
                                                         dir => WobblyLifeDirs.Make(dir, "1.1.0.0", "aaaa1111aaa")));

                FileAssert.Exists(Path.Combine(target, "mine.txt"));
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

        private static string MakeZip(string dir, params (string name, string contents)[] files)
        {
            var path = Path.Combine(dir, "dd.zip");
            using (var zip = new ZipOutputStream(File.Create(path)))
            {
                foreach (var (name, contents) in files)
                {
                    zip.PutNextEntry(new ZipEntry(name));
                    var bytes = Encoding.UTF8.GetBytes(contents);
                    zip.Write(bytes, 0, bytes.Length);
                    zip.CloseEntry();
                }
            }
            return path;
        }

        private static string Sha256(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            }
        }
    }
}
