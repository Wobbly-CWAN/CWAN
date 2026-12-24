using System.Collections.Generic;
using System.IO;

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
            if (CurrentInstance is not GameInstance inst
                || CopyMetadata.Load(inst.GameDir) is not { PendingToolkitInstall: true })
            {
                return;
            }
            var registry = RegistryManager.Instance(inst, repoData).registry;
            if (CopyToolkit.Installed(inst, registry))
            {
                CopyToolkit.MarkDone(inst);
                return;
            }
            if (CopyToolkit.Module(inst, registry) is CkanModule mod)
            {
                currentUser.RaiseMessage(Properties.Resources.MainInstallingToolkit, mod.name, inst.Name);
                InstallToolkit(mod);
            }
            else
            {
                log.WarnFormat("No {0} release for {1} in the catalog yet",
                               ((ICopyBasedGame)inst.Game).RequiredModIdentifier, inst.Name);
                currentUser.RaiseMessage(Properties.Resources.MainToolkitNotInCatalog, inst.Name);
            }
        }

        private void InstallToolkit(CkanModule mod)
        {
            if (CurrentInstance == null)
            {
                return;
            }
            DisableMainWindow();
            ShowWaitDialog();
            Wait.StartWaiting(InstallMods, PostInstallMods, true,
                              new InstallArgument(new List<ModChange>
                                                  {
                                                      new ModChange(mod, GUIModChangeType.Install,
                                                                    ServiceLocator.Container.Resolve<IConfiguration>()),
                                                  },
                                                  RelationshipResolverOptions.DependsOnlyOpts(CurrentInstance.StabilityToleranceConfig))
                              {
                                  SkipRecommendations = true,
                              });
        }

        /// <summary>
        /// A modded copy without ModdingToolkit would write its saves into the Steam game's saves.
        /// Refuse to start it, and offer to install the toolkit.
        /// </summary>
        /// <returns>true if the game can start</returns>
        private bool ToolkitReadyToPlay(IRegistryQuerier registry)
        {
            if (CurrentInstance is not GameInstance inst
                || !CopyToolkit.Applies(inst))
            {
                return true;
            }
            if (CopyToolkit.Installed(inst, registry))
            {
                // The registry can't tell whether the files are still there
                if (CopyToolkit.FileProblem(inst) is not string problem)
                {
                    return true;
                }
                log.Warn(problem);
                currentUser.RaiseError("{0}", File.Exists(UpgradeJournal.PathIn(inst.GameDir))
                                                  ? problem
                                                  : string.Format(Properties.Resources.MainPlayFilesMissing,
                                                                  inst.Name));
                return false;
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
