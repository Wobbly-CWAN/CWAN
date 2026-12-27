using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using ICSharpCode.SharpZipLib.Zip;
using NUnit.Framework;

using CKAN;
using CKAN.Instances;
using CKAN.IO;

using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>CWAN fork: the zip that BepInEx downloads at the first start with mods</summary>
    [TestFixture]
    public class UnityLibsTests
    {
        private const string Version = "2099.1.7";
        private const string Zip     = "BepInEx/unity-libs/2099.1.7.zip";

        [SetUp]
        public void Setup()
        {
            f    = new InPlaceFixture();
            good = MakeZip("UnityEngine.CoreModule.dll");
            using (var sha = SHA256.Create())
            {
                UnityLibs.Known[Version] = (good.Length, BitConverter.ToString(sha.ComputeHash(good))
                                                                     .Replace("-", ""));
            }
            downloads = 0;
            Serve(good);
            WriteVersion($"{Version}f2");
        }

        [TearDown]
        public void TearDown()
        {
            UnityLibs.Known.Remove(Version);
            f.Dispose();
        }

        [Test]
        public void AddMods_Online_GoodZipInPlace()
        {
            var inst = f.Modded();

            CollectionAssert.AreEqual(good, File.ReadAllBytes(f.InGame(Zip)));
            FileAssert.DoesNotExist(f.InGame(Zip + ".tmp"));
            Assert.AreEqual(LoaderState.On, LoaderSwitch.State(inst));
            Assert.AreEqual(1, downloads);
            Assert.IsEmpty(f.User.Errors);
            Assert.AreEqual("The first start with mods takes a minute or two. The screen may stay black or look stuck. That's normal, so please don't close it. Later starts are faster.",
                            InPlaceHealth.SlowStartNotice(inst));
        }

        /// <summary>D130: warned, not refused</summary>
        [Test]
        public void AddMods_Offline_ModsOnAndSaidOnce()
        {
            Offline();

            var inst = f.Modded();

            Assert.AreEqual(LoaderState.On, LoaderSwitch.State(inst));
            FileAssert.DoesNotExist(f.InGame(Zip));
            Assert.AreEqual("Your mods are in the game, but CWAN couldn't download one file they need. The game gets it by itself if you're online the first time you start it with mods.",
                            f.User.Errors.Single());
            StringAssert.Contains("you need to be online", InPlaceHealth.SlowStartNotice(inst)!);

            // The loader is the same after this change
            f.Upgrade(inst, GamePassCatalog.TestMod, "1.0");
            Assert.AreEqual(1, f.User.Errors.Count);
        }

        /// <summary>A Wi-Fi login page, or a server that has something else now</summary>
        [Test]
        public void Download_NotTheFile_NothingInPlace()
        {
            Serve(System.Text.Encoding.ASCII.GetBytes("<html>Log in</html>"));
            f.Modded();
            FileAssert.DoesNotExist(f.InGame(Zip));

            // The same size, so only the hash tells
            Serve(good.Reverse().ToArray());
            Assert.AreEqual(UnityLibsResult.Failed, UnityLibs.Ensure(f.Game, f.User));
            FileAssert.DoesNotExist(f.InGame(Zip));
        }

        [TestCase("html"), TestCase("cut"), TestCase("empty"), TestCase("flipped")]
        public void Play_BrokenZip_Replaced(string how)
        {
            var inst = f.Modded();
            Break(how);

            Assert.IsTrue(BeforePlay(inst).CanPlay);

            CollectionAssert.AreEqual(good, File.ReadAllBytes(f.InGame(Zip)));
        }

        [Test]
        public void Play_BrokenZipOffline_RemovedAndStillPlays()
        {
            var inst = f.Modded();
            Break("cut");
            Offline();

            Assert.IsTrue(BeforePlay(inst).CanPlay);

            FileAssert.DoesNotExist(f.InGame(Zip));
            StringAssert.Contains("you need to be online", InPlaceHealth.SlowStartNotice(inst)!);
        }

        /// <summary>The look right before the start mustn't wait for the same server again</summary>
        [Test]
        public void MayLaunch_NoSecondDownload()
        {
            var inst = f.Modded();
            File.Delete(f.InGame(Zip));
            downloads = 0;

            Assert.IsTrue(InPlaceHealth.MayLaunch(f.Manager, inst, f.RepoData, f.User, f.Mirror));

            Assert.AreEqual(0, downloads);
        }

        [Test]
        public void Play_InteropThere_LeftAlone()
        {
            var inst = f.Modded();
            Break("cut");
            InPlaceFixture.Write(f.InGame("BepInEx/interop/Game.dll"), "interop");
            downloads = 0;

            BeforePlay(inst);
            UnityLibs.RemoveBroken(f.Game);

            Assert.AreEqual(0, downloads);
            FileAssert.Exists(f.InGame(Zip));
        }

        /// <summary>BepInEx may be writing the file right now</summary>
        [Test]
        public void GameRunning_LeftAlone()
        {
            f.Modded();
            Break("cut");
            f.Running = true;
            downloads = 0;

            UnityLibs.RemoveBroken(f.Game);
            Assert.AreEqual(UnityLibsResult.NotNeeded, UnityLibs.Ensure(f.Game, f.User));

            Assert.AreEqual(0, downloads);
            FileAssert.Exists(f.InGame(Zip));
        }

        [Test]
        public void ModsOff_NotDownloaded()
        {
            f.Modded();
            File.Delete(f.InGame(Zip));
            File.Move(f.InGame("winhttp.dll"), f.InGame("elsewhere.dll"));

            Assert.AreEqual(UnityLibsResult.NotNeeded, UnityLibs.Ensure(f.Game, f.User));
        }

        /// <summary>For a start from the Xbox app</summary>
        [Test]
        public void Open_BrokenZip_Removed()
        {
            var inst = f.Modded();
            Break("html");
            Offline();

            InPlaceHealth.Check(f.Manager, inst, f.RepoData, f.User, false, f.Mirror, f.Repos);

            FileAssert.DoesNotExist(f.InGame(Zip));
        }

        /// <summary>A Unity version CWAN doesn't know: only a file that is no zip goes</summary>
        [Test]
        public void UnknownVersion_LeftToTheLoader()
        {
            WriteVersion("2099.2.0f1");
            var inst  = f.Modded();
            var other = f.InGame("BepInEx/unity-libs/2099.2.0.zip");
            Assert.AreEqual(0, downloads);
            Assert.IsEmpty(f.User.Errors);
            StringAssert.Contains("you need to be online", InPlaceHealth.SlowStartNotice(inst)!);

            InPlaceFixture.Write(other, "<html>");
            Assert.IsTrue(BeforePlay(inst).CanPlay);
            FileAssert.DoesNotExist(other);

            File.WriteAllBytes(other, MakeZip("UnityEngine.dll"));
            Assert.IsTrue(BeforePlay(inst).CanPlay);
            FileAssert.Exists(other);
            Assert.AreEqual(0, downloads);
        }

        [TestCase("https://example.com/{VERSION}.zip",    false)]
        [TestCase("https://example.com/a/2099.1.7.zip?b", false)]
        [TestCase("{VERSION}.zip",                        true)]
        [TestCase("2099.1.7.zip",                         true)]
        [TestCase("",                                     true)]
        public void OtherAddress_NeverDownloaded(string setting, bool byHand)
        {
            var inst = f.Modded();
            File.WriteAllText(f.InGame("BepInEx/config/BepInEx.cfg"),
                              $"[Other]\nUnityBaseLibrariesSource = no\n[IL2CPP]\n## text\n# Default value: x\nUnityBaseLibrariesSource = {setting}\n");
            Break("html");
            downloads = 0;

            Assert.IsTrue(BeforePlay(inst).CanPlay);

            Assert.AreEqual(0, downloads);
            Assert.AreEqual(byHand, File.Exists(f.InGame(Zip)), "only the player's own file stays");
        }

        /// <summary>The settings file as the loader ships it</summary>
        [Test]
        public void DefaultAddressInSettings_Downloaded()
        {
            f.Modded();
            File.Delete(f.InGame(Zip));
            File.WriteAllText(f.InGame("BepInEx/config/BepInEx.cfg"),
                              "[IL2CPP]\r\n\r\nUnityBaseLibrariesSource = https://unity.bepinex.dev/libraries/{VERSION}.zip\r\n");

            Assert.AreEqual(UnityLibsResult.Ready, UnityLibs.Ensure(f.Game, f.User));
        }

        [TestCase("globalgamemanagers", 0x30, "2022.3.62f2", "2022.3.62")]
        [TestCase("globalgamemanagers", 0x14, "2019.4.1f1",  "2019.4.1")]
        [TestCase("data.unity3d",       0x12, "2022.3.62f2", "2022.3.62")]
        [TestCase("mainData",           0x14, "5.6.0p3",     "5.6.0")]
        [TestCase("globalgamemanagers", 0x30, "nothing",     null)]
        public void UnityVersion_WhereBepInExLooks(string file, int offset, string text, string? version)
        {
            File.Delete(f.InGame("Wobbly Life_Data/globalgamemanagers"));
            WriteVersion(text, file, offset);

            Assert.AreEqual(version, UnityLibs.UnityVersion(f.Game));
        }

        /// <summary>The one real pair, so a slip of the keyboard shows</summary>
        [Test]
        public void Known_TodaysGamePassBuild()
        {
            Assert.AreEqual((1900589L, "575e7d600f69de8200ccf4db700b3ae6252366c22e8c3434c860e428974518d1".ToUpperInvariant()),
                            UnityLibs.Known["2022.3.62"]);
        }

        /// <summary>A cut at any moment leaves no broken zip and never breaks the rule</summary>
        [Test]
        public void AddMods_CutAnywhere_RuleHoldsAndZipIsWholeOrMissing()
        {
            var copies = f.Crashes(() => f.Modded());

            Assert.IsTrue(copies.Any(c => c.step.EndsWith("unity-libs in place")));
            foreach (var (step, root) in copies)
            {
                InPlaceFixture.AssertInvariant(root.Directory.FullName, null, step);
                var zip = Path.Combine(InPlaceFixture.GameIn(root.Directory.FullName), Zip);
                if (File.Exists(zip))
                {
                    CollectionAssert.AreEqual(good, File.ReadAllBytes(zip), step);
                }
            }
        }

        /// <summary>Neither damage nor the player's: nothing is asked, kept or left over</summary>
        [Test]
        public void Zip_IsNoDamageAndGoesWithTheMods()
        {
            var before = f.GameFiles().Keys.ToArray();
            var inst   = f.Modded();
            InPlaceFixture.Write(f.InGame(Zip + ".tmp"), "a cut left this");

            var check = InPlaceHealth.Check(f.Manager, inst, f.RepoData, f.User, true, f.Mirror, f.Repos);
            Assert.IsNull(check.Problem);
            Assert.AreEqual(CheckQuestion.None, check.Question);
            Assert.IsTrue(new InPlaceRecovery(inst, f.Registry(inst), f.Manager.Cache!, f.Config, f.User,
                                              f.RepoData, f.Mirror).Run().Ok);
            FileAssert.Exists(f.InGame(Zip));

            var result = f.Modding.Unmod(inst);

            Assert.IsEmpty(result.Extras);
            CollectionAssert.AreEquivalent(before.Append("CWAN/instance.json"), f.GameFiles().Keys);
            Assert.IsFalse(Directory.EnumerateFiles(f.Root, "2099.1.7.zip*", SearchOption.AllDirectories).Any(),
                           "nor in the kept folder");
        }

        [Test]
        public void Fetch_GoodServer_Contents()
        {
            using (var server = new Server(good, good.Length))
            {
                CollectionAssert.AreEqual(good, UnityLibs.Fetch(server.Url, good.Length, default));
            }
        }

        /// <summary>The pinned file is still what the server has</summary>
        [Test, Category("FlakyNetwork")]
        public void Fetch_RealServer_KnownFile()
        {
            var (size, sha256) = UnityLibs.Known["2022.3.62"];

            var contents = UnityLibs.Fetch(new Uri("https://unity.bepinex.dev/libraries/2022.3.62.zip"),
                                           size, default);

            Assert.AreEqual(size, contents.Length);
            using (var sha = SHA256.Create())
            {
                Assert.AreEqual(sha256, BitConverter.ToString(sha.ComputeHash(contents)).Replace("-", ""));
            }
        }

        /// <summary>The server sends headers and then nothing: BepInEx would wait for ever</summary>
        [TestCase(true), TestCase(false)]
        public void Fetch_Stalled_EndsInTime(bool stallTimeout)
        {
            var (stall, total) = (UnityLibs.StallTimeout, UnityLibs.TotalTimeout);
            UnityLibs.StallTimeout = TimeSpan.FromSeconds(stallTimeout ? 1 : 60);
            UnityLibs.TotalTimeout = TimeSpan.FromSeconds(stallTimeout ? 60 : 1);
            try
            {
                using (var server = new Server(good, 100000))
                {
                    var task = Task.Run(() => Assert.Catch(() => UnityLibs.Fetch(server.Url, 100000, default)));
                    Assert.IsTrue(task.Wait(TimeSpan.FromSeconds(20)), "ends");
                    Assert.IsTrue(task.Result is IOException or WebException or TimeoutException,
                                  task.Result!.ToString());
                }
            }
            finally
            {
                (UnityLibs.StallTimeout, UnityLibs.TotalTimeout) = (stall, total);
            }
        }

        [Test]
        public void Fetch_Cancelled_EndsAtOnce()
        {
            using (var server = new Server(good, 100000))
            using (var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300)))
            {
                Assert.Catch<OperationCanceledException>(
                    () => UnityLibs.Fetch(server.Url, 100000, cancel.Token));
            }
        }

        /// <summary>Answers one request, then says nothing more until it is closed</summary>
        private sealed class Server : IDisposable
        {
            public Server(byte[] contents, long length)
            {
                listener.Start();
                Url = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/a.zip");
                Task.Run(() =>
                {
                    using (var client = listener.AcceptTcpClient())
                    using (var stream = client.GetStream())
                    {
                        stream.ReadByte();
                        var head = System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {length}\r\n\r\n");
                        stream.Write(head, 0, head.Length);
                        stream.Write(contents, 0, contents.Length);
                        stream.Flush();
                        done.Wait(TimeSpan.FromMinutes(2));
                    }
                });
            }

            public readonly Uri Url;

            public void Dispose()
            {
                done.Set();
                listener.Stop();
            }

            private readonly TcpListener          listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly ManualResetEventSlim done     = new ManualResetEventSlim();
        }

        private void Serve(byte[] contents)
            => UnityLibs.Download = (url, size, cancel) =>
            {
                ++downloads;
                Assert.AreEqual($"https://unity.bepinex.dev/libraries/{Version}.zip", url.ToString());
                return contents;
            };

        private static void Offline()
            => UnityLibs.Download = (url, size, cancel) => throw new WebException("offline");

        private void Break(string how)
        {
            var flipped = good.ToArray();
            flipped[good.Length / 3] ^= 0xff;
            Directory.CreateDirectory(Path.GetDirectoryName(f.InGame(Zip))!);
            File.WriteAllBytes(f.InGame(Zip),
                               how switch
                               {
                                   "html" => System.Text.Encoding.ASCII.GetBytes("<html>Log in</html>"),
                                   "cut"  => good.Take(good.Length / 2).ToArray(),
                                   "empty" => Array.Empty<byte>(),
                                   _      => flipped,
                               });
        }

        private CheckResult BeforePlay(GameInstance inst)
            => InPlaceHealth.BeforePlay(f.Manager, inst, f.RepoData, f.User, f.Mirror, f.Repos);

        private void WriteVersion(string version, string file = "globalgamemanagers", int offset = 0x30)
            => File.WriteAllBytes(f.InGame($"Wobbly Life_Data/{file}"),
                                  new byte[offset].Concat(System.Text.Encoding.ASCII.GetBytes(version))
                                                  .Concat(new byte[64])
                                                  .ToArray());

        /// <summary>Contents that don't shrink, so that half the file is really half</summary>
        private static byte[] MakeZip(string name)
        {
            var contents = new byte[20000];
            new Random(1).NextBytes(contents);
            using (var memory = new MemoryStream())
            {
                using (var zip = new ZipOutputStream(memory))
                {
                    zip.PutNextEntry(new ZipEntry(name));
                    zip.Write(contents, 0, contents.Length);
                    zip.CloseEntry();
                }
                return memory.ToArray();
            }
        }

        private InPlaceFixture f = null!;
        private byte[]         good = null!;
        private int            downloads;
    }
}
