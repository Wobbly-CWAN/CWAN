using System.Collections.Generic;
using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using CKAN.Games;
using CKAN.Instances;

namespace CKAN.GUI
{
    /// <summary>
    /// Don't start the game while changes are waiting, without asking
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class Main
    {
        private string? playAfterInstall;

        /// <returns>true to go on and start the game</returns>
        private bool ReadyToPlayWithPendingChanges(string command)
        {
            var pending = PendingChanges.UserRequested(ManageMods.PendingChangeSet);
            if (Wait.Busy || pending.Count == 0)
            {
                return true;
            }
            var list = PendingChanges.Describe(pending);
            if (ManageMods.HasConflicts)
            {
                return YesNoDialog(string.Format(Properties.Resources.MainPlayPendingConflicts, list),
                                   Properties.Resources.MainPlayWithoutChanges,
                                   Properties.Resources.MainGoBack);
            }
            var installs = PendingChanges.OnlyInstalls(pending);
            // Not YesNoDialog(): closing the window must neither install nor play
            switch (yesNoDialog.ShowYesNoDialog(this,
                        string.Format(installs ? Properties.Resources.MainPlayPendingInstalls
                                               : Properties.Resources.MainPlayPendingChanges, list),
                        installs ? Properties.Resources.MainPlayInstallFirst : Properties.Resources.MainPlayChangeFirst,
                        installs ? Properties.Resources.MainPlayWithoutMods  : Properties.Resources.MainPlayWithoutChanges))
            {
                case DialogResult.Yes:
                    if (Wait.Busy)
                    {
                        // A refresh started while the question was open
                        return false;
                    }
                    if (!Visible)
                    {
                        // Started from the tray icon
                        OpenWindow();
                    }
                    playAfterInstall = command;
                    Changeset_OnConfirmChanges(ManageMods.PendingChangeSet);
                    return false;
                case DialogResult.No:
                    return true;
                default:
                    return false;
            }
        }

        /// <returns>false if the changes would take out the toolkit and the user wants to keep it</returns>
        private bool ConfirmToolkitRemoval(GameInstance inst, List<ModChange> changes)
            => CopyMetadata.IsInPlaceGame(inst.GameDir)
                   ? ConfirmInPlaceToolkitRemoval(inst, changes)
                   : ConfirmCopyToolkitRemoval(inst, changes);

        private bool ConfirmCopyToolkitRemoval(GameInstance inst, List<ModChange> changes)
            => !CopyToolkit.Applies(inst)
               || inst.Game is not ICopyBasedGame game
               || PendingChanges.Removes(changes, game.RequiredMod(inst.GameDir).Identifier) is not CkanModule toolkit
               // The safe answer is the default button, and closing the window counts as it
               || yesNoDialog.ShowYesNoDialog(this,
                      string.Format(Properties.Resources.MainRemoveToolkit, toolkit.name),
                      Properties.Resources.MainRemoveToolkitKeep,
                      Properties.Resources.MainRemoveToolkitRemove) == DialogResult.No;

        /// <summary>
        /// A game modded in place can't lose the toolkit while other mods stay, and losing
        /// it with all of them is worth their names
        /// </summary>
        private bool ConfirmInPlaceToolkitRemoval(GameInstance inst, List<ModChange> changes)
        {
            if (!ToolkitRemoval.MayChange(inst))
            {
                return true;
            }
            var registry = RegistryManager.Instance(inst, repoData).registry;
            switch (ToolkitRemoval.Ask(ToolkitRemoval.Effect(inst, registry, changes),
                                       (text, yes, no, defaultNo)
                                           => yesNoDialog.ShowYesNoDialog(this, text, yes, no, defaultNo)
                                              == DialogResult.Yes,
                                       ConfirmRemoveAll))
            {
                case ToolkitRemoval.Answer.RemoveAll:
                    playAfterInstall = null;
                    UnmodOpenGame();
                    return false;

                case ToolkitRemoval.Answer.GoOnForGood:
                    playAfterInstall = null;
                    return true;

                case ToolkitRemoval.Answer.Stop:
                    return false;

                default:
                    return true;
            }
        }

        private void PlayIfPending()
        {
            if (playAfterInstall is string command && !Wait.Busy)
            {
                playAfterInstall = null;
                Util.Invoke(this, () => ManageMods.StartGame(command));
            }
        }
    }
}
