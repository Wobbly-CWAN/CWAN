using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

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

        /// <summary>For tests: how a command is handed to Windows</summary>
        internal static Action<string, string> Run = RunProcess;

        /// <summary>How long the game may take to appear after it was asked to start</summary>
        internal static TimeSpan StartTimeout = TimeSpan.FromSeconds(120);

        /// <summary>How often the process list is read while waiting</summary>
        internal static TimeSpan PollInterval = TimeSpan.FromSeconds(1);

        private const string ShellFolder = @"shell:AppsFolder\";

        /// <summary>
        /// The command line that starts the Xbox app's game, as its Start menu entry does
        /// </summary>
        public static string CommandLine(string packageFamily)
            => $"explorer.exe {ShellFolder}{packageFamily}!Game";

        public static bool IsXboxCommandLine(string command)
            => command.IndexOf(ShellFolder, StringComparison.OrdinalIgnoreCase) >= 0;

        /// <returns>Whether the command line starts the Xbox app's Wobbly Life</returns>
        public static bool IsGameCommandLine(string command)
            => command.IndexOf(ShellFolder + XboxConstants.PackageName,
                               StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>
        /// Ask Windows to start the game, then look for its process. Explorer's own ends
        /// at once, and the game is no child of ours.
        /// </summary>
        /// <param name="gameDir">The game's folder</param>
        /// <param name="binary">First part of the command line, "explorer.exe"</param>
        /// <param name="arguments">The rest of it</param>
        /// <param name="user">Told if the game doesn't appear, or started without mods</param>
        /// <param name="started">The game's process was found</param>
        /// <param name="stopped">It has quit</param>
        /// <param name="onExit">It has quit, or never appeared</param>
        /// <returns>Ends once the game has quit and everything has been said</returns>
        internal static Task Start(string  gameDir,
                                   string  binary,
                                   string  arguments,
                                   IUser   user,
                                   Action  started,
                                   Action  stopped,
                                   Action? onExit)
        {
            var before = new HashSet<int>(Ids());
            var modded = LoaderSwitch.IsInPlace(gameDir);
            // Throws to the caller if it can't be run at all
            Run(binary, arguments);
            return Task.Factory.StartNew(() => Follow(gameDir, before, modded, user,
                                                      started, stopped, onExit),
                                         TaskCreationOptions.LongRunning);
        }

        private static void Follow(string       gameDir,
                                   HashSet<int> before,
                                   bool         modded,
                                   IUser        user,
                                   Action       started,
                                   Action       stopped,
                                   Action?      onExit)
        {
            string? news = null;
            try
            {
                if (WaitForNew(gameDir, before) is not IGameProcess proc)
                {
                    news = Properties.Resources.XboxDidNotStart;
                }
                else
                {
                    using (proc)
                    {
                        InPlaceHealth.NoteStart(gameDir);
                        started();
                        try
                        {
                            WaitForEnd(proc);
                        }
                        finally
                        {
                            stopped();
                        }
                    }
                    // BepInEx makes these at its first start, after downloading what it needs
                    if (modded && InPlaceHealth.InteropEmpty(gameDir))
                    {
                        news = Properties.Resources.XboxStartedWithoutMods;
                    }
                }
            }
            catch (Exception exc)
            {
                log.Error($"Lost track of the game in {gameDir}", exc);
            }
            try
            {
                onExit?.Invoke();
            }
            catch (Exception exc)
            {
                // What there is to say still has to be said
                log.Error("Could not tell that the game has quit", exc);
            }
            if (news != null)
            {
                user.RaiseError("{0}", news);
            }
        }

        private static IGameProcess? WaitForNew(string gameDir, HashSet<int> before)
        {
            var waited = Stopwatch.StartNew();
            while (true)
            {
                IGameProcess? found = null;
                try
                {
                    foreach (var proc in Processes(ProcessName))
                    {
                        if (found == null && !before.Contains(proc.Id) && IsGame(proc, gameDir))
                        {
                            found = proc;
                        }
                        else
                        {
                            proc.Dispose();
                        }
                    }
                }
                catch (Exception exc)
                {
                    log.Warn("Could not list the processes", exc);
                }
                if (found != null || waited.Elapsed >= StartTimeout)
                {
                    return found;
                }
                Thread.Sleep(PollInterval);
            }
        }

        private static void WaitForEnd(IGameProcess proc)
        {
            try
            {
                proc.WaitForExit();
                return;
            }
            catch (Exception exc)
            {
                log.Info($"Can't watch process {proc.Id}, looking for it instead", exc);
            }
            while (Ids().Contains(proc.Id))
            {
                Thread.Sleep(PollInterval);
            }
        }

        private static IReadOnlyList<int> Ids()
        {
            var processes = Processes(ProcessName);
            var ids = processes.Select(p => p.Id).ToArray();
            foreach (var proc in processes)
            {
                proc.Dispose();
            }
            return ids;
        }

        [ExcludeFromCodeCoverage]
        private static void RunProcess(string binary, string arguments)
            => Process.Start(new ProcessStartInfo(binary, arguments) { UseShellExecute = true })
                      ?.Dispose();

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
