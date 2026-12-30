#if NETFRAMEWORK || WINDOWS

using System.Collections.Generic;
using System.IO;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN;
using CKAN.GUI;

using Tests.Data;

namespace Tests.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class LockQuestionTests
    {
        [TestCase(true),
         TestCase(false)]
        public void Live_TryAgain_FileStays(bool yes)
            => WithLock((path, asked) =>
            {
                Assert.AreEqual(yes, Ask(new RegistryInUseKraken(path), yes, asked));

                StringAssert.StartsWith("CWAN is already open with this game.", asked[0]);
                Assert.AreEqual("Try again|Go back|False", asked[1]);
                FileAssert.Exists(path);
            });

        [TestCase(true),
         TestCase(false)]
        public void UnknownOldLock_DeletesOnlyOnYes(bool yes)
            => WithLock((path, asked) =>
            {
                var k = new RegistryInUseKraken(path, state: LockState.Unknown, why: LockWhy.OldLock,
                                                holder: LockRecord.Parse("4321"));

                Assert.AreEqual(yes, Ask(k, yes, asked));

                StringAssert.Contains("a program is running under its number (4321)", asked[0]);
                // "No" is the default
                Assert.AreEqual("Open anyway|Go back|True", asked[1]);
                Assert.AreEqual(!yes, File.Exists(path));
            });

        [TestCase(LockWhy.OtherComputer, "linux",   "It was last opened on the computer \"Attic\"."),
         TestCase(LockWhy.OtherSystem,   "windows", "the Windows version of CWAN"),
         TestCase(LockWhy.OtherSystem,   "linux",   "the Linux version of CWAN"),
         TestCase(LockWhy.NoAccess,      "linux",   "CWAN isn't allowed to read the lock file:")]
        public void Unknown_SaysWhy(LockWhy why, string os, string expected)
            => WithLock((path, asked) =>
            {
                var holder = LockRecord.Parse($"1\ncwan-lock 2\nos={os}\nhost=Attic\n");

                Ask(new RegistryInUseKraken(path, state: LockState.Unknown, why: why, holder: holder),
                    false, asked);

                StringAssert.Contains(expected, asked[0]);
                FileAssert.Exists(path);
            });

        [TestCase(true),
         TestCase(false)]
        public void NoWrite_NeverDeletes(bool yes)
            => WithLock((path, asked) =>
            {
                var k = new RegistryInUseKraken(path, state: LockState.Unknown, why: LockWhy.NoWrite);

                Assert.AreEqual(yes, Ask(k, yes, asked));

                StringAssert.StartsWith("CWAN can't write in this folder:", asked[0]);
                Assert.AreEqual("Try again|Go back|False", asked[1]);
                FileAssert.Exists(path);
            });

        [Test]
        public void Unknown_CantRemove_SaysSoAndGoesBack()
            => WithLock((path, asked) =>
            {
                // A folder of that name can't be removed as a file
                File.Delete(path);
                Directory.CreateDirectory(path);
                var k    = new RegistryInUseKraken(path, state: LockState.Unknown, why: LockWhy.OldLock,
                                                   holder: LockRecord.Parse("4321"));
                var said = new List<string>();

                var again = Main.LockQuestion(k, (text, yes, no, defaultNo) => true, said.Add);

                Assert.IsFalse(again);
                Assert.AreEqual(1, said.Count);
                StringAssert.StartsWith("The lock can't be removed:", said[0]);
                DirectoryAssert.Exists(path);
            });

        private static bool Ask(RegistryInUseKraken k, bool answer, List<string> asked)
            => Main.LockQuestion(k,
                                 (text, yes, no, defaultNo) =>
                                 {
                                     asked.Add(text);
                                     asked.Add($"{yes}|{no}|{defaultNo}");
                                     return answer;
                                 },
                                 text => Assert.Fail(text));

        private static void WithLock(System.Action<string, List<string>> test)
        {
            using (var dir = new TemporaryDirectory(Path.Combine(Path.GetTempPath(),
                                                                 Path.GetRandomFileName())))
            {
                var path = Path.Combine(dir, "registry.locked");
                File.WriteAllText(path, "4321");
                test(path, new List<string>());
            }
        }
    }
}

#endif
