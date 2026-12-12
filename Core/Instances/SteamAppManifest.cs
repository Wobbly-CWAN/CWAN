using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using log4net;

namespace CKAN.Instances
{
    /// <summary>
    /// CWAN fork: the parts of a Steam appmanifest_&lt;appid&gt;.acf that matter for copying a game:
    /// whether Steam is in the middle of changing the files, which build is installed,
    /// and which depot manifests make it up.
    /// Parsed by hand, because ValveKeyValue turns 19-digit manifest ids into floats.
    /// </summary>
    public sealed class SteamAppManifest
    {
        /// <summary>Steam's EAppState bit for "fully installed"</summary>
        public const int FullyInstalled = 4;

        /// <summary>
        /// EAppState bits that mean Steam is changing or checking the files right now, or they're
        /// damaged: files missing (32), files corrupt (128), update running (256), update paused (512),
        /// update started (1024), uninstalling (2048), reconfiguring (65536), validating (131072),
        /// adding files (262144), preallocating (524288), downloading (1048576), staging (2097152),
        /// committing (4194304), update stopping (8388608).
        /// "Update required" (2) alone is fine: the update is queued and the files are untouched.
        /// </summary>
        public const int BusyMask = 32 | 128 | 256 | 512 | 1024 | 2048
                                    | 65536 | 131072 | 262144 | 524288
                                    | 1048576 | 2097152 | 4194304 | 8388608;

        /// <summary>Null if the manifest has no StateFlags</summary>
        public int?   StateFlags { get; private set; }
        public ulong  BuildId    { get; private set; }

        /// <summary>Depot id to manifest id, from InstalledDepots</summary>
        public IReadOnlyDictionary<string, string> DepotManifests { get; private set; }
            = new Dictionary<string, string>();

        /// <summary>
        /// True if the files are complete and Steam isn't touching them
        /// (or the manifest doesn't say)
        /// </summary>
        public bool IsFullyInstalled
            => StateFlags is not int flags
               || ((flags & FullyInstalled) != 0 && (flags & BusyMask) == 0);

        public static string PathFor(string steamAppsPath, ulong appId)
            => Path.Combine(steamAppsPath, $"appmanifest_{appId}.acf");

        public static SteamAppManifest? Read(string steamAppsPath, ulong appId)
        {
            var path = PathFor(steamAppsPath, appId);
            if (!File.Exists(path))
            {
                return null;
            }
            try
            {
                return Parse(File.ReadAllText(path));
            }
            catch (Exception exc)
            {
                log.Warn($"Could not read {path}", exc);
                return null;
            }
        }

        public static SteamAppManifest Parse(string text)
        {
            var root  = ParseKeyValues(text);
            var state = root.Values.OfType<Dictionary<string, object>>().FirstOrDefault()
                        ?? new Dictionary<string, object>();
            var depots = state.TryGetValue("InstalledDepots", out object? d)
                         && d is Dictionary<string, object> depotMap
                             ? depotMap.Where(kv => kv.Value is Dictionary<string, object> dep
                                                    && dep.ContainsKey("manifest"))
                                       .ToDictionary(kv => kv.Key,
                                                     kv => (string)((Dictionary<string, object>)kv.Value)["manifest"])
                             : new Dictionary<string, string>();
            return new SteamAppManifest()
            {
                StateFlags     = state.TryGetValue("StateFlags", out object? sf)
                                 && sf is string sfs && int.TryParse(sfs, out int flags)
                                     ? flags : null,
                BuildId        = state.TryGetValue("buildid", out object? b)
                                 && b is string bs && ulong.TryParse(bs, out ulong build)
                                     ? build : 0,
                DepotManifests = depots,
            };
        }

        /// <summary>
        /// Steam's text KeyValues: "key" "value" pairs and "key" { ... } blocks.
        /// Keys are case-insensitive, like Steam treats them.
        /// </summary>
        private static Dictionary<string, object> ParseKeyValues(string text)
        {
            var stack = new Stack<Dictionary<string, object>>();
            var cur   = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            string? pendingKey = null;
            int i = 0;
            while (i < text.Length)
            {
                var c = text[i];
                if (char.IsWhiteSpace(c))
                {
                    ++i;
                }
                else if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    while (i < text.Length && text[i] != '\n')
                    {
                        ++i;
                    }
                }
                else if (c == '{')
                {
                    var child = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                    cur[pendingKey ?? ""] = child;
                    pendingKey = null;
                    stack.Push(cur);
                    cur = child;
                    ++i;
                }
                else if (c == '}')
                {
                    if (stack.Count > 0)
                    {
                        cur = stack.Pop();
                    }
                    pendingKey = null;
                    ++i;
                }
                else
                {
                    var token = ReadToken(text, ref i);
                    if (pendingKey == null)
                    {
                        pendingKey = token;
                    }
                    else
                    {
                        cur[pendingKey] = token;
                        pendingKey = null;
                    }
                }
            }
            while (stack.Count > 0)
            {
                cur = stack.Pop();
            }
            return cur;
        }

        private static string ReadToken(string text, ref int i)
        {
            var sb = new StringBuilder();
            if (text[i] == '"')
            {
                ++i;
                while (i < text.Length && text[i] != '"')
                {
                    if (text[i] == '\\' && i + 1 < text.Length)
                    {
                        ++i;
                    }
                    sb.Append(text[i]);
                    ++i;
                }
                ++i;
            }
            else
            {
                while (i < text.Length && !char.IsWhiteSpace(text[i])
                       && text[i] != '{' && text[i] != '}' && text[i] != '"')
                {
                    sb.Append(text[i]);
                    ++i;
                }
            }
            return sb.ToString();
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(SteamAppManifest));
    }
}
