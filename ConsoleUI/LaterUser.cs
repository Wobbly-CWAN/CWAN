using System.Collections.Concurrent;

namespace CKAN.ConsoleUI
{
    /// <summary>
    /// CWAN fork: keeps what another thread has to say until the screen can show it. Only
    /// the screen's own thread may draw, or the two write into each other.
    /// </summary>
    internal sealed class LaterUser : IUser
    {
        public bool Headless => true;

        public bool Any => !messages.IsEmpty;

        /// <returns>The oldest message, null if there is none</returns>
        public string? Take()
            => messages.TryDequeue(out string? message) ? message : null;

        public void RaiseError(string message, params object[] args)
            => messages.Enqueue(string.Format(message, args));

        public void RaiseMessage(string message, params object[] args)
            => messages.Enqueue(string.Format(message, args));

        public bool RaiseYesNoDialog(string question) => false;
        public int RaiseSelectionDialog(string message, params object[] args) => -1;
        public void RaiseProgress(string message, int percent) { }
        public void RaiseProgress(ByteRateCounter rateCounter) { }

        private readonly ConcurrentQueue<string> messages = new ConcurrentQueue<string>();
    }
}
