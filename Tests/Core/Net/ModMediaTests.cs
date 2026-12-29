using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using NUnit.Framework;

using CKAN;
using Tests.Data;

namespace Tests.Core.Net
{
    /// <summary>
    /// CWAN fork (D47): the media index and its image cache
    /// </summary>
    [TestFixture]
    public class ModMediaTests
    {
        private static readonly Uri IndexUrl = new Uri("https://media.example/CWAN-media/index.json");

        private const string Icon  = "SomeMod/icon-0123456789ab.png";
        private const string Shot1 = "SomeMod/0123456789ab.jpg";
        private const string Shot2 = "SomeMod/abcdef012345.jpg";

        private static readonly byte[] Png  = PngOf(128, 128);
        private static readonly byte[] Jpeg = JpegOf(1280, 720);

        /// <summary>Just the header of a PNG: signature and IHDR</summary>
        private static byte[] PngOf(int width, int height)
            => new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
                            0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52 }
                   .Concat(BigEndian(width, 4)).Concat(BigEndian(height, 4))
                   .Concat(new byte[] { 8, 6, 0, 0, 0, 1, 2, 3, 4 })
                   .ToArray();

        /// <summary>Just the start of a JPEG: SOI, an APP0 segment, and a baseline frame header</summary>
        private static byte[] JpegOf(int width, int height)
            => new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 1, 2, 0xFF, 0xC0, 0, 17, 8 }
                   .Concat(BigEndian(height, 2)).Concat(BigEndian(width, 2))
                   .Concat(new byte[] { 3, 1, 0x22, 0, 2, 0x11, 1, 3, 0x11, 1 })
                   .ToArray();

        private static IEnumerable<byte> BigEndian(int value, int bytes)
            => Enumerable.Range(0, bytes).Select(i => (byte)(value >> (8 * (bytes - 1 - i))));

        private static string IndexJson(string mods)
            => $"{{\"spec\": 1, \"mods\": {{{mods}}}}}";

        private static readonly string GoodIndex
            = IndexJson($"\"SomeMod\": {{\"icon\": \"{Icon}\", \"screenshots\": [\"{Shot1}\", \"{Shot2}\"]}}");

        private static string Note(string version, string text)
            => $"{{\"version\": \"{version}\", \"text\": \"{text}\"}}";

        private static string ChangesJson(params string[] notes)
            => $"\"changes\": [{string.Join(", ", notes)}]";

        /// <summary>
        /// A fake server: URL to content, counting requests. Missing URLs throw like a 404.
        /// </summary>
        private sealed class FakeServer
        {
            public readonly Dictionary<Uri, byte[]> Files    = new Dictionary<Uri, byte[]>();
            public readonly Dictionary<Uri, int>    Requests = new Dictionary<Uri, int>();
            public bool Offline;

            public void Put(string relative, byte[] content)
                => Files[new Uri(IndexUrl, relative)] = content;

            public void Put(string relative, string content)
                => Put(relative, System.Text.Encoding.UTF8.GetBytes(content));

            public int Delay;

            public void Download(Uri url, string path)
            {
                lock (Requests)
                {
                    Requests[url] = Requests.TryGetValue(url, out var n) ? n + 1 : 1;
                }
                if (Delay > 0)
                {
                    Thread.Sleep(Delay);
                }
                if (Offline)
                {
                    throw new IOException("offline");
                }
                if (!Files.TryGetValue(url, out var content))
                {
                    throw new FileNotFoundException(url.ToString());
                }
                File.WriteAllBytes(path, content);
            }
        }

        [Test]
        public void Parse_GoodIndex_ImagesRelativeToTheIndex()
        {
            var parsed = ModMedia.Parse(GoodIndex, IndexUrl)!;

            Assert.That(parsed.Keys, Is.EquivalentTo(new[] { "SomeMod" }));
            Assert.That(parsed["SomeMod"].Icon,
                        Is.EqualTo(new Uri("https://media.example/CWAN-media/" + Icon)));
            Assert.That(parsed["SomeMod"].Screenshots.Select(u => u.AbsoluteUri),
                        Is.EqualTo(new[] { "https://media.example/CWAN-media/" + Shot1,
                                           "https://media.example/CWAN-media/" + Shot2 }));
        }

        [TestCase("[]")]
        [TestCase("{}")]
        [TestCase("{\"mods\": []}")]
        [TestCase("not json at all")]
        public void Parse_NotAnIndex_Null(string json)
        {
            Assert.That(ModMedia.Parse(json, IndexUrl), Is.Null);
        }

        [TestCase("\"..\": {\"icon\": \"../icon-0123456789ab.png\"}")]
        [TestCase("\".\": {\"icon\": \"./icon-0123456789ab.png\"}")]
        [TestCase("\"Bad\": {\"icon\": \"../icon-0123456789ab.png\"}")]
        [TestCase("\"Bad\": {\"icon\": \"Other/icon-0123456789ab.png\"}")]
        [TestCase("\"Bad\": {\"icon\": \"Bad/0123456789ab.jpg\"}")]
        [TestCase("\"Bad\": {\"icon\": \"Bad/icon-0123456789.png\"}")]
        [TestCase("\"Bad\": {\"icon\": \"https://evil.example/Bad/icon-0123456789ab.png\"}")]
        [TestCase("\"Bad\": {\"icon\": \"/Bad/icon-0123456789ab.png\"}")]
        [TestCase("\"Bad\": {\"icon\": 42, \"screenshots\": [\"Bad/icon-0123456789ab.png\", 7, \"Bad/x.html\"]}")]
        [TestCase("\"Bad\": \"not an object\"")]
        public void Parse_EntryBreakingTheRules_Skipped(string badEntry)
        {
            var json = IndexJson($"{badEntry}, \"SomeMod\": {{\"icon\": \"{Icon}\"}}");

            var parsed = ModMedia.Parse(json, IndexUrl)!;

            Assert.That(parsed.Keys, Is.EquivalentTo(new[] { "SomeMod" }));
        }

        [Test]
        public void Parse_SevenScreenshots_FirstFive()
        {
            var shots = Enumerable.Range(1, 7).Select(i => $"\"SomeMod/{i:x12}.jpg\"");
            var json  = IndexJson($"\"SomeMod\": {{\"screenshots\": [{string.Join(", ", shots)}]}}");

            var parsed = ModMedia.Parse(json, IndexUrl)!;

            Assert.That(parsed["SomeMod"].Screenshots.Select(u => u.Segments.Last()),
                        Is.EqualTo(Enumerable.Range(1, 5).Select(i => $"{i:x12}.jpg")));
            Assert.That(parsed["SomeMod"].Icon, Is.Null);
        }

        [Test]
        public void Parse_Changes_ReadInOrder()
        {
            var changes = ChangesJson(Note("0.3.1", "one\\ntwo"), Note("0.3.0", "three"));
            var parsed  = ModMedia.Parse(IndexJson($"\"SomeMod\": {{{changes}}}"), IndexUrl)!;

            Assert.That(parsed["SomeMod"].Changes.Select(n => n.Version.ToString()),
                        Is.EqualTo(new[] { "0.3.1", "0.3.0" }));
            Assert.That(parsed["SomeMod"].Changes.Select(n => n.Text),
                        Is.EqualTo(new[] { "one\ntwo", "three" }));
        }

        [Test]
        public void Parse_ChangesOnly_EntryKept()
        {
            var changes = ChangesJson(Note("1.0", "new"));
            var parsed  = ModMedia.Parse(IndexJson($"\"SomeMod\": {{{changes}}}"), IndexUrl)!;

            Assert.That(parsed["SomeMod"].Icon, Is.Null);
            Assert.That(parsed["SomeMod"].Screenshots, Is.Empty);
            Assert.That(parsed["SomeMod"].Changes, Has.Count.EqualTo(1));
        }

        [Test]
        public void Parse_NoChangesField_EmptyList()
        {
            Assert.That(ModMedia.Parse(GoodIndex, IndexUrl)!["SomeMod"].Changes, Is.Empty);
        }

        [Test]
        public void Parse_WithChanges_IconAndScreenshotsAsBefore()
        {
            var changes = ChangesJson(Note("1.0", "new"));
            var json    = IndexJson($"\"SomeMod\": {{\"icon\": \"{Icon}\", "
                                    + $"\"screenshots\": [\"{Shot1}\", \"{Shot2}\"], {changes}}}");

            var before = ModMedia.Parse(GoodIndex, IndexUrl)!["SomeMod"];
            var after  = ModMedia.Parse(json, IndexUrl)!["SomeMod"];

            Assert.That(after.Icon, Is.EqualTo(before.Icon));
            Assert.That(after.Screenshots, Is.EqualTo(before.Screenshots));
        }

        [TestCase("\"changes\": {\"version\": \"2.0\", \"text\": \"x\"}", 0),
         TestCase("\"changes\": [\"a string\", {0}]", 1),
         TestCase("\"changes\": [{\"version\": \"2.0\"}, {0}]", 1),
         TestCase("\"changes\": [{\"version\": 42, \"text\": \"x\"}, {0}]", 1),
         TestCase("\"changes\": [{\"version\": \"2.0\", \"text\": \"\"}, {0}]", 1),
         TestCase("\"changes\": [{\"version\": \"11111111111111111111111111111111111111111111111111111111111111111\", \"text\": \"x\"}, {0}]", 1)]
        public void Parse_BadNote_SkippedOthersKept(string changes, int kept)
        {
            var json = IndexJson($"\"SomeMod\": {{\"icon\": \"{Icon}\", "
                                 + changes.Replace("{0}", Note("1.0", "good")) + "}");

            var entry = ModMedia.Parse(json, IndexUrl)!["SomeMod"];

            Assert.That(entry.Icon, Is.Not.Null);
            Assert.That(entry.Changes.Select(n => n.Text),
                        Is.EqualTo(Enumerable.Repeat("good", kept)));
        }

        [Test]
        public void Parse_NoteText_ControlCharsOutAndCut()
        {
            var text    = "a\\r\\nb\\tc\\u202Ed" + new string('x', 5000);
            var changes = ChangesJson(Note("1.0", text));

            var note = ModMedia.Parse(IndexJson($"\"SomeMod\": {{{changes}}}"), IndexUrl)!
                               ["SomeMod"].Changes.Single();

            Assert.That(note.Text, Does.StartWith("a\nbcdxx"));
            Assert.That(note.Text, Has.Length.EqualTo(ModMedia.MaxChangeChars));
        }

        [Test]
        public void Parse_SameVersionTwice_FirstWins()
        {
            var changes = ChangesJson(Note("1.0", "first"), Note("1.0", "second"));

            var entry = ModMedia.Parse(IndexJson($"\"SomeMod\": {{{changes}}}"), IndexUrl)!["SomeMod"];

            Assert.That(entry.Changes.Select(n => n.Text), Is.EqualTo(new[] { "first" }));
        }

        [Test]
        public void Parse_ElevenNotes_FirstTen()
        {
            var changes = ChangesJson(Enumerable.Range(1, 11)
                                                .Select(i => Note($"1.{i}", "x"))
                                                .ToArray());

            var entry = ModMedia.Parse(IndexJson($"\"SomeMod\": {{{changes}}}"), IndexUrl)!["SomeMod"];

            Assert.That(entry.Changes.Select(n => n.Version.ToString()),
                        Is.EqualTo(Enumerable.Range(1, 10).Select(i => $"1.{i}")));
        }

        [Test]
        public void Refresh_IndexWithChanges_SavedAndServedOffline()
        {
            using (var dir = new TemporaryDirectory())
            {
                var server  = new FakeServer();
                var changes = ChangesJson(Note("1.0", "new"));
                server.Put("index.json", IndexJson($"\"SomeMod\": {{{changes}}}"));
                new ModMedia(IndexUrl, dir.Directory.FullName, server.Download).Refresh();

                server.Offline = true;
                var later = new ModMedia(IndexUrl, dir.Directory.FullName, server.Download);
                later.Refresh();

                Assert.That(later.For("SomeMod")?.Changes.Single().Text, Is.EqualTo("new"));
            }
        }

        [TestCase("https://other.example/CWAN-media/SomeMod/0123456789ab.jpg")]
        [TestCase("https://media.example/CWAN-media/SomeMod/0123456789ab.jpg?x=1")]
        [TestCase("https://media.example/CWAN-media/SomeMod/../0123456789ab.jpg")]
        [TestCase("https://media.example/SomeMod/0123456789ab.jpg")]
        public void CachePathOf_NotOneOfTheIndexImages_Null(string url)
        {
            using (var dir = new TemporaryDirectory())
            {
                var media = new ModMedia(IndexUrl, dir.Directory.FullName, (u, p) => { });
                Assert.That(media.CachePathOf(new Uri(url)), Is.Null);
            }
        }

        [Test]
        public void Refresh_NewIndex_SavedAndChangedRaisedOnce()
        {
            using (var dir = new TemporaryDirectory())
            {
                var server = new FakeServer();
                server.Put("index.json", GoodIndex);
                var media   = new ModMedia(IndexUrl, dir.Directory.FullName, server.Download);
                int changes = 0;
                media.IndexChanged += () => ++changes;

                Assert.That(media.Refresh(), Is.True);
                Assert.That(media.Refresh(), Is.False);

                Assert.That(changes, Is.EqualTo(1));
                Assert.That(media.For("SomeMod")?.Screenshots, Has.Count.EqualTo(2));
                Assert.That(media.For("OtherMod"), Is.Null);
                Assert.That(File.ReadAllText(Path.Combine(dir.Directory.FullName, "index.json")),
                            Is.EqualTo(GoodIndex));
            }
        }

        [Test]
        public void Refresh_Offline_KeepsTheSavedIndex()
        {
            using (var dir = new TemporaryDirectory())
            {
                var server = new FakeServer();
                server.Put("index.json", GoodIndex);
                new ModMedia(IndexUrl, dir.Directory.FullName, server.Download).Refresh();

                server.Offline = true;
                var later = new ModMedia(IndexUrl, dir.Directory.FullName, server.Download);

                Assert.DoesNotThrow(() => later.Refresh());
                Assert.That(later.Refresh(), Is.False);
                Assert.That(later.For("SomeMod")?.Icon, Is.Not.Null);
            }
        }

        [Test]
        public void Refresh_MalformedIndex_KeepsTheSavedOne()
        {
            using (var dir = new TemporaryDirectory())
            {
                var server = new FakeServer();
                server.Put("index.json", GoodIndex);
                var media = new ModMedia(IndexUrl, dir.Directory.FullName, server.Download);
                media.Refresh();

                server.Put("index.json", "<html>Not found</html>");

                Assert.That(media.Refresh(), Is.False);
                Assert.That(media.For("SomeMod"), Is.Not.Null);
                Assert.That(File.ReadAllText(Path.Combine(dir.Directory.FullName, "index.json")),
                            Is.EqualTo(GoodIndex));
            }
        }

        [Test]
        public void Fetch_Image_DownloadedOnceThenFromTheCache()
        {
            using (var dir = new TemporaryDirectory())
            {
                var server = new FakeServer();
                server.Put("index.json", GoodIndex);
                server.Put(Icon, Png);
                var media = new ModMedia(IndexUrl, dir.Directory.FullName, server.Download);
                media.Refresh();
                var url = media.For("SomeMod")!.Icon!;

                var first  = media.Fetch(url);
                var second = media.Fetch(url);

                Assert.That(first, Is.EqualTo(Path.Combine(dir.Directory.FullName, "SomeMod", "icon-0123456789ab.png")));
                Assert.That(second, Is.EqualTo(first));
                Assert.That(File.ReadAllBytes(first!), Is.EqualTo(Png));
                Assert.That(server.Requests[url], Is.EqualTo(1));
                Assert.That(Directory.GetFiles(Path.GetDirectoryName(first!)!, "*.part"), Is.Empty);
            }
        }

        [Test]
        public void Fetch_FailedDownload_NotRetriedThisSession()
        {
            using (var dir = new TemporaryDirectory())
            {
                var server = new FakeServer();
                server.Put("index.json", GoodIndex);
                var media = new ModMedia(IndexUrl, dir.Directory.FullName, server.Download);
                media.Refresh();
                var url = media.For("SomeMod")!.Screenshots[0];

                Assert.That(media.Fetch(url), Is.Null);
                server.Put(Shot1, Jpeg);
                Assert.That(media.Fetch(url), Is.Null);

                Assert.That(server.Requests[url], Is.EqualTo(1));
            }
        }

        [Test]
        public void Fetch_WrongTypeOrTooBig_Refused()
        {
            using (var dir = new TemporaryDirectory())
            {
                var server = new FakeServer();
                server.Put("index.json", GoodIndex);
                server.Put(Icon, Jpeg);  // a JPEG where a PNG belongs
                server.Put(Shot1, Jpeg.Concat(new byte[ModMedia.MaxImageBytes]).ToArray());
                server.Put(Shot2, Jpeg);
                var media = new ModMedia(IndexUrl, dir.Directory.FullName, server.Download);
                media.Refresh();
                var entry = media.For("SomeMod")!;

                Assert.That(media.Fetch(entry.Icon!), Is.Null);
                Assert.That(media.Fetch(entry.Screenshots[0]), Is.Null);
                Assert.That(media.Fetch(entry.Screenshots[1]), Is.Not.Null);
                Assert.That(Directory.GetFiles(Path.Combine(dir.Directory.FullName, "SomeMod")),
                            Has.Length.EqualTo(1));
            }
        }

        [Test]
        public void Refresh_ImagesNoLongerListed_Pruned()
        {
            using (var dir = new TemporaryDirectory())
            {
                var root   = dir.Directory.FullName;
                var server = new FakeServer();
                server.Put("index.json", GoodIndex);
                server.Put(Icon,  Png);
                server.Put(Shot1, Jpeg);
                server.Put(Shot2, Jpeg);
                var media = new ModMedia(IndexUrl, root, server.Download);
                media.Refresh();
                var entry = media.For("SomeMod")!;
                media.Fetch(entry.Icon!);
                media.Fetch(entry.Screenshots[0]);
                media.Fetch(entry.Screenshots[1]);
                // A gone mod, a leftover download, and files that aren't ours
                Directory.CreateDirectory(Path.Combine(root, "GoneMod"));
                File.WriteAllBytes(Path.Combine(root, "GoneMod", "0123456789ab.jpg"), Jpeg);
                File.WriteAllBytes(Path.Combine(root, "SomeMod", "fedcba987654.jpg.part"), Jpeg);
                File.WriteAllText(Path.Combine(root, "SomeMod", "notes.txt"), "mine");
                Directory.CreateDirectory(Path.Combine(root, "_other"));
                File.WriteAllBytes(Path.Combine(root, "_other", "0123456789ab.jpg"), Jpeg);

                server.Put("index.json", IndexJson($"\"SomeMod\": {{\"screenshots\": [\"{Shot2}\"]}}"));
                Assert.That(media.Refresh(), Is.True);

                Assert.That(Directory.GetFiles(Path.Combine(root, "SomeMod")).Select(Path.GetFileName),
                            Is.EquivalentTo(new[] { "abcdef012345.jpg", "notes.txt" }));
                Assert.That(Directory.Exists(Path.Combine(root, "GoneMod")), Is.False);
                Assert.That(File.Exists(Path.Combine(root, "_other", "0123456789ab.jpg")), Is.True);
                Assert.That(media.For("SomeMod")?.Icon, Is.Null);
            }
        }

        [Test]
        public void Refresh_AnotherCWANSavedTheSameIndex_StillShown()
        {
            using (var dir = new TemporaryDirectory())
            {
                var server = new FakeServer();
                server.Put("index.json", IndexJson($"\"OtherMod\": {{\"icon\": \"OtherMod/icon-0123456789ab.png\"}}"));
                var media = new ModMedia(IndexUrl, dir.Directory.FullName, server.Download);
                media.Refresh();
                int changes = 0;
                media.IndexChanged += () => ++changes;

                // A second CWAN refreshes first and saves the new index
                server.Put("index.json", GoodIndex);
                new ModMedia(IndexUrl, dir.Directory.FullName, server.Download).Refresh();

                Assert.That(media.Refresh(), Is.True);
                Assert.That(changes, Is.EqualTo(1));
                Assert.That(media.For("SomeMod"), Is.Not.Null);
                Assert.That(media.For("OtherMod"), Is.Null);
            }
        }

        [Test]
        public void Refresh_AfterAFailedImage_TriesItAgain()
        {
            using (var dir = new TemporaryDirectory())
            {
                var server = new FakeServer();
                server.Put("index.json", GoodIndex);
                var media = new ModMedia(IndexUrl, dir.Directory.FullName, server.Download);
                media.Refresh();
                var url = media.For("SomeMod")!.Screenshots[0];
                Assert.That(media.Fetch(url), Is.Null);
                int changes = 0;
                media.IndexChanged += () => ++changes;

                server.Put(Shot1, Jpeg);
                Assert.That(media.Refresh(), Is.False);

                Assert.That(changes, Is.EqualTo(1), "the GUI should drop the missing images");
                Assert.That(media.Fetch(url), Is.Not.Null);
                Assert.That(server.Requests[url], Is.EqualTo(2));
            }
        }

        [Test]
        public void Discard_UnreadableImage_DeletedAndNotFetchedAgainThisSession()
        {
            using (var dir = new TemporaryDirectory())
            {
                var server = new FakeServer();
                server.Put("index.json", GoodIndex);
                server.Put(Shot1, Jpeg);
                var media = new ModMedia(IndexUrl, dir.Directory.FullName, server.Download);
                media.Refresh();
                var url  = media.For("SomeMod")!.Screenshots[0];
                var path = media.Fetch(url)!;

                media.Discard(url);

                Assert.That(File.Exists(path), Is.False);
                Assert.That(media.Fetch(url), Is.Null);
                Assert.That(server.Requests[url], Is.EqualTo(1));
            }
        }

        [Test]
        public void ImageSize_PngAndJpegHeaders_Read()
        {
            using (var dir = new TemporaryDirectory())
            {
                var png  = Path.Combine(dir.Directory.FullName, "a.png");
                var jpeg = Path.Combine(dir.Directory.FullName, "a.jpg");
                var junk = Path.Combine(dir.Directory.FullName, "a.bin");
                File.WriteAllBytes(png,  PngOf(128, 96));
                File.WriteAllBytes(jpeg, JpegOf(1280, 720));
                File.WriteAllBytes(junk, new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 200 });

                Assert.That(ModMedia.ImageSize(png),  Is.EqualTo((128, 96)));
                Assert.That(ModMedia.ImageSize(jpeg), Is.EqualTo((1280, 720)));
                Assert.That(ModMedia.ImageSize(junk), Is.Null);
            }
        }

        [Test]
        public void Fetch_HugeDimensions_Refused()
        {
            using (var dir = new TemporaryDirectory())
            {
                var server = new FakeServer();
                server.Put("index.json", GoodIndex);
                server.Put(Icon,  PngOf(30000, 30000));
                server.Put(Shot1, JpegOf(ModMedia.MaxImageSide + 1, 720));
                var media = new ModMedia(IndexUrl, dir.Directory.FullName, server.Download);
                media.Refresh();
                var entry = media.For("SomeMod")!;

                Assert.That(media.Fetch(entry.Icon!), Is.Null);
                Assert.That(media.Fetch(entry.Screenshots[0]), Is.Null);
            }
        }

        [Test]
        public void Fetch_SameImageFromManyThreads_DownloadedOnce()
        {
            using (var dir = new TemporaryDirectory())
            {
                var server = new FakeServer();
                server.Put("index.json", GoodIndex);
                server.Put(Shot1, Jpeg);
                var media = new ModMedia(IndexUrl, dir.Directory.FullName, server.Download);
                media.Refresh();
                var url = media.For("SomeMod")!.Screenshots[0];
                server.Delay = 200;

                var paths = Enumerable.Range(0, 8)
                                      .Select(_ => Task.Run(() => media.Fetch(url)))
                                      .ToArray();
                Task.WaitAll(paths);

                Assert.That(paths.Select(t => t.Result), Has.All.Not.Null);
                Assert.That(server.Requests[url], Is.EqualTo(1));
            }
        }
    }
}
