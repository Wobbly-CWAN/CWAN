using System.Collections.Generic;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using Autofac;

using CKAN.Configuration;
using CKAN.Games;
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
        /// A modded copy without ModdingToolkit would write its saves into the Steam game's saves.
        /// Refuse to start it, and offer to install the toolkit.
        /// </summary>
        /// <returns>true if the game can start</returns>
        private bool ToolkitReadyToPlay(IRegistryQuerier registry)
        {
            if (CurrentInstance is not GameInstance inst
                || !CopyToolkit.Applies(inst)
                || CopyToolkit.Installed(inst, registry))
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
    }
}
