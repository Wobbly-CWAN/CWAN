using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using CKAN.Instances;

namespace Tests.Data
{
    /// <summary>
    /// CWAN fork: a computer with drives that are folders, for finding Xbox installs
    /// </summary>
    public sealed class FakeXboxSystem : IXboxSystem
    {
        public FakeXboxSystem(params string[] drives)
        {
            Drives = drives.ToList();
        }

        public readonly List<string>               Drives;
        public readonly Dictionary<string, byte[]> GamingRoots = new Dictionary<string, byte[]>();

        /// <summary>Drives that fail when read</summary>
        public readonly HashSet<string> Broken = new HashSet<string>();

        /// <summary>What reading a broken drive throws</summary>
        public System.Exception Error = new IOException("broken drive");

        /// <summary>The package's full name, null if this user doesn't have it</summary>
        public string? FullName = "10192RubberBandGames.WobblyLife_1.2.0.0_x64__cy31b6rjjkmkj";

        /// <summary>How often the drives were listed</summary>
        public int Scans;

        public IEnumerable<string> DriveRoots()
        {
            ++Scans;
            return Drives;
        }

        public byte[]? ReadGamingRoot(string driveRoot)
            => Broken.Contains(driveRoot)
                   ? throw Error
                   : GamingRoots.TryGetValue(driveRoot, out byte[]? data) ? data : null;

        public bool PackageRegisteredForUser(string packageName, out string? familyName)
        {
            familyName = FullName == null ? null : XboxLibrary.FamilyName(packageName, FullName);
            return FullName != null;
        }

        /// <summary>An install in one of the drive's library folders, returning its game folder</summary>
        public static string Install(string drive,
                                     string library = "XboxGames",
                                     string name    = "Wobbly Life",
                                     string version = WobblyLifeDirs.Version)
        {
            var content = Path.Combine(drive, library, name, "Content");
            Directory.CreateDirectory(content);
            WobblyLifeDirs.MakeGamePass(content, version);
            return content;
        }

        /// <summary>The bytes of a .GamingRoot file naming these folders</summary>
        public static byte[] GamingRoot(params string[] folders)
            => Encoding.ASCII.GetBytes("RGBX")
                             .Concat(System.BitConverter.GetBytes((uint)folders.Length))
                             .Concat(folders.SelectMany(f => Encoding.Unicode.GetBytes(f + "\0")))
                             .ToArray();
    }
}
