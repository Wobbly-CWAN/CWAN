using System;
using System.Collections.Generic;
using System.Linq;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using CKAN.Extensions;

namespace CKAN.GUI
{
    /// <summary>
    /// Questions about the changes that haven't been applied yet
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public static class PendingChanges
    {
        private const int maxLines = 10;

        /// <summary>
        /// The changes the user asked for, without dependencies and automatic removals
        /// </summary>
        public static List<ModChange> UserRequested(IEnumerable<ModChange> changes)
            => changes.Where(ch => ch.Reasons.Any(r => r is SelectionReason.UserRequested))
                      .ToList();

        public static bool OnlyInstalls(IReadOnlyCollection<ModChange> changes)
            => changes.All(ch => ch.ChangeType == GUIModChangeType.Install);

        /// <summary>
        /// One line per change, sorted by mod name
        /// </summary>
        public static string Describe(IReadOnlyCollection<ModChange> changes)
        {
            var installs = OnlyInstalls(changes);
            var lines    = changes.OrderBy(ch => ch.Mod.name)
                                  .Take(maxLines)
                                  .Select(ch => installs ? $"  - {ch.Mod.name}"
                                                         : $"  - {ch.ChangeType.LocalizeDescription()}: {ch.Mod.name}")
                                  .ToList();
            if (changes.Count > maxLines)
            {
                lines.Add(string.Format(Properties.Resources.MainPlayPendingMore,
                                        changes.Count - maxLines));
            }
            return string.Join(Environment.NewLine, lines);
        }

        /// <returns>
        /// The module if the changes take this mod out, null if they don't
        /// or only change its version
        /// </returns>
        public static CkanModule? Removes(IEnumerable<ModChange> changes, string identifier)
        {
            var forMod = changes.Where(ch => ch.Mod.identifier == identifier)
                                .ToList();
            return forMod.Any(ch => ch.ChangeType is GUIModChangeType.Install
                                                  or GUIModChangeType.Update)
                ? null
                : forMod.FirstOrDefault(ch => ch.ChangeType == GUIModChangeType.Remove)?.Mod;
        }
    }
}
