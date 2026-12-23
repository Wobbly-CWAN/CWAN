using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using CKAN.Games;
using CKAN.Games.WobblyLife;
using CKAN.Versioning;

namespace CKAN.Instances
{
    /// <summary>CWAN fork: what a change would do to the protection of a game</summary>
    public enum ToolkitEffect
    {
        Fine,

        /// <summary>Mods would be left without the toolkit: refused with T8</summary>
        ToolkitStays,

        /// <summary>The toolkit or the loader goes, and no mod stays</summary>
        RemovesAll,
    }

    /// <summary>CWAN fork: <see cref="InPlaceRules.Effect"/></summary>
    public sealed class ToolkitChange
    {
        internal ToolkitChange(ToolkitEffect effect, IReadOnlyList<string>? otherMods = null)
        {
            Effect    = effect;
            OtherMods = otherMods ?? Array.Empty<string>();
        }

        public ToolkitEffect Effect { get; }

        /// <summary>
        /// For <see cref="ToolkitEffect.RemovesAll"/>: the names of the mods that go along,
        /// without the toolkit and the loader
        /// </summary>
        public IReadOnlyList<string> OtherMods { get; }
    }

    /// <summary>CWAN fork: what may be changed in a game modded in place</summary>
    public static class InPlaceRules
    {
        /// <summary>
        /// <see cref="GameInstanceManager.InPlaceFolderAt"/> of the last manager made: the
        /// installer has no manager. Without one nobody can tell, and changes are refused.
        /// </summary>
        internal static Func<string, InPlaceFolder>? FolderAt;

        /// <summary>
        /// Refuse a change to a folder with the Xbox game's files, unless it is the game
        /// itself with modding turned on. Does nothing for other games.
        /// </summary>
        /// <exception cref="InPlaceRefusedKraken">The folder may not be changed</exception>
        public static void CheckFolder(GameInstance inst, GuardOperation operation)
        {
            var dir = inst.GameDir;
            if (inst.Game is not ICopyBasedGame
                || !(CopyMetadata.IsInPlaceGame(dir) || WobblyLife.MayBeXbox(dir)))
            {
                return;
            }
            switch (FolderAt?.Invoke(dir) ?? InPlaceFolder.CantTell)
            {
                case InPlaceFolder.HandCopy:
                    throw new InPlaceRefusedKraken(new Problem(ProblemCode.T28));
                case InPlaceFolder.CantTell:
                    throw new InPlaceRefusedKraken(
                        Directory.Exists(dir) ? new Problem(ProblemCode.T12, Problem.NothingChanged)
                                              : new Problem(ProblemCode.T4));
            }
            switch (CopyMetadata.Read(dir).State)
            {
                case FolderState.InPlace:
                    return;
                case FolderState.Damaged:
                    // Recovery restores it, a change can't be kept safe
                    if (operation == GuardOperation.Change)
                    {
                        throw new InPlaceRefusedKraken(
                            new Problem(ProblemCode.T23, reason: new Problem(ProblemCode.R9)));
                    }
                    return;
                default:
                    throw new InPlaceRefusedKraken(new Problem(ProblemCode.T34));
            }
        }

        /// <summary>
        /// Refuse a change that would leave mods in a game modded in place without the mod
        /// that keeps the Xbox worlds apart. The installer asks before it starts.
        /// </summary>
        /// <param name="inst">The game</param>
        /// <param name="reg">Its registry before the change</param>
        /// <param name="adding">What the change installs</param>
        /// <param name="removing">Identifiers of what the change removes</param>
        /// <exception cref="InPlaceRefusedKraken">The toolkit has to stay</exception>
        public static void Before(GameInstance            inst,
                                  Registry                reg,
                                  IEnumerable<CkanModule> adding,
                                  IEnumerable<string>     removing)
        {
            var dir  = inst.GameDir;
            var open = LoaderGuard.OpenOperation(dir);
            if (inst.Game is not ICopyBasedGame
                || !CopyMetadata.IsInPlaceGame(dir)
                // Repair and removing all mods take things apart on purpose
                || open is GuardOperation.Recover or GuardOperation.Unmod
                // The guard refuses next, with the better text
                || (open == null && LoaderSwitch.State(inst) is not (LoaderState.On
                                                                     or LoaderState.NoMods
                                                                     or LoaderState.NotFinished)))
            {
                return;
            }
            if (Effect(inst, reg, adding, removing).Effect == ToolkitEffect.ToolkitStays)
            {
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.T8));
            }
        }

        /// <summary>
        /// What a change would do to the toolkit of a game modded in place: the one rule
        /// behind T8 and the question before removing it
        /// </summary>
        /// <param name="inst">The game</param>
        /// <param name="reg">Its registry before the change</param>
        /// <param name="adding">What the change installs</param>
        /// <param name="removing">Identifiers of what the change removes</param>
        public static ToolkitChange Effect(GameInstance            inst,
                                           Registry                reg,
                                           IEnumerable<CkanModule> adding,
                                           IEnumerable<string>     removing)
        {
            var dir = inst.GameDir;
            if (inst.Game is not ICopyBasedGame game || !CopyMetadata.IsInPlaceGame(dir))
            {
                return new ToolkitChange(ToolkitEffect.Fine);
            }
            var removed = removing.ToHashSet();
            var after   = reg.InstalledModules
                             .Where(m => !m.Module.IsDLC && !removed.Contains(m.identifier))
                             .ToDictionary(m => m.identifier, m => m.Module.version);
            foreach (var module in adding.Where(m => !m.IsDLC))
            {
                after[module.identifier] = module.version;
            }
            var (identifier, minVersion) = game.RequiredMod(dir);
            if (after.Count > 0)
            {
                return new ToolkitChange(after.TryGetValue(identifier, out ModuleVersion? version)
                                         && version.CompareTo(minVersion) >= 0
                                             ? ToolkitEffect.Fine
                                             : ToolkitEffect.ToolkitStays);
            }
            var protection = LoaderSwitch.ProtectionModules(inst, reg);
            return protection.Any(m => removed.Contains(m.identifier))
                       ? new ToolkitChange(ToolkitEffect.RemovesAll,
                                           reg.InstalledModules
                                              .Where(m => !m.Module.IsDLC
                                                          && removed.Contains(m.identifier)
                                                          && !protection.Contains(m))
                                              .Select(m => m.Module.name)
                                              .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
                                              .ToArray())
                       : new ToolkitChange(ToolkitEffect.Fine);
        }
    }
}
