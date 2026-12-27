using System;
using System.IO;
using System.Transactions;
using System.Collections.Generic;
using System.Linq;

using Autofac;

using CKAN.Instances;
using CKAN.IO;
using CKAN.Configuration;
using CKAN.ConsoleUI.Toolkit;

namespace CKAN.ConsoleUI {

    /// <summary>
    /// Screen for installing mods
    /// </summary>
    public class InstallScreen : ProgressScreen {

        /// <summary>
        /// Initialize the Screen
        /// </summary>
        /// <param name="theme">The visual theme to use to draw the dialog</param>
        /// <param name="mgr">Game instance manager containing instances</param>
        /// <param name="repoData">Repository data manager providing info from repos</param>
        /// <param name="userAgent">HTTP useragent string to use</param>
        /// <param name="cp">Plan of mods to install or remove</param>
        /// <param name="dbg">True if debug options should be available, false otherwise</param>
        public InstallScreen(ConsoleTheme          theme,
                             GameInstanceManager   mgr,
                             RepositoryDataManager repoData,
                             string?               userAgent,
                             ChangePlan            cp,
                             bool                  dbg)
            : base(
                theme,
                Properties.Resources.InstallTitle,
                Properties.Resources.InstallMessage)
        {
            debug   = dbg;
            manager = mgr;
            plan    = cp;
            this.repoData = repoData;
            this.userAgent = userAgent;
        }

        /// <summary>
        /// Run the screen
        /// </summary>
        /// <param name="process">Framework parameter not used by this object</param>
        public override void Run(Action? process = null)
        {
            var rejected = new HashSet<CkanModule>();
            DrawBackground();
            if (manager.CurrentInstance != null && manager.Cache != null)
            {
                // CWAN fork: around the transaction, which can still roll back after the installer
                LoaderGuard? loaderGuard = null;
                try
                {
                    loaderGuard = LoaderGuard.Begin(manager.CurrentInstance,
                                                    RegistryManager.Instance(manager.CurrentInstance, repoData),
                                                    GuardOperation.Change, user: this);
                }
                catch (InPlaceRefusedKraken kraken)
                {
                    RaiseError("{0}", kraken.Message);
                    return;
                }
                using var guard     = loaderGuard;
                var       committed = false;
                using (TransactionScope trans = CkanTransaction.CreateTransactionScope()) {
                    var autoInstalled = new HashSet<CkanModule>();
                    bool retry = false;
                    do {
                        Draw();
                        var regMgr   = RegistryManager.Instance(manager.CurrentInstance, repoData);
                        var registry = regMgr.registry;
                        try {
                            // Reset this so we stop unless an exception sets it to true
                            retry = false;

                            var stabilityTolerance = manager.CurrentInstance.StabilityToleranceConfig;

                            // GUI prompts user to choose recs/sugs,
                            // CmdLine assumes recs and ignores sugs
                            if (plan.Install.Count > 0) {
                                // Track previously rejected optional dependencies and don't prompt for them again.
                                DependencyScreen ds = new DependencyScreen(theme, manager, manager.CurrentInstance, registry, userAgent, plan, rejected, debug);
                                if (ds.HaveOptions()) {
                                    LaunchSubScreen(ds);
                                }
                            }

                            // FUTURE: BackgroundWorker

                            HashSet<string>? possibleConfigOnlyDirs = null;

                            if (manager.Instances.Count > 0)
                            {
                                RaiseMessage(Properties.Resources.InstallDeduplicateScanning);
                            }
                            var deduper = new InstalledFilesDeduplicator(manager.CurrentInstance,
                                                                         manager.Instances.Values,
                                                                         repoData);

                            ModuleInstaller inst = new ModuleInstaller(manager.CurrentInstance, manager.Cache,
                                                                       ServiceLocator.Container.Resolve<IConfiguration>(),
                                                                       this);
                            if (plan.Remove.Count > 0) {
                                inst.UninstallList(plan.Remove, ref possibleConfigOnlyDirs, regMgr, true, new List<CkanModule>(plan.Install));
                                plan.Remove.Clear();
                            }
                            NetAsyncModulesDownloader dl = new NetAsyncModulesDownloader(this, manager.Cache, userAgent);
                            if (plan.Install.Count > 0) {
                                var installed = registry.InstalledModules
                                                        .Select(im => im.Module)
                                                        .ToArray();
                                // CWAN fork: for a new mod, the newest version that can be
                                // installed with the updates it needs
                                var picker = new InstallPicker(registry, manager.CurrentInstance,
                                                               Array.Empty<string>());
                                CkanModule? Pick(CkanModule m)
                                {
                                    if (registry.InstalledModule(m.identifier) != null)
                                    {
                                        return null;
                                    }
                                    var pick = picker.Pick(m.identifier,
                                                           plan.Install.Where(other => other != m)
                                                                       .ToArray());
                                    if (pick.WhyNotNewer != null)
                                    {
                                        RaiseMessage("{0}", pick.WhyNotNewer);
                                    }
                                    return pick.Module;
                                }
                                var iList = plan.Install
                                                .Select(m => Pick(m)
                                                             ?? Utilities.DefaultIfThrows(() =>
                                                                 registry.LatestAvailable(m.identifier, stabilityTolerance,
                                                                                          manager.CurrentInstance.VersionCriteria(),
                                                                                          null,
                                                                                          installed, plan.Install))
                                                             ?? m)
                                                .ToArray();
                                // CWAN fork: new mods go together with the updates, they may need them
                                var updates = registry.UpgradeableModulesWithNeeded(
                                                           manager.CurrentInstance, plan.Upgrade,
                                                           new HashSet<string>(), null,
                                                           iList.Where(m => registry.InstalledModule(m.identifier) == null)
                                                                .ToArray())
                                                      .Select(tuple => tuple.module)
                                                      .ToArray();
                                if (updates.Length > 0) {
                                    inst.Upgrade(iList.Concat(updates).ToArray(), dl, ref possibleConfigOnlyDirs, regMgr,
                                                 deduper, autoInstalled, options: resolvOpts(stabilityTolerance));
                                    plan.Upgrade.Clear();
                                } else {
                                    inst.InstallList(iList, resolvOpts(stabilityTolerance), regMgr,
                                                     ref possibleConfigOnlyDirs, deduper, userAgent, dl, autoInstalled);
                                }
                                plan.Install.Clear();
                            }
                            if (plan.Upgrade.Count > 0) {
                                var upgradeable = registry.UpgradeableModulesWithNeeded(manager.CurrentInstance,
                                                                                        plan.Upgrade,
                                                                                        new HashSet<string>())
                                                          .Select(tuple => tuple.module)
                                                          .ToArray();
                                inst.Upgrade(upgradeable, dl, ref possibleConfigOnlyDirs, regMgr, deduper, autoInstalled);
                                plan.Upgrade.Clear();
                            }
                            if (plan.Replace.Count > 0) {
                                inst.Replace(AllReplacements(plan.Replace), resolvOpts(stabilityTolerance), dl,
                                             ref possibleConfigOnlyDirs, regMgr, deduper, true);
                            }

                            trans.Complete();
                            committed = true;
                            // Don't let the installer re-use old screen references
                            inst.User = new NullUser();

                            HandlePossibleConfigOnlyDirs(theme, registry, possibleConfigOnlyDirs);

                        } catch (TooManyModsProvideKraken ex) {
                            var ch = new ConsoleChoiceDialog<CkanModule>(
                                theme,
                                ex.Message,
                                Properties.Resources.InstallTooManyModsNameHeader,
                                ex.modules.ToList(),
                                mod => mod.ToString(),
                                (a, b) => (repoData.GetDownloadCount(registry.Repositories.Values, b.identifier) ?? 0)
                                          - (repoData.GetDownloadCount(registry.Repositories.Values, a.identifier) ?? 0)
                            );
                            var chosen = ch.Run();
                            DrawBackground();
                            if (chosen != null) {
                                // Use chosen to continue installing
                                plan.Install.Add(chosen);
                                autoInstalled.Add(chosen);
                                retry = true;
                            }

                        } catch (CancelledActionKraken) {
                            // Don't need to tell the user they just cancelled out.
                        } catch (RequestThrottledKraken ex) {
                            if (RaiseYesNoDialog(string.Format(Properties.Resources.InstallAuthTokenPrompt, ex.Message))) {
                                if (ex.infoUrl != null) {
                                    ModInfoScreen.LaunchURL(theme, ex.infoUrl);
                                }
                                LaunchSubScreen(new AuthTokenScreen(theme));
                            }
                        } catch (Kraken kraken) {
                            // Show nice message for mod problems
                            RaiseError("{0}", kraken.Message);
                            RaiseMessage(Properties.Resources.InstallFilesReverted);
                        } catch (Exception exc) {
                            // Show stack trace for code problems
                            RaiseError("{0}", exc.ToString());
                            RaiseMessage(Properties.Resources.InstallFilesReverted);
                        }
                    } while (retry);
                }
                if (committed)
                {
                    guard?.Complete();
                }
            }
        }

        private void HandlePossibleConfigOnlyDirs(ConsoleTheme     theme,
                                                  Registry         registry,
                                                  HashSet<string>? possibleConfigOnlyDirs)
        {
            if (possibleConfigOnlyDirs != null && manager.CurrentInstance != null
                // CWAN fork: nothing of the player's is deleted there; Unmod moves it aside
                && !CopyMetadata.IsInPlaceGame(manager.CurrentInstance.GameDir))
            {
                // Check again for registered files, since we may
                // just have installed or upgraded some
                possibleConfigOnlyDirs.RemoveWhere(
                    d => !Directory.Exists(d)
                         || Directory.EnumerateFileSystemEntries(d, "*", SearchOption.AllDirectories)
                                     .Select(absF => manager.CurrentInstance.ToRelativeGameDir(absF))
                                     .Any(relF => registry.FileOwner(relF) != null));
                if (possibleConfigOnlyDirs.Count > 0)
                {
                    LaunchSubScreen(new DeleteDirectoriesScreen(theme, manager.CurrentInstance, possibleConfigOnlyDirs));
                }
            }
        }

        private IEnumerable<ModuleReplacement> AllReplacements(IEnumerable<string> identifiers)
        {
            if (manager.CurrentInstance != null)
            {
                IRegistryQuerier registry = RegistryManager.Instance(manager.CurrentInstance, repoData).registry;

                foreach (string id in identifiers) {
                    var repl = registry.GetReplacement(
                        id, manager.CurrentInstance.StabilityToleranceConfig,
                        manager.CurrentInstance.VersionCriteria());
                    if (repl != null) {
                        yield return repl;
                    }
                }
            }
        }

        private static RelationshipResolverOptions resolvOpts(StabilityToleranceConfig stabTolCfg)
            => new RelationshipResolverOptions(stabTolCfg) {
            with_all_suggests              = false,
            with_suggests                  = false,
            with_recommends                = false,
            without_toomanyprovides_kraken = false,
            without_enforce_consistency    = false
        };

        private readonly GameInstanceManager   manager;
        private readonly RepositoryDataManager repoData;
        private readonly string?               userAgent;
        private readonly ChangePlan            plan;
        private readonly bool                  debug;
    }

}
