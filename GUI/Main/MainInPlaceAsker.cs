using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using CKAN.GUI.Attributes;
using CKAN.Instances;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the window's questions about a game modded in place, each with its own
    /// named buttons. Closing a box means the safe answer.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class Main : IInPlaceAsker
    {
        [ForbidGUICalls]
        void IInPlaceAsker.Tell(string message, string? keptDir)
        {
            currentUser.RaiseMessage("{0}", message);
            if (keptDir == null)
            {
                Util.Invoke(this, () => MessageBox.Show(this, message, Meta.ProductName,
                                                        MessageBoxButtons.OK,
                                                        MessageBoxIcon.Information));
            }
            else if (YesNoDialog(message,
                                 Properties.Resources.MainInPlaceShowFiles,
                                 Properties.Resources.MainInPlaceOk))
            {
                Utilities.ProcessStartURL(keptDir);
            }
        }

        [ForbidGUICalls]
        bool IInPlaceAsker.PutRight(CheckQuestion question, string text)
            => YesNoDialog(text,
                           question == CheckQuestion.UpdateToolkit
                               ? Properties.Resources.MainInPlaceUpdateToolkit
                               : Properties.Resources.MainInPlacePutModsBack,
                           Properties.Resources.MainInPlaceNotNow);

        // Removing all mods isn't offered here yet
        [ForbidGUICalls]
        ModsOffChoice IInPlaceAsker.ModsOff(Problem problem, CheckQuestion question, bool atPlay)
            => YesNoDialog(InPlaceHealth.ModsOffText(problem, atPlay),
                           !atPlay ? Properties.Resources.MainInPlaceTryAgain
                           : question == CheckQuestion.UpdateToolkit
                               ? Properties.Resources.MainInPlaceUpdateToolkit
                               : Properties.Resources.MainInPlacePutModsBack,
                           Properties.Resources.MainInPlaceNotNow)
                   ? ModsOffChoice.TryAgain
                   : ModsOffChoice.NotNow;

        [ForbidGUICalls]
        bool IInPlaceAsker.RemoveAll()
            => YesNoDialog(CKAN.Properties.Resources.XboxUnmodConfirm,
                           Properties.Resources.MainInPlaceRemoveAll,
                           Properties.Resources.MainInPlaceCancel);
    }
}
