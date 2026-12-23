using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using log4net;

using CKAN.Games.WobblyLife;
using CKAN.IO;
using CKAN.Versioning;

namespace CKAN.Instances
{
    /// <summary>
    /// CWAN fork: what finding the Xbox app's games needs from Windows
    /// </summary>
    public interface IXboxSystem
    {
        /// <summary>Root folders of the drives that are ready, fixed or removable</summary>
        IEnumerable<string> DriveRoots();

        /// <summary>The drive's .GamingRoot file, or null if it has none</summary>
        byte[]? ReadGamingRoot(string driveRoot);

        /// <summary>Whether this user has the package installed, and under which family name</summary>
        bool PackageRegisteredForUser(string packageName, out string? familyName);
    }

    /// <summary>
    /// CWAN fork: an install of Wobbly Life made by the Xbox app
    /// </summary>
    public sealed class XboxInstall
    {
        public XboxInstall(string       contentDir,
                           string       packageFamily,
                           GameVersion? version,
                           bool         registeredForThisUser,
                           bool         complete)
        {
            ContentDir            = contentDir;
            PackageFamily         = packageFamily;
            Version               = version;
            RegisteredForThisUser = registeredForThisUser;
            Complete              = complete;
        }

        /// <summary>The game's folder</summary>
        public string       ContentDir            { get; }
        public string       PackageFamily         { get; }
        public GameVersion? Version               { get; }
        public bool         RegisteredForThisUser { get; }

        /// <summary>False while the Xbox app is still installing or updating the game</summary>
        public bool         Complete              { get; }
    }

    /// <summary>
    /// CWAN fork: finds the Xbox app's Wobbly Life by its files, without PowerShell or WinRT
    /// </summary>
    public static class XboxLibrary
    {
        public static IReadOnlyList<XboxInstall> Find(IXboxSystem sys)
        {
            var found      = new List<XboxInstall>();
            var registered = false;
            string? family = null;
            try
            {
                registered = sys.PackageRegisteredForUser(XboxConstants.PackageName, out family);
            }
            catch (Exception exc)
            {
                log.Warn("Could not check which Xbox packages are installed", exc);
            }
            foreach (var drive in Utilities.DefaultIfThrows(() => sys.DriveRoots().ToArray())
                                  ?? Array.Empty<string>())
            {
                try
                {
                    var onDrive = new List<XboxInstall>();
                    foreach (var content in LibraryFolders(sys, drive)
                                                .Where(Directory.Exists)
                                                .SelectMany(Directory.EnumerateDirectories)
                                                .Select(game => Path.Combine(game, "Content"))
                                                .Where(WobblyLife.IsXboxFolder))
                    {
                        var dir = CKANPathUtils.NormalizePath(Path.GetFullPath(content));
                        if (!found.Concat(onDrive).Any(i => SamePath(i.ContentDir, dir)))
                        {
                            onDrive.Add(new XboxInstall(dir,
                                                        family ?? XboxConstants.PackageFamily,
                                                        WobblyLife.VersionFromXboxConfig(dir),
                                                        registered,
                                                        IsComplete(dir)));
                        }
                    }
                    found.AddRange(onDrive);
                }
                catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
                {
                    log.Warn($"Could not look for Xbox games on {drive}", exc);
                }
            }
            return found;
        }

        /// <summary>
        /// The install a folder the player picked stands for: the game's own folder,
        /// the folder above it, or the package's folder below WindowsApps, which
        /// is a link to the game
        /// </summary>
        public static XboxInstall? Behind(string path, IReadOnlyList<XboxInstall> found)
        {
            var dir = CKANPathUtils.NormalizePath(Path.GetFullPath(path));
            if (found.FirstOrDefault(i => SamePath(i.ContentDir, dir)
                                          || SamePath(i.ContentDir, $"{dir}/Content"))
                is XboxInstall install)
            {
                return install;
            }
            var parts = dir.Split('/');
            if (parts.Length >= 2
                && parts[parts.Length - 2].Equals("WindowsApps", StringComparison.OrdinalIgnoreCase)
                && parts[parts.Length - 1].StartsWith($"{XboxConstants.PackageName}_",
                                                      StringComparison.OrdinalIgnoreCase))
            {
                // With more than one install there's no telling which the link leads to
                var usable = Usable(found);
                return usable.Count == 1 ? usable[0] : null;
            }
            return null;
        }

        /// <summary>The complete installs if there are any, else all of them</summary>
        public static IReadOnlyList<XboxInstall> Usable(IReadOnlyList<XboxInstall> found)
            => found.Any(i => i.Complete) ? found.Where(i => i.Complete).ToArray()
                                          : found;

        /// <summary>
        /// The family name in a package's full name, e.g. "name_1.2.0.0_x64__publisher"
        /// gives "name_publisher", or null if there's none
        /// </summary>
        public static string? FamilyName(string packageName, string fullName)
        {
            var at = fullName.LastIndexOf("__", StringComparison.Ordinal);
            return at < 0 || at + 2 >= fullName.Length
                       ? null
                       : $"{packageName}_{fullName.Substring(at + 2)}";
        }

        private static IEnumerable<string> LibraryFolders(IXboxSystem sys, string drive)
            => new string[] { Path.Combine(drive, XboxConstants.LibraryFolder) }
                   .Concat(GamingRootFolders(sys.ReadGamingRoot(drive), drive));

        /// <summary>
        /// The folders a .GamingRoot file names: "RGBX", a little-endian count,
        /// then that many null-terminated UTF-16LE paths relative to the drive.
        /// Empty if the file isn't like that.
        /// </summary>
        private static IReadOnlyList<string> GamingRootFolders(byte[]? data, string drive)
        {
            if (data == null)
            {
                return Array.Empty<string>();
            }
            var magic = System.Text.Encoding.ASCII.GetBytes(XboxConstants.GamingRootMagic);
            if (data.Length >= magic.Length + 4 && data.Take(magic.Length).SequenceEqual(magic))
            {
                var count = data[4] | ((uint)data[5] << 8) | ((uint)data[6] << 16) | ((uint)data[7] << 24);
                if (count <= XboxConstants.GamingRootMaxFolders)
                {
                    var folders = new List<string>();
                    var start   = magic.Length + 4;
                    for (var at = start; folders.Count < count && at + 1 < data.Length; at += 2)
                    {
                        if (data[at] == 0 && data[at + 1] == 0)
                        {
                            var relative = System.Text.Encoding.Unicode.GetString(data, start, at - start)
                                                           .Replace('\\', '/');
                            if (relative.Length == 0 || Path.IsPathRooted(relative))
                            {
                                break;
                            }
                            folders.Add(Path.Combine(drive, relative));
                            start = at + 2;
                        }
                    }
                    if (folders.Count == count)
                    {
                        return folders;
                    }
                }
            }
            log.WarnFormat("Ignoring a {0} file on {1} that can't be understood",
                           XboxConstants.GamingRootFile, drive);
            return Array.Empty<string>();
        }

        private static bool IsComplete(string dir)
            => new WobblyLife().GameInFolder(new DirectoryInfo(dir))
               && WobblyLife.VersionFromXboxConfig(dir) != null
               && new string[]
                  {
                      "GameAssembly.dll",
                      "UnityPlayer.dll",
                      "Wobbly Life_Data/il2cpp_data/Metadata/global-metadata.dat",
                  }.All(f => File.Exists(Path.Combine(dir, f)));

        private static bool SamePath(string a, string b)
            => a.Equals(b, Platform.PathComparison);

        private static readonly ILog log = LogManager.GetLogger(typeof(XboxLibrary));
    }

    /// <summary>
    /// CWAN fork: the real computer. Only Windows has the Xbox app.
    /// </summary>
    public sealed class WindowsXboxSystem : IXboxSystem
    {
        public IEnumerable<string> DriveRoots()
            => Platform.IsWindows
                   ? DriveInfo.GetDrives()
                              .Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable
                                          && d.IsReady)
                              .Select(d => d.RootDirectory.FullName)
                   : Enumerable.Empty<string>();

        public byte[]? ReadGamingRoot(string driveRoot)
        {
            var path = Path.Combine(driveRoot, XboxConstants.GamingRootFile);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }

        public bool PackageRegisteredForUser(string packageName, out string? familyName)
        {
            familyName = null;
            if (!Platform.IsWindows)
            {
                return false;
            }
            using (var packages = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(XboxConstants.UserPackagesKey))
            {
                var fullName = packages?.GetSubKeyNames()
                                        .FirstOrDefault(n => n.StartsWith($"{packageName}_",
                                                                          StringComparison.OrdinalIgnoreCase));
                if (fullName == null)
                {
                    return false;
                }
                familyName = XboxLibrary.FamilyName(packageName, fullName);
                return true;
            }
        }
    }
}
