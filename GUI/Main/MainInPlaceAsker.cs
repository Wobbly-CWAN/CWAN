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
            => yesNoDialog.ShowYesNoDialog(this, text,
                                           question == CheckQuestion.UpdateToolkit
                                               ? Properties.Resources.MainInPlaceUpdateToolkit
                                               : Properties.Resources.MainInPlacePutModsBack,
                                           Properties.Resources.MainInPlaceNotNow)
               == DialogResult.Yes;

        [ForbidGUICalls]
        ModsOffChoice IInPlaceAsker.ModsOff(Problem problem, CheckQuestion question, bool atPlay)
            => ModsOffDialog.Choose(this, InPlaceHealth.ModsOffText(problem, atPlay),
                                    question, atPlay);

        [ForbidGUICalls]
        bool IInPlaceAsker.RemoveAll()
            => ConfirmRemoveAll();

        /// <summary>Removing is the answer that isn't taken by pressing Enter</summary>
        [ForbidGUICalls]
        private bool ConfirmRemoveAll()
            => yesNoDialog.ShowYesNoDialog(this, CKAN.Properties.Resources.XboxUnmodConfirm,
                                           Properties.Resources.MainInPlaceRemoveAll,
                                           Properties.Resources.MainInPlaceCancel,
                                           true)
               == DialogResult.Yes;
    }
}
