using System.IO;

namespace CKAN
{
    /// <summary>
    /// CWAN fork: what the command line and the console say about a registry's lock, worded as
    /// the window's question is
    /// </summary>
    public static class LockTexts
    {
        public static string Text(RegistryInUseKraken k)
        {
            if (k.State == LockState.Live)
            {
                return Properties.Resources.LockLive;
            }
            if (k.Why == LockWhy.NoWrite)
            {
                var folder = Path.GetDirectoryName(k.lockfilePath) ?? k.lockfilePath;
                return string.Format(Properties.Resources.LockNoWrite, Platform.FormatPath(folder));
            }
            return string.Format(Properties.Resources.LockUnknown, Reason(k));
        }

        private static string Reason(RegistryInUseKraken k)
            => k.Why switch
            {
                LockWhy.OtherComputer => string.Format(Properties.Resources.LockWhyComputer,
                                                       k.Holder?.Host),
                LockWhy.OtherSystem   => string.Format(Properties.Resources.LockWhySystem,
                                                       k.Holder?.Os == "windows" ? "Windows" : "Linux"),
                LockWhy.NoAccess      => string.Format(Properties.Resources.LockWhyAccess,
                                                       Platform.FormatPath(k.lockfilePath)),
                _                     => string.Format(Properties.Resources.LockWhyOld,
                                                       k.Holder?.Pid),
            };
    }
}
