using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using CKAN.IO;

namespace Tests.Data
{
    /// <summary>CWAN fork: a process list the test fills in</summary>
    internal sealed class FakeProcesses
    {
        public sealed class Proc : IGameProcess
        {
            public string  Name = XboxLauncher.ProcessName;
            public int     Id   { get; set; }
            public string? Path;

            /// <summary>Windows refuses to say which program it is</summary>
            public bool Unreadable;

            /// <summary>Its handle can't be opened</summary>
            public bool Unwatchable;

            public readonly ManualResetEventSlim Exit = new ManualResetEventSlim();

            public string? FileName  => Unreadable ? throw new UnauthorizedAccessException("denied")
                                                   : Path;
            public bool    HasExited => Unwatchable ? throw new UnauthorizedAccessException("denied")
                                                    : Exit.IsSet;

            public void WaitForExit()
            {
                if (Unwatchable)
                {
                    throw new UnauthorizedAccessException("denied");
                }
                if (!Exit.Wait(TimeSpan.FromMinutes(1)))
                {
                    throw new TimeoutException("The test never ended this process");
                }
            }

            public void Dispose() { }
        }

        public const string StorePath = @"C:\Program Files\WindowsApps\10192RubberBandGames.WobblyLife_1.2.0.0_x64__cy31b6rjjkmkj\Wobbly Life.exe";

        public IReadOnlyList<IGameProcess> List(string name)
        {
            lock (all)
            {
                return all.Where(p => p.Name == name && !p.Exit.IsSet)
                          .ToArray<IGameProcess>();
            }
        }

        public Proc Start(string? path = StorePath, string name = XboxLauncher.ProcessName)
        {
            lock (all)
            {
                var proc = new Proc() { Id = 100 + all.Count, Path = path, Name = name };
                all.Add(proc);
                return proc;
            }
        }

        private readonly List<Proc> all = new List<Proc>();
    }
}
