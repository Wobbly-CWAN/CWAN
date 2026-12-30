using System;
using System.IO;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class Main
    {
        /// <summary>CWAN fork: the game is locked</summary>
        /// <returns>true to try again</returns>
        private bool LockQuestion(RegistryInUseKraken k)
            => LockQuestion(k,
                            (text, yes, no, defaultNo) => YesNoDialog(text, yes, no, defaultNo),
                            text => errorDialog.ShowErrorDialog(this, "{0}", text));

        internal static bool LockQuestion(RegistryInUseKraken                k,
                                          Func<string, string, string, bool, bool> ask,
                                          Action<string>                     say)
        {
            var again = Properties.Resources.MainLockTryAgain;
            var back  = Properties.Resources.MainGoBack;
            if (k.State == LockState.Live)
            {
                return ask(Properties.Resources.MainLockLive, again, back, false);
            }
            if (k.Why == LockWhy.NoWrite)
            {
                var folder = Path.GetDirectoryName(k.lockfilePath) ?? k.lockfilePath;
                return ask(string.Format(Properties.Resources.MainLockNoWrite,
                                         Platform.FormatPath(folder)),
                           again, back, false);
            }
            if (!ask(string.Format(Properties.Resources.MainLockUnknown, LockReason(k)),
                     Properties.Resources.MainLockOpenAnyway, back, true))
            {
                return false;
            }
            try
            {
                RegistryLock.Break(k.lockfilePath);
                return true;
            }
            catch (Exception exc) when (exc is IOException || exc is UnauthorizedAccessException)
            {
                say(string.Format(Properties.Resources.MainLockCantBreak,
                                  Platform.FormatPath(k.lockfilePath)));
                return false;
            }
        }

        private static string LockReason(RegistryInUseKraken k)
            => k.Why switch
            {
                LockWhy.OtherComputer => string.Format(Properties.Resources.MainLockWhyComputer,
                                                       k.Holder?.Host),
                LockWhy.OtherSystem   => string.Format(Properties.Resources.MainLockWhySystem,
                                                       k.Holder?.Os == "windows" ? "Windows" : "Linux"),
                LockWhy.NoAccess      => string.Format(Properties.Resources.MainLockWhyAccess,
                                                       Platform.FormatPath(k.lockfilePath)),
                _                     => string.Format(Properties.Resources.MainLockWhyOld,
                                                       k.Holder?.Pid),
            };
    }
}
