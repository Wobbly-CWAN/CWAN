using System;
using System.Collections.Generic;
using System.IO;

using NUnit.Framework;

using CKAN;
using CKAN.ConsoleUI;

using Tests.Data;

namespace Tests.ConsoleUI
{
    /// <summary>CWAN fork: what the console asks about a locked game</summary>
    [TestFixture]
    public class LockAnswerTests
    {
        [Test]
        public void Live_TryAgain_FileStays()
            => WithLock(path =>
            {
                var buttons = new List<string>();

                Assert.IsTrue(Ask(new RegistryInUseKraken(path), buttons, true));

                CollectionAssert.AreEqual(new string[] { "Try again" }, buttons);
                FileAssert.Exists(path);
            });

        [TestCase(true),
         TestCase(false)]
        public void Unknown_DeletesOnlyOnYes(bool yes)
            => WithLock(path =>
            {
                var buttons = new List<string>();
                var k = new RegistryInUseKraken(path, state: LockState.Unknown, why: LockWhy.OldLock,
                                                holder: LockRecord.Parse("4321"));

                Assert.AreEqual(yes, Ask(k, buttons, yes));

                CollectionAssert.AreEqual(new string[] { "Open anyway" }, buttons);
                Assert.AreEqual(!yes, File.Exists(path));
            });

        [Test]
        public void NoWrite_NeverDeletes()
            => WithLock(path =>
            {
                var buttons = new List<string>();
                var k = new RegistryInUseKraken(path, state: LockState.Unknown, why: LockWhy.NoWrite);

                Assert.IsTrue(Ask(k, buttons, true));

                CollectionAssert.AreEqual(new string[] { "Try again" }, buttons);
                FileAssert.Exists(path);
            });

        [Test]
        public void Unknown_CantRemove_SaysSoAndGoesBack()
            => WithLock(path =>
            {
                // A folder of that name can't be removed as a file
                File.Delete(path);
                Directory.CreateDirectory(path);
                var k = new RegistryInUseKraken(path, state: LockState.Unknown, why: LockWhy.OldLock,
                                                holder: LockRecord.Parse("4321"));
                var said = new List<string>();

                Assert.IsFalse(GameInstanceListScreen.LockAnswer(k, (text, button) => true, said.Add));

                Assert.AreEqual(1, said.Count);
                StringAssert.StartsWith("The lock can't be removed:", said[0]);
                DirectoryAssert.Exists(path);
            });

        private static bool Ask(RegistryInUseKraken k, List<string> buttons, bool answer)
            => GameInstanceListScreen.LockAnswer(k,
                                                 (text, button) =>
                                                 {
                                                     buttons.Add(button);
                                                     return answer;
                                                 },
                                                 text => Assert.Fail(text));

        private static void WithLock(Action<string> test)
        {
            using (var dir = new TemporaryDirectory(Path.Combine(Path.GetTempPath(),
                                                                 Path.GetRandomFileName())))
            {
                var path = Path.Combine(dir, "registry.locked");
                File.WriteAllText(path, "4321");
                test(path);
            }
        }
    }
}
