using System;
using System.IO;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CKAN.Instances
{
    /// <summary>
    /// CWAN fork: what a copy's folder remembers from Play to the look after the game:
    /// worlds-watch.json
    /// </summary>
    public static class SteamWorldsWatch
    {
        internal const string FileName = "worlds-watch.json";

        /// <summary>The name of the backup that the worlds will be compared with</summary>
        /// <returns>false if there is a watch and it can't be read</returns>
        internal static bool TryBaseline(string folder, out string? name)
        {
            name = null;
            var path = Path.Combine(folder, FileName);
            if (!File.Exists(path))
            {
                return true;
            }
            try
            {
                name = (string?)JObject.Parse(File.ReadAllText(path))["Backup"];
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            {
                return false;
            }
            return name != null;
        }
    }
}
