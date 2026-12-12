using System;
using System.IO;
using System.Linq;

using NUnit.Framework;

using CKAN.IO;
using Tests.Data;

namespace Tests.Core.IO
{
    /// <summary>
    /// CWAN fork (D32): the Steam login DepotDownloader saves after a QR login is deleted,
    /// and logins it saved before are kept. The layout is DepotDownloader 3.4.0's real one.
    /// </summary>
    [TestFixture]
    public class DepotDownloaderLoginsTests
    {
        private static string Store(string root, string url)
            => Path.Combine(root, "zc3j5wp5.uo0", "ojtfdg53.snx", url, "AssemFiles");

        private static string WriteLogin(string root, string url, string contents = "token")
        {
            var dir = Store(root, url);
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, DepotDownloaderLogins.FileName);
            File.WriteAllText(path, contents);
            return path;
        }

        [Test]
        public void Clean_LoginSavedDuringRun_Deleted()
        {
            using (var root = new TemporaryDirectory())
            using (var tool = new TemporaryDirectory())
            {
                var pending = DepotDownloaderLogins.PendingFile(tool.Directory.FullName);
                DepotDownloaderLogins.Snapshot(root.Directory.FullName, pending);
                var saved = WriteLogin(root.Directory.FullName, "Url.ttff5n11thng2llgv1tgmzua5zsosrts");

                var removed = DepotDownloaderLogins.Clean(root.Directory.FullName, pending);

                CollectionAssert.AreEqual(new string[] { saved }, removed);
                FileAssert.DoesNotExist(saved);
                FileAssert.DoesNotExist(pending);
            }
        }

        [Test]
        public void Clean_LoginFromBeforeTheRun_Kept()
        {
            using (var root = new TemporaryDirectory())
            using (var tool = new TemporaryDirectory())
            {
                var theirs  = WriteLogin(root.Directory.FullName, "Url.theirowndepotdownloader");
                var pending = DepotDownloaderLogins.PendingFile(tool.Directory.FullName);
                DepotDownloaderLogins.Snapshot(root.Directory.FullName, pending);
                var ours = WriteLogin(root.Directory.FullName, "Url.cwanstool");

                DepotDownloaderLogins.Clean(root.Directory.FullName, pending);

                FileAssert.Exists(theirs);
                FileAssert.DoesNotExist(ours);
            }
        }

        [Test]
        public void Clean_LoginRewrittenDuringRun_Deleted()
        {
            using (var root = new TemporaryDirectory())
            using (var tool = new TemporaryDirectory())
            {
                // CWAN's own store from a run that crashed before this fix, logged in again now
                var path    = WriteLogin(root.Directory.FullName, "Url.cwanstool", "old");
                var pending = DepotDownloaderLogins.PendingFile(tool.Directory.FullName);
                DepotDownloaderLogins.Snapshot(root.Directory.FullName, pending);
                File.WriteAllText(path, "a newer, longer token");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));

                DepotDownloaderLogins.Clean(root.Directory.FullName, pending);

                FileAssert.DoesNotExist(path);
            }
        }

        [Test]
        public void Clean_OtherFiles_Kept()
        {
            using (var root = new TemporaryDirectory())
            using (var tool = new TemporaryDirectory())
            {
                var pending = DepotDownloaderLogins.PendingFile(tool.Directory.FullName);
                DepotDownloaderLogins.Snapshot(root.Directory.FullName, pending);
                var store = Store(root.Directory.FullName, "Url.someotherapp");
                Directory.CreateDirectory(store);
                var other = Path.Combine(store, "settings.config");
                File.WriteAllText(other, "");
                // Same name, but not in an isolated storage file folder
                var notStore = Path.Combine(root.Directory.FullName, DepotDownloaderLogins.FileName);
                File.WriteAllText(notStore, "");

                var removed = DepotDownloaderLogins.Clean(root.Directory.FullName, pending);

                CollectionAssert.IsEmpty(removed);
                FileAssert.Exists(other);
                FileAssert.Exists(notStore);
            }
        }

        [Test]
        public void Clean_NoRecord_DeletesNothing()
        {
            using (var root = new TemporaryDirectory())
            using (var tool = new TemporaryDirectory())
            {
                var path = WriteLogin(root.Directory.FullName, "Url.theirowndepotdownloader");

                var removed = DepotDownloaderLogins.Clean(root.Directory.FullName,
                                                          DepotDownloaderLogins.PendingFile(tool.Directory.FullName));

                CollectionAssert.IsEmpty(removed);
                FileAssert.Exists(path);
            }
        }

        [Test]
        public void Clean_UnreadableRecord_DeletesEveryLogin()
        {
            using (var root = new TemporaryDirectory())
            using (var tool = new TemporaryDirectory())
            {
                var path    = WriteLogin(root.Directory.FullName, "Url.cwanstool");
                var pending = DepotDownloaderLogins.PendingFile(tool.Directory.FullName);
                File.WriteAllText(pending, "{ not json");

                DepotDownloaderLogins.Clean(root.Directory.FullName, pending);

                FileAssert.DoesNotExist(path);
                FileAssert.DoesNotExist(pending);
            }
        }

        [Test]
        public void Clean_NoIsolatedStorage_NothingToDo()
        {
            using (var tool = new TemporaryDirectory())
            {
                var root    = Path.Combine(tool.Directory.FullName, "missing");
                var pending = DepotDownloaderLogins.PendingFile(tool.Directory.FullName);
                DepotDownloaderLogins.Snapshot(root, pending);

                var removed = DepotDownloaderLogins.Clean(root, pending);

                CollectionAssert.IsEmpty(removed);
                FileAssert.DoesNotExist(pending);
            }
        }

        [Test]
        public void Find_RealLayout_FindsEachStore()
        {
            using (var root = new TemporaryDirectory())
            {
                var a = WriteLogin(root.Directory.FullName, "Url.a");
                var b = WriteLogin(root.Directory.FullName, "Url.b");

                CollectionAssert.AreEquivalent(new string[] { a, b },
                                               DepotDownloaderLogins.Find(root.Directory.FullName).ToArray());
            }
        }
    }
}
