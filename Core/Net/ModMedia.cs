using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using log4net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using CKAN.Extensions;
using CKAN.Games;
using CKAN.IO;
using CKAN.Versioning;

namespace CKAN
{
    /// <summary>CWAN fork: what changed in one version of a mod, as plain text</summary>
    public sealed class ModChangeNote
    {
        public ModChangeNote(ModuleVersion version, string text)
        {
            Version = version;
            Text    = text;
        }

        public ModuleVersion Version { get; }

        /// <summary>Lines split by \n</summary>
        public string        Text    { get; }
    }

    /// <summary>
    /// CWAN fork (D47): a mod's icon, screenshots and release notes, as listed in the media index
    /// </summary>
    public sealed class ModMediaEntry
    {
        public ModMediaEntry(Uri?                          icon,
                             IReadOnlyList<Uri>            screenshots,
                             IReadOnlyList<ModChangeNote>? changes = null)
        {
            Icon        = icon;
            Screenshots = screenshots;
            Changes     = changes ?? Array.Empty<ModChangeNote>();
        }

        /// <summary>128×128 PNG, or null</summary>
        public Uri?              Icon        { get; }

        /// <summary>Up to 5 JPEGs, best first</summary>
        public IReadOnlyList<Uri> Screenshots { get; }

        /// <summary>Release notes, in the index's order (newest first)</summary>
        public IReadOnlyList<ModChangeNote> Changes { get; }
    }

    /// <summary>
    /// CWAN fork (D47): icons and screenshots for mods, from a media index (index.json) keyed
    /// by mod identifier, so they don't depend on catalog metadata or on which version is installed.
    /// The index and the images are cached on disk; image names are content hashes, so a cached
    /// file never goes stale. Nothing here throws on network or file errors: without images,
    /// mods simply show none.
    /// </summary>
    public sealed class ModMedia
    {
        /// <summary>
        /// The shared media index for a game, or null if the game has none
        /// </summary>
        public static ModMedia? ForGame(IGame game)
            => game is IModMediaGame g
                   ? shared.GetOrAdd(g.ModMediaIndexUrl,
                                     url => new ModMedia(url, Path.Combine(CKANPathUtils.AppDataPath,
                                                                           "media", game.ShortName)))
                   : null;

        /// <param name="indexUrl">Where index.json is; image paths in it are relative to it</param>
        /// <param name="cacheDir">Folder for the cached index and images</param>
        /// <param name="download">Downloads a URL to a file, throwing on failure; for tests</param>
        public ModMedia(Uri                  indexUrl,
                        string               cacheDir,
                        Action<Uri, string>? download = null)
        {
            IndexUrl      = indexUrl;
            this.cacheDir = cacheDir;
            this.download = download ?? ((url, path) => Net.Download(url, out _, null, path));
            baseUrl       = new Uri(indexUrl, ".");
        }

        public Uri IndexUrl { get; }

        /// <summary>
        /// Raised (on a background thread) when the images to show may have changed:
        /// a refresh brought a different index, or images that failed before can be tried again
        /// </summary>
        public event Action? IndexChanged;

        /// <summary>The images of a mod, or null if it has none</summary>
        public ModMediaEntry? For(string identifier)
        {
            LoadCached();
            return entries.TryGetValue(identifier, out var e) ? e : null;
        }

        /// <summary>
        /// Read the index saved by the last refresh, once
        /// </summary>
        public void LoadCached()
        {
            if (!loadedCache)
            {
                // Not the refresh lock, so the GUI never waits for an index download
                lock (cacheLock)
                {
                    if (!loadedCache)
                    {
                        try
                        {
                            if (File.Exists(IndexPath)
                                && File.ReadAllText(IndexPath) is var json
                                && Parse(json, IndexUrl) is { } parsed)
                            {
                                entries     = parsed;
                                entriesJson = json;
                            }
                        }
                        catch (Exception exc)
                        {
                            log.Warn($"Can't read {IndexPath}", exc);
                        }
                        loadedCache = true;
                    }
                }
            }
        }

        /// <summary>
        /// Download the index. On success it's saved, cached images it no longer lists are
        /// deleted, images that failed to download may be tried again, and
        /// <see cref="IndexChanged"/> is raised if any of that matters.
        /// </summary>
        /// <returns>true if the index changed</returns>
        public bool Refresh()
        {
            LoadCached();
            bool changed, retry;
            lock (refreshLock)
            {
                var part = IndexPath + ".part";
                try
                {
                    Directory.CreateDirectory(cacheDir);
                    download(IndexUrl, part);
                    var json = File.ReadAllText(part);
                    if (Parse(json, IndexUrl) is not { } parsed)
                    {
                        log.WarnFormat("Ignoring a malformed media index from {0}", IndexUrl);
                        return false;
                    }
                    // Compared with what's in use, not with the file: another CWAN may have
                    // written the file, or reading it may have failed at start
                    changed = json != entriesJson;
                    if (changed)
                    {
                        entries     = parsed;
                        entriesJson = json;
                    }
                    SaveIndex(json);
                    Prune(parsed);
                    // We're online, so images that failed before get another chance
                    retry = !failed.IsEmpty;
                    failed.Clear();
                }
                catch (Exception exc)
                {
                    // Expected offline; the saved index stays in use
                    log.InfoFormat("Can't refresh the media index {0}: {1}", IndexUrl, exc.Message);
                    return false;
                }
                finally
                {
                    TryDelete(part);
                }
            }
            if (changed || retry)
            {
                IndexChanged?.Invoke();
            }
            return changed;
        }

        /// <summary>
        /// Forget a cached image that turned out to be unreadable (e.g. a damaged download),
        /// so it's downloaded again in the next session
        /// </summary>
        public void Discard(Uri imageUrl)
        {
            if (CachePathOf(imageUrl) is string path)
            {
                log.WarnFormat("Discarding unreadable cached image {0}", path);
                failed[imageUrl] = true;
                TryDelete(path);
            }
        }

        /// <summary>
        /// The cached file for an image, downloading it first if needed.
        /// A download that fails isn't tried again until the client restarts.
        /// </summary>
        /// <returns>Path of the file, or null if it's not available</returns>
        public string? Fetch(Uri imageUrl)
        {
            if (CachePathOf(imageUrl) is not string dest)
            {
                return null;
            }
            if (File.Exists(dest))
            {
                return dest;
            }
            if (failed.ContainsKey(imageUrl))
            {
                return null;
            }
            var job = inFlight.GetOrAdd(imageUrl,
                                        url => new Lazy<string?>(() => DownloadImage(url, dest)));
            try
            {
                return job.Value;
            }
            finally
            {
                inFlight.TryRemove(imageUrl, out _);
            }
        }

        /// <summary>
        /// Where an image from this index is cached, or null if the URL isn't one of its images
        /// </summary>
        public string? CachePathOf(Uri imageUrl)
            => imageUrl.AbsoluteUri.StartsWith(baseUrl.AbsoluteUri, StringComparison.Ordinal)
               && imageUrl.Query.Length == 0
               && imageUrl.Fragment.Length == 0
               && ImagePath.Match(imageUrl.AbsoluteUri.Substring(baseUrl.AbsoluteUri.Length))
                  is { Success: true } m
                   ? Path.Combine(cacheDir, m.Groups["id"].Value, m.Groups["file"].Value)
                   : null;

        /// <summary>
        /// Read an index. Entries that break the rules are skipped, so one bad entry
        /// never costs the others their images.
        /// </summary>
        /// <returns>Images by identifier, or null if this isn't an index at all</returns>
        public static IReadOnlyDictionary<string, ModMediaEntry>? Parse(string json, Uri indexUrl)
        {
            JObject? root;
            try
            {
                root = JsonConvert.DeserializeObject<JObject>(json);
            }
            catch (JsonException exc)
            {
                log.Warn("Can't parse the media index", exc);
                return null;
            }
            if (root?["mods"] is not JObject mods)
            {
                return null;
            }
            var result = new Dictionary<string, ModMediaEntry>();
            foreach (var prop in mods.Properties())
            {
                if (!Identifier.IsMatch(prop.Name) || prop.Value is not JObject mod)
                {
                    log.WarnFormat("Skipping media index entry {0}", prop.Name);
                    continue;
                }
                var icon = mod["icon"] is JValue { Value: string iconPath }
                           && ImageUrl(indexUrl, prop.Name, iconPath, true) is Uri iconUrl
                               ? iconUrl
                               : null;
                var shots = (mod["screenshots"] as JArray ?? new JArray())
                                .OfType<JValue>()
                                .Select(v => v.Value is string shotPath
                                                 ? ImageUrl(indexUrl, prop.Name, shotPath, false)
                                                 : null)
                                .OfType<Uri>()
                                .Take(MaxScreenshots)
                                .ToList();
                var changes = (mod["changes"] as JArray ?? new JArray())
                                  .OfType<JObject>()
                                  .Select(ChangeNote)
                                  .OfType<ModChangeNote>()
                                  .GroupBy(n => n.Version.ToString())
                                  .Select(g => g.First())
                                  .Take(MaxChanges)
                                  .ToList();
                if (icon != null || shots.Count > 0 || changes.Count > 0)
                {
                    result[prop.Name] = new ModMediaEntry(icon, shots, changes);
                }
            }
            return result;
        }

        /// <summary>Screenshots shown per mod (D47)</summary>
        public const int MaxScreenshots = 5;

        /// <summary>Release notes kept per mod; looser than the indexer's, so it can be tuned alone</summary>
        public const int MaxChanges = 10;

        /// <summary>Longest release note, in characters</summary>
        public const int MaxChangeChars = 4000;

        /// <summary>Largest image file accepted, in bytes</summary>
        public const long MaxImageBytes = 2 * 1024 * 1024;

        /// <summary>
        /// Largest width or height accepted, so a small file can't decode to gigabytes.
        /// The indexer makes 128 px icons and screenshots up to 1280 px wide.
        /// </summary>
        public const int MaxImageSide = 4096;

        private static Uri? ImageUrl(Uri indexUrl, string identifier, string path, bool icon)
            => ImagePath.Match(path) is { Success: true } m
               && m.Groups["id"].Value == identifier
               && m.Groups["file"].Value.StartsWith("icon-") == icon
                   ? new Uri(new Uri(indexUrl, "."), path)
                   : null;

        // A note that breaks the rules is skipped, like a bad image path
        private static ModChangeNote? ChangeNote(JObject o)
        {
            if (o["version"] is not JValue { Value: string version }
                || version.Length is < 1 or > 64
                || o["text"] is not JValue { Value: string raw })
            {
                return null;
            }
            // No control characters but the line breaks, and nothing that reorders the text
            var text = new string(raw.Replace("\r\n", "\n")
                                     .Replace('\r', '\n')
                                     .Where(c => c == '\n'
                                                 || !(char.IsControl(c)
                                                      || c is (>= '\u2028' and <= '\u202E')
                                                           or (>= '\u2066' and <= '\u2069')))
                                     .ToArray())
                           .Trim();
            if (text.Length > MaxChangeChars)
            {
                text = text.Substring(0, MaxChangeChars);
            }
            if (text.Length == 0)
            {
                return null;
            }
            try
            {
                return new ModChangeNote(new ModuleVersion(version), text);
            }
            catch (FormatException)
            {
                return null;
            }
        }

        private string? DownloadImage(Uri url, string dest)
        {
            var part = dest + ".part";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                download(url, part);
                if (new FileInfo(part).Length > MaxImageBytes
                    || !HasRightMagic(part, dest)
                    || ImageSize(part) is not { } size
                    || size.width > MaxImageSide || size.height > MaxImageSide)
                {
                    log.WarnFormat("Ignoring {0}: too big or not the expected image type", url);
                    failed[url] = true;
                    return null;
                }
                if (!File.Exists(dest))
                {
                    File.Move(part, dest);
                }
                return dest;
            }
            catch (Exception exc)
            {
                log.InfoFormat("Can't download {0}: {1}", url, exc.Message);
                failed[url] = true;
                return File.Exists(dest) ? dest : null;
            }
            finally
            {
                TryDelete(part);
            }
        }

        private void SaveIndex(string json)
        {
            try
            {
                if (!File.Exists(IndexPath) || File.ReadAllText(IndexPath) != json)
                {
                    json.WriteThroughTo(IndexPath);
                }
            }
            catch (Exception exc)
            {
                // E.g. another CWAN is writing it; the index in memory is still right
                log.InfoFormat("Can't save {0}: {1}", IndexPath, exc.Message);
            }
        }

        /// <summary>
        /// Width and height from a PNG or JPEG header, without decoding the image,
        /// or null if the header can't be read
        /// </summary>
        public static (int width, int height)? ImageSize(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                using (var reader = new BinaryReader(stream))
                {
                    var head = reader.ReadBytes(8);
                    if (head.SequenceEqual(PngMagic))
                    {
                        // Length, "IHDR", then width and height, big-endian
                        reader.ReadBytes(4);
                        return reader.ReadBytes(4).SequenceEqual(Ihdr)
                                   ? (BigEndian(reader.ReadBytes(4)), BigEndian(reader.ReadBytes(4)))
                                   : null;
                    }
                    if (head.Length >= 2 && head[0] == 0xFF && head[1] == 0xD8)
                    {
                        // Walk the segments to the frame header (SOFn)
                        stream.Position = 2;
                        while (stream.Position + 4 <= stream.Length)
                        {
                            if (reader.ReadByte() != 0xFF)
                            {
                                return null;
                            }
                            var marker = reader.ReadByte();
                            if (marker == 0xFF || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
                            {
                                // Fill byte or a marker without a length
                                if (marker == 0xFF)
                                {
                                    stream.Position--;
                                }
                                continue;
                            }
                            var length = BigEndian(reader.ReadBytes(2));
                            if (length < 2)
                            {
                                return null;
                            }
                            if (marker >= 0xC0 && marker <= 0xCF
                                && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                            {
                                // Precision, then height and width
                                reader.ReadByte();
                                var height = BigEndian(reader.ReadBytes(2));
                                var width  = BigEndian(reader.ReadBytes(2));
                                return (width, height);
                            }
                            stream.Position += length - 2;
                        }
                    }
                    return null;
                }
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static int BigEndian(byte[] bytes)
            => bytes.Aggregate(0, (n, b) => (n << 8) | b);

        private static bool HasRightMagic(string path, string dest)
        {
            var magic = dest.EndsWith(".png", StringComparison.Ordinal) ? PngMagic : JpegMagic;
            var buf = new byte[magic.Length];
            using (var stream = File.OpenRead(path))
            {
                return stream.Read(buf, 0, buf.Length) == buf.Length
                       && buf.SequenceEqual(magic);
            }
        }

        /// <summary>
        /// Delete cached images the index doesn't list, and leftovers of interrupted downloads.
        /// Only files named like ours are touched.
        /// </summary>
        private void Prune(IReadOnlyDictionary<string, ModMediaEntry> index)
        {
            try
            {
                PruneFiles(index);
            }
            catch (Exception exc)
            {
                log.InfoFormat("Can't prune {0}: {1}", cacheDir, exc.Message);
            }
        }

        private void PruneFiles(IReadOnlyDictionary<string, ModMediaEntry> index)
        {
            var keep = new HashSet<string>(index.Values
                                                .SelectMany(e => e.Icon is Uri icon
                                                                     ? e.Screenshots.Append(icon)
                                                                     : e.Screenshots)
                                                .Select(CachePathOf)
                                                .OfType<string>(),
                                           Platform.PathComparer);
            foreach (var dir in Directory.EnumerateDirectories(cacheDir))
            {
                if (!Identifier.IsMatch(Path.GetFileName(dir)))
                {
                    continue;
                }
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    var name = Path.GetFileName(file);
                    if ((FileName.IsMatch(name) && !keep.Contains(file))
                        || (name.EndsWith(".part", StringComparison.Ordinal)
                            && !inFlight.Keys.Any(u => CachePathOf(u) + ".part" == file)))
                    {
                        TryDelete(file);
                    }
                }
                if (!Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    try
                    {
                        Directory.Delete(dir);
                    }
                    catch
                    {
                    }
                }
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception exc)
            {
                // E.g. open in another program on Windows; it goes next time
                log.DebugFormat("Can't delete {0}: {1}", path, exc.Message);
            }
        }

        private string IndexPath => Path.Combine(cacheDir, "index.json");

        // CKAN's identifier rule, so never "." or ".."
        private static readonly Regex Identifier = new Regex(@"^[A-Za-z0-9][A-Za-z0-9-]+\z",
                                                             RegexOptions.Compiled);
        private static readonly Regex FileName   = new Regex(@"^(icon-[0-9a-f]{12}\.png|[0-9a-f]{12}\.jpg)\z",
                                                             RegexOptions.Compiled);
        private static readonly Regex ImagePath  = new Regex(@"^(?<id>[A-Za-z0-9][A-Za-z0-9-]+)/(?<file>icon-[0-9a-f]{12}\.png|[0-9a-f]{12}\.jpg)\z",
                                                             RegexOptions.Compiled);

        private static readonly byte[] PngMagic  = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        private static readonly byte[] JpegMagic = { 0xFF, 0xD8, 0xFF };
        private static readonly byte[] Ihdr      = { 0x49, 0x48, 0x44, 0x52 };

        private readonly string              cacheDir;
        private readonly Uri                 baseUrl;
        private readonly Action<Uri, string> download;
        private readonly object              refreshLock = new object();
        private readonly object              cacheLock   = new object();
        private volatile bool                loadedCache;
        // The text entries came from, to tell whether a refresh changed anything
        private volatile string?             entriesJson;
        private volatile IReadOnlyDictionary<string, ModMediaEntry> entries
            = new Dictionary<string, ModMediaEntry>();
        private readonly ConcurrentDictionary<Uri, bool>            failed   = new ConcurrentDictionary<Uri, bool>();
        private readonly ConcurrentDictionary<Uri, Lazy<string?>>   inFlight = new ConcurrentDictionary<Uri, Lazy<string?>>();

        private static readonly ConcurrentDictionary<Uri, ModMedia> shared = new ConcurrentDictionary<Uri, ModMedia>();
        private static readonly ILog log = LogManager.GetLogger(typeof(ModMedia));
    }
}
