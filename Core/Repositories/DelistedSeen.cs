using System;
using System.Collections.Generic;
using System.IO;

using log4net;
using Newtonsoft.Json;

using CKAN.Extensions;

namespace CKAN
{
    /// <summary>
    /// CWAN fork (D112): which delistings a game's player has been told about, by
    /// <see cref="DelistedMod.Key"/>, in the game's CWAN folder. A missing or broken file
    /// counts as empty, and failing to save only means telling them again.
    /// </summary>
    public sealed class DelistedSeen
    {
        public static DelistedSeen Load(GameInstance instance)
            => Load(Path.Combine(instance.CkanDir, FileName));

        public static DelistedSeen Load(string path)
        {
            var seen = new DelistedSeen(path);
            try
            {
                if (File.Exists(path)
                    && JsonConvert.DeserializeObject<Contents>(File.ReadAllText(path)) is { } saved)
                {
                    seen.Told.UnionWith(saved.told ?? Array.Empty<string>());
                    seen.Play.UnionWith(saved.play ?? Array.Empty<string>());
                }
            }
            catch (Exception exc)
            {
                log.Warn($"Can't read {path}", exc);
            }
            return seen;
        }

        public void Save()
        {
            try
            {
                new FileInfo(path).Directory?.Create();
                JsonConvert.SerializeObject(new Contents() { told = Sorted(Told), play = Sorted(Play) },
                                            Formatting.Indented)
                           .WriteThroughTo(path);
            }
            catch (Exception exc)
            {
                log.Warn($"Can't save {path}", exc);
            }
        }

        /// <summary>Delistings announced when CWAN opened</summary>
        public HashSet<string> Told { get; } = new HashSet<string>();

        /// <summary>Harmful mods the player doesn't want to be asked about before playing</summary>
        public HashSet<string> Play { get; } = new HashSet<string>();

        public const string FileName = "delisted-seen.json";

        private DelistedSeen(string path)
        {
            this.path = path;
        }

        private static string[] Sorted(HashSet<string> keys)
        {
            var result = new string[keys.Count];
            keys.CopyTo(result);
            Array.Sort(result, StringComparer.Ordinal);
            return result;
        }

        private sealed class Contents
        {
            public string[]? told;
            public string[]? play;
        }

        private readonly string path;

        private static readonly ILog log = LogManager.GetLogger(typeof(DelistedSeen));
    }
}
