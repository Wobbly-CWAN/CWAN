using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

using log4net;

namespace CKAN.IO
{
    /// <summary>
    /// Starts programs through the desktop's Explorer when this process
    /// carries the PreferSystem32 image-load mitigation.
    ///
    /// Firefox turns that mitigation on for itself, and Windows passes it to
    /// every child process, so a client opened from Firefox's downloads list
    /// has it, and so does any game the client starts. With it set, the loader
    /// takes System32's winhttp.dll over the proxy DLL in the game folder,
    /// and loaders such as BepInEx's doorstop never run.
    /// A child process can't turn the mitigation off, even with an explicit
    /// creation attribute, but a program Explorer starts gets Explorer's
    /// mitigations instead of ours.
    /// </summary>
    [ExcludeFromCodeCoverage]
    public static class ExplorerLauncher
    {
        /// <summary>
        /// True if this process loads DLLs from System32 before a program's own folder,
        /// and passes that on to programs it starts
        /// </summary>
        public static bool PrefersSystem32Dlls()
        {
            if (!Platform.IsWindows)
            {
                return false;
            }
            try
            {
                return GetProcessMitigationPolicy(GetCurrentProcess(), ProcessImageLoadPolicy,
                                                  out uint flags, (UIntPtr)sizeof(uint))
                       && (flags & PreferSystem32Images) != 0;
            }
            catch (Exception exc)
            {
                log.Debug("Could not read the image load policy", exc);
                return false;
            }
        }

        /// <summary>
        /// Ask the desktop's Explorer to open a file or URL,
        /// the way Raymond Chen describes for starting an unelevated program
        /// from an elevated one.
        /// A new Shell.Application object wouldn't do: it runs inside this
        /// process, so the program would still inherit our mitigations.
        /// </summary>
        /// <param name="file">Absolute path of the program, or a URL</param>
        /// <param name="arguments">Command line arguments for the program</param>
        /// <param name="directory">Working directory for the program</param>
        /// <returns>true if Explorer accepted the request, false otherwise</returns>
        public static bool TryStart(string file, string arguments, string directory)
        {
            if (!Platform.IsWindows)
            {
                return false;
            }
            try
            {
                var shellWindowsType = Type.GetTypeFromCLSID(ShellWindowsCLSID, true);
                var shellWindows     = Activator.CreateInstance(shellWindowsType!);
                // FindWindowSW(CSIDL_DESKTOP, empty, SWC_DESKTOP, out hwnd, SWFO_NEEDDISPATCH)
                var findArgs = new object?[] { CSIDL_DESKTOP, null, SWC_DESKTOP, 0, SWFO_NEEDDISPATCH };
                var byRefHwnd = new ParameterModifier(findArgs.Length);
                byRefHwnd[3] = true;
                var desktop = Invoke(shellWindows, "FindWindowSW", BindingFlags.InvokeMethod,
                                     findArgs, byRefHwnd);
                var view    = Invoke(desktop, "Document",    BindingFlags.GetProperty);
                var shell   = Invoke(view,    "Application", BindingFlags.GetProperty);
                shell.GetType().InvokeMember("ShellExecute", BindingFlags.InvokeMethod, null, shell,
                                             new object[] { file, arguments, directory, "open", SW_SHOWNORMAL });
                log.InfoFormat("Asked Explorer to start {0} {1}", file, arguments);
                return true;
            }
            catch (Exception exc)
            {
                log.Warn($"Could not start {file} through Explorer", exc);
                return false;
            }
        }

        /// <summary>
        /// Find a process started from the given program after the given time.
        /// Explorer doesn't hand us the process it starts, so we look for it.
        /// </summary>
        /// <param name="file">Absolute path of the program</param>
        /// <param name="since">Time just before the program was started</param>
        /// <param name="timeout">How long to keep looking</param>
        /// <returns>The process, or null if none turned up in time</returns>
        public static Process? FindStarted(string file, DateTime since, TimeSpan timeout)
        {
            var name     = Path.GetFileNameWithoutExtension(file);
            var fullPath = Path.GetFullPath(file);
            var deadline = DateTime.Now + timeout;
            // Start times have coarse resolution, so allow a little slack
            var earliest = since - TimeSpan.FromSeconds(2);
            do
            {
                foreach (var proc in Process.GetProcessesByName(name))
                {
                    if (IsStartedFrom(proc, fullPath, earliest))
                    {
                        return proc;
                    }
                    proc.Dispose();
                }
                Thread.Sleep(250);
            } while (DateTime.Now < deadline);
            return null;
        }

        private static bool IsStartedFrom(Process proc, string fullPath, DateTime earliest)
        {
            try
            {
                if (proc.HasExited || proc.StartTime < earliest)
                {
                    return false;
                }
            }
            catch
            {
                // Not ours to look at
                return false;
            }
            try
            {
                return proc.MainModule?.FileName is string path
                       && string.Equals(Path.GetFullPath(path), fullPath,
                                        StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                // Can't read the image path (e.g. a different bitness); name and start time match
                return true;
            }
        }

        private static object Invoke(object? target, string name, BindingFlags flags,
                                     object?[]? args = null, ParameterModifier? modifier = null)
            => target?.GetType()
                      .InvokeMember(name, flags, null, target, args,
                                    modifier is ParameterModifier m ? new ParameterModifier[] { m } : null,
                                    null, null)
               ?? throw new COMException($"{name} returned nothing");

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessMitigationPolicy(IntPtr hProcess, int mitigationPolicy,
                                                              out uint lpBuffer, UIntPtr dwLength);

        // PROCESS_MITIGATION_POLICY.ProcessImageLoadPolicy
        private const int  ProcessImageLoadPolicy = 10;
        // PROCESS_MITIGATION_IMAGE_LOAD_POLICY: NoRemoteImages, NoLowMandatoryLabelImages, PreferSystem32Images
        private const uint PreferSystem32Images   = 1u << 2;

        private static readonly Guid ShellWindowsCLSID = new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
        private const int CSIDL_DESKTOP     = 0;
        private const int SWC_DESKTOP       = 8;
        private const int SWFO_NEEDDISPATCH = 1;
        private const int SW_SHOWNORMAL     = 1;

        private static readonly ILog log = LogManager.GetLogger(typeof(ExplorerLauncher));
    }
}
