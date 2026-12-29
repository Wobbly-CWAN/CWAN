#if NETFRAMEWORK || WINDOWS

using System;
using System.IO;
using System.Linq;

using NUnit.Framework;

using CKAN;
using CKAN.GUI;
using CKAN.Versioning;
using Tests.Data;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace Tests.GUI
{
    /// <summary>
    /// CWAN fork: the "What's new" text of the details page
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class WhatsNewTests
    {
        private static ModChangeNote Note(string version)
            => new ModChangeNote(new ModuleVersion(version), $"notes of {version}");

        private static string Text(string installed, string target, params string[] versions)
            => WhatsNew.Text(versions.Select(Note).ToArray(),
                             new ModuleVersion(installed), new ModuleVersion(target));

        // The update can need another mod's update first, so the version it goes to
        // isn't the newest that fits what's installed now
        [TestCase(null,  "What's new in version 2.0\nnotes of 2.0"),
         TestCase("3.0", "What's new\nVersion 3.0\nnotes of 3.0\n\nVersion 2.0\nnotes of 2.0")]
        public void For_UpdateNeedingOtherUpdates_UpToTheVersionUpdateNames(string? held, string expected)
        {
            var installed = CkanModule.FromJson(TestData.DogeCoinFlag_101());
            CkanModule Newer(string version)
                => CkanModule.FromJson(TestData.DogeCoinFlag_101()
                                               .Replace("\"1.01\"", $"\"{version}\""));
            using (var inst     = new DisposableKSP())
            using (var repo     = new TemporaryRepository(TestData.DogeCoinFlag_101()))
            using (var repoData = new TemporaryRepositoryData(new NullUser(), repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            using (var mediaDir = new TemporaryDirectory())
            {
                var media = new ModMedia(
                    new Uri("https://media.example/index.json"), mediaDir.Directory.FullName,
                    (url, path) => File.WriteAllText(path,
                        "{\"mods\": {\"" + installed.identifier + "\": {\"changes\": ["
                        + "{\"version\": \"3.0\", \"text\": \"notes of 3.0\"},"
                        + "{\"version\": \"2.0\", \"text\": \"notes of 2.0\"}]}}}"));
                media.Refresh();
                regMgr.registry.RegisterModule(installed, Array.Empty<string>(), inst.KSP, false);
                var mod = new GUIMod(regMgr.registry.InstalledModule(installed.identifier)!,
                                     repoData.Manager, regMgr.registry,
                                     inst.KSP.StabilityToleranceConfig, inst.KSP,
                                     cache, null, false, false);

                mod.SetUpdate(Newer("2.0"), held == null ? null : Newer(held),
                              Array.Empty<CkanModule>());

                Assert.AreEqual(expected, WhatsNew.For(mod, media));
            }
        }

        // The only update needs a held mod: there's no update target, but "Update to" still shows
        [Test]
        public void For_OnlyUpdateNeedsHeldMod_UpToThatVersion()
        {
            var installed = CkanModule.FromJson(TestData.DogeCoinFlag_101());
            CkanModule Newer(string version)
                => CkanModule.FromJson(TestData.DogeCoinFlag_101()
                                               .Replace("\"1.01\"", $"\"{version}\""));
            using (var inst     = new DisposableKSP())
            using (var repo     = new TemporaryRepository(TestData.DogeCoinFlag_101()))
            using (var repoData = new TemporaryRepositoryData(new NullUser(), repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            using (var mediaDir = new TemporaryDirectory())
            {
                var media = new ModMedia(
                    new Uri("https://media.example/index.json"), mediaDir.Directory.FullName,
                    (url, path) => File.WriteAllText(path,
                        "{\"mods\": {\"" + installed.identifier + "\": {\"changes\": ["
                        + "{\"version\": \"3.0\", \"text\": \"notes of 3.0\"},"
                        + "{\"version\": \"2.0\", \"text\": \"notes of 2.0\"}]}}}"));
                media.Refresh();
                regMgr.registry.RegisterModule(installed, Array.Empty<string>(), inst.KSP, false);
                var mod = new GUIMod(regMgr.registry.InstalledModule(installed.identifier)!,
                                     repoData.Manager, regMgr.registry,
                                     inst.KSP.StabilityToleranceConfig, inst.KSP,
                                     cache, null, false, false);

                mod.SetUpdate(null, Newer("3.0"), Array.Empty<CkanModule>());

                Assert.IsFalse(mod.HasUpdate);
                Assert.AreEqual("What's new\nVersion 3.0\nnotes of 3.0\n\nVersion 2.0\nnotes of 2.0",
                                WhatsNew.For(mod, media));
            }
        }

        private static string Limited(int maxLines, out bool cut, params ModChangeNote[] notes)
            => WhatsNew.Text(notes, new ModuleVersion("1.0"), new ModuleVersion("9.0"),
                             maxLines, out cut);

        private static ModChangeNote LongNote(string version, params string[] lines)
            => new ModChangeNote(new ModuleVersion(version), string.Join("\n", lines));

        [Test]
        public void Text_ThreeShortLines_NotCut()
        {
            var text = Limited(WhatsNew.ShortLines, out var cut, LongNote("2.0", "a", "b", "c"));

            Assert.IsFalse(cut);
            Assert.AreEqual("What's new in version 2.0\na\nb\nc", text);
        }

        [Test]
        public void Text_TwoNotesTooLong_CutWithoutDanglingHeading()
        {
            var one  = new string('x', 200);
            var two  = new string('y', 135);
            var text = Limited(WhatsNew.ShortLines, out var cut,
                               LongNote("3.0", one, two), LongNote("2.0", "older"));

            Assert.IsTrue(cut);
            Assert.AreEqual($"What's new\nVersion 3.0\n{one}\n{two}", text);
        }

        [Test]
        public void Text_NextNotesFirstLineDoesNotFit_NoDanglingHeading()
        {
            var text = Limited(6, out var cut,
                               LongNote("3.0", "a"), LongNote("2.0", new string('y', 135)));

            Assert.IsTrue(cut);
            Assert.AreEqual("What's new\nVersion 3.0\na", text);
        }

        [Test]
        public void Text_FirstLineTooLong_ShownWhole()
        {
            var first = new string('x', 900);
            var text  = Limited(WhatsNew.ShortLines, out var cut, LongNote("2.0", first, "more"));

            Assert.IsTrue(cut);
            Assert.AreEqual($"What's new in version 2.0\n{first}", text);
        }

        [Test]
        public void Text_OnlyOneHugeLine_NothingLeftOut()
        {
            var first = new string('x', 900);
            var text  = Limited(WhatsNew.ShortLines, out var cut, LongNote("2.0", first));

            Assert.IsFalse(cut);
            Assert.AreEqual($"What's new in version 2.0\n{first}", text);
        }

        [Test]
        public void Text_NoLimit_SameAsThreeArguments()
        {
            var notes = new[] { LongNote("3.0", "a", "b", "c", "d", "e", "f", "g"), Note("2.0") };
            var text  = Limited(0, out var cut, notes);

            Assert.IsFalse(cut);
            Assert.AreEqual(WhatsNew.Text(notes, new ModuleVersion("1.0"), new ModuleVersion("9.0")),
                            text);
        }

        [Test]
        public void Text_NullNotesOrVersions_Empty()
        {
            var v     = new ModuleVersion("1.0");
            var notes = new[] { Note("2.0") };

            Assert.AreEqual("", WhatsNew.Text(null,  v,    v));
            Assert.AreEqual("", WhatsNew.Text(notes, null, v));
            Assert.AreEqual("", WhatsNew.Text(notes, v,    null));
        }

        [Test]
        public void Text_NothingInRange_Empty()
        {
            Assert.AreEqual("", Text("1.0", "2.0", "0.9", "3.0"));
        }

        [Test]
        public void Text_OneInRange_HeadingNamesTheVersion()
        {
            Assert.AreEqual("What's new in version 0.3.1\nnotes of 0.3.1",
                            Text("0.3.0", "0.3.1", "0.3.1"));
        }

        [Test]
        public void Text_TwoInRange_NewestFirstUnderVersionLines()
        {
            Assert.AreEqual("What's new\nVersion 0.3.1\nnotes of 0.3.1\n\nVersion 0.3.0\nnotes of 0.3.0",
                            Text("0.2.0", "0.3.1", "0.3.0", "0.3.1"));
        }

        [Test]
        public void Text_NoteForInstalledVersion_LeftOut()
        {
            Assert.AreEqual("What's new in version 2.0\nnotes of 2.0",
                            Text("1.0", "2.0", "2.0", "1.0"));
        }

        [Test]
        public void Text_NoteAboveTarget_LeftOut()
        {
            Assert.AreEqual("What's new in version 2.0\nnotes of 2.0",
                            Text("1.0", "2.0", "3.0", "2.0"));
        }

        [Test]
        public void Text_0_4_10_IsNewerThan_0_4_9()
        {
            Assert.AreEqual("What's new in version 0.4.10\nnotes of 0.4.10",
                            Text("0.4.9", "0.4.10", "0.4.10"));
        }

        [Test]
        public void Text_SixInRange_NewestFive()
        {
            var text = Text("1.0", "2.0", "1.1", "1.2", "1.3", "1.4", "1.5", "1.6");

            Assert.That(text, Does.Contain("Version 1.6").And.Contain("Version 1.2"));
            Assert.That(text, Does.Not.Contain("Version 1.1"));
        }
    }
}

#endif
