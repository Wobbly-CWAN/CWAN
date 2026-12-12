using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using log4net;

namespace CKAN.IO
{
    /// <summary>
    /// CWAN fork: what's needed to start a Windows game copy under Proton the way Steam does,
    /// but from a folder Steam doesn't manage. Found from the game's own Proton prefix,
    /// so the game must have been started from Steam once.
    /// </summary>
    public sealed class ProtonSetup
    {
        public ProtonSetup(string steamRoot, string[] appsPaths, string compatDataPath,
                           string protonDir, string? runtimeDir, ulong appId)
        {
            SteamRoot      = steamRoot;
            AppsPaths      = appsPaths;
            CompatDataPath = compatDataPath;
            ProtonDir      = protonDir;
            RuntimeDir     = runtimeDir;
            AppId          = appId;
        }

        public readonly string   SteamRoot;
        public readonly string[] AppsPaths;
        public readonly string   CompatDataPath;
        public readonly string   ProtonDir;

        /// <summary>The Steam Linux Runtime folder Proton asks for, or null for an old Proton that runs without one</summary>
        public readonly string?  RuntimeDir;
        public readonly ulong    AppId;

        public string PrefixPath => Path.Combine(CompatDataPath, "pfx");
    }

    /// <summary>
    /// CWAN fork: starts a copy of a Windows game under Proton (spike S2, route A):
    /// Steam Linux Runtime entry point, then Proton's waitforexitandrun, sharing the game's
    /// Steam prefix compatdata/&lt;appid&gt;. Both block until the game exits.
    /// </summary>
    public static class ProtonLauncher
    {
        /// <summary>
        /// The game's Proton prefix folder (compatdata/&lt;appid&gt;) in any Steam library, or null
        /// </summary>
        public static string? CompatDataPath(SteamLibrary steam, ulong appId)
            => steam.AppsPaths.Select(p => Path.Combine(p, "compatdata", appId.ToString()))
                              .FirstOrDefault(p => Directory.Exists(Path.Combine(p, "pfx")));

        /// <summary>
        /// Find Proton, its runtime and the prefix for an app, or null with the reason
        /// </summary>
        public static ProtonSetup? Find(SteamLibrary steam, ulong appId, out string? problem)
        {
            problem = null;
            if (steam.SteamRoot is not string root)
            {
                problem = Properties.Resources.ProtonNoSteam;
                return null;
            }
            if (CompatDataPath(steam, appId) is not string compat)
            {
                problem = Properties.Resources.ProtonNoPrefix;
                return null;
            }
            if ((ProtonFromConfigInfo(compat) ?? NewestProton(steam)) is not string proton)
            {
                problem = Properties.Resources.ProtonNotFound;
                return null;
            }
            var runtime = RuntimeFor(steam, proton);
            return new ProtonSetup(root, steam.AppsPaths, compat, proton, runtime, appId);
        }

        /// <summary>
        /// Command line and environment to start a game exe from a copy folder
        /// </summary>
        public static ProcessStartInfo StartInfo(ProtonSetup setup, string copyDir,
                                                 string exePath, string arguments)
        {
            var proton = Path.Combine(setup.ProtonDir, "proton");
            var psi = new ProcessStartInfo()
            {
                UseShellExecute  = false,
                WorkingDirectory = copyDir,
            };
            if (setup.RuntimeDir is string runtime)
            {
                psi.FileName  = Path.Combine(runtime, "_v2-entry-point");
                psi.Arguments = $"--verb=waitforexitandrun -- {Quote(proton)} waitforexitandrun {Quote(exePath)} {arguments}".TrimEnd();
            }
            else
            {
                psi.FileName  = proton;
                psi.Arguments = $"waitforexitandrun {Quote(exePath)} {arguments}".TrimEnd();
            }
            foreach (var kv in Environment(setup, copyDir))
            {
                psi.Environment[kv.Key] = kv.Value;
            }
            return psi;
        }

        public static IReadOnlyDictionary<string, string> Environment(ProtonSetup setup, string copyDir)
        {
            var appId = setup.AppId.ToString();
            var tools = new[] { setup.ProtonDir, setup.RuntimeDir }.OfType<string>();
            return new Dictionary<string, string>
            {
                { "STEAM_COMPAT_DATA_PATH",           setup.CompatDataPath },
                { "STEAM_COMPAT_CLIENT_INSTALL_PATH", setup.SteamRoot },
                { "STEAM_COMPAT_APP_ID",              appId },
                { "SteamAppId",                       appId },
                { "SteamGameId",                      appId },
                { "STEAM_COMPAT_INSTALL_PATH",        copyDir },
                { "STEAM_COMPAT_LIBRARY_PATHS",       string.Join(":", setup.AppsPaths) },
                { "STEAM_COMPAT_TOOL_PATHS",          string.Join(":", tools) },
                { "STEAM_COMPAT_MOUNTS",              copyDir },
                // BepInEx's doorstop is a winhttp.dll proxy; Proton appends its own overrides to this (D6)
                { "WINEDLLOVERRIDES",                 "winhttp=n,b" },
            };
        }

        /// <summary>
        /// Processes started from a game folder: Proton's launcher and Wine's game process
        /// name its exe in their command line, as a Linux path or as Wine's Z: path
        /// </summary>
        public static IEnumerable<int> ProcessesRunningFrom(string gameDir)
        {
            var unixDir = CKANPathUtils.NormalizePath(Path.GetFullPath(gameDir)) + "/";
            var wineDir = "Z:" + unixDir.Replace('/', '\\');
            if (!Directory.Exists("/proc"))
            {
                yield break;
            }
            foreach (var procDir in Directory.EnumerateDirectories("/proc"))
            {
                if (!int.TryParse(Path.GetFileName(procDir), out int pid))
                {
                    continue;
                }
                string cmdline;
                try
                {
                    cmdline = File.ReadAllText(Path.Combine(procDir, "cmdline")).Replace('\0', ' ');
                }
                catch
                {
                    // Gone already, or not ours to read
                    continue;
                }
                if (cmdline.Contains(unixDir) || cmdline.IndexOf(wineDir, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    yield return pid;
                }
            }
        }

        /// <summary>
        /// True if any process runs in the prefix. Proton's waitforexitandrun waits for all of
        /// them before starting the game, so a launch into a busy prefix would hang silently.
        /// </summary>
        [ExcludeFromCodeCoverage]
        public static bool PrefixBusy(ProtonSetup setup)
            => ProcessesUsing(setup.PrefixPath).Any();

        [ExcludeFromCodeCoverage]
        public static IEnumerable<int> ProcessesUsing(string prefixPath)
        {
            if (!Directory.Exists("/proc"))
            {
                yield break;
            }
            var want = $"WINEPREFIX={prefixPath.TrimEnd('/')}";
            foreach (var dir in Directory.EnumerateDirectories("/proc"))
            {
                if (!int.TryParse(Path.GetFileName(dir), out int pid))
                {
                    continue;
                }
                string env;
                try
                {
                    env = File.ReadAllText(Path.Combine(dir, "environ"));
                }
                catch
                {
                    // Gone, or someone else's process
                    continue;
                }
                if (env.Split('\0').Any(v => v.TrimEnd('/') == want))
                {
                    yield return pid;
                }
            }
        }

        /// <summary>
        /// The prefix records which Proton last ran it, e.g. a line
        /// ".../steamapps/common/Proton - Experimental/files/share/fonts/"
        /// </summary>
        internal static string? ProtonFromConfigInfo(string compatDataPath)
        {
            var path = Path.Combine(compatDataPath, "config_info");
            if (!File.Exists(path))
            {
                return null;
            }
            try
            {
                return File.ReadAllLines(path)
                           .Select(l => FilesDir.Match(l))
                           .Where(m => m.Success)
                           .Select(m => m.Groups["proton"].Value)
                           .FirstOrDefault(p => File.Exists(Path.Combine(p, "proton")));
            }
            catch (Exception exc)
            {
                log.Warn($"Could not read {path}", exc);
                return null;
            }
        }

        /// <summary>
        /// Fallback: Proton Experimental if installed, else the Proton folder that sorts last
        /// </summary>
        private static string? NewestProton(SteamLibrary steam)
        {
            var all = steam.AppsPaths.Select(p => Path.Combine(p, "common"))
                                     .Where(Directory.Exists)
                                     .SelectMany(Directory.EnumerateDirectories)
                                     .Where(d => Path.GetFileName(d).StartsWith("Proton")
                                                 && File.Exists(Path.Combine(d, "proton")))
                                     .ToArray();
            return all.FirstOrDefault(d => Path.GetFileName(d) == "Proton - Experimental")
                   ?? all.OrderBy(d => Path.GetFileName(d), StringComparer.Ordinal).LastOrDefault();
        }

        /// <summary>
        /// Proton's toolmanifest.vdf names the runtime it needs by app id; find that app's folder
        /// </summary>
        internal static string? RuntimeFor(SteamLibrary steam, string protonDir)
        {
            var manifest = Path.Combine(protonDir, "toolmanifest.vdf");
            if (!File.Exists(manifest)
                || RequireTool.Match(File.ReadAllText(manifest)) is not { Success: true } m)
            {
                return null;
            }
            var toolId = m.Groups["id"].Value;
            foreach (var apps in steam.AppsPaths)
            {
                var acf = Path.Combine(apps, $"appmanifest_{toolId}.acf");
                if (File.Exists(acf)
                    && InstallDir.Match(File.ReadAllText(acf)) is { Success: true } dirMatch)
                {
                    var dir = Path.Combine(apps, "common", dirMatch.Groups["dir"].Value);
                    if (File.Exists(Path.Combine(dir, "_v2-entry-point")))
                    {
                        return dir;
                    }
                }
            }
            log.WarnFormat("Proton at {0} needs Steam tool {1}, which isn't installed", protonDir, toolId);
            return null;
        }

        private static string Quote(string s) => $"\"{s}\"";

        private static readonly Regex FilesDir    = new Regex(@"^(?<proton>/.+?)/files/", RegexOptions.Compiled);
        private static readonly Regex RequireTool = new Regex("\"require_tool_appid\"\\s+\"(?<id>\\d+)\"", RegexOptions.Compiled);
        private static readonly Regex InstallDir  = new Regex("\"installdir\"\\s+\"(?<dir>[^\"]+)\"", RegexOptions.Compiled);

        private static readonly ILog log = LogManager.GetLogger(typeof(ProtonLauncher));
    }
}
