using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using log4net;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the large pictures of the mod tiles. Only what a paint asks for is loaded,
    /// on the media threads, and only so much is kept. Everything here belongs to the UI thread,
    /// except the loading itself.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    internal sealed class ModTileImages : IDisposable
    {
        /// <summary>Most pixel data kept, in bytes</summary>
        public const long DefaultLimit = 48 * 1024 * 1024;

        /// <param name="owner">The control whose thread uses the pictures</param>
        /// <param name="invalidate">Called when a picture arrived</param>
        /// <param name="limit">Most bytes of pixels to keep</param>
        /// <param name="enqueue">Runs the loading; for tests</param>
        public ModTileImages(Control         owner,
                             Action<Uri>     invalidate,
                             long            limit   = DefaultLimit,
                             Action<Action>? enqueue = null)
        {
            this.owner      = owner;
            this.invalidate = invalidate;
            this.limit      = limit;
            this.enqueue    = enqueue ?? MediaWorker.Enqueue;
        }

        /// <summary>
        /// The width screenshots are wanted at. Loads for another width are dropped, and after
        /// a change of more than one step everything is loaded again.
        /// </summary>
        public int Bucket
        {
            get => bucket;
            set
            {
                var old = bucket;
                bucket = value;
                if (old > 0 && Math.Abs(value - old) > 32)
                {
                    Clear();
                }
            }
        }

        /// <summary>Bytes of pixels held</summary>
        public long Bytes   { get; private set; }
        /// <summary>Pictures held</summary>
        public int  Count   => pictures.Count;
        /// <summary>Pictures being loaded</summary>
        public int  Pending => loading.Count;

        /// <summary>A new paint starts: what it asks for now is what's on screen</summary>
        public void BeginPaint() => ++paint;

        /// <summary>
        /// A picture if it's here; otherwise starts loading it and returns null
        /// </summary>
        /// <param name="media">The index the picture is listed in</param>
        /// <param name="url">Which picture</param>
        /// <param name="size">The box it's for</param>
        /// <param name="cover">true to fill the box exactly, false to fit inside it</param>
        public Image? Get(ModMedia media, Uri url, Size size, bool cover)
        {
            var key = (url, size, cover);
            if (pictures.TryGetValue(key, out var picture))
            {
                picture.Stamp = paint;
                return picture.Bitmap;
            }
            if (!failed.Contains(key) && loading.Add(key))
            {
                var wanted = generation;
                enqueue(() => Load(media, key, wanted));
            }
            return null;
        }

        /// <summary>Was loading it tried and given up?</summary>
        public bool Failed(Uri url, Size size, bool cover) => failed.Contains((url, size, cover));

        /// <summary>Forget everything, also what failed and what's still loading</summary>
        public void Clear()
        {
            ++generation;
            foreach (var picture in pictures.Values)
            {
                picture.Bitmap.Dispose();
            }
            pictures.Clear();
            loading.Clear();
            failed.Clear();
            Bytes = 0;
        }

        public void Dispose() => Clear();

        // On a media thread
        private void Load(ModMedia media, (Uri url, Size size, bool cover) key, int wanted)
        {
            if (generation != wanted)
            {
                return;
            }
            var (url, size, cover) = key;
            // Screenshots for a width that's gone meanwhile aren't worth loading
            var stale  = cover && size.Width != bucket;
            var bitmap = stale ? null
                       : cover ? ModMediaImages.FetchCovered(media, url, size)
                       :         ModMediaImages.FetchFitted(media, url, size);
            Util.AsyncInvoke(owner, () =>
            {
                if (generation != wanted)
                {
                    bitmap?.Dispose();
                    return;
                }
                loading.Remove(key);
                if (bitmap != null)
                {
                    Store(key, bitmap);
                }
                else if (!stale)
                {
                    failed.Add(key);
                    return;
                }
                invalidate(url);
            });
        }

        private void Store((Uri, Size, bool) key, Bitmap bitmap)
        {
            pictures[key] = new Picture(bitmap) { Stamp = paint };
            Bytes += BytesOf(bitmap);
            while (Bytes > limit)
            {
                // The one longest unseen, but never one the last paint drew
                var old = pictures.Where(kvp => kvp.Value.Stamp < paint)
                                  .OrderBy(kvp => kvp.Value.Stamp)
                                  .Select(kvp => ((Uri, Size, bool)?)kvp.Key)
                                  .FirstOrDefault();
                if (old is not { } oldKey)
                {
                    break;
                }
                Bytes -= BytesOf(pictures[oldKey].Bitmap);
                pictures[oldKey].Bitmap.Dispose();
                pictures.Remove(oldKey);
            }
            log.DebugFormat("Tile pictures: {0} held, {1} bytes, {2} loading",
                            pictures.Count, Bytes, loading.Count);
        }

        private static long BytesOf(Bitmap bitmap) => 4L * bitmap.Width * bitmap.Height;

        private sealed class Picture
        {
            public Picture(Bitmap bitmap)
            {
                Bitmap = bitmap;
            }

            public Bitmap Bitmap { get; }
            public long   Stamp  { get; set; }
        }

        private readonly Control        owner;
        private readonly Action<Uri>    invalidate;
        private readonly long           limit;
        private readonly Action<Action> enqueue;
        private long         paint;
        private volatile int generation;
        private volatile int bucket;

        private readonly Dictionary<(Uri, Size, bool), Picture> pictures = new Dictionary<(Uri, Size, bool), Picture>();
        private readonly HashSet<(Uri, Size, bool)>             loading  = new HashSet<(Uri, Size, bool)>();
        private readonly HashSet<(Uri, Size, bool)>             failed   = new HashSet<(Uri, Size, bool)>();

        private static readonly ILog log = LogManager.GetLogger(typeof(ModTileImages));
    }
}
