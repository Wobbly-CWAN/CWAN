using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

using CKAN;
using CKAN.Instances;

namespace LockHolder
{
    /// <summary>
    /// CWAN fork: one of several processes that go for the same lock file at the same
    /// instant, for the tests of RegistryLock. Arguments: lock path, hold ms (the turn's length;
    /// a single holder holds until its input closes), ["turn"].
    /// Exit code 0 for a holder and for a plain refusal, 2 for anything else.
    /// Or: "worlds", game folder, user data folder, "hold" or "rounds": a second CWAN that
    /// backs up the Steam worlds, for the tests of SteamWorldsBackup.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            if (args[0] == "worlds")
            {
                return Worlds(args[1], args[2], args[3] == "hold");
            }
            var path = args[0];
            var hold = int.Parse(args[1]);
            var turn = args.Length > 2 && args[2] == "turn";
            int pid;
            using (var self = Process.GetCurrentProcess())
            {
                pid = self.Id;
            }
            try
            {
                // So the real try isn't slowed by the JIT, or the processes would rarely collide
                var warm = $"{path}.warm{pid}";
                File.WriteAllText(warm, "999999999");
                RegistryLock.Acquire(warm).Dispose();

                Say("READY");
                var at = long.Parse(Console.ReadLine() ?? "0");
                while (DateTime.UtcNow.Ticks < at)
                {
                }

                return turn ? TakeTurn(path, hold, pid)
                            : TakeOnce(path, hold);
            }
            catch (Exception exc)
            {
                Say(exc.ToString().Replace('\r', ' ').Replace('\n', ' '));
                return 2;
            }
        }

        private static int TakeOnce(string path, int hold)
        {
            try
            {
                using (RegistryLock.Acquire(path))
                {
                    Say("HELD");
                    // Until the test has every answer: it closes our input then. A fixed time
                    // would let a helper that the computer held up start after the release
                    Console.ReadLine();
                }
                return 0;
            }
            catch (RegistryInUseKraken k)
            {
                Say($"NO {k.State} {k.Why}");
                return 0;
            }
        }

        /// <summary>Wait for the lock, write down when it was ours, and give it back</summary>
        private static int TakeTurn(string path, int hold, int pid)
        {
            var until = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < until)
            {
                try
                {
                    using (RegistryLock.Acquire(path))
                    {
                        File.AppendAllText(path + ".log", $"in {pid}\n");
                        Thread.Sleep(hold);
                        File.AppendAllText(path + ".log", $"out {pid}\n");
                    }
                    Say("DONE");
                    return 0;
                }
                catch (RegistryInUseKraken k) when (k.State == LockState.Live)
                {
                }
                catch (RegistryInUseKraken k)
                {
                    Say($"NO {k.State} {k.Why}");
                    return 2;
                }
            }
            Say("TIMEOUT");
            return 2;
        }

        /// <summary>
        /// "hold": stop inside one backup, after "HELD", until a line comes. "rounds": a backup
        /// for every line, which is its time in ticks. Each backup's state is said.
        /// </summary>
        private static int Worlds(string gameDir, string userData, bool hold)
        {
            var options = new BackupOptions();
            if (hold)
            {
                var free = options.FreeSpace;
                options.FreeSpace = dir =>
                {
                    Say("HELD");
                    Console.ReadLine();
                    return free(dir);
                };
                Say(SteamWorldsBackup.BeforePlay(gameDir, userData, null, options).State.ToString());
                return 0;
            }
            // A second try would hide that the first one failed
            var retried = false;
            options.Pause = t => retried = true;
            Say("READY");
            while (Console.ReadLine() is string line)
            {
                var at = new DateTime(long.Parse(line), DateTimeKind.Utc);
                retried = false;
                var state = SteamWorldsBackup.BeforePlay(gameDir, userData, at, options).State;
                Say(retried ? $"{state} at the second try" : state.ToString());
            }
            return 0;
        }

        private static void Say(string line)
        {
            Console.WriteLine(line);
            Console.Out.Flush();
        }
    }
}
