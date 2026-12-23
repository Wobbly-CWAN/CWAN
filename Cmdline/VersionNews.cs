namespace CKAN.CmdLine
{
    /// <summary>
    /// CWAN fork: what the command line says about new releases of CWAN.
    /// A development build says nothing and asks nobody.
    /// </summary>
    internal static class VersionNews
    {
        /// <summary>
        /// "cwan upgrade cwan"
        /// </summary>
        /// <returns>OK if this is the newest release, else ERROR, since nothing was updated</returns>
        public static int Upgrade(VersionCheck check, IUser user)
        {
            if (check.Running is not { } running)
            {
                Say(user, string.Format(Properties.Resources.VersionNewsDevBuild, AutoUpdate.ReleasesURL));
                return Exit.ERROR;
            }
            if (!check.Refresh(force: true))
            {
                Say(user, string.Format(Properties.Resources.VersionNewsFailed, check.Page));
                return Exit.ERROR;
            }
            if (check.Available is { } notice)
            {
                Announce(user, notice);
                Say(user, string.Format(Properties.Resources.VersionNewsHowTo,
                                        Platform.IsWindows ? "cwan-windows.exe" : "cwan-mono.exe"));
                return Exit.ERROR;
            }
            Say(user, string.Format(Properties.Resources.VersionNewsLatest, running));
            return Exit.OK;
        }

        /// <summary>
        /// The end of "cwan update": mention a newer release, if there is one
        /// </summary>
        public static void AfterUpdate(VersionCheck check, IUser user)
        {
            if (user.Headless || check.Running == null)
            {
                return;
            }
            check.Refresh();
            if (check.Available is { } notice)
            {
                Announce(user, notice);
            }
        }

        private static void Announce(IUser user, VersionNotice notice)
        {
            Say(user, string.Format(notice.Serious ? Properties.Resources.VersionNewsSerious
                                                   : Properties.Resources.VersionNewsNew,
                                    notice.Version, notice.Text)
                            .Trim());
            Say(user, string.Format(Properties.Resources.VersionNewsGet, notice.Page));
        }

        // The sentence comes from a file, so it mustn't be read as a format string
        private static void Say(IUser user, string message)
        {
            user.RaiseMessage("{0}", message);
        }
    }
}
