using System.Diagnostics.CodeAnalysis;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using log4net;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork (D35): shows problems in message boxes, for "cwan play" started from a
    /// shortcut, where there's no console and no main window. Messages and progress only
    /// go to the log.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows6.1")]
    #endif
    [ExcludeFromCodeCoverage]
    public sealed class MessageBoxUser : IUser
    {
        public bool Headless => true;

        public bool RaiseYesNoDialog(string question)
            => MessageBox.Show(question, Title, MessageBoxButtons.YesNo,
                               MessageBoxIcon.Question) == DialogResult.Yes;

        public int RaiseSelectionDialog(string message, params object[] args)
            => -1;

        public void RaiseError(string message, params object[] args)
            => MessageBox.Show(args.Length > 0 ? string.Format(message, args) : message,
                               Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);

        public void RaiseProgress(string message, int percent)
        {
        }

        public void RaiseProgress(ByteRateCounter rateCounter)
        {
        }

        /// <summary>
        /// CWAN fork: show messages too. For the Xbox game, where they say what became of
        /// the player's mods.
        /// </summary>
        public bool ShowMessages { get; set; }

        public void RaiseMessage(string message, params object[] args)
        {
            log.InfoFormat(message, args);
            if (ShowMessages)
            {
                MessageBox.Show(args.Length > 0 ? string.Format(message, args) : message,
                                Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private const string Title = "CWAN";

        private static readonly ILog log = LogManager.GetLogger(typeof(MessageBoxUser));
    }
}
