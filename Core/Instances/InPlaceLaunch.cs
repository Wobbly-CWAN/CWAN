using System;
using System.IO;
using System.Linq;

using Newtonsoft.Json.Linq;

using CKAN.Extensions;

namespace CKAN.Instances
{
    public static partial class InPlaceHealth
    {
        private const string LastStartFile        = "last-start.json";
        private const string LastStartFingerprint = "lastStartedFingerprint";

        private static string LastStartPath(string gameDir)
            => Path.Combine(gameDir, GameInstance.CkanDirName, LastStartFile);

        /// <summary>
        /// The game was started: its next start is a quick one until the Xbox app updates it
        /// </summary>
        internal static void NoteStart(string gameDir)
        {
            if (!CopyMetadata.IsInPlaceGame(gameDir))
            {
                return;
            }
            Try("note the start", () =>
                new JObject() { { LastStartFingerprint, InPlaceModding.Fingerprint(gameDir) } }
                    .ToString()
                    .WriteThroughTo(LastStartPath(gameDir)));
        }

        /// <returns>Whether BepInEx has made nothing yet</returns>
        internal static bool InteropEmpty(string gameDir)
        {
            var dir = Path.Combine(gameDir, "BepInEx", "interop");
            return !Directory.Exists(dir) || !Directory.EnumerateFileSystemEntries(dir).Any();
        }
    }
}
