using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using log4net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using CKAN.Games;
using CKAN.Extensions;
using CKAN.IO;

namespace CKAN
{
    /// <summary>
    /// CWAN fork (D112): why a mod was taken out of the catalog
    /// </summary>
    public enum DelistReason
    {
        /// <summary>A reason this version of CWAN doesn't know</summary>
        Unknown,
        Author,
        Harmful,
    }

    /// <summary>
    /// CWAN fork (D112): a mod that was taken out of the catalog
    /// </summary>
    public sealed class DelistedMod
    {
        public DelistedMod(string identifier, DelistReason reason, string? since)
        {
            Identifier = identifier;
            Reason     = reason;
            Since      = since;
        }

        public string       Identifier { get; }
        public DelistReason Reason     { get; }
        public string?      Since      { get; }

        /// <summary>
        /// For remembering that the player was told. A new reason or date is announced again.
        /// </summary>
        public string Key => $"{Identifier}|{Reason}|{Since}";
    }

    /// <summary>
    /// CWAN fork (D112): the mods that were taken out of the catalog, from delisted.json beside it.
    /// The last good download is kept on disk. Nothing here throws on network or file errors:
    /// without the list, no mod is reported as delisted.
    /// </summary>
    public sealed class DelistedMods
    {
        /// <summary>
        /// The shared list for a game, or null if the game has none
        /// </summary>
        public static DelistedMods? ForGame(IGame game)
            => game is IDelistingGame g
                   ? shared.GetOrAdd(g.DelistedModsUrl,
                                     url => new DelistedMods(url, Path.Combine(CKANPathUtils.AppDataPath,
                                                                               $"delisted-{game.ShortName}.json")))
                   : null;

        /// <param name="url">Where delisted.json is</param>
        /// <param name="cachePath">Where to keep the last download</param>
        /// <param name="download">Downloads a URL with a user agent, throwing on failure; for tests</param>
        public DelistedMods(Uri                          url,
                            string                       cachePath,
                            Func<Uri, string?, string?>? download = null)
        {
            this.url       = url;
            this.cachePath = cachePath;
            this.download  = download ?? ((u, userAgent) => Net.DownloadText(u, userAgent, timeout: DownloadTimeoutMs));
        }

        /// <summary>
        /// Read delisted.json
        /// </summary>
        /// <returns>Delisted mods by identifier, or null if this isn't a list we understand</returns>
        public static IReadOnlyDictionary<string, DelistedMod>? Parse(string json)
        {
            try
            {
                if (JsonConvert.DeserializeObject<JObject>(json, parseSettings) is not { } root
                    || root["spec"] is not JValue { Value: long spec } || spec != 1
                    || root["mods"] is not JObject mods)
                {
                    return null;
                }
                // The command line may be given an identifier in any case
                var result = new Dictionary<string, DelistedMod>(StringComparer.OrdinalIgnoreCase);
                foreach (var prop in mods.Properties())
                {
                    if (prop.Value is JObject mod
                        && StringOf(mod["status"]) == "delisted")
                    {
                        result[prop.Name] = new DelistedMod(
                            prop.Name,
                            StringOf(mod["reason"]) switch
                            {
                                "author"  => DelistReason.Author,
                                "harmful" => DelistReason.Harmful,
                                _         => DelistReason.Unknown,
                            },
                            StringOf(mod["since"]));
                    }
                }
                return result;
            }
            catch (Exception exc)
            {
                log.Warn("Can't parse the list of delisted mods", exc);
                return null;
            }
        }

        /// <summary>
        /// Download the list. A failed or malformed download keeps the one we have.
        /// </summary>
        public void Refresh(string? userAgent)
        {
            lock (cacheLock)
            {
                lastTry = DateTime.UtcNow;
            }
            try
            {
                if (download(url, userAgent) is string json
                    && Parse(json) is { } parsed)
                {
                    lock (cacheLock)
                    {
                        entries = parsed;
                        Save(json);
                    }
                }
            }
            catch (Exception exc)
            {
                // Expected offline; the last download stays in use
                log.InfoFormat("Can't refresh the list of delisted mods from {0}: {1}", url, exc.Message);
            }
        }

        /// <summary>
        /// Download the list if that wasn't tried lately, for a CWAN that has been open for a while.
        /// Gives up waiting after a moment, so a bad connection can't hold up the caller;
        /// the download then finishes in the background.
        /// </summary>
        /// <param name="userAgent">User agent for the download</param>
        /// <param name="maxAge">Do nothing if the last try is younger than this</param>
        /// <param name="maxWait">How long the caller can wait</param>
        public void RefreshIfOld(string? userAgent, TimeSpan maxAge, TimeSpan maxWait)
        {
            lock (cacheLock)
            {
                if (DateTime.UtcNow - lastTry < maxAge)
                {
                    return;
                }
                lastTry = DateTime.UtcNow;
            }
            // Refresh doesn't throw
            Task.Run(() => Refresh(userAgent)).Wait(maxWait);
        }

        /// <summary>
        /// Whether a mod is delisted. A mod that wasn't harmful and that a repository still
        /// offers doesn't count: it was relisted, the list and the catalog were downloaded
        /// minutes apart, or its author has a repository of their own.
        /// </summary>
        public DelistedMod? Find(string                  identifier,
                                 RepositoryDataManager   repoData,
                                 IEnumerable<Repository> repos)
            => Entries.TryGetValue(identifier, out var mod)
               && (mod.Reason == DelistReason.Harmful
                   || !repoData.GetAvailableModules(repos, mod.Identifier).Any())
                   ? mod
                   : null;

        /// <summary>
        /// The installed mods that are delisted
        /// </summary>
        public IReadOnlyList<(InstalledModule mod, DelistedMod why)> Installed(Registry              registry,
                                                                               RepositoryDataManager repoData)
            => registry.InstalledModules
                       .Select(im => (mod: im, why: Find(im.identifier, repoData,
                                                         registry.Repositories.Values)))
                       .Where(pair => pair.why != null)
                       .Select(pair => (pair.mod, pair.why!))
                       .ToList();

        /// <summary>
        /// The installed mods that turned out to be harmful. Doesn't need the catalog,
        /// so it's quick enough for starting the game from a shortcut.
        /// </summary>
        public IReadOnlyList<(InstalledModule mod, DelistedMod why)> InstalledHarmful(Registry registry)
        {
            var result = new List<(InstalledModule mod, DelistedMod why)>();
            foreach (var im in registry.InstalledModules)
            {
                if (Entries.TryGetValue(im.identifier, out var why)
                    && why.Reason == DelistReason.Harmful)
                {
                    result.Add((im, why));
                }
            }
            return result;
        }

        /// <summary>
        /// The direct dependencies of a mod or modpack that can't be had:
        /// delisted and not installed. An any_of isn't looked into.
        /// </summary>
        public IReadOnlyList<(ModuleRelationshipDescriptor relationship, DelistedMod why)> Missing(
                CkanModule            module,
                Registry              registry,
                RepositoryDataManager repoData)
        {
            var installed = registry.Installed();
            return (module.depends ?? Enumerable.Empty<RelationshipDescriptor>())
                       .OfType<ModuleRelationshipDescriptor>()
                       .Where(rel => !installed.ContainsKey(rel.name))
                       .Select(rel => (relationship: rel,
                                       why: Find(rel.name, repoData, registry.Repositories.Values)))
                       .Where(pair => pair.why != null)
                       .Select(pair => (pair.relationship, pair.why!))
                       .ToList();
        }

        /// <summary>The list, read from disk the first time unless a download got here first</summary>
        private IReadOnlyDictionary<string, DelistedMod> Entries
        {
            get
            {
                lock (cacheLock)
                {
                    return entries ??= Load();
                }
            }
        }

        private IReadOnlyDictionary<string, DelistedMod> Load()
        {
            try
            {
                if (File.Exists(cachePath)
                    && Parse(File.ReadAllText(cachePath)) is { } parsed)
                {
                    return parsed;
                }
            }
            catch (Exception exc)
            {
                log.Warn($"Can't read {cachePath}", exc);
            }
            return new Dictionary<string, DelistedMod>();
        }

        private void Save(string json)
        {
            try
            {
                new FileInfo(cachePath).Directory?.Create();
                json.WriteThroughTo(cachePath);
            }
            catch (Exception exc)
            {
                // The list in memory is still right
                log.InfoFormat("Can't save {0}: {1}", cachePath, exc.Message);
            }
        }

        private static string? StringOf(JToken? token)
            => token is JValue { Value: string s } ? s : null;

        private readonly Uri                         url;
        private readonly string                      cachePath;
        private readonly Func<Uri, string?, string?> download;
        private readonly object                      cacheLock = new object();

        private IReadOnlyDictionary<string, DelistedMod>? entries;
        private DateTime                                  lastTry = DateTime.MinValue;

        private const int DownloadTimeoutMs = 15000;

        // Keep "since" as written instead of turning it into a date
        private static readonly JsonSerializerSettings parseSettings = new JsonSerializerSettings()
        {
            DateParseHandling = DateParseHandling.None,
        };

        private static readonly ConcurrentDictionary<Uri, DelistedMods> shared
            = new ConcurrentDictionary<Uri, DelistedMods>();

        private static readonly ILog log = LogManager.GetLogger(typeof(DelistedMods));
    }
}
