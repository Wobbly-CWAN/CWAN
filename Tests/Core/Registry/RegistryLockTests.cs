using System;
using System.Diagnostics;
using System.IO;

using NUnit.Framework;

using CKAN;

using Tests.Data;

namespace Tests.Core.Registry
{
    [TestFixture]
    public class RegistryLockTests
    {
        private sealed class FakeProbe : ILockProbe
        {
            public string  Os      { get; set; } = "linux";
            public string  Host    { get; set; } = "here";
            public string  BootId  { get; set; } = "boot1";
            public string? Started { get; set; }
            public bool    Running { get; set; }
            public int     Pauses  { get; private set; }
            public Action? OnPause { get; set; }

            public string? StartOf(int pid) => Started;
            public bool    Alive(int pid)   => Running;
            public void    Pause()          { ++Pauses; OnPause?.Invoke(); }
        }

        private static string Record(string os = "linux", string host = "here",
                                     string boot = "boot1", string start = "100")
            => $"4321\ncwan-lock 2\nos={os}\nhost={host}\nboot={boot}\nstart={start}\n";

        [TestCase(""),
         TestCase("  "),
         TestCase("abc"),
         TestCase("12 34"),
         TestCase("4321\ncwan-lock 3\n")]
        public void Parse_NotALock_Null(string text)
            => Assert.IsNull(LockRecord.Parse(text));

        [TestCase("4321"),
         TestCase("4321\n")]
        public void Parse_NumberOnly_Version1(string text)
        {
            var rec = LockRecord.Parse(text)!;

            Assert.AreEqual((4321, 1, "", "", "", ""),
                            (rec.Pid, rec.Version, rec.Os, rec.Host, rec.Boot, rec.Start));
        }

        [Test]
        public void Parse_Version2_EveryField()
        {
            var rec = LockRecord.Parse(Record())!;

            Assert.AreEqual((4321, 2, "linux", "here", "boot1", "100"),
                            (rec.Pid, rec.Version, rec.Os, rec.Host, rec.Boot, rec.Start));
        }

        [Test]
        public void Parse_UnknownAndMissingKeys()
        {
            var rec = LockRecord.Parse("7\ncwan-lock 2\nos=windows\ncolour=red\nhost=PC\nboot=\n")!;

            Assert.AreEqual(("windows", "PC", "", ""), (rec.Os, rec.Host, rec.Boot, rec.Start));
        }

        // One case for each row of the table: record, this system, verdict
        // 1: nothing readable
        [TestCase(null, "linux", "here", "boot1", null, true,  "Stale",   "None"),
        // 2, 3: the id only
         TestCase("4321", "linux", "here", "boot1", null, false, "Stale",   "None"),
         TestCase("4321", "linux", "here", "boot1", null, true,  "Unknown", "OldLock"),
        // 4: Windows, also from another computer
         TestCase("windows/here//", "windows", "here", "", null, true, "Stale", "None"),
         TestCase("windows/there//", "windows", "here", "", null, true, "Stale", "None"),
        // 5: before the last restart
         TestCase("linux/here/boot0/100", "linux", "HERE", "boot1", "100", true, "Stale", "None"),
        // 6: gone, or the id is another program's
         TestCase("linux/here/boot1/100", "linux", "here", "boot1", null,  true, "Stale", "None"),
         TestCase("linux/here/boot1/100", "linux", "here", "boot1", "200", true, "Stale", "None"),
        // 7: running
         TestCase("linux/here/boot1/100", "linux", "here", "boot1", "100", true, "Live", "InUse"),
        // 8, 9: nothing to compare
         TestCase("linux/here/boot1/", "linux", "here", "boot1", "100", false, "Stale",   "None"),
         TestCase("linux/here//100",   "linux", "here", "boot1", "100", true,  "Unknown", "OldLock"),
         TestCase("linux/here/boot0/100", "linux", "here", "", "100",   false, "Stale",   "None"),
         TestCase("other/here//",      "other", "here", "",      null,  true,  "Unknown", "OldLock"),
        // 10, 11
         TestCase("linux/there/boot1/100", "linux", "here", "boot1", "100", true, "Unknown", "OtherComputer"),
         TestCase("windows/here//",        "linux", "here", "boot1", "100", true, "Unknown", "OtherSystem")]
        public void Judge_Table(string? record, string os, string host, string boot,
                                string? started, bool running, string state, string why)
        {
            var parts = record?.Split('/');
            var rec = record == null    ? null
                    : parts!.Length < 4 ? LockRecord.Parse(record)
                    : LockRecord.Parse(Record(parts[0], parts[1], parts[2], parts[3]));
            var probe = new FakeProbe() { Os = os, Host = host, BootId = boot,
                                          Started = started, Running = running };

            var verdict = RegistryLock.Judge(rec, probe);

            Assert.AreEqual((state, why), (verdict.State.ToString(), verdict.Why.ToString()));
        }

        [Test]
        public void Acquire_NoFile_WritesOwnRecordAndRemovesIt()
        {
            var probe = new SystemLockProbe();
            using (var dir = new TemporaryDirectory(Path.Combine(Path.GetTempPath(),
                                                                 Path.GetRandomFileName())))
            {
                var path = Path.Combine(dir, "registry.locked");
                using (RegistryLock.Acquire(path))
                {
                    var copy = Path.Combine(dir, "copy");
                    if (Platform.IsWindows)
                    {
                        // No other process can open it, which is what takes over rely on
                        Assert.Throws<IOException>(() => File.ReadAllText(path));
                        // The command works on a file nobody holds
                        var free = Path.Combine(dir, "free");
                        File.WriteAllText(free, "1");
                        Assert.AreEqual(0, Run("cmd.exe", $"/c copy \"{free}\" \"{copy}\""));
                        Assert.AreNotEqual(0, Run("cmd.exe", $"/c copy \"{path}\" \"{copy}\""));
                    }
                    else
                    {
                        // On Mono and Linux only the file system's own tools can
                        Assert.AreEqual(0, Run("cp", $"\"{path}\" \"{copy}\""));
                        var rec = LockRecord.Parse(File.ReadAllText(copy))!;
                        using (var self = Process.GetCurrentProcess())
                        {
                            Assert.AreEqual((self.Id, 2, "linux", probe.Host, probe.BootId,
                                             probe.StartOf(self.Id)),
                                            (rec.Pid, rec.Version, rec.Os, rec.Host, rec.Boot,
                                             rec.Start));
                        }
                        Assert.IsNotEmpty(rec.Boot);
                        Assert.IsNotEmpty(rec.Start);
                    }
                }
                FileAssert.DoesNotExist(path);
            }
        }

        [TestCase(""),
         TestCase("garbage"),
         TestCase("999999999")]
        public void Acquire_LeftOver_TakenOver(string content)
        {
            WithFolder((path, probe) =>
            {
                File.WriteAllText(path, content);

                using (RegistryLock.Acquire(path))
                {
                    FileAssert.Exists(path);
                }

                Assert.AreEqual(content == "999999999" ? 0 : 1, probe.Pauses);
                FileAssert.DoesNotExist(path);
            });
        }

        [Test]
        public void Acquire_OldLockWithRunningId_Unknown()
        {
            WithFolder((path, probe) =>
            {
                probe.Running = true;
                File.WriteAllText(path, Process.GetCurrentProcess().Id.ToString());

                var k = Assert.Throws<RegistryInUseKraken>(() => RegistryLock.Acquire(path))!;

                Assert.AreEqual((LockState.Unknown, LockWhy.OldLock), (k.State, k.Why));
                FileAssert.Exists(path);
            });
        }

        [Test]
        public void Acquire_BeforeRestart_TakenOver()
        {
            WithFolder((path, probe) =>
            {
                File.WriteAllText(path, Record(boot: "boot0"));

                using (RegistryLock.Acquire(path))
                {
                    FileAssert.Exists(path);
                }
            });
        }

        [Test]
        public void Acquire_SameProcessStillRunning_Live()
        {
            WithFolder((path, probe) =>
            {
                probe.Started = "100";
                File.WriteAllText(path, Record());

                var k = Assert.Throws<RegistryInUseKraken>(() => RegistryLock.Acquire(path))!;

                Assert.AreEqual((LockState.Live, LockWhy.InUse, 4321), (k.State, k.Why, k.Holder!.Pid));
                FileAssert.Exists(path);
            });
        }

        [Test]
        public void Acquire_HeldOpen_Live()
        {
            WithFolder((path, probe) =>
            {
                using (new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var k = Assert.Throws<RegistryInUseKraken>(() => RegistryLock.Acquire(path))!;

                    Assert.AreEqual(LockState.Live, k.State);
                    FileAssert.Exists(path);
                }
            });
        }

        [Test]
        public void Acquire_Twice_Live()
        {
            WithFolder((path, probe) =>
            {
                using (RegistryLock.Acquire(path))
                {
                    var k = Assert.Throws<RegistryInUseKraken>(() => RegistryLock.Acquire(path))!;

                    Assert.AreEqual(LockState.Live, k.State);
                    FileAssert.Exists(path);
                }
            });
        }

        [Test]
        public void Acquire_NoFolder_NoWrite()
        {
            WithFolder((path, probe) =>
            {
                var missing = Path.Combine(Path.GetDirectoryName(path)!, "missing", "registry.locked");

                var k = Assert.Throws<RegistryInUseKraken>(() => RegistryLock.Acquire(missing))!;

                Assert.AreEqual((LockState.Unknown, LockWhy.NoWrite), (k.State, k.Why));
                // The one retry
                Assert.AreEqual(1, probe.Pauses);
            });
        }

        [Test]
        public void Acquire_RecordArrivesDuringPause_Live()
        {
            WithFolder((path, probe) =>
            {
                File.WriteAllText(path, "");
                probe.Started = "100";
                probe.OnPause = () => File.WriteAllText(path, Record());

                var k = Assert.Throws<RegistryInUseKraken>(() => RegistryLock.Acquire(path))!;

                Assert.AreEqual((LockState.Live, LockWhy.InUse), (k.State, k.Why));
                Assert.AreEqual(Record(), File.ReadAllText(path));
                Assert.AreEqual(1, probe.Pauses);
            });
        }

        [Test]
        public void Acquire_OwnRecordLeftBehind_RealProbe()
        {
            if (Platform.IsWindows)
            {
                Assert.Ignore("Linux only: the boot id and start tick");
            }
            using (var dir = new TemporaryDirectory(Path.Combine(Path.GetTempPath(),
                                                                 Path.GetRandomFileName())))
            {
                var path = Path.Combine(dir, "registry.locked");
                var copy = Path.Combine(dir, "copy");
                string text;
                using (RegistryLock.Acquire(path))
                {
                    Assert.AreEqual(0, Run("cp", $"\"{path}\" \"{copy}\""));
                    text = File.ReadAllText(copy);
                }

                File.WriteAllText(path, text);
                var k = Assert.Throws<RegistryInUseKraken>(() => RegistryLock.Acquire(path))!;
                Assert.AreEqual((LockState.Live, LockWhy.InUse), (k.State, k.Why));
                using (var self = Process.GetCurrentProcess())
                {
                    Assert.AreEqual(self.Id, k.Holder?.Pid);
                }
                FileAssert.Exists(path);

                // Another start tick: the number is another program's by now
                File.WriteAllText(path, text.Replace("start=", "start=9"));
                using (var stream = RegistryLock.Acquire(path))
                {
                    Assert.IsNotNull(stream);
                }

                // Another boot: written before the last restart
                File.WriteAllText(path, text.Replace("boot=", "boot=x"));
                using (var stream = RegistryLock.Acquire(path))
                {
                    Assert.IsNotNull(stream);
                }
            }
        }

        private static int Run(string program, string arguments)
        {
            using (var process = Process.Start(new ProcessStartInfo(program, arguments)
                                               {
                                                   UseShellExecute = false,
                                                   CreateNoWindow  = true,
                                               })!)
            {
                process.WaitForExit();
                return process.ExitCode;
            }
        }

        private static void WithFolder(Action<string, FakeProbe> test)
        {
            var real  = RegistryLock.Probe;
            var probe = new FakeProbe();
            using (var dir = new TemporaryDirectory(Path.Combine(Path.GetTempPath(),
                                                                 Path.GetRandomFileName())))
            {
                try
                {
                    RegistryLock.Probe = probe;
                    test(Path.Combine(dir, "registry.locked"), probe);
                }
                finally
                {
                    RegistryLock.Probe = real;
                }
            }
        }
    }
}
