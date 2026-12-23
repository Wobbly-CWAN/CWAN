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
        private void ShowDelistedNotice()
        {
            if (Wait.Busy || playAfterInstall != null || tellingDelisted
                || CurrentInstance is not GameInstance inst)
            {
                return;
            }
            var seen = DelistedSeen.Load(inst);
            var (harmful, mods) = DelistedNotice.ToTell(InstalledDelisted(RegistryManager.Instance(inst, repoData)
                                                                                        .registry),
                                                        seen);
            if (mods.Count == 0)
            {
                return;
            }
            DialogResult answer;
            // A refresh can finish while the question is open
            tellingDelisted = true;
            try
            {
                // The first button is the default: keep a calm one, remove a harmful one
                answer = yesNoDialog.ShowYesNoDialog(this,
                             DelistedNotice.Message(harmful, mods),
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
                return;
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
        }

        /// <returns>true to go on and start the game</returns>
        private bool ReadyToPlayWithHarmful(Registry registry)
        {
            if (CurrentInstance is not GameInstance inst)
            {
                return true;
            }
            var seen = DelistedSeen.Load(inst);
            var mods = DelistedNotice.ToAskBeforePlay(InstalledDelisted(registry), seen);
            if (mods.Count == 0)
            {
                return true;
            }
            var result = SuppressableYesNoDialog(
                string.Format(Properties.Resources.DelistedPlayHarmful, DelistedNotice.Names(mods)),
                Properties.Resources.DelistedPlayDontAsk,
                Properties.Resources.DelistedPlayAnyway,
                Properties.Resources.DelistedGoBack);
            if (result.Item1 != DialogResult.Yes)
            {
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
                                           string.Join(System.Environment.NewLine,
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
