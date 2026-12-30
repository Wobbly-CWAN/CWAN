using System.IO;

using NUnit.Framework;

using CKAN;

namespace Tests.Core.Registry
{
    /// <summary>CWAN fork: what the command line and the console say about a lock</summary>
    [TestFixture]
    public class LockTextsTests
    {
        private static readonly string path = Path.Combine(Path.GetTempPath(), "CWAN", "registry.locked");

        [TestCase(LockState.Live,    LockWhy.InUse,         "linux",
                  "CWAN is already open with this game."),
         TestCase(LockState.Unknown, LockWhy.NoWrite,       "linux",
                  "CWAN can't write in this folder:"),
         TestCase(LockState.Unknown, LockWhy.OldLock,       "linux",
                  "a program is running under its number (4321)"),
         TestCase(LockState.Unknown, LockWhy.OtherComputer, "linux",
                  "It was last opened on the computer \"Attic\"."),
         TestCase(LockState.Unknown, LockWhy.OtherSystem,   "windows", "the Windows version of CWAN"),
         TestCase(LockState.Unknown, LockWhy.OtherSystem,   "linux",   "the Linux version of CWAN"),
         TestCase(LockState.Unknown, LockWhy.NoAccess,      "linux",
                  "CWAN isn't allowed to read the lock file:")]
        public void Text_SaysWhy(LockState state, LockWhy why, string os, string expected)
        {
            var holder = LockRecord.Parse($"4321\ncwan-lock 2\nos={os}\nhost=Attic\n");

            var text = LockTexts.Text(new RegistryInUseKraken(path, state: state, why: why,
                                                              holder: holder));

            StringAssert.Contains(expected, text);
            StringAssert.DoesNotContain("{", text);
            StringAssert.DoesNotContain("delete", text);
        }
    }
}
