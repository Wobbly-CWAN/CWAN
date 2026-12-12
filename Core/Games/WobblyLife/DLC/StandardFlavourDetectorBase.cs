using System;
using System.IO;
using System.Diagnostics.CodeAnalysis;

using CKAN.DLC;
using CKAN.Versioning;

namespace CKAN.Games.WobblyLife.DLC
{
    /// <summary>
    /// Base class for detectors of the build flavour of Wobbly Life.
    /// The Steam build is Unity Mono (modded with BepInEx 5),
    /// the Xbox app / PC Game Pass build is IL2CPP (modded with BepInEx 6),
    /// and mods for one don't load on the other.
    /// </summary>
    /// <remarks>
    /// This isn't really DLC, but it's the existing way to get an auto-detected,
    /// unremovable pseudo-module that other modules can depend on or conflict with.
    /// Unlike KSP's DLC, the identifier is used as is, without a -DLC suffix,
    /// and the version is the game version, since the flavour has no version of its own.
    /// </remarks>
    public abstract class StandardFlavourDetectorBase : IDlcDetector
    {
        public GameVersion ReleaseGameVersion => new GameVersion(0);

        public string IdentifierBaseName { get; }

        private readonly string markerFileRelative;

        protected StandardFlavourDetectorBase(string identifier,
                                              string markerFileRelative)
        {
            if (string.IsNullOrWhiteSpace(identifier))
            {
                throw new ArgumentException("Value must be provided.", nameof(identifier));
            }
            if (string.IsNullOrWhiteSpace(markerFileRelative))
            {
                throw new ArgumentException("Value must be provided.", nameof(markerFileRelative));
            }
            IdentifierBaseName      = identifier;
            this.markerFileRelative = markerFileRelative;
        }

        public bool IsInstalled(GameInstance                                    inst,
                                [NotNullWhen(true)] out string?                 identifier,
                                [NotNullWhen(true)] out UnmanagedModuleVersion? version)
        {
            if (File.Exists(Path.Combine(inst.GameDir, markerFileRelative)))
            {
                identifier = IdentifierBaseName;
                // A null version string gives an unknown version, which matches any relationship
                version    = new UnmanagedModuleVersion(inst.Version()?.ToString());
                return true;
            }
            identifier = null;
            version    = null;
            return false;
        }

        /// <summary>
        /// The folder of the file that tells the flavours apart
        /// </summary>
        public string InstallPath()
            => Path.GetDirectoryName(markerFileRelative) ?? "";

        public bool AllowedOnBaseVersion(GameVersion baseVersion)
            => true;
    }
}
