namespace CKAN
{
    /// <summary>
    /// Holds URLs that we launch for F1 help
    /// </summary>
    public static class HelpURLs
    {
        #region CKAN documentation

        /// <summary>
        /// CWAN fork: all help but the user guide is the README's Help section.
        /// </summary>
        public const string Help = "https://github.com/Wobbly-CWAN/CWAN#help";

        public const string UserGuide = "https://wobbly-cwan.github.io/install/";
        public const string RemoveMods = UserGuide + "#remove-everything";
        public const string Console = "https://wobbly-cwan.github.io/console/";
        public const string PlayWithFriends = "https://wobbly-cwan.github.io/friends/";
        public const string SteamCloud = "https://wobbly-cwan.github.io/steam-cloud/";
        public const string ManageInstances = Help;
        public const string CompatibleGameVersions = Help;
        public const string ModPacks = Help;
        // These two answer a specific technical error, and upstream's pages are what we have
        public const string AuthTokens = "https://github.com/KSP-CKAN/CKAN/wiki/Adding-a-GitHub-API-authtoken";
        public const string CertificateErrors = "https://github.com/KSP-CKAN/CKAN/wiki/SSL-certificate-errors";

        public const string CloneFakeInstances = Help;
        public const string DeleteDirectories = Help;
        public const string PreferredHosts = Help;
        public const string Filters = Help;
        public const string Labels = Help;
        public const string PlayTime = Help;
        public const string DownloadsFailed = Help;
        public const string UnmanagedFiles = Help;
        public const string InstallationHistory = Help;

        #endregion

        #region Support

        // See IGame.ModSupportURL for in-game support links
        // CWAN fork: support for this client is Wobbly-CWAN, not upstream CKAN.
        // We have no Discord; empty hides the menu item
        public static readonly string CKANDiscord = "";
        public const string CKANIssues = "https://github.com/Wobbly-CWAN/CWAN/issues/new";

        #endregion
    }
}
