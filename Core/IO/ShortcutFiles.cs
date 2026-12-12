using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif
using System.Text;
using System.Text.RegularExpressions;

using log4net;

namespace CKAN.IO
{
    /// <summary>
    /// CWAN fork (D35): desktop and menu shortcuts that start a command.
    /// .lnk files on Windows, freedesktop.org .desktop files elsewhere.
    /// </summary>
    public static class ShortcutFiles
    {
        /// <summary>What a shortcut shows and starts</summary>
        public sealed class Spec
        {
            /// <summary>Name shown to the player, e.g. "Wobbly Life (modded)"</summary>
            public string  Name       = "";
            /// <summary>Tooltip or comment</summary>
            public string  Comment    = "";
            /// <summary>Program to start</summary>
            public string  Exe        = "";
            /// <summary>Its arguments, unquoted</summary>
            public string[] Arguments = Array.Empty<string>();
            public string? WorkingDir;
            /// <summary>Windows: a file holding the icon (index 0). Elsewhere: an icon theme name or an image path.</summary>
            public string? Icon;
        }

        /// <summary>The player's desktop folder, or null if there's none</summary>
        public static string? DesktopFolder()
        {
            if (Platform.IsWindows)
            {
                return NonEmpty(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            }
            if (Platform.IsMac)
            {
                return null;
            }
            var home = Environment.GetEnvironmentVariable("HOME");
            if (string.IsNullOrEmpty(home))
            {
                return null;
            }
            var dir = XdgUserDir(Path.Combine(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is string c
                                              && c.Length > 0 ? c : Path.Combine(home, ".config"),
                                              "user-dirs.dirs"),
                                 "XDG_DESKTOP_DIR", home)
                      ?? Path.Combine(home, "Desktop");
            // Don't make a desktop folder for a desktop that doesn't use one
            return Directory.Exists(dir) && !PathsEqual(dir, home) ? dir : null;
        }

        /// <summary>The folder for the player's own Start menu or applications menu entries</summary>
        public static string? MenuFolder()
        {
            if (Platform.IsWindows)
            {
                return NonEmpty(Environment.GetFolderPath(Environment.SpecialFolder.Programs));
            }
            if (Platform.IsMac)
            {
                return null;
            }
            var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is string d && d.Length > 0
                               ? d
                               : Environment.GetEnvironmentVariable("HOME") is string h && h.Length > 0
                                   ? Path.Combine(h, ".local", "share")
                                   : null;
            return dataHome == null ? null : Path.Combine(dataHome, "applications");
        }

        /// <summary>
        /// Reads a folder from a user-dirs.dirs file, e.g. XDG_DESKTOP_DIR="$HOME/Desktop"
        /// </summary>
        public static string? XdgUserDir(string userDirsFile, string key, string home)
        {
            try
            {
                if (!File.Exists(userDirsFile))
                {
                    return null;
                }
                var line = File.ReadAllLines(userDirsFile)
                               .Select(l => l.Trim())
                               .FirstOrDefault(l => l.StartsWith(key + "=", StringComparison.Ordinal));
                if (line == null)
                {
                    return null;
                }
                var value = line.Substring(key.Length + 1).Trim().Trim('"');
                return value.StartsWith("$HOME", StringComparison.Ordinal)
                           ? home + value.Substring("$HOME".Length)
                           : value.StartsWith("/") ? value : null;
            }
            catch (Exception exc)
            {
                log.DebugFormat("Can't read {0}: {1}", userDirsFile, exc.Message);
                return null;
            }
        }

        /// <summary>The file a shortcut with this name gets in this folder</summary>
        public static string PathFor(string folder, string name, bool menu)
            => Path.Combine(folder,
                            Platform.IsWindows ? SafeFileName(name) + ".lnk"
                            // Menu entries are found by their file name, so keep it plain
                            : menu ? "cwan-" + Slug(name) + ".desktop"
                                   : SafeFileName(name) + ".desktop");

        /// <summary>Writes a shortcut, replacing one already there</summary>
        /// <returns>Its path</returns>
        [ExcludeFromCodeCoverage]
        public static string Write(string folder, Spec spec, bool menu)
        {
            Directory.CreateDirectory(folder);
            var path = PathFor(folder, spec.Name, menu);
            if (Platform.IsWindows)
            {
                WriteLnk(path, spec);
            }
            else
            {
                File.WriteAllText(path, DesktopEntry(spec));
                MakeLaunchable(path);
            }
            log.InfoFormat("Wrote shortcut {0}", path);
            return path;
        }

        /// <summary>
        /// The command a shortcut starts, program and arguments joined, to compare with what
        /// it should start; null if it can't be read
        /// </summary>
        [ExcludeFromCodeCoverage]
        public static string? ReadCommand(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }
                if (Platform.IsWindows)
                {
                    return ReadLnkCommand(path);
                }
                return File.ReadAllLines(path)
                           .FirstOrDefault(l => l.StartsWith("Exec=", StringComparison.Ordinal))
                           ?.Substring("Exec=".Length);
            }
            catch (Exception exc)
            {
                log.DebugFormat("Can't read shortcut {0}: {1}", path, exc.Message);
                return null;
            }
        }

        /// <summary>One argument quoted the way this platform's shortcuts hold it</summary>
        public static string QuoteArg(string arg)
            => Platform.IsWindows ? QuoteWindowsArg(arg) : QuoteExecArg(arg);

        /// <summary>The command a shortcut for this spec holds, as ReadCommand returns it</summary>
        public static string Command(Spec spec)
            => Platform.IsWindows
                   ? spec.Exe + " " + WindowsArguments(spec.Arguments)
                   : DesktopExec(spec);

        /// <summary>
        /// How to start the running CWAN again: its executable, plus the assembly
        /// when it runs under mono or dotnet
        /// </summary>
        public static (string exe, string[] args) SelfCommand()
        {
            var exe = RunningExecutable() ?? "";
            var name = Path.GetFileNameWithoutExtension(exe).ToLowerInvariant();
            if ((name.StartsWith("mono") || name == "dotnet")
                && EntryAssemblyPath() is string asm && asm.Length > 0)
            {
                return (exe, new string[] { asm });
            }
            return (exe, Array.Empty<string>());
        }

        /// <summary>
        /// The entry assembly's file, for a host that runs it (mono, dotnet). Single-file
        /// apps have none, but they are their own executable and never get here.
        /// </summary>
        private static string? EntryAssemblyPath()
            #if NET5_0_OR_GREATER
            => Assembly.GetEntryAssembly()?.GetName().Name is string n
                   ? Path.Combine(AppContext.BaseDirectory, n + ".dll")
                   : null;
            #else
            => Assembly.GetEntryAssembly()?.Location;
            #endif

        private static string? RunningExecutable()
            #if NET5_0_OR_GREATER
            => Environment.ProcessPath;
            #else
            => Utilities.DefaultIfThrows(() => Process.GetCurrentProcess().MainModule?.FileName);
            #endif

        #region Linux .desktop files

        /// <summary>A freedesktop.org desktop entry for this spec</summary>
        public static string DesktopEntry(Spec spec)
        {
            var sb = new StringBuilder();
            sb.Append("[Desktop Entry]\n");
            sb.Append("Type=Application\n");
            sb.Append("Version=1.0\n");
            sb.Append("Name=").Append(EscapeValue(spec.Name)).Append('\n');
            if (spec.Comment.Length > 0)
            {
                sb.Append("Comment=").Append(EscapeValue(spec.Comment)).Append('\n');
            }
            sb.Append("Exec=").Append(DesktopExec(spec)).Append('\n');
            if (spec.WorkingDir != null)
            {
                sb.Append("Path=").Append(EscapeValue(spec.WorkingDir)).Append('\n');
            }
            if (spec.Icon != null)
            {
                sb.Append("Icon=").Append(EscapeValue(spec.Icon)).Append('\n');
            }
            sb.Append("Terminal=false\n");
            sb.Append("Categories=Game;\n");
            return sb.ToString();
        }

        private static string DesktopExec(Spec spec)
            => string.Join(" ", spec.Arguments.Prepend(spec.Exe).Select(QuoteExecArg));

        /// <summary>
        /// Quotes an argument for an Exec key: double quotes around anything with reserved
        /// characters, a backslash before " ` $ and \ inside them, % doubled, and then the
        /// string escape that turns each backslash into two
        /// </summary>
        public static string QuoteExecArg(string arg)
        {
            var a = arg.Replace("%", "%%");
            if (a.Length > 0 && !Regex.IsMatch(a, @"[\s""'\\><~|&;$*?#()`]"))
            {
                return a;
            }
            var quoted = "\"" + Regex.Replace(a, @"([""`$\\])", @"\$1") + "\"";
            return quoted.Replace("\\", "\\\\");
        }

        private static string EscapeValue(string value)
            => value.Replace("\\", "\\\\").Replace("\n", "\\n").Replace("\t", "\\t").Replace("\r", "\\r");

        [ExcludeFromCodeCoverage]
        private static void MakeLaunchable(string path)
        {
            // Desktops only start .desktop files that are executable (and, on GNOME, trusted)
            RunQuietly("chmod", "+x", path);
            if (path.EndsWith(".desktop") && DesktopFolder() is string desktop
                && PathsEqual(Path.GetDirectoryName(path) ?? "", desktop))
            {
                RunQuietly("gio", "set", path, "metadata::trusted", "true");
            }
        }

        [ExcludeFromCodeCoverage]
        private static void RunQuietly(string exe, params string[] args)
        {
            try
            {
                var psi = new ProcessStartInfo(exe)
                {
                    UseShellExecute        = false,
                    CreateNoWindow         = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError  = true,
                    Arguments              = string.Join(" ", args.Select(a => "\"" + a.Replace("\"", "\\\"") + "\"")),
                };
                using (var proc = Process.Start(psi))
                {
                    proc?.WaitForExit(10000);
                }
            }
            catch (Exception exc)
            {
                log.DebugFormat("{0} failed: {1}", exe, exc.Message);
            }
        }

        #endregion

        #region Windows .lnk files

        /// <summary>Arguments joined the way Windows programs split them</summary>
        public static string WindowsArguments(IEnumerable<string> args)
            => string.Join(" ", args.Select(QuoteWindowsArg));

        private static string QuoteWindowsArg(string arg)
        {
            if (arg.Length > 0 && arg.All(c => !char.IsWhiteSpace(c) && c != '"'))
            {
                return arg;
            }
            // Backslashes before a quote, and at the end, are doubled
            var sb = new StringBuilder("\"");
            var slashes = 0;
            foreach (var c in arg)
            {
                if (c == '\\')
                {
                    ++slashes;
                    continue;
                }
                sb.Append('\\', c == '"' ? slashes * 2 + 1 : slashes);
                slashes = 0;
                sb.Append(c);
            }
            sb.Append('\\', slashes * 2);
            return sb.Append('"').ToString();
        }

        // SW_SHOWMINNOACTIVE: the console of a console program starts minimised
        private const int ShowMinimisedNoActivate = 7;

        [ExcludeFromCodeCoverage]
        #if NET5_0_OR_GREATER
        [SupportedOSPlatform("windows")]
        #endif
        private static void WriteLnk(string path, Spec spec)
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                link.SetPath(spec.Exe);
                link.SetArguments(WindowsArguments(spec.Arguments));
                link.SetDescription(spec.Comment);
                if (spec.WorkingDir != null)
                {
                    link.SetWorkingDirectory(spec.WorkingDir);
                }
                if (spec.Icon != null)
                {
                    link.SetIconLocation(spec.Icon, 0);
                }
                link.SetShowCmd(ShowMinimisedNoActivate);
                ((IPersistFile)link).Save(path, true);
            }
            finally
            {
                Marshal.FinalReleaseComObject(link);
            }
        }

        [ExcludeFromCodeCoverage]
        #if NET5_0_OR_GREATER
        [SupportedOSPlatform("windows")]
        #endif
        private static string ReadLnkCommand(string path)
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                ((IPersistFile)link).Load(path, 0);
                var exe  = new StringBuilder(1024);
                var args = new StringBuilder(8192);
                link.GetPath(exe, exe.Capacity, IntPtr.Zero, 0);
                link.GetArguments(args, args.Capacity);
                return exe + " " + args;
            }
            finally
            {
                Marshal.FinalReleaseComObject(link);
            }
        }

        [ComImport]
        [Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, int fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
            void Resolve(IntPtr hwnd, int fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        #endregion

        private static string SafeFileName(string name)
            => string.Join("", name.Split(Path.GetInvalidFileNameChars())).Trim();

        private static string Slug(string name)
            => Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');

        private static string? NonEmpty(string s)
            => string.IsNullOrEmpty(s) ? null : s;

        private static bool PathsEqual(string a, string b)
            => CKANPathUtils.NormalizePath(Path.GetFullPath(a))
                            .Equals(CKANPathUtils.NormalizePath(Path.GetFullPath(b)),
                                    Platform.PathComparison);

        private static readonly ILog log = LogManager.GetLogger(typeof(ShortcutFiles));
    }
}
