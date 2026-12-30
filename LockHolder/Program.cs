using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

using CKAN;

namespace LockHolder
{
    /// <summary>
    /// CWAN fork: one of several processes that go for the same lock file at the same
    /// instant, for the tests of RegistryLock. Arguments: lock path, hold ms (the turn's length;
    /// a single holder holds until its input closes), ["turn"].
    /// Exit code 0 for a holder and for a plain refusal, 2 for anything else.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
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

        private static void Say(string line)
        {
            Console.WriteLine(line);
            Console.Out.Flush();
        }
    }
}
