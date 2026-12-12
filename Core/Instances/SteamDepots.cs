using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using log4net;
using Newtonsoft.Json;

using CKAN.Extensions;
using CKAN.Games;
using CKAN.IO;
using CKAN.Versioning;

namespace CKAN.Instances
{
    /// <summary>
    /// CWAN fork (D32): a game build that can be downloaded from Steam by its depot manifest.
    /// One entry of the catalog's steam-depots.json.
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public sealed class SteamDepotBuild
    {
        [JsonProperty("version")]
        public string? Version { get; set; }

        [JsonProperty("buildHash")]
        public string? BuildHash { get; set; }

        [JsonProperty("steamBuildId")]
        public ulong? SteamBuildId { get; set; }

        /// <summary>Depot id → manifest id</summary>
        [JsonProperty("depots")]
        public Dictionary<string, string> Depots { get; set; } = new Dictionary<string, string>();

        /// <summary>
        /// Whether ModdingToolkit can keep this build's saves apart from the Steam game's.
        /// Builds without it are never offered.
        /// </summary>
        [JsonProperty("saveIsolation")]
        public bool SaveIsolation { get; set; }

        [JsonProperty("date", NullValueHandling = NullValueHandling.Ignore)]
        public string? Date { get; set; }

        public GameVersion? GameVersion
            => Version != null && Versioning.GameVersion.TryParse(Version, out GameVersion? v) ? v : null;

        public string? ManifestFor(string depotId)
            => Depots.TryGetValue(depotId, out string? m) ? m : null;

        public string Description => GameSource.DescribeVersion(Version, BuildHash);
    }

    /// <summary>
    /// CWAN fork (D32): the builds of a game that CWAN can download from Steam
    /// </summary>
    public static class SteamDepots
    {
        /// <summary>
        /// Parse steam-depots.json. Anything malformed gives an empty list:
        /// old builds are an extra, never a reason to fail.
        /// </summary>
        public static IReadOnlyList<SteamDepotBuild> Parse(string json)
        {
            try
            {
                return JsonConvert.DeserializeObject<List<SteamDepotBuild>>(json)
                       ?? new List<SteamDepotBuild>();
            }
            catch (JsonException exc)
            {
                log.Warn("Can't read steam-depots.json", exc);
                return Array.Empty<SteamDepotBuild>();
            }
        }

        /// <summary>
        /// The builds a player can get a copy of: in the game's depot and with separate saves,
        /// newest first
        /// </summary>
        public static IReadOnlyList<SteamDepotBuild> Offered(IEnumerable<SteamDepotBuild> builds,
                                                             ICopyBasedGame             game)
            => builds.Where(b => b.SaveIsolation
                                 && b.GameVersion != null
                                 && b.ManifestFor(game.SteamDepotId.ToString()) != null)
                     .OrderByDescending(b => b.GameVersion)
                     .ToList();

        /// <summary>
        /// Download the list, falling back to the copy from the last download.
        /// Returns an empty list if neither is there.
        /// </summary>
        public static IReadOnlyList<SteamDepotBuild> Load(ICopyBasedGame game, string? userAgent)
        {
            var cached = Path.Combine(CKANPathUtils.AppDataPath, $"steam-depots-{game.SteamAppId}.json");
            if (game.SteamDepotsUrl is Uri url)
            {
                try
                {
                    if (Net.DownloadText(url, userAgent) is string json
                        && Parse(json).Count > 0)
                    {
                        new FileInfo(cached).Directory?.Create();
                        json.WriteThroughTo(cached);
                        return Parse(json);
                    }
                }
                catch (Exception exc)
                {
                    // Expected offline; the last download is used instead
                    log.InfoFormat("Can't download {0}: {1}", url, exc.Message);
                }
            }
            return File.Exists(cached) ? Parse(File.ReadAllText(cached))
                                       : Array.Empty<SteamDepotBuild>();
        }

        /// <summary>
        /// For InstanceUpgrader.Upgrade: true for a rollback whose game files CWAN can
        /// download again, so only those are deleted (D14, D32)
        /// </summary>
        public static Func<RollbackInfo, bool> Redownloadable(ICopyBasedGame game, string? userAgent)
            => Redownloadable(Load(game, userAgent), game);

        /// <summary>
        /// True for a rollback of a build in this list that CWAN offers
        /// </summary>
        public static Func<RollbackInfo, bool> Redownloadable(IEnumerable<SteamDepotBuild> builds,
                                                              ICopyBasedGame              game)
        {
            var offered = Offered(builds, game);
            var depot   = game.SteamDepotId.ToString();
            return rb => offered.Any(b => (rb.SteamManifest != null
                                           && b.ManifestFor(depot) == rb.SteamManifest)
                                          || (rb.Version != null && rb.BuildHash != null
                                              && b.Version == rb.Version
                                              && b.BuildHash == rb.BuildHash));
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(SteamDepots));
    }
}
