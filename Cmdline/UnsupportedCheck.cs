namespace CKAN.CmdLine
{
    /// <summary>
    /// CWAN fork (D130): the command line warns about a risk to the Steam worlds and lets the
    /// player decide. Where nobody can answer, a flag says to go on.
    /// </summary>
    internal static class UnsupportedCheck
    {
        public const string AllowOption = "--allow-unsupported";

        /// <returns>true to go on</returns>
        internal static bool GoOn(IUser user, string warning, string goBackQuestion,
                                  bool allowed, bool canAsk)
        {
            user.RaiseError("{0}", warning);
            if (allowed)
            {
                return true;
            }
            if (!canAsk)
            {
                user.RaiseError(Properties.Resources.UnsupportedNeedsFlag, AllowOption);
                return false;
            }
            return HarmfulCheck.SaysPlay(user, goBackQuestion);
        }
    }
}
