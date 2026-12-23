using System;
using System.Collections.Generic;
using System.Linq;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork (D112): which delisted mods to tell the player about, and in what words
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public static class DelistedNotice
    {
        /// <summary>
        /// The delistings to announce now: the harmful ones the player hasn't been told about,
        /// or if there are none, the others. Those wait for the next time.
        /// </summary>
        public static (bool harmful, IReadOnlyList<(InstalledModule mod, DelistedMod why)> mods) ToTell(
                IEnumerable<(InstalledModule mod, DelistedMod why)> installed,
                DelistedSeen                                        seen)
        {
            var news    = installed.Where(d => !seen.Told.Contains(d.why.Key)).ToArray();
            var harmful = news.Where(d => d.why.Reason == DelistReason.Harmful).ToArray();
            return harmful.Length > 0 ? (true, harmful)
                                      : (false, news);
        }

        /// <summary>The harmful mods to ask about before starting the game</summary>
        public static IReadOnlyList<(InstalledModule mod, DelistedMod why)> ToAskBeforePlay(
                IEnumerable<(InstalledModule mod, DelistedMod why)> installed,
                DelistedSeen                                        seen)
            => installed.Where(d => d.why.Reason == DelistReason.Harmful
                                    && !seen.Play.Contains(d.why.Key))
                        .ToArray();

        /// <summary>The text of the message when CWAN opens</summary>
        public static string Message(bool                                                       harmful,
                                     IReadOnlyList<(InstalledModule mod, DelistedMod why)> mods)
            => harmful ? string.Format(Properties.Resources.DelistedDialogHarmful, Names(mods))
               : mods.Count == 1 ? mods[0].why.Notice(mods[0].mod.Module.name)
               : string.Format(mods.All(d => d.why.Reason == DelistReason.Author)
                                   ? Properties.Resources.DelistedDialogAuthor
                                   : Properties.Resources.DelistedDialogUnknown,
                               Names(mods));

        public static string Names(IEnumerable<(InstalledModule mod, DelistedMod why)> mods)
            => string.Join(Environment.NewLine, mods.Select(d => d.mod.Module.name));
    }
}
