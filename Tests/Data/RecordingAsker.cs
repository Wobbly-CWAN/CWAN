using System;
using System.Collections.Generic;

using CKAN.Instances;

namespace Tests.Data
{
    /// <summary>
    /// CWAN fork: notes what a window was asked to show, in order. Questions are answered
    /// from <see cref="Choices"/>, then as the user does, and each dialog only once with a
    /// yes, so a repair that keeps failing ends.
    /// </summary>
    public sealed class RecordingAsker : IInPlaceAsker
    {
        public RecordingAsker(AnsweringUser user, Action<string, string?>? tell = null)
        {
            this.user = user;
            this.tell = tell;
        }

        /// <summary>One line per call</summary>
        public readonly List<string> Calls = new List<string>();

        public readonly List<(string message, string? keptDir)> Told
            = new List<(string, string?)>();

        /// <summary>What to answer at <see cref="ModsOff"/></summary>
        public readonly Queue<ModsOffChoice> Choices = new Queue<ModsOffChoice>();

        /// <summary>What to answer at <see cref="RemoveAll"/></summary>
        public readonly Queue<bool> Removals = new Queue<bool>();

        public void Tell(string message, string? keptDir)
        {
            Calls.Add("Tell");
            Told.Add((message, keptDir));
            tell?.Invoke(message, keptDir);
        }

        public bool PutRight(CheckQuestion question, string text)
        {
            Calls.Add($"PutRight {question}");
            user.Questions.Add(text);
            return user.Answer;
        }

        public ModsOffChoice ModsOff(Problem problem, CheckQuestion question, bool atPlay)
        {
            Calls.Add($"ModsOff {problem.Reason?.Code} {question} {(atPlay ? "play" : "open")}");
            user.Questions.Add(InPlaceHealth.ModsOffText(problem, atPlay));
            if (Choices.Count > 0)
            {
                return Choices.Dequeue();
            }
            var again = user.Answer && !tried;
            tried = true;
            return again ? ModsOffChoice.TryAgain : ModsOffChoice.NotNow;
        }

        public bool RemoveAll()
        {
            Calls.Add("RemoveAll");
            return Removals.Count == 0 || Removals.Dequeue();
        }

        private readonly AnsweringUser            user;
        private readonly Action<string, string?>? tell;
        private          bool                     tried;
    }
}
