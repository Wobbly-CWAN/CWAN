using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;

using log4net;

using CKAN.Instances;

namespace CKAN.IO
{
    /// <summary>CWAN fork: a running process, as far as finding the game needs it</summary>
    internal interface IGameProcess : IDisposable
    {
        int Id { get; }

        /// <summary>Its program. Null or an exception if Windows doesn't say.</summary>
        string? FileName { get; }

        bool HasExited { get; }

        /// <summary>Throws if the process can't be watched</summary>
        void WaitForExit();
    }

    /// <summary>CWAN fork: the Xbox app's Wobbly Life as a running program</summary>
    public static class XboxLauncher
    {
        /// <summary>The game's process. Not the launch helper's: other games have one too.</summary>
        internal const string ProcessName = "Wobbly Life";

        /// <summary>For tests: the running processes of a name</summary>
        internal static Func<string, IReadOnlyList<IGameProcess>> Processes = SystemProcesses;

        /// <summary>
        /// Whether the game in this folder is running. Windows starts it from
        /// WindowsApps, not from the folder the player sees. A process whose program
        /// can't be read counts: it may be the game, started by another user.
        /// </summary>
        public static bool IsRunning(string gameDir)
        {
            var processes = Processes(ProcessName);
            try
            {
                return processes.Any(p => IsGame(p, gameDir));
            }
            finally
            {
                foreach (var proc in processes)
                {
                    proc.Dispose();
                }
            }
        }

        private static bool IsGame(IGameProcess proc, string gameDir)
        {
            string? file = null;
            try
            {
                file = proc.FileName;
            }
            catch (Exception exc)
            {
                log.Debug($"Can't tell which program process {proc.Id} runs", exc);
            }
            if (file == null)
            {
                return !HasExited(proc);
            }
            var path = CKANPathUtils.NormalizePath(file);
            return path.StartsWith(CKANPathUtils.NormalizePath(Path.GetFullPath(gameDir)) + "/",
                                   Platform.PathComparison)
                   || path.IndexOf($"/WindowsApps/{XboxConstants.PackageName}_",
                                   StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <returns>True only if Windows says the process is gone</returns>
        private static bool HasExited(IGameProcess proc)
        {
            try
            {
                return proc.HasExited;
            }
            catch (Exception exc)
            {
                log.Debug($"Can't tell whether process {proc.Id} has exited", exc);
                return false;
            }
        }

        [ExcludeFromCodeCoverage]
        private static IReadOnlyList<IGameProcess> SystemProcesses(string name)
            => Process.GetProcessesByName(name)
                      .Select(p => (IGameProcess)new SystemProcess(p))
                      .ToArray();

        [ExcludeFromCodeCoverage]
        private sealed class SystemProcess : IGameProcess
        {
            public SystemProcess(Process proc)
            {
                this.proc = proc;
            }

            public int     Id        => proc.Id;
            public string? FileName  => proc.MainModule?.FileName;
            public bool    HasExited => proc.HasExited;
            public void WaitForExit() => proc.WaitForExit();
            public void Dispose() => proc.Dispose();

            private readonly Process proc;
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(XboxLauncher));
    }
}
