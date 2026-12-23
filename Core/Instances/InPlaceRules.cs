using System;
using System.IO;

using CKAN.Games;
using CKAN.Games.WobblyLife;

namespace CKAN.Instances
{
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
    }
}
