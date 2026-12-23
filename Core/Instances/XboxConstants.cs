using CKAN.Versioning;

namespace CKAN.Instances
{
    /// <summary>
    /// CWAN fork: the facts about the Xbox app (PC Game Pass) version of Wobbly Life
    /// that the client relies on, kept in one place
    /// </summary>
    public static class XboxConstants
    {
        /// <summary>Identity/@Name in the game's MicrosoftGame.config</summary>
        public const string PackageName = "10192RubberBandGames.WobblyLife";

        /// <summary>
        /// The package family, for when Windows doesn't say which one is installed (C2)
        /// </summary>
        public const string PackageFamily = PackageName + "_cy31b6rjjkmkj";

        /// <summary>
        /// The key below HKEY_CURRENT_USER with a subkey per package installed for the user (C2)
        /// </summary>
        public const string UserPackagesKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

        /// <summary>The folder for games on every drive the Xbox app uses</summary>
        public const string LibraryFolder = "XboxGames";

        /// <summary>A drive's file naming its other library folders (C1)</summary>
        public const string GamingRootFile = ".GamingRoot";

        /// <summary>The first bytes of <see cref="GamingRootFile"/></summary>
        public const string GamingRootMagic = "RGBX";

        /// <summary>More folders than this in <see cref="GamingRootFile"/> means it's bad data</summary>
        public const int GamingRootMaxFolders = 16;

        /// <summary>A bigger <see cref="GamingRootFile"/> than this isn't read</summary>
        public const long GamingRootMaxBytes = 64 * 1024;

        /// <summary>The file in a game's folder that names the package and the game version</summary>
        public const string GameConfigFile = "MicrosoftGame.config";

        /// <summary>Lowest ModdingToolkit-IL2CPP that keeps the Xbox worlds safe (D102)</summary>
        public static ModuleVersion ToolkitMinVersion => ToolkitMinOverride ?? toolkitMin;

        /// <summary>For tests: a later CWAN with a higher minimum</summary>
        internal static ModuleVersion? ToolkitMinOverride;

        private static readonly ModuleVersion toolkitMin = new ModuleVersion("0.4.10");
    }
}
