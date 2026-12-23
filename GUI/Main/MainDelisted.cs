using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork (D112): tell players who have a mod that was taken out of the catalog
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class Main
    {
        private bool tellingDelisted;

        /// <summary>Once per mod and game folder, when the mod list has loaded</summary>
        /// <returns>true if the question was shown, or is still open</returns>
        private bool ShowDelistedNotice()
        {
            if (tellingDelisted)
            {
                return true;
            }
            if (Wait.Busy || playAfterInstall != null
                || CurrentInstance is not GameInstance inst)
            {
                return false;
            }
            var seen = DelistedSeen.Load(inst);
            var registry = RegistryManager.Instance(inst, repoData).registry;
            var (harmful, mods) = DelistedNotice.ToTell(InstalledDelisted(registry), seen);
            if (mods.Count == 0)
            {
                return false;
            }
            DialogResult answer;
            // A refresh can finish while the question is open
            tellingDelisted = true;
            try
            {
                // The first button is the default: keep a calm one, remove a harmful one
                answer = yesNoDialog.ShowYesNoDialog(this,
                             DelistedNotice.Message(harmful, mods, DelistedNotice.NeededBy(mods, registry)),
                             harmful ? Properties.Resources.DelistedRemove
                                     : Properties.Resources.DelistedKeep,
                             harmful ? Properties.Resources.DelistedKeepAnyway
                                     : Properties.Resources.DelistedRemove);
            }
            finally
            {
                tellingDelisted = false;
            }
            var remove = answer == (harmful ? DialogResult.Yes : DialogResult.No);
            // Closing the window keeps a calm one; a harmful one is asked about again
            if ((harmful && answer == DialogResult.Cancel)
                || (remove && Wait.Busy)
                || CurrentInstance != inst)
            {
                return true;
            }
            seen.Told.UnionWith(mods.Select(d => d.why.Key));
            seen.Save();
            if (remove)
            {
                Util.Invoke(this, () =>
                {
                    ManageMods.MarkForRemoval(mods.Select(d => d.mod.identifier));
                    tabController.ShowTab(ChangesetTabPage.Name, 1);
                });
            }
            return true;
        }

        /// <summary>Whether delisted.json has news that the mod list doesn't show yet</summary>
        private bool DelistedChanged()
            => CurrentInstance is GameInstance inst
               && ManageMods.MainModList is ModList list
               && DelistedMods.ForGame(inst.Game) is { } delisted
               && DelistedNotice.Changed(list.Modules, delisted, repoData,
                                         RegistryManager.Instance(inst, repoData).registry
                                                        .Repositories.Values);

        /// <returns>true to go on and start the game</returns>
        private bool ReadyToPlayWithHarmful(Registry registry)
        {
            if (CurrentInstance is not GameInstance inst)
            {
                return true;
            }
            // CWAN may have been open for days, and this is the last moment to warn
            DelistedMods.ForGame(inst.Game)?.RefreshIfOld(userAgent, TimeSpan.FromMinutes(15),
                                                                     TimeSpan.FromSeconds(3));
            var seen = DelistedSeen.Load(inst);
            var mods = DelistedNotice.ToAskBeforePlay(InstalledDelisted(registry), seen);
            if (mods.Count == 0)
            {
                return true;
            }
            // The safe answer is the default button, and closing the window counts as it
            var result = SuppressableYesNoDialog(
                string.Format(Properties.Resources.DelistedPlayHarmful, DelistedNotice.Names(mods)),
                Properties.Resources.DelistedPlayDontAsk,
                Properties.Resources.DelistedGoBack,
                Properties.Resources.DelistedPlayAnyway);
            if (result.Item1 != DialogResult.No)
            {
                if (!Wait.Busy && DelistedChanged())
                {
                    // Mark it in the list and offer to remove it
                    RefreshModList(false);
                }
                return false;
            }
            if (result.Item2)
            {
                seen.Play.UnionWith(mods.Select(d => d.why.Key));
                seen.Save();
            }
            return true;
        }

        /// <summary>
        /// Ask about the mods of a modpack that can't be had, and take them out of it
        /// </summary>
        /// <returns>false to skip the modpack</returns>
        private bool ReadyToInstallModpack(CkanModule module, Registry registry)
        {
            if (CurrentInstance is not GameInstance inst
                || DelistedMods.ForGame(inst.Game)?.Missing(module, registry, repoData)
                   is not { Count: > 0 } missing)
            {
                return true;
            }
            if (!YesNoDialog(string.Format(Properties.Resources.DelistedInModpack,
                                           string.Join(Environment.NewLine,
                                                       missing.Select(m => m.relationship.name))),
                             Properties.Resources.DelistedInstallRest,
                             Properties.Resources.AllModVersionsInstallNo))
            {
                return false;
            }
            module.depends?.RemoveAll(rel => missing.Any(m => ReferenceEquals(m.relationship, rel)));
            return true;
        }

        private IReadOnlyList<(InstalledModule mod, DelistedMod why)> InstalledDelisted(Registry registry)
            => (CurrentInstance is GameInstance inst
                    ? DelistedMods.ForGame(inst.Game)?.Installed(registry, repoData)
                    : null)
               ?? new List<(InstalledModule mod, DelistedMod why)>();
    }
}
