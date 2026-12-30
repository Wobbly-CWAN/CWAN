#if NETFRAMEWORK || WINDOWS

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN;
using CKAN.GUI;

// The WinForms designer namespaces have a CategoryAttribute too
using CategoryAttribute = NUnit.Framework.CategoryAttribute;

namespace Tests.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class ModTileImagesTests
    {
        private static readonly Uri IndexUrl = new Uri("https://media.example/CWAN-media/index.json");

        // wider, taller, the same shape, one pixel
        [TestCase(400, 100, 160,  90, 111,   0, 178, 100),
         TestCase(100, 400, 160,  90,   0, 172, 100,  56),
         TestCase(320, 180, 160,  90,   0,   0, 320, 180),
         TestCase(  1,   1, 160,  90,   0,   0,   1,   1),
         TestCase(  1, 100,  90, 160,   0,  49,   1,   2)]
        public void CoverSource_CentredPartWithTheBoxShape(int srcW, int srcH, int boxW, int boxH,
                                                           int x, int y, int w, int h)
        {
            Assert.AreEqual(new Rectangle(x, y, w, h),
                            ModMediaImages.CoverSource(new Size(srcW, srcH), new Size(boxW, boxH)));
        }

        [TestCase(400, 100),
         TestCase(100, 400),
         TestCase( 16,  16)]
        [Category("Display")]
        public void LoadCovered_ExactlyTheBox(int width, int height)
        {
            using (var dir = new TempFolder())
            {
                var path = dir.PathOf("pic.jpg");
                File.WriteAllBytes(path, Jpeg(width, height));

                using (var bmp = ModMediaImages.LoadCovered(path, new Size(160, 90)))
                {
                    Assert.AreEqual(new Size(160, 90), bmp!.Size);
                }
            }
        }

        [Test]
        [Category("Display")]
        public void Get_MissThenHeld_AskedOnce()
        {
            WithImages(1_000_000, (images, media, server, arrived) =>
            {
                var size = new Size(32, 18);

                Assert.IsNull(images.Get(media, Shot(1), size, true));
                Assert.IsNotNull(images.Get(media, Shot(1), size, true));
                Assert.AreEqual(1, server.Requests);
                Assert.AreEqual(1, arrived.Count);
                Assert.AreEqual(4 * 32 * 18, images.Bytes);
            });
        }

        [Test]
        [Category("Display")]
        public void Get_OverTheLimit_DropsTheLongestUnseen()
        {
            // Room for two
            WithImages(5000, (images, media, server, arrived) =>
            {
                var size = new Size(32, 18);
                images.BeginPaint();
                images.Get(media, Shot(1), size, true);
                images.BeginPaint();
                images.Get(media, Shot(2), size, true);
                images.BeginPaint();
                images.Get(media, Shot(3), size, true);

                Assert.AreEqual(2, images.Count);
                Assert.LessOrEqual(images.Bytes, 5000);
                Assert.IsNotNull(images.Get(media, Shot(2), size, true));
                Assert.IsNotNull(images.Get(media, Shot(3), size, true));
                Assert.IsNull(images.Get(media, Shot(1), size, true));
            });
        }

        [Test]
        [Category("Display")]
        public void Get_OverTheLimit_KeepsWhatTheLastPaintDrew()
        {
            WithImages(5000, (images, media, server, arrived) =>
            {
                var size = new Size(32, 18);
                images.BeginPaint();
                for (int i = 1; i <= 4; ++i)
                {
                    images.Get(media, Shot(i), size, true);
                }

                Assert.AreEqual(4, images.Count);
            });
        }

        [Test]
        [Category("Display")]
        public void Get_Failed_NotAskedAgainUntilCleared()
        {
            WithImages(1_000_000, (images, media, server, arrived) =>
            {
                var size = new Size(32, 18);
                server.Offline = true;

                images.Get(media, Shot(1), size, true);
                Assert.IsNull(images.Get(media, Shot(1), size, true));
                Assert.AreEqual(1, server.Requests);
                Assert.IsEmpty(arrived);
                Assert.AreEqual(0, images.Pending);
            });
        }

        [Test]
        [Category("Display")]
        public void Clear_LateResultDropped()
        {
            var jobs = new List<Action>();
            WithImages(1_000_000, (images, media, server, arrived) =>
            {
                images.Get(media, Shot(1), new Size(32, 18), true);
                images.Clear();
                jobs.ForEach(job => job());

                Assert.AreEqual(0, images.Count);
                Assert.AreEqual(0, images.Bytes);
                Assert.IsEmpty(arrived);
            },
            jobs.Add);
        }

        [Test]
        [Category("Display")]
        public void Bucket_Changed_StaleLoadSkippedAndAllReloaded()
        {
            var jobs = new List<Action>();
            WithImages(1_000_000, (images, media, server, arrived) =>
            {
                void Run()
                {
                    var now = jobs.ToArray();
                    jobs.Clear();
                    foreach (var job in now)
                    {
                        job();
                    }
                }
                images.Bucket = 224;
                images.Get(media, Shot(1), new Size(224, 126), true);
                Run();
                Assert.AreEqual(1, images.Count);

                // One step: what's held stays, a load for the old width is skipped
                images.Get(media, Shot(2), new Size(224, 126), true);
                images.Bucket = 256;
                Run();
                Assert.AreEqual(1, images.Count);
                Assert.AreEqual(0, images.Pending);
                Assert.AreEqual(1, server.Requests);

                images.Bucket = 320;
                Assert.AreEqual(0, images.Count);
            },
            jobs.Add);
        }

        [Test]
        [Category("Display")]
        public void TileView_ScrolledTwice_StaysUnderTheLimit()
        {
            const long limit = 1_000_000;
            var server = new Server();
            using (var dir = new TempFolder())
            {
                var media = new ModMedia(IndexUrl, dir.PathOf("cache"), server.Download);
                ManageModsTests.WithWindow((manageMods, list, registry) =>
                {
                    var mods = list.Modules.ToArray();
                    server.Index = "{\"spec\": 1, \"mods\": {"
                                   + string.Join(", ", mods.Select(m =>
                                         $"\"{m.Identifier}\": {{\"screenshots\": [\"{m.Identifier}/0123456789ab.jpg\"]}}"))
                                   + "}}";
                    media.Refresh();
                    using (var form = new Form() { ClientSize = new Size(700, 500) })
                    using (var view = new ModTileView() { Dock = DockStyle.Fill })
                    {
                        var images = new ModTileImages(view, url => { }, limit, job => job());
                        view.MediaSource = () => media;
                        view.Images      = images;
                        form.Controls.Add(view);
                        view.SetItems(mods);
                        form.Show();
                        Application.DoEvents();
                        using (var bmp = new Bitmap(view.Width, view.Height))
                        {
                            for (int pass = 0; pass < 2; ++pass)
                            {
                                for (int i = 0; i < mods.Length; ++i)
                                {
                                    view.EnsureVisible(i);
                                    view.DrawToBitmap(bmp, view.ClientRectangle);
                                    Assert.LessOrEqual(images.Bytes, limit);
                                }
                            }
                        }
                        Assert.Greater(images.Count, 0);
                        form.Close();
                    }
                });
            }
        }

        [Test]
        [Category("Display")]
        public void Failed_OnlyAfterALoadThatGaveUp()
        {
            WithImages(1_000_000, (images, media, server, arrived) =>
            {
                var size = new Size(32, 18);
                images.Get(media, Shot(1), size, true);
                Assert.IsFalse(images.Failed(Shot(1), size, true));

                server.Offline = true;
                images.Get(media, Shot(2), size, true);
                Assert.IsTrue(images.Failed(Shot(2), size, true));
                Assert.IsFalse(images.Failed(Shot(2), size, false));
            });
        }

        private static Uri Shot(int i)
            => new Uri(IndexUrl, $"SomeMod/{i:x12}.jpg");

        private static void WithImages(long                                                limit,
                                       Action<ModTileImages, ModMedia, Server, List<Uri>>  test,
                                       Action<Action>?                                     enqueue = null)
        {
            using (var dir = new TempFolder())
            using (var owner = new Control())
            {
                var server  = new Server();
                var media   = new ModMedia(IndexUrl, dir.PathOf("cache"), server.Download);
                var arrived = new List<Uri>();
                using (var images = new ModTileImages(owner, arrived.Add, limit,
                                                      enqueue ?? (job => job())))
                {
                    images.Bucket = 32;
                    test(images, media, server, arrived);
                }
            }
        }

        private static byte[] Jpeg(int width, int height)
        {
            using (var bmp = new Bitmap(width, height))
            using (var stream = new MemoryStream())
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.SteelBlue);
                }
                bmp.Save(stream, ImageFormat.Jpeg);
                return stream.ToArray();
            }
        }

        /// <summary>Serves the index, and a picture for everything else</summary>
        private sealed class Server
        {
            public string Index = "";
            public int    Requests;
            public bool   Offline;

            public void Download(Uri url, string path)
            {
                if (url == IndexUrl)
                {
                    File.WriteAllText(path, Index);
                    return;
                }
                ++Requests;
                if (Offline)
                {
                    throw new IOException("offline");
                }
                File.WriteAllBytes(path, Jpeg(64, 36));
            }
        }

        private sealed class TempFolder : IDisposable
        {
            private readonly string path = Path.Combine(Path.GetTempPath(),
                                                        "cwan-tiles-" + Guid.NewGuid().ToString("N"));

            public TempFolder()
            {
                Directory.CreateDirectory(path);
            }

            public string PathOf(string name) => Path.Combine(path, name);

            public void Dispose() => Directory.Delete(path, true);
        }
    }
}

#endif
