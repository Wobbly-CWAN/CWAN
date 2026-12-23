namespace CKAN.Instances
{
    /// <summary>CWAN fork: the answer to "your mods are off right now"</summary>
    public enum ModsOffChoice
    {
        NotNow,
        TryAgain,
        RemoveAll,
    }

    /// <summary>
    /// CWAN fork: what a window shows while it opens or starts a game modded in place.
    /// Each question has its own named buttons, and closing it means the safe answer.
    /// </summary>
    public interface IInPlaceAsker
    {
        /// <summary>News that isn't a problem</summary>
        /// <param name="message">What happened</param>
        /// <param name="keptDir">
        /// A folder with files CWAN left alone or moved out of the way, null if none
        /// </param>
        void Tell(string message, string? keptDir);

        /// <summary>Files are gone or the toolkit is old: offer the repair</summary>
        /// <returns>Whether to repair now</returns>
        bool PutRight(CheckQuestion question, string text);

        /// <summary>The mods are off, and the player has to know</summary>
        /// <param name="problem">Why; its text is the start of the message</param>
        /// <param name="question">What the look wanted to ask, for the button's name</param>
        /// <param name="atPlay">Whether the player wants to play right now</param>
        ModsOffChoice ModsOff(Problem problem, CheckQuestion question, bool atPlay);

        /// <summary>Ask whether to remove all mods</summary>
        bool RemoveAll();
    }
}
