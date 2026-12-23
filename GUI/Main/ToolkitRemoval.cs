using System;
using System.Collections.Generic;
using System.Linq;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using CKAN.Instances;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: what is asked before changes take Modding Toolkit out of a game modded
    /// in place
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public static class ToolkitRemoval
    {
        /// <summary>What becomes of the changes</summary>
        public enum Answer
        {
            /// <summary>Nothing to ask: go on</summary>
            GoOn,
            /// <summary>Go on, and don't start the game afterwards</summary>
            GoOnForGood,
            /// <summary>Leave everything as it is</summary>
            Stop,
            /// <summary>Drop the changes and remove all mods</summary>
            RemoveAll,
        }

        /// <summary>A yes/no question: text, yes, no, whether Enter says no</summary>
        public delegate bool Question(string text, string yes, string no, bool defaultNo);

        /// <param name="change">From <see cref="InPlaceRules.Effect"/></param>
        /// <param name="ask">Ask a question with named buttons</param>
        /// <param name="removeAll">Ask whether to remove all mods</param>
        public static Answer Ask(ToolkitChange change, Question ask, Func<bool> removeAll)
        {
            switch (change.Effect)
            {
                case ToolkitEffect.ToolkitStays:
                    return ask($"{CKAN.Properties.Resources.XboxToolkitStays} {Properties.Resources.MainInPlaceRemoveAllInstead}",
                               Properties.Resources.MainInPlaceRemoveAll,
                               Properties.Resources.MainInPlaceGoBack,
                               false)
                           && removeAll() ? Answer.RemoveAll : Answer.Stop;

                case ToolkitEffect.RemovesAll:
                    return (change.OtherMods.Count == 0
                                ? removeAll()
                                : ask(ModsGoToo(change.OtherMods),
                                      Properties.Resources.MainInPlaceRemoveAll,
                                      Properties.Resources.MainInPlaceGoBack,
                                      true))
                           ? Answer.GoOnForGood : Answer.Stop;

                default:
                    return Answer.GoOn;
            }
        }

        /// <summary>The question that names the mods that go along, at most ten of them</summary>
        public static string ModsGoToo(IReadOnlyList<string> names)
            => string.Format(CKAN.Properties.Resources.XboxModsGoToo,
                             string.Join(", ", names.Count <= maxNames
                                                   ? names
                                                   : names.Take(maxNames)
                                                          .Append(string.Format(Properties.Resources.MainPlayPendingMore,
                                                                                names.Count - maxNames))));

        /// <summary>
        /// Whether the game's mods can be changed at all. While they are off the change is
        /// refused, and the refusal says why.
        /// </summary>
        public static bool MayChange(GameInstance inst)
            => LoaderSwitch.State(inst) is LoaderState.On or LoaderState.NoMods
                                        or LoaderState.NotFinished;

        /// <summary>What the changes would do to the toolkit</summary>
        /// <param name="inst">The game</param>
        /// <param name="registry">Its registry</param>
        /// <param name="changes">The change set</param>
        public static ToolkitChange Effect(GameInstance inst, Registry registry, IReadOnlyCollection<ModChange> changes)
        {
            var adding   = new List<CkanModule>();
            var removing = new List<string>();
            foreach (var change in changes)
            {
                switch (change.ChangeType)
                {
                    case GUIModChangeType.Remove:
                        removing.Add(change.Mod.identifier);
                        break;
                    case GUIModChangeType.Update:
                        adding.Add(change is ModUpgrade upgrade ? upgrade.targetMod : change.Mod);
                        break;
                    case GUIModChangeType.Install:
                        adding.Add(change.Mod);
                        break;
                    case GUIModChangeType.Replace:
                        if (registry.GetReplacement(change.Mod, inst.StabilityToleranceConfig,
                                                    inst.VersionCriteria())
                            is ModuleReplacement replacement)
                        {
                            removing.Add(replacement.ToReplace.identifier);
                            adding.Add(replacement.ReplaceWith);
                        }
                        break;
                }
            }
            return InPlaceRules.Effect(inst, registry, adding, removing);
        }

        private const int maxNames = 10;
    }
}
