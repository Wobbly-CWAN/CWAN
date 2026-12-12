using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;

using ICSharpCode.SharpZipLib.Zip;
using log4net;

namespace CKAN.IO
{
    /// <summary>
    /// CWAN fork (D32): SteamRE's DepotDownloader (GPL-2.0), run as a separate program to
    /// download an old game build from Steam with the player's own account.
    /// CWAN fetches a pinned release on first use and checks its SHA-256; it never ships it.
    /// Logins are by QR code only, so CWAN never sees or handles a password.
    /// </summary>
    public static class DepotDownloaderTool
    {
        public const string Version = "3.4.0";

        private static readonly Dictionary<string, (string asset, string sha256, string exe)> Assets =
            new Dictionary<string, (string, string, string)>
            {
                ["linux-x64"]   = ("DepotDownloader-linux-x64.zip",
                                   "a999dec66b4850fc961bd50366696d23c2d0fad7b18790e6a5647b2f19097a53",
                                   "DepotDownloader"),
                ["windows-x64"] = ("DepotDownloader-windows-x64.zip",
                                   "41c9e9f0df54b3ad02e67a11726756e5c73283bd7c2e1b04acfa5ae4c2ed3767",
                                   "DepotDownloader.exe"),
            };

        /// <summary>The release asset for this computer, or null if there is none</summary>
        public static string? PlatformKey
            => !Environment.Is64BitOperatingSystem ? null
               : Platform.IsWindows ? "windows-x64"
               : Platform.IsUnix    ? "linux-x64"
               : null;

        public static Uri AssetUrl(string platformKey)
            => new Uri($"https://github.com/SteamRE/DepotDownloader/releases/download/DepotDownloader_{Version}/{Assets[platformKey].asset}");

        public static string ToolDir(string appDataDir)
            => Path.Combine(appDataDir, "tools", $"DepotDownloader-{Version}");

        /// <summary>
        /// The tool's executable, downloaded and checked first if it isn't there yet
        /// </summary>
        [ExcludeFromCodeCoverage]
        public static string Ensure(string appDataDir, string? userAgent, IUser? user)
        {
            var key = PlatformKey
                      ?? throw new Kraken(Properties.Resources.DepotDownloaderNoPlatform);
            var (_, sha256, exe) = Assets[key];
            var dir  = ToolDir(appDataDir);
            var path = Path.Combine(dir, exe);
            if (File.Exists(path))
            {
                return path;
            }
            var zip = Net.Download(AssetUrl(key), out _, userAgent, null, user);
            try
            {
                Install(zip, sha256, dir, exe);
            }
            finally
            {
                File.Delete(zip);
            }
            return path;
        }

        /// <summary>
        /// Check the zip's SHA-256 and unpack the executable into dir
        /// </summary>
        public static void Install(string zipPath, string sha256, string dir, string exe)
        {
            string actual;
            using (var stream = File.OpenRead(zipPath))
            using (var sha = SHA256.Create())
            {
                actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            }
            if (!actual.Equals(sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new Kraken(string.Format(Properties.Resources.DepotDownloaderBadHash,
                                               zipPath, sha256, actual));
            }
            var tmp = dir + ".partial";
            if (Directory.Exists(tmp))
            {
                Directory.Delete(tmp, true);
            }
            Directory.CreateDirectory(tmp);
            using (var zf = new ZipFile(zipPath))
            {
                foreach (ZipEntry entry in zf)
                {
                    if (!entry.IsFile || Path.GetFileName(entry.Name) != entry.Name)
                    {
                        // Only the files at the top; nothing that could point outside dir
                        continue;
                    }
                    using (var input  = zf.GetInputStream(entry))
                    using (var output = File.Create(Path.Combine(tmp, entry.Name)))
                    {
                        input.CopyTo(output);
                    }
                }
            }
            if (!File.Exists(Path.Combine(tmp, exe)))
            {
                throw new Kraken(string.Format(Properties.Resources.DepotDownloaderNoExe, exe));
            }
            if (Platform.IsUnix)
            {
                MakeExecutable(Path.Combine(tmp, exe));
            }
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dir)!);
            Directory.Move(tmp, dir);
        }

        [ExcludeFromCodeCoverage]
        private static void MakeExecutable(string path)
        {
            using (var chmod = Process.Start(new ProcessStartInfo("chmod", $"+x \"{path}\"")
                                             {
                                                 UseShellExecute = false,
                                                 CreateNoWindow  = true,
                                             }))
            {
                chmod?.WaitForExit();
            }
        }

        /// <summary>
        /// Arguments to download one depot manifest into dir, logging in by QR code.
        /// No -remember-password, so the saved login is never used again; but DepotDownloader
        /// saves it anyway, so Run deletes it afterwards (DepotDownloaderLogins).
        /// </summary>
        public static string[] DownloadArguments(ulong appId, ulong depotId, string manifest, string dir)
            => new string[]
            {
                "-app",      appId.ToString(),
                "-depot",    depotId.ToString(),
                "-manifest", manifest,
                "-os",       "windows",
                "-dir",      dir,
                "-validate",
                "-qr",
            };

        /// <summary>
        /// Arguments to download only some files of a depot manifest, for the catalog's add-build script
        /// </summary>
        public static string[] FileListArguments(ulong appId, ulong depotId, string manifest,
                                                 string dir, string fileListPath)
            => DownloadArguments(appId, depotId, manifest, dir)
                   .Concat(new string[] { "-filelist", fileListPath })
                   .ToArray();

        /// <summary>DepotDownloader's own state folder, which it creates in the target</summary>
        public const string StateFolder = ".DepotDownloader";

        #region Output

        /// <summary>
        /// Reads DepotDownloader's output line by line and says what each line means
        /// </summary>
        public sealed class OutputParser
        {
            /// <summary>A whole QR code was read; true for dark modules</summary>
            public event Action<bool[,]>? QrCode;

            /// <summary>The QR code was scanned and the login worked</summary>
            public event Action? LoggedIn;

            /// <summary>Percent of the download done</summary>
            public event Action<double>? Progress;

            /// <summary>
            /// The tool asked for something only a person at a terminal could give,
            /// e.g. a password. CWAN never answers; the download has failed.
            /// </summary>
            public bool AskedForInput { get; private set; }

            /// <summary>
            /// The login didn't finish, e.g. because Steam moved the connection to another
            /// server while DepotDownloader waited for the scan
            /// </summary>
            public bool LoginFailed { get; private set; }

            /// <summary>The last lines from both output streams, without QR code or blank lines, for an error message</summary>
            public IEnumerable<string> LastLines
            {
                get
                {
                    lock (lastLines)
                    {
                        return lastLines.ToArray();
                    }
                }
            }

            /// <summary>A line DepotDownloader wrote to standard error; kept for the error message only</summary>
            public void ErrorLine(string line)
            {
                Remember(line);
            }

            public void Line(string line)
            {
                Remember(line);
                if (qrRows != null)
                {
                    if (IsQrRow(line) && (qrRows.Count == 0 || line.Length == qrRows[0].Length))
                    {
                        qrRows.Add(line);
                        if (qrRows.Count * 2 == line.Length)
                        {
                            // Square: done
                            QrCode?.Invoke(ToModules(qrRows));
                            qrRows = null;
                        }
                        return;
                    }
                    qrRows = null;
                }
                if (line.StartsWith(QrHeader, StringComparison.Ordinal))
                {
                    qrRows = new List<string>();
                }
                else if (line.StartsWith(LoginSuccess, StringComparison.Ordinal)
                         || LicensesPattern.IsMatch(line))
                {
                    if (!loggedIn)
                    {
                        loggedIn = true;
                        LoggedIn?.Invoke();
                    }
                }
                else if (ProgressPattern.Match(line) is { Success: true } m
                         && double.TryParse(m.Groups["pct"].Value.Replace(',', '.'),
                                            System.Globalization.NumberStyles.Float,
                                            System.Globalization.CultureInfo.InvariantCulture,
                                            out double pct))
                {
                    Progress?.Invoke(pct);
                }
                else if (InputPrompts.Any(p => line.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    AskedForInput = true;
                }
            }

            private void Remember(string line)
            {
                if (string.IsNullOrWhiteSpace(line) || IsQrRow(line))
                {
                    return;
                }
                lock (lastLines)
                {
                    lastLines.Enqueue(line);
                    while (lastLines.Count > 8)
                    {
                        lastLines.Dequeue();
                    }
                }
                if (!loggedIn && LoginFailures.Any(p => line.StartsWith(p, StringComparison.Ordinal)))
                {
                    LoginFailed = true;
                }
            }

            private static bool IsQrRow(string line)
                => line.Length >= 2 && line.Length % 2 == 0
                   && line.All(c => c == Dark || c == ' ');

            private static bool[,] ToModules(List<string> rows)
            {
                var size = rows.Count;
                var modules = new bool[size, size];
                for (int y = 0; y < size; ++y)
                {
                    for (int x = 0; x < size; ++x)
                    {
                        modules[y, x] = rows[y][2 * x] == Dark;
                    }
                }
                return modules;
            }

            private List<string>? qrRows;
            private volatile bool loggedIn;
            private readonly Queue<string> lastLines = new Queue<string>();

            private const char   Dark         = '█';
            private const string QrHeader     = "Use the Steam Mobile App to sign in with this QR code";
            private const string LoginSuccess = "Success! Next time you can login";

            // Printed once the account is logged in, whether or not Steam sent new guard data
            private static readonly Regex LicensesPattern =
                new Regex(@"^Got \d+ licenses for account!", RegexOptions.Compiled);

            private static readonly string[] LoginFailures =
            {
                "Unable to get steam3 credentials",
                "Failed to authenticate with Steam",
            };

            private static readonly Regex ProgressPattern =
                new Regex(@"^\s*(?<pct>\d{1,3}[.,]\d\d)% ", RegexOptions.Compiled);

            private static readonly string[] InputPrompts =
            {
                "Enter account password",
                "Please enter your 2 factor auth code",
                "Please enter the authentication code",
                "This account is protected by Steam Guard",
            };
        }

        /// <summary>
        /// Run DepotDownloader with stdin closed, feeding its output to the parser.
        /// Stops it if it asks for input or if cancelled. Deletes the Steam login it saves,
        /// however the run ends.
        /// </summary>
        [ExcludeFromCodeCoverage]
        public static void Run(string             exe,
                               string[]           args,
                               OutputParser       parser,
                               CancellationToken  cancel)
        {
            var root    = DepotDownloaderLogins.DefaultRoot;
            var pending = DepotDownloaderLogins.PendingFile(Path.GetDirectoryName(exe) ?? "");
            // An earlier run that was interrupted first, then a record of what's there now
            DepotDownloaderLogins.Clean(root, pending);
            DepotDownloaderLogins.Snapshot(root, pending);
            try
            {
                RunProcess(exe, args, parser, cancel);
            }
            finally
            {
                DepotDownloaderLogins.Clean(root, pending);
            }
        }

        [ExcludeFromCodeCoverage]
        private static void RunProcess(string             exe,
                                       string[]           args,
                                       OutputParser       parser,
                                       CancellationToken  cancel)
        {
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute        = false,
                CreateNoWindow         = true,
                RedirectStandardInput  = true,
                RedirectStandardOutput = true,
                RedirectStandardError  = true,
                WorkingDirectory       = Path.GetDirectoryName(exe) ?? "",
            };
            psi.Arguments = string.Join(" ", args.Select(QuoteArgument));
            log.InfoFormat("Running {0} {1}", exe, psi.Arguments);
            using (var proc = Process.Start(psi)
                              ?? throw new Kraken(string.Format(Properties.Resources.DepotDownloaderNoExe, exe)))
            {
                // Nobody answers prompts: a password or code request ends the run
                proc.StandardInput.Close();
                var stopped = false;
                void Stop()
                {
                    if (!stopped)
                    {
                        stopped = true;
                        try { proc.Kill(); } catch { }
                    }
                }
                using (cancel.Register(Stop))
                {
                    proc.ErrorDataReceived += (s, e) =>
                    {
                        if (e.Data != null)
                        {
                            log.Debug(e.Data);
                            parser.ErrorLine(e.Data);
                        }
                    };
                    proc.BeginErrorReadLine();
                    // Read bytes, decoded line by line (see DecodeLine).
                    // Prompts are written without a newline, so check partial lines too.
                    var oem    = WindowsOemEncoding();
                    var stdout = new BufferedStream(proc.StandardOutput.BaseStream);
                    var line   = new List<byte>();
                    int b;
                    while ((b = stdout.ReadByte()) != -1)
                    {
                        if (b == '\n')
                        {
                            var text = DecodeLine(line.ToArray(), oem).TrimEnd('\r');
                            line.Clear();
                            log.Debug(text);
                            parser.Line(text);
                        }
                        else
                        {
                            line.Add((byte)b);
                            if ((b == ':' || b == ' ') && line.Count < 200)
                            {
                                var partial = DecodeLine(line.ToArray(), oem);
                                var probe = new OutputParser();
                                probe.Line(partial);
                                if (probe.AskedForInput)
                                {
                                    parser.Line(partial);
                                }
                            }
                        }
                        if (parser.AskedForInput)
                        {
                            Stop();
                            break;
                        }
                    }
                    proc.WaitForExit();
                }
                cancel.ThrowIfCancellationRequested();
                if (parser.AskedForInput)
                {
                    throw new Kraken(Properties.Resources.DepotDownloaderAskedForInput);
                }
                if (proc.ExitCode != 0 && parser.LoginFailed)
                {
                    throw new Kraken(string.Format(Properties.Resources.DepotDownloaderLoginFailed,
                                                   string.Join(Environment.NewLine, parser.LastLines)));
                }
                if (proc.ExitCode != 0)
                {
                    throw new Kraken(string.Format(Properties.Resources.DepotDownloaderFailed,
                                                   proc.ExitCode,
                                                   string.Join(Environment.NewLine, parser.LastLines)));
                }
            }
        }

        /// <summary>
        /// DepotDownloader writes in its console's code page: UTF-8 on Linux, but on Windows the
        /// OEM code page (437 on an English Windows, where the QR code's \u2588 is the single
        /// byte 0xDB). A line that isn't valid UTF-8 is read in that code page instead.
        /// </summary>
        /// <param name="bytes">One line of output, without the newline</param>
        /// <param name="oem">The Windows OEM code page, or null to fall back to ASCII plus the block characters</param>
        public static string DecodeLine(byte[] bytes, System.Text.Encoding? oem)
        {
            try
            {
                return StrictUtf8.GetString(bytes);
            }
            catch (System.Text.DecoderFallbackException)
            {
            }
            if (oem != null)
            {
                return oem.GetString(bytes);
            }
            // The block characters are at the same place in every DOS code page
            return new string(bytes.Select(b => b < 0x80 ? (char)b
                                              : b == 0xDB ? '\u2588'
                                              : b == 0xDC ? '\u2584'
                                              : b == 0xDF ? '\u2580'
                                              : '?')
                                   .ToArray());
        }

        private static readonly System.Text.Encoding StrictUtf8 = new System.Text.UTF8Encoding(false, true);

        /// <summary>
        /// The code page a new console gets on this Windows (GetOEMCP, which follows the
        /// "use Unicode UTF-8" setting), or null elsewhere or if it isn't available
        /// </summary>
        [ExcludeFromCodeCoverage]
        public static System.Text.Encoding? WindowsOemEncoding()
        {
            if (!Platform.IsWindows)
            {
                return null;
            }
            try
            {
                #if NET5_0_OR_GREATER
                System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
                #endif
                return System.Text.Encoding.GetEncoding((int)GetOEMCP());
            }
            catch (Exception exc)
            {
                log.Warn("Can't get the OEM code page", exc);
                return null;
            }
        }

        [DllImport("kernel32.dll")]
        private static extern uint GetOEMCP();

        private static string QuoteArgument(string arg)
            => arg.Length > 0 && arg.All(c => !char.IsWhiteSpace(c) && c != '"')
                   ? arg
                   : "\"" + arg.Replace("\"", "\\\"") + "\"";

        #endregion

        private static readonly ILog log = LogManager.GetLogger(typeof(DepotDownloaderTool));
    }
}
