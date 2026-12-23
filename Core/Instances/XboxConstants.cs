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

        /// <summary>The file in a game's folder that names the package and the game version</summary>
        public const string GameConfigFile = "MicrosoftGame.config";

        /// <summary>Lowest ModdingToolkit-IL2CPP that keeps the Xbox worlds safe (D102)</summary>
        public static readonly ModuleVersion ToolkitMinVersion = new ModuleVersion("0.4.10");
    }
}
