using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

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

        // noFlock: decided the old way, as on a disk without the system's own lock
        [Test]
        public void Acquire_LeftOver_TakenOver([Values("", "garbage", "999999999")] string content,
                                               [Values(false, true)] bool noFlock)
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
            }, noFlock);
        }

        [Test]
        public void Break_HeldByNow_Refused()
        {
            WithFolder((path, probe) =>
            {
                probe.Started = "100";
                using (RegistryLock.Acquire(path))
                {
                    Assert.Throws<IOException>(() => RegistryLock.Break(path));
                    FileAssert.Exists(path);
                }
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

        [TestCase(false),
         TestCase(true)]
        public void Acquire_BeforeRestart_TakenOver(bool noFlock)
        {
            WithFolder((path, probe) =>
            {
                File.WriteAllText(path, Record(boot: "boot0"));

                using (RegistryLock.Acquire(path))
                {
                    FileAssert.Exists(path);
                }
            }, noFlock);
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

        [TestCase(false),
         TestCase(true)]
        public void Acquire_Twice_Live(bool noFlock)
        {
            WithFolder((path, probe) =>
            {
                using (RegistryLock.Acquire(path))
                {
                    var k = Assert.Throws<RegistryInUseKraken>(() => RegistryLock.Acquire(path))!;

                    Assert.AreEqual(LockState.Live, k.State);
                    FileAssert.Exists(path);
                }
            }, noFlock);
        }

        [Test]
        public void Acquire_NoFolder_NoWrite()
        {
            WithFolder((path, probe) =>
            {
                var missing = Path.Combine(Path.GetDirectoryName(path)!, "missing", "registry.locked");

                var k = Assert.Throws<RegistryInUseKraken>(() => RegistryLock.Acquire(missing))!;

                Assert.AreEqual((LockState.Unknown, LockWhy.NoWrite), (k.State, k.Why));
                // A missing folder isn't waited for
                Assert.AreEqual(0, probe.Pauses);
            });
        }

        [TestCase(false),
         TestCase(true)]
        public void Acquire_RecordArrivesDuringPause_Live(bool noFlock)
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
            }, noFlock);
        }

        [Test]
        public void Acquire_ManyThreadsOnLeftover_OneHolder()
        {
            // The real probe: on Windows its pause must really wait
            using (var dir = new TemporaryDirectory(Path.Combine(Path.GetTempPath(),
                                                                 Path.GetRandomFileName())))
            {
                var path = Path.Combine(dir, "registry.locked");
                for (var round = 1; round <= 20; ++round)
                {
                    File.WriteAllText(path, "999999999");
                    var held    = new ConcurrentBag<FileStream>();
                    var refused = new ConcurrentBag<string>();
                    using (var barrier = new Barrier(8))
                    {
                        var threads = Enumerable.Range(0, 8)
                            .Select(i => new Thread(() =>
                            {
                                barrier.SignalAndWait();
                                try
                                {
                                    held.Add(RegistryLock.Acquire(path));
                                }
                                catch (RegistryInUseKraken k)
                                {
                                    refused.Add($"{k.State} {k.Why}");
                                }
                                catch (Exception exc)
                                {
                                    refused.Add(exc.ToString());
                                }
                            }))
                            .ToArray();
                        foreach (var thread in threads)
                        {
                            thread.Start();
                        }
                        foreach (var thread in threads)
                        {
                            thread.Join();
                        }
                    }
                    var holders = held.Count;
                    foreach (var stream in held)
                    {
                        stream.Dispose();
                    }

                    Assert.AreEqual(1, holders, $"round {round}: holders");
                    CollectionAssert.AreEqual(Enumerable.Repeat("Live InUse", 7), refused,
                                              $"round {round}");
                    FileAssert.DoesNotExist(path);
                }
            }
        }

        [Test]
        public void Acquire_LeftoverOpenElsewhere_TakenOver()
        {
            if (!Platform.IsWindows)
            {
                Assert.Ignore("Windows only: a deleted file that stays while someone has it open");
            }
            WithFolder((path, probe) =>
            {
                File.WriteAllText(path, "999999999");
                var other = new FileStream(path, FileMode.Open, FileAccess.Read,
                                           FileShare.ReadWrite | FileShare.Delete);
                // Another newcomer reading the leftover, which lets go while we wait
                probe.OnPause = () => other.Dispose();
                try
                {
                    using (RegistryLock.Acquire(path))
                    {
                        FileAssert.Exists(path);
                    }
                    Assert.LessOrEqual(probe.Pauses, 1);
                    FileAssert.DoesNotExist(path);
                }
                finally
                {
                    other.Dispose();
                }
            });
        }

        // What Windows does and Wine doesn't: a deleted file stays in its folder, and every
        // open of it is refused with "access denied", until the last one who has it open lets go
        [TestCase(FileMode.CreateNew),
         TestCase(FileMode.Open)]
        public void Acquire_BeingDeleted_WaitsThenHolds(FileMode refused)
        {
            WithPendingDeletes((path, probe) =>
            {
                File.WriteAllText(path, "999999999");
                var pending = true;
                RegistryLock.Opening = mode =>
                {
                    if (pending && mode == refused)
                    {
                        throw new UnauthorizedAccessException("being deleted");
                    }
                };
                probe.OnPause = () =>
                {
                    // One wait more than a file that isn't there gets
                    if (probe.Pauses == 3)
                    {
                        File.Delete(path);
                        pending = false;
                    }
                };

                using (RegistryLock.Acquire(path))
                {
                    FileAssert.Exists(path);
                }

                Assert.AreEqual(3, probe.Pauses);
                FileAssert.DoesNotExist(path);
            });
        }

        [TestCase(FileMode.CreateNew),
         TestCase(FileMode.Open)]
        public void Acquire_BeingDeletedThenSomeoneHolds_Live(FileMode refused)
        {
            WithPendingDeletes((path, probe) =>
            {
                File.WriteAllText(path, "999999999");
                var pending = true;
                FileStream? other = null;
                RegistryLock.Opening = mode =>
                {
                    if (pending && mode == refused)
                    {
                        throw new UnauthorizedAccessException("being deleted");
                    }
                };
                probe.OnPause = () =>
                {
                    if (pending)
                    {
                        // Gone, and a faster newcomer has made its own
                        File.Delete(path);
                        other = new FileStream(path, FileMode.CreateNew, FileAccess.Write,
                                               FileShare.None);
                        pending = false;
                    }
                };
                try
                {
                    var k = Assert.Throws<RegistryInUseKraken>(() => RegistryLock.Acquire(path))!;

                    Assert.AreEqual((LockState.Live, LockWhy.InUse), (k.State, k.Why));
                    Assert.AreEqual(1, probe.Pauses);
                    FileAssert.Exists(path);
                }
                finally
                {
                    other?.Dispose();
                }
            });
        }

        [TestCase(true),
         TestCase(false)]
        public void Acquire_NeverOpens_SaysCantReadAfterFiveWaits(bool onlyReads)
        {
            WithPendingDeletes((path, probe) =>
            {
                File.WriteAllText(path, "999999999");
                RegistryLock.Opening = mode =>
                {
                    if (!onlyReads || mode == FileMode.Open)
                    {
                        throw new UnauthorizedAccessException("not allowed");
                    }
                };

                var k = Assert.Throws<RegistryInUseKraken>(() => RegistryLock.Acquire(path))!;

                // Never "can't write in this folder": the file is there
                Assert.AreEqual((LockState.Unknown, LockWhy.NoAccess), (k.State, k.Why));
                Assert.AreEqual(5, probe.Pauses);
                FileAssert.Exists(path);
            });
        }

        [Test]
        public void Acquire_CantRead_NoWaitWhereDeletedFilesGoAtOnce()
        {
            WithPendingDeletes((path, probe) =>
            {
                File.WriteAllText(path, "999999999");
                RegistryLock.Opening = mode =>
                {
                    if (mode == FileMode.Open)
                    {
                        throw new UnauthorizedAccessException("not allowed");
                    }
                };

                var k = Assert.Throws<RegistryInUseKraken>(() => RegistryLock.Acquire(path))!;

                Assert.AreEqual((LockState.Unknown, LockWhy.NoAccess), (k.State, k.Why));
                Assert.AreEqual(0, probe.Pauses);
            }, pendingDeletes: false);
        }

        [Test]
        public void Acquire_LeftoverRemovedWhileLooking_StartsOver()
        {
            LinuxOnly();
            WithFolder((path, probe) =>
            {
                File.WriteAllText(path, "garbage");
                probe.OnPause = () => File.Delete(path);

                using (RegistryLock.Acquire(path))
                {
                    var copy = path + ".copy";
                    Assert.AreEqual(0, Run("cp", $"\"{path}\" \"{copy}\""));
                    using (var self = Process.GetCurrentProcess())
                    {
                        Assert.AreEqual(self.Id, LockRecord.Parse(File.ReadAllText(copy))!.Pid);
                    }
                }
                FileAssert.DoesNotExist(path);
            });
        }

        [Test]
        public void Acquire_LeftoverReplacedWhileLooking_Live()
        {
            LinuxOnly();
            WithFolder((path, probe) =>
            {
                File.WriteAllText(path, "");
                probe.Started = "100";
                probe.OnPause = () =>
                {
                    File.Delete(path);
                    File.WriteAllText(path, Record());
                };

                var k = Assert.Throws<RegistryInUseKraken>(() => RegistryLock.Acquire(path))!;

                Assert.AreEqual((LockState.Live, LockWhy.InUse), (k.State, k.Why));
                Assert.AreEqual(Record(), File.ReadAllText(path));
            });
        }

        [Test]
        public void Dispose_FileReplaced_NotDeleted()
        {
            LinuxOnly();
            WithFolder((path, probe) =>
            {
                using (RegistryLock.Acquire(path))
                {
                    File.Delete(path);
                    File.WriteAllText(path, "x");
                }

                Assert.AreEqual("x", File.ReadAllText(path));
            });
        }

        [Test]
        public void Acquire_LeftoverCantBeDeleted_NoWrite()
        {
            LinuxOnly();
            WithFolder((path, probe) =>
            {
                var folder = Path.Combine(Path.GetDirectoryName(path)!, "readonly");
                var held   = Path.Combine(folder, "registry.locked");
                Directory.CreateDirectory(folder);
                File.WriteAllText(held, "999999999");
                try
                {
                    Assert.AreEqual(0, Run("chmod", $"555 \"{folder}\""));
                    try
                    {
                        File.WriteAllText(Path.Combine(folder, "probe"), "");
                        Assert.Ignore("The folder can still be written (root?)");
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }

                    var k = Assert.Throws<RegistryInUseKraken>(() => RegistryLock.Acquire(held))!;

                    Assert.AreEqual((LockState.Unknown, LockWhy.NoWrite), (k.State, k.Why));
                    Assert.AreEqual(0, probe.Pauses);
                }
                finally
                {
                    Run("chmod", $"755 \"{folder}\"");
                }
            }, noFlock: true);
        }

        [Test]
        public void Acquire_LeftoverReadOnly_TakenOver()
        {
            LinuxOnly();
            WithFolder((path, probe) =>
            {
                // Can't be opened for writing, so it is decided the old way: removed and made anew
                File.WriteAllText(path, "999999999");
                Assert.AreEqual(0, Run("chmod", $"444 \"{path}\""));

                using (RegistryLock.Acquire(path))
                {
                    var copy = path + ".copy";
                    Assert.AreEqual(0, Run("cp", $"\"{path}\" \"{copy}\""));
                    using (var self = Process.GetCurrentProcess())
                    {
                        Assert.AreEqual(self.Id, LockRecord.Parse(File.ReadAllText(copy))!.Pid);
                    }
                }
                FileAssert.DoesNotExist(path);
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

        private static void LinuxOnly()
        {
            if (!Platform.IsUnix)
            {
                Assert.Ignore("Linux only: flock, and files removed while open");
            }
        }

        /// <summary>The way without flock, with Windows' answer for a file that is being deleted</summary>
        private static void WithPendingDeletes(Action<string, FakeProbe> test, bool pendingDeletes = true)
        {
            var was = RegistryLock.PendingDeletes;
            try
            {
                RegistryLock.PendingDeletes = pendingDeletes;
                WithFolder(test, noFlock: true);
            }
            finally
            {
                RegistryLock.PendingDeletes = was;
                RegistryLock.Opening        = null;
            }
        }

        private static void WithFolder(Action<string, FakeProbe> test, bool noFlock = false)
        {
            var real  = RegistryLock.Probe;
            var probe = new FakeProbe();
            using (var dir = new TemporaryDirectory(Path.Combine(Path.GetTempPath(),
                                                                 Path.GetRandomFileName())))
            {
                try
                {
                    RegistryLock.Probe = probe;
                    FileLock.Off = noFlock;
                    test(Path.Combine(dir, "registry.locked"), probe);
                }
                finally
                {
                    RegistryLock.Probe = real;
                    FileLock.Off = false;
                }
            }
        }
    }
}
