using System;
using System.IO;
using System.Linq;

using log4net;

using CKAN.IO;
using CKAN.Extensions;

namespace CKAN.Instances
{
    /// <summary>
    /// CWAN fork (D36): where a new modded copy goes unless the player picks a folder.
    /// A CWAN folder beside the Steam library that holds the game (or beside the game's own
    /// folder, for a source added by hand), so copies land on the drive the player keeps
    /// games on. CWAN's data folder when that place is protected, hidden, can't be written,
    /// or is short of space. Never inside Steam's folder: uninstalling Steam would delete it.
    /// </summary>
    public static class CopyLocation
    {
        /// <summary>Name of the folder that holds copies</summary>
        public const string FolderName = "CWAN";

        /// <summary>The fallback: CWAN's own data folder</summary>
        public static string AppDataFolder
            => Path.Combine(CKANPathUtils.AppDataPath, "instances");

        /// <summary>
        /// The folder a copy of this source goes in by default.
        /// Checks the drive, so call it once per dialog, not per keystroke.
        /// </summary>
        /// <param name="source">The game source, or null if unknown</param>
        /// <param name="bytesNeeded">Size of the copy</param>
        public static string DefaultFolder(GameSource? source, long bytesNeeded)
            => DefaultFolder(source, bytesNeeded, AppDataFolder, CKANPathUtils.AppDataPath,
                             CanWrite, FreeBytes);

        /// <summary>
        /// The folder a copy of this source goes in by default, with the checks injected for tests
        /// </summary>
        public static string DefaultFolder(GameSource?          source,
                                           long                 bytesNeeded,
                                           string               appDataFolder,
                                           string               appDataPath,
                                           Func<string, bool>   canWrite,
                                           Func<string, long?>  freeBytes)
        {
            if (source != null
                && Candidate(source, appDataPath) is string candidate
                && NearestExisting(candidate) is string existing
                && canWrite(existing)
                && !(freeBytes(existing) is long free
                     // Room for the copy and a little to spare
                     && free < bytesNeeded + bytesNeeded / 10))
            {
                return candidate;
            }
            return appDataFolder;
        }

        /// <summary>
        /// The CWAN folder beside the Steam library holding the source, or beside the
        /// source's own folder, if that's a sensible place for games
        /// </summary>
        /// <returns>null if not</returns>
        public static string? Candidate(GameSource source, string appDataPath)
        {
            // The Steam library is the folder that holds steamapps
            var anchor = source.Kind == GameSourceKind.Steam && source.SteamAppsPath != null
                             ? Path.GetDirectoryName(TrimSeparators(source.SteamAppsPath))
                             : TrimSeparators(source.GameDir);
            if (anchor == null || anchor.Length == 0)
            {
                return null;
            }
            // A library or game at the top of a drive: the CWAN folder goes there too
            var parent    = Path.GetDirectoryName(anchor) ?? anchor;
            var candidate = Path.Combine(parent, FolderName);
            if (IsInside(candidate, appDataPath) || IsInside(appDataPath, candidate))
            {
                // E.g. ~/.local/share/Steam, whose neighbour is CWAN's own data folder
                return null;
            }
            if (Platform.IsWindows
                && ProtectedWindowsFolders().Any(p => IsInside(candidate, p)))
            {
                return null;
            }
            if (!Platform.IsWindows && HasHiddenPart(candidate))
            {
                // ~/.steam, a Flatpak's ~/.var/app/...: Steam's own space, and out of sight
                return null;
            }
            return candidate;
        }

        private static string[] ProtectedWindowsFolders()
            => new Environment.SpecialFolder[]
               {
                   Environment.SpecialFolder.ProgramFiles,
                   Environment.SpecialFolder.ProgramFilesX86,
                   Environment.SpecialFolder.Windows,
               }
               .Select(Environment.GetFolderPath)
               .Where(p => !string.IsNullOrEmpty(p))
               .ToArray();

        private static bool HasHiddenPart(string path)
            => CKANPathUtils.NormalizePath(path)
                            .Split('/')
                            .Any(part => part.StartsWith(".") && part != "." && part != "..");

        private static string TrimSeparators(string path)
            => path.Length > 1 ? path.TrimEnd('/', '\\') : path;

        private static bool IsInside(string path, string dir)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(dir))
            {
                return false;
            }
            var p = CKANPathUtils.NormalizePath(Path.GetFullPath(path));
            var d = CKANPathUtils.NormalizePath(Path.GetFullPath(dir)).TrimEnd('/');
            return p.Equals(d, Platform.PathComparison)
                   || p.StartsWith(d + "/", Platform.PathComparison);
        }

        /// <summary>The folder itself if it exists, else its closest existing parent</summary>
        public static string? NearestExisting(string path)
        {
            for (var dir = path; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            {
                if (Directory.Exists(dir))
                {
                    return dir;
                }
            }
            return null;
        }

        /// <summary>
        /// Whether the current user can make folders here; leaves nothing behind
        /// </summary>
        public static bool CanWrite(string dir)
        {
            // A folder with a file in it, as a copy makes. On a Windows drive root users
            // may create folders but not files, and a copy only needs the former.
            var probe = Path.Combine(dir, ".cwan-write-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(probe);
                File.WriteAllText(Path.Combine(probe, "probe.txt"), "");
                Directory.Delete(probe, true);
                return true;
            }
            catch (Exception exc)
            {
                log.DebugFormat("Can't write to {0}: {1}", dir, exc.Message);
                return false;
            }
        }

        /// <summary>Free bytes on the drive holding this existing folder, if known</summary>
        public static long? FreeBytes(string existingDir)
            => new DirectoryInfo(existingDir).GetDrive()?.AvailableFreeSpace;

        private static readonly ILog log = LogManager.GetLogger(typeof(CopyLocation));
    }
}
