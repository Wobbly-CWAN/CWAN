using System;
using System.IO;

using log4net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using CKAN.Extensions;
using CKAN.IO;

namespace CKAN
{
    /// <summary>
    /// CWAN fork: a release newer than the one that's running
    /// </summary>
    public sealed class VersionNotice
    {
        internal VersionNotice(ClientRelease version, string text, Uri page, bool serious)
        {
            Version = version;
            Text    = text;
            Page    = page;
            Serious = serious;
        }

        public ClientRelease Version { get; }

        /// <summary>One sentence about it, may be empty</summary>
        public string        Text    { get; }

        /// <summary>Where to download it</summary>
        public Uri           Page    { get; }

        /// <summary>The running release has a problem that this one doesn't</summary>
        public bool          Serious { get; }
    }

    /// <summary>
    /// CWAN fork: what client-version.json in the catalog repository says about new releases.
    /// The last good download is kept on disk. Nothing here throws on network or file errors:
    /// without the file, no new release is reported.
    /// </summary>
    public sealed class VersionCheck
    {
        public static readonly Uri FileUrl =
            new Uri("https://raw.githubusercontent.com/Wobbly-CWAN/CWAN-meta/main/client-version.json");

        /// <summary>
        /// The check for this player, shared by all their game folders
        /// </summary>
        public static VersionCheck Default(string? userAgent)
            => new VersionCheck(Path.Combine(CKANPathUtils.AppDataPath, "client-version.json"),
                                Path.Combine(CKANPathUtils.AppDataPath, "client-version-skipped.txt"),
                                ClientRelease.Running,
                                () => Net.DownloadText(FileUrl, userAgent, timeout: DownloadTimeoutMs));

        /// <param name="cachePath">Where to keep the last download</param>
        /// <param name="skippedPath">Where to keep the version the player skipped</param>
        /// <param name="running">The release that's running, null in a development build</param>
        /// <param name="download">Downloads client-version.json, throwing on failure</param>
        public VersionCheck(string         cachePath,
                            string         skippedPath,
                            ClientRelease? running,
                            Func<string?>  download)
        {
            this.cachePath   = cachePath;
            this.skippedPath = skippedPath;
            Running          = running;
            this.download    = download;
        }

        /// <summary>The release that's running, null in a development build</summary>
        public ClientRelease? Running { get; }

        /// <summary>The newest release according to the file, null if nothing is known</summary>
        public ClientRelease? Latest => Contents().file?.Version;

        /// <summary>The release newer than this one, whether the player skipped it or not</summary>
        public VersionNotice? Available => NoticeFor(Contents().file);

        /// <summary>The release to tell the player about</summary>
        public VersionNotice? Notice
        {
            get
            {
                var (file, skipped) = Contents();
                return NoticeFor(file) is { } notice
                       && (notice.Serious
                           || skipped == null
                           || skipped.CompareTo(notice.Version) < 0)
                           ? notice
                           : null;
            }
        }

        /// <summary>Where to download CWAN</summary>
        public Uri Page => Contents().file?.Page ?? new Uri(AutoUpdate.ReleasesURL);

        /// <summary>
        /// Download the file. A failed or malformed download keeps what we have.
        /// </summary>
        /// <param name="force">Download even if that worked in the last 24 hours</param>
        /// <returns>true if the file is loaded and fresh</returns>
        public bool Refresh(bool force = false)
        {
            lock (refreshLock)
            {
                if (!force && DateTime.UtcNow - lastDownload < maxAge)
                {
                    return true;
                }
                try
                {
                    if (download() is not string json
                        || Parse(json) is not { } parsed)
                    {
                        log.InfoFormat("Nothing usable at {0}", FileUrl);
                        return false;
                    }
                    lock (contentsLock)
                    {
                        LoadOnce();
                        file = parsed;
                    }
                    lastDownload = DateTime.UtcNow;
                    Write(json, cachePath);
                    return true;
                }
                catch (Exception exc)
                {
                    // Expected offline; the last download stays in use
                    log.InfoFormat("Can't check for a new CWAN at {0}: {1}", FileUrl, exc.Message);
                    return false;
                }
            }
        }

        /// <summary>Don't tell the player about this release again, unless it's serious</summary>
        public void Skip(VersionNotice notice)
        {
            lock (contentsLock)
            {
                LoadOnce();
                skipped = notice.Version;
            }
            Write(notice.Version.ToString(), skippedPath);
        }

        private VersionNotice? NoticeFor(VersionFile? latest)
        {
            if (Running == null
                || latest == null
                || latest.Version.CompareTo(Running) <= 0)
            {
                return null;
            }
            var serious = latest.FixedIn != null && Running.CompareTo(latest.FixedIn) < 0;
            return new VersionNotice(latest.Version,
                                     serious && latest.Problem.Length > 0 ? latest.Problem
                                                                          : latest.WhatsNew,
                                     latest.Page,
                                     serious);
        }

        private (VersionFile? file, ClientRelease? skipped) Contents()
        {
            lock (contentsLock)
            {
                LoadOnce();
                return (file, skipped);
            }
        }

        // Only call while holding contentsLock
        private void LoadOnce()
        {
            if (!loaded)
            {
                loaded  = true;
                file    = Read(cachePath) is string json ? Parse(json) : null;
                skipped = ClientRelease.Parse(Read(skippedPath));
            }
        }

        private static string? Read(string path)
        {
            try
            {
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch (Exception exc)
            {
                log.Warn($"Can't read {path}", exc);
                return null;
            }
        }

        private static void Write(string contents, string path)
        {
            try
            {
                if (Path.GetDirectoryName(path) is { Length: > 0 } dir)
                {
                    Directory.CreateDirectory(dir);
                }
                contents.WriteThroughTo(path);
            }
            catch (Exception exc)
            {
                log.Warn($"Can't save {path}", exc);
            }
        }

        /// <returns>The file's contents, or null if this isn't a file we understand</returns>
        private static VersionFile? Parse(string json)
        {
            try
            {
                if (JsonConvert.DeserializeObject<JObject>(json, parseSettings) is not { } root
                    || root["spec"] is not JValue { Value: long spec } || spec != 1
                    || ClientRelease.Parse(StringOf(root["version"])) is not { } version)
                {
                    return null;
                }
                var serious = root["serious"] as JObject;
                var fixedIn = ClientRelease.Parse(StringOf(serious?["fixed_in"]));
                if (fixedIn != null && fixedIn.CompareTo(version) > 0)
                {
                    fixedIn = null;
                }
                return new VersionFile(version,
                                       Sentence(root["whats_new"]),
                                       Uri.TryCreate(StringOf(root["page"]), UriKind.Absolute, out Uri? page)
                                           && page.Scheme == Uri.UriSchemeHttps
                                               ? page
                                               : new Uri(AutoUpdate.ReleasesURL),
                                       fixedIn,
                                       fixedIn == null ? "" : Sentence(serious?["problem"]));
            }
            catch (Exception exc)
            {
                log.Warn("Can't parse client-version.json", exc);
                return null;
            }
        }

        private static string? StringOf(JToken? token)
            => token is JValue { Value: string s } ? s : null;

        // One line of at most 200 characters
        private static string Sentence(JToken? token)
        {
            var text = (StringOf(token) ?? "").Replace("\r\n", " ")
                                              .Replace('\r', ' ')
                                              .Replace('\n', ' ')
                                              .Trim();
            return text.Length <= maxSentence
                       ? text
                       : text.Substring(0, char.IsHighSurrogate(text[maxSentence - 1])
                                               ? maxSentence - 1
                                               : maxSentence)
                             .TrimEnd();
        }

        private sealed class VersionFile
        {
            public VersionFile(ClientRelease  version,
                               string         whatsNew,
                               Uri            page,
                               ClientRelease? fixedIn,
                               string         problem)
            {
                Version  = version;
                WhatsNew = whatsNew;
                Page     = page;
                FixedIn  = fixedIn;
                Problem  = problem;
            }

            public ClientRelease  Version  { get; }
            public string         WhatsNew { get; }
            public Uri            Page     { get; }
            public ClientRelease? FixedIn  { get; }
            public string         Problem  { get; }
        }

        private const int DownloadTimeoutMs = 15000;
        private const int maxSentence       = 200;
        private static readonly TimeSpan maxAge = TimeSpan.FromHours(24);

        private static readonly JsonSerializerSettings parseSettings = new JsonSerializerSettings()
        {
            DateParseHandling = DateParseHandling.None,
        };

        private static readonly ILog log = LogManager.GetLogger(typeof(VersionCheck));

        private readonly string        cachePath;
        private readonly string        skippedPath;
        private readonly Func<string?> download;

        // Two locks, so that reading the properties never waits for a download
        private readonly object refreshLock  = new object();
        private readonly object contentsLock = new object();

        private DateTime       lastDownload;
        private bool           loaded;
        private VersionFile?   file;
        private ClientRelease? skipped;
    }
}
