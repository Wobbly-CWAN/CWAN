using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using ICSharpCode.SharpZipLib.Zip;
using log4net;

using CKAN.Games.WobblyLife;

namespace CKAN.Instances
{
    /// <summary>CWAN fork: what there is of the file BepInEx needs at the first start</summary>
    internal enum UnityLibsState
    {
        /// <summary>Which file it wants can't be told, or the player brings it: hands off</summary>
        NotOurs,
        Missing,

        /// <summary>BepInEx would use it all the same, and load no mods</summary>
        Broken,
        Ready,
    }

    /// <summary>CWAN fork: <see cref="UnityLibs.Ensure"/></summary>
    internal enum UnityLibsResult
    {
        /// <summary>The mods are off, BepInEx has made its files already, or the game is in use</summary>
        NotNeeded,
        Ready,

        /// <summary>CWAN doesn't know what this file should be, so BepInEx downloads it</summary>
        LeftToLoader,

        /// <summary>It couldn't be downloaded. BepInEx tries again at the start.</summary>
        Failed,
    }

    /// <summary>
    /// CWAN fork: the zip of Unity's own libraries that BepInEx downloads at the first start
    /// with mods. It takes any file with the right name for good, whatever is in it, and
    /// waits for a stalled download for ever. So CWAN gets the file first if it knows what
    /// has to be in it, and removes a broken one. From the server BepInEx uses: we may not
    /// pass the file on ourselves.
    /// </summary>
    internal static class UnityLibs
    {
        private const string DefaultSource = "https://unity.bepinex.dev/libraries/{VERSION}.zip";

        /// <summary>
        /// Size and SHA-256 by Unity version, for <see cref="DefaultSource"/> only. A version
        /// that isn't here is left to BepInEx.
        /// </summary>
        internal static readonly Dictionary<string, (long Size, string Sha256)> Known
            = new Dictionary<string, (long Size, string Sha256)>()
            {
                { "2022.3.62", (1900589, "575E7D600F69DE8200CCF4DB700B3AE6252366C22E8C3434C860E428974518D1") },
            };

        /// <summary>For tests</summary>
        internal static Func<Uri, long, CancellationToken, byte[]> Download = Fetch;
        internal static TimeSpan StallTimeout = TimeSpan.FromSeconds(10);
        internal static TimeSpan TotalTimeout = TimeSpan.FromSeconds(30);

        /// <summary>What BepInEx would find if the game started now. Changes nothing.</summary>
        public static UnityLibsState State(string gameDir)
            => Wanted(gameDir) is Target target ? State(target) : UnityLibsState.NotOurs;

        /// <summary>
        /// Delete a broken file, so that BepInEx downloads it again. Only as long as it has
        /// made nothing from it, and never while the game may be downloading it.
        /// </summary>
        public static void RemoveBroken(string gameDir)
        {
            if (InPlaceHealth.InteropEmpty(gameDir)
                && Wanted(gameDir) is Target target
                && State(target) == UnityLibsState.Broken
                && !InUse(gameDir))
            {
                try
                {
                    log.WarnFormat("{0} is broken, deleting it", target.Path);
                    SafeFile.Delete(target.Path);
                    LoaderSwitch.OnStep("broken unity-libs deleted");
                }
                catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
                {
                    log.Warn($"Could not delete {target.Path}", exc);
                }
            }
        }

        /// <summary>
        /// Make sure that the next start finds a good file, if it needs one. Never throws for
        /// a download or a file that fails: the game starts without it, and BepInEx tries too.
        /// </summary>
        /// <param name="gameDir">A game modded in place</param>
        /// <param name="user">Told about the download</param>
        /// <param name="cancelToken">Gives up the download</param>
        public static UnityLibsResult Ensure(string            gameDir,
                                             IUser             user,
                                             CancellationToken cancelToken = default)
        {
            if (!CopyMetadata.IsInPlaceGame(gameDir)
                || !LoaderSwitch.IsInPlace(gameDir)
                || !InPlaceHealth.InteropEmpty(gameDir)
                || InUse(gameDir))
            {
                return UnityLibsResult.NotNeeded;
            }
            RemoveBroken(gameDir);
            if (Wanted(gameDir) is not Target target)
            {
                return UnityLibsResult.LeftToLoader;
            }
            if (State(target) == UnityLibsState.Ready)
            {
                return UnityLibsResult.Ready;
            }
            if (target.Url == null)
            {
                return UnityLibsResult.LeftToLoader;
            }
            try
            {
                user.RaiseMessage(Properties.Resources.NetAsyncDownloaderDownloading, target.Url);
                var contents = Download(target.Url, target.Size, cancelToken);
                if (contents.Length != target.Size || Sha256(contents) != target.Sha256)
                {
                    log.WarnFormat("{0} isn't the file it should be ({1} bytes)", target.Url, contents.Length);
                    return UnityLibsResult.Failed;
                }
                if (InUse(gameDir))
                {
                    // Started meanwhile, so BepInEx may be writing the same file
                    return UnityLibsResult.NotNeeded;
                }
                // Under another name first, then renamed
                SafeFile.Write(target.Path, contents);
                LoaderSwitch.OnStep("unity-libs in place");
                return UnityLibsResult.Ready;
            }
            catch (Exception exc) when (exc is WebException or IOException or UnauthorizedAccessException
                                            or OperationCanceledException or TimeoutException)
            {
                log.Warn($"Could not get {target.Url}", exc);
                return UnityLibsResult.Failed;
            }
        }

        private static bool InUse(string gameDir)
            => LoaderGuard.InUse(new WobblyLife(), gameDir) != null;

        private sealed class Target
        {
            public Target(string path, Uri? url, long size, string? sha256)
            {
                Path   = path;
                Url    = url;
                Size   = size;
                Sha256 = sha256;
            }

            public readonly string  Path;

            /// <summary>Null if only BepInEx may download it</summary>
            public readonly Uri?    Url;
            public readonly long    Size;
            public readonly string? Sha256;
        }

        /// <summary>
        /// The file BepInEx wants, worked out as its Il2CppInteropManager does. Null if that
        /// can't be told, or if the setting is only a file name: then the player puts the
        /// file there, and BepInEx never goes online.
        /// </summary>
        private static Target? Wanted(string gameDir)
        {
            if (Setting(gameDir) is not string setting
                || UnityVersion(gameDir) is not string version
                || !Uri.TryCreate(setting.Replace("{VERSION}", version), UriKind.Absolute, out Uri? url)
                || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps)
                || Path.GetFileName(url.AbsolutePath) is not { Length: > 0 } name)
            {
                return null;
            }
            var path = Path.Combine(gameDir, "BepInEx", "unity-libs", name);
            // Never from an address that somebody else has set
            return setting == DefaultSource && Known.TryGetValue(version, out var known)
                       ? new Target(path, url, known.Size, known.Sha256)
                       : new Target(path, null, 0, null);
        }

        /// <summary>The address in BepInEx.cfg, null if the file can't be read</summary>
        private static string? Setting(string gameDir)
        {
            var cfg = Path.Combine(gameDir, LoaderSettings.Cfg);
            try
            {
                var section = "";
                var value   = DefaultSource;
                foreach (var line in File.Exists(cfg) ? File.ReadAllLines(cfg).Select(l => l.Trim())
                                                      : Enumerable.Empty<string>())
                {
                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        section = line.Substring(1, line.Length - 2);
                    }
                    else if (section == "IL2CPP" && !line.StartsWith("#")
                             && line.Split(new char[] { '=' }, 2) is { Length: 2 } parts
                             && parts[0].Trim() == "UnityBaseLibrariesSource")
                    {
                        value = parts[1].Trim();
                    }
                }
                return value;
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not read {cfg}", exc);
                return null;
            }
        }

        /// <summary>
        /// Where BepInEx's UnityInfo looks, in its order. It tries the version of the exe
        /// last, which Windows doesn't let us read.
        /// </summary>
        private static readonly (string File, int[] Offsets)[] versionPlaces = new (string, int[])[]
        {
            ("globalgamemanagers", new int[] { 0x14, 0x30 }),
            ("data.unity3d",       new int[] { 0x12 }),
            ("mainData",           new int[] { 0x14 }),
        };

        /// <summary>The game's Unity version, e.g. 2022.3.62, null if it can't be told</summary>
        internal static string? UnityVersion(string gameDir)
        {
            foreach (var (file, offsets) in versionPlaces)
            {
                var path = Path.Combine(gameDir, "Wobbly Life_Data", file);
                try
                {
                    if (!File.Exists(path))
                    {
                        continue;
                    }
                    var start = new byte[0x60];
                    int length;
                    using (var stream = File.OpenRead(path))
                    {
                        length = stream.Read(start, 0, start.Length);
                    }
                    foreach (var offset in offsets.Where(o => o < length))
                    {
                        var text = System.Text.Encoding.ASCII.GetString(start, offset, length - offset)
                                                 .Split('\0')[0];
                        if (Regex.Match(text, @"^(\d+\.\d+\.\d+)([a-z]\d+)?$") is { Success: true } match)
                        {
                            return match.Groups[1].Value;
                        }
                    }
                }
                catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
                {
                    log.Warn($"Could not read {path}", exc);
                    return null;
                }
            }
            return null;
        }

        private static UnityLibsState State(Target target)
        {
            try
            {
                if (!File.Exists(target.Path))
                {
                    return UnityLibsState.Missing;
                }
                // A whole zip is good even if it isn't the one we know: the server may have a
                // newer one, and deleting it wouldn't help
                return (target.Sha256 != null
                        && new FileInfo(target.Path).Length == target.Size
                        && SafeFile.Sha256(target.Path) == target.Sha256)
                       || WholeZip(target.Path)
                           ? UnityLibsState.Ready
                           : UnityLibsState.Broken;
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                // In use, which says nothing about what is in it
                log.Warn($"Could not read {target.Path}", exc);
                return UnityLibsState.NotOurs;
            }
        }

        /// <summary>Whether every entry can be unpacked and there is a DLL among them</summary>
        private static bool WholeZip(string path)
        {
            // Throws here if the file can't be read, so that below it's the contents
            using (File.OpenRead(path)) { }
            try
            {
                if (!NetModuleCache.ZipValid(path, out string reason, null))
                {
                    log.InfoFormat("{0}: {1}", path, reason);
                    return false;
                }
                using (var zip = new ZipFile(path))
                {
                    return zip.Cast<ZipEntry>()
                              .Any(e => e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
                }
            }
            catch (EndOfStreamException exc)
            {
                log.Info($"{path} is cut short", exc);
                return false;
            }
        }

        private static string Sha256(byte[] contents)
        {
            using (var sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(contents)).Replace("-", "");
            }
        }

        /// <summary>
        /// Into memory, so nothing half done is ever on disk. It ends in time whatever the
        /// connection does, which <see cref="NetAsyncDownloader"/> can't promise for a server
        /// that stops answering.
        /// </summary>
        /// <param name="url">The file</param>
        /// <param name="size">How long it should be; no more than a little over it is read</param>
        /// <param name="cancelToken">Gives up</param>
        internal static byte[] Fetch(Uri url, long size, CancellationToken cancelToken)
        {
            #pragma warning disable SYSLIB0014
            var request = (HttpWebRequest)WebRequest.Create(url);
            #pragma warning restore SYSLIB0014
            request.UserAgent        = Net.UserAgentString;
            request.Timeout          = (int)StallTimeout.TotalMilliseconds;
            request.ReadWriteTimeout = (int)StallTimeout.TotalMilliseconds;
            using (var stop = CancellationTokenSource.CreateLinkedTokenSource(cancelToken))
            {
                stop.CancelAfter(TotalTimeout);
                var reading = Task.Run(() => Read(request, size));
                try
                {
                    reading.Wait(stop.Token);
                    return reading.Result;
                }
                catch (AggregateException exc) when (exc.InnerException is Exception inner)
                {
                    throw inner is WebException or IOException
                              ? inner
                              : new IOException(inner.Message, inner);
                }
                catch (OperationCanceledException)
                {
                    request.Abort();
                    cancelToken.ThrowIfCancellationRequested();
                    throw new TimeoutException($"{url} took too long");
                }
            }
        }

        private static byte[] Read(HttpWebRequest request, long size)
        {
            using (var response = request.GetResponse())
            using (var stream   = response.GetResponseStream())
            using (var result   = new MemoryStream())
            {
                var buffer = new byte[65536];
                int count;
                while (result.Length <= size && (count = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    result.Write(buffer, 0, count);
                }
                return result.ToArray();
            }
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(UnityLibs));
    }
}
