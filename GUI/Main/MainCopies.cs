using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using Autofac;

using CKAN.Configuration;
using CKAN.Games;
using CKAN.GUI.Attributes;
using CKAN.Instances;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork (D30): every modded copy has ModdingToolkit, which keeps its saves apart
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class Main
    {
        /// <summary>
        /// Install ModdingToolkit into a new copy without asking, once the catalog has it.
        /// Offline at the first start, this runs again after the next refresh that works.
        /// </summary>
        private void InstallToolkitIfPending()
        {
            // For this refresh only, whatever comes of it
            var skip = skipToolkitInstall;
            skipToolkitInstall = false;
            if (CurrentInstance is not GameInstance inst
                || CopyMetadata.LoadActive(inst.GameDir) is not { PendingToolkitInstall: true })
            {
                return;
            }
            var registry = RegistryManager.Instance(inst, repoData).registry;
            if (CopyToolkit.Installed(inst, registry))
            {
                CopyToolkit.MarkDone(inst);
                return;
            }
            if (skip)
            {
                return;
            }
            if (CopyToolkit.Module(inst, registry) is CkanModule mod)
            {
                currentUser.RaiseMessage(CopyMetadata.IsInPlaceGame(inst.GameDir)
                                             ? Properties.Resources.MainInPlaceInstallingToolkit
                                             : Properties.Resources.MainInstallingToolkit,
                                         mod.name, inst.Name);
                firstInstall = InstallToolkit(mod);
            }
            else
            {
                log.WarnFormat("No {0} release for {1} in the catalog yet",
                               ((ICopyBasedGame)inst.Game).RequiredMod(inst.GameDir).Identifier, inst.Name);
                currentUser.RaiseMessage(Properties.Resources.MainToolkitNotInCatalog, inst.Name);
            }
        }

        /// <returns>What was handed to the install, null if there is no game</returns>
        private InstallArgument? InstallToolkit(CkanModule mod)
        {
            if (CurrentInstance == null)
            {
                return null;
            }
            DisableMainWindow();
            ShowWaitDialog();
            var install = new InstallArgument(new List<ModChange>
                                              {
                                                  new ModChange(mod, GUIModChangeType.Install,
                                                                ServiceLocator.Container.Resolve<IConfiguration>()),
                                              },
                                              RelationshipResolverOptions.DependsOnlyOpts(CurrentInstance.StabilityToleranceConfig))
            {
                SkipRecommendations = true,
            };
            Wait.StartWaiting(InstallMods, PostInstallMods, true, install);
            return install;
        }

        // The toolkit's first install, until it has worked
        private InstallArgument? firstInstall;

        /// <summary>After the first install of the toolkit into a game modded in place</summary>
        private void SayModsAreOn()
        {
            if (firstInstall == null || lastInstall != firstInstall)
            {
                return;
            }
            firstInstall = null;
            if (CurrentInstance is GameInstance inst
                && CopyMetadata.IsInPlaceGame(inst.GameDir)
                && LoaderSwitch.State(inst) == LoaderState.On)
            {
                ((IInPlaceAsker)this).Tell(Properties.Resources.MainInPlaceFirstModsOn, null);
            }
        }

        /// <summary>
        /// A game modded in place never starts without the toolkit: nothing else keeps its
        /// worlds apart, and CWAN can't back those up. Offer to install it.
        /// </summary>
        private bool InPlaceToolkitReady(GameInstance inst, IRegistryQuerier registry)
        {
            if (CopyToolkit.Installed(inst, registry))
            {
                return true;
            }
            if (CopyToolkit.Module(inst, registry) is CkanModule mod)
            {
                if (YesNoDialog(string.Format(Properties.Resources.MainPlayNeedsToolkit, inst.Name, mod.name),
                                Properties.Resources.MainPlayInstallToolkit,
                                Properties.Resources.MainGoBack))
                {
                    InstallToolkit(mod);
                }
            }
            else
            {
                currentUser.RaiseError(Properties.Resources.MainPlayNeedsToolkitNoRelease, inst.Name);
            }
            return false;
        }

        /// <summary>
        /// A modded copy whose toolkit may not load could write into the Steam game's worlds.
        /// Warn and offer the safer step; the player decides (D130).
        /// </summary>
        /// <param name="registry">The copy's installed mods</param>
        /// <param name="warned">true if the player was warned and chose to play</param>
        /// <returns>true if the game can start</returns>
        private bool ToolkitReadyToPlay(IRegistryQuerier registry, out bool warned)
        {
            warned = false;
            if (CurrentInstance is not GameInstance inst)
            {
                return true;
            }
            if (CopyMetadata.IsInPlaceGame(inst.GameDir))
            {
                return InPlaceToolkitReady(inst, registry);
            }
            if (PlayGuard.Refusal(inst) is string refusal)
            {
                currentUser.RaiseError("{0}", refusal);
                return false;
            }
            if (PlayGuard.Check(inst, registry) is not PlayWarning warning)
            {
                return true;
            }
            // Not YesNoDialog(): closing the window must not start the game
            switch (yesNoDialog.ShowYesNoDialog(this,
                        PlayGuard.Text(warning, inst, PlayGuard.Backup(inst), true),
                        SaferButton(warning.Step),
                        Properties.Resources.DelistedPlayAnyway))
            {
                case DialogResult.No:
                    warned = true;
                    return true;
                case DialogResult.Yes when !Wait.Busy:
                    TakeSaferStep(warning, inst, registry);
                    return false;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Ask whether to finish an interrupted upgrade to a version the toolkit doesn't support.
        /// Undoing is the default, and closing the window undoes too.
        /// </summary>
        [ForbidGUICalls]
        private bool FinishAnyway(string question)
            => yesNoDialog.ShowYesNoDialog(this, question,
                                           Properties.Resources.MainUnfinishedUndo,
                                           Properties.Resources.MainUnfinishedFinish) == DialogResult.No;

        private static string SaferButton(SaferStep step)
            => step switch
            {
                SaferStep.Install   => Properties.Resources.MainPlayInstallToolkit,
                SaferStep.Reinstall => Properties.Resources.MainPlayReinstall,
                SaferStep.Update    => Properties.Resources.MainPlayUpdate,
                SaferStep.RollBack  => Properties.Resources.MainPlayShowCopies,
                _                   => Properties.Resources.DelistedGoBack,
            };

        private void TakeSaferStep(PlayWarning warning, GameInstance inst, IRegistryQuerier registry)
        {
            if (warning.Step == SaferStep.GoBack)
            {
                return;
            }
            if (!Visible)
            {
                OpenWindow();
            }
            switch (warning.Step)
            {
                case SaferStep.Install:
                    InstallToolkit(warning.Toolkit!);
                    break;

                case SaferStep.Reinstall:
                case SaferStep.Update:
                    // The player sees the changes and clicks Apply, as with "Reinstall" in the menu
                    var config = ServiceLocator.Container.Resolve<IConfiguration>();
                    ManageMods_StartChangeSet(PlayGuard.Repairs(warning, inst, registry)
                                                       .Select(r => r.from.version.Equals(r.to.version)
                                                                        ? new ModReinstall(r.to, true, false, true, config)
                                                                        : (ModChange)new ModUpgrade(r.from, r.to, config))
                                                       .ToList(),
                                              null!);
                    break;

                case SaferStep.RollBack:
                    ManageGameInstancesToolStripMenuItem_Click(null, null);
                    break;
            }
        }
    }
}
