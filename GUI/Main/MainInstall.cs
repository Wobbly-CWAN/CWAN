using System;
using System.IO;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Transactions;
using System.Threading;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using Autofac;

using CKAN.IO;
using CKAN.GUI.Attributes;
using CKAN.Configuration;
using CKAN.Extensions;
using CKAN.Instances;
using CKAN.Versioning;

// Don't warn if we use our own obsolete properties
#pragma warning disable 0618

namespace CKAN.GUI
{
    using InstallResult = Tuple<bool, List<ModChange>>;

    /// <summary>
    /// Type expected by InstallMods in DoWorkEventArgs.Argument
    /// Not a `using` because it's used by other files
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public class InstallArgument : Tuple<List<ModChange>, RelationshipResolverOptions>
    {
        public InstallArgument(List<ModChange> changes, RelationshipResolverOptions options)
            : base(changes, options)
        { }

        /// <summary>
        /// CWAN fork: install without the recommendations and suggestions screen,
        /// e.g. ModdingToolkit right after making a copy (D27, D30)
        /// </summary>
        public bool SkipRecommendations { get; set; }
    }

    public partial class Main
    {
        // CWAN fork: what Retry does again
        private InstallArgument? lastInstall;

        /// <summary>
        /// Initiate the GUI installer flow for one specific module
        /// </summary>
        /// <param name="registry">Reference to the registry</param>
        /// <param name="modules">Modules to install</param>
        public void InstallModuleDriver(IRegistryQuerier registry, IEnumerable<CkanModule> modules)
        {
            if (CurrentInstance != null)
            {
                try
                {
                    DisableMainWindow();
                    var userChangeSet = new List<ModChange>();
                    foreach (var module in modules)
                    {
                        var installed = registry.InstalledModule(module.identifier);
                        if (installed != null)
                        {
                            // Already installed, remove it first
                            userChangeSet.Add(new ModChange(installed.Module, GUIModChangeType.Remove,
                                                            ServiceLocator.Container.Resolve<IConfiguration>()));
                        }
                        // Install the selected mod
                        userChangeSet.Add(new ModChange(module, GUIModChangeType.Install,
                                                        ServiceLocator.Container.Resolve<IConfiguration>()));
                    }
                    if (userChangeSet.Count > 0)
                    {
                        // Resolve the provides relationships in the dependencies
                        Wait.StartWaiting(InstallMods, PostInstallMods, true,
                            new InstallArgument(userChangeSet,
                                                RelationshipResolverOptions.DependsOnlyOpts(CurrentInstance.StabilityToleranceConfig)));
                    }
                }
                catch
                {
                    // If we failed, do the clean-up normally done by PostInstallMods.
                    EnableMainWindow();
                    HideWaitDialog();
                }
            }
        }

        [ForbidGUICalls]
        private void InstallMods(object? sender, DoWorkEventArgs? e)
        {
            bool canceled = false;
            if (CurrentInstance != null
                && Manager.Cache != null
                && e?.Argument is (List<ModChange> changes, RelationshipResolverOptions options))
            {
                // CWAN fork: name the page right away (the resources need the GUI thread)
                Util.Invoke(this, () =>
                {
                    tabController.RenameTab(WaitTabPage.Name, Properties.Resources.MainInstallWaitTitle);
                });
                lastInstall = e.Argument as InstallArgument;
                var cancelTokenSrc = new CancellationTokenSource();
                Wait.OnCancel += () =>
                {
                    canceled = true;
                    cancelTokenSrc.Cancel();
                };

                var registry_manager = RegistryManager.Instance(CurrentInstance, repoData);

                currentUser.RaiseMessage(Properties.Resources.MainRepoScanning);
                registry_manager.ScanUnmanagedFiles();

                var registry = registry_manager.registry;
                var stabilityTolerance = CurrentInstance.StabilityToleranceConfig;
                var installer = new ModuleInstaller(CurrentInstance, Manager.Cache,
                                                    ServiceLocator.Container.Resolve<IConfiguration>(),
                                                    currentUser, cancelTokenSrc.Token);
                // Avoid accumulating multiple event handlers
                installer.OneComplete     -= OnModInstalled;
                installer.InstallProgress -= OnModInstalling;
                installer.OneComplete     += OnModInstalled;
                installer.InstallProgress += OnModInstalling;
                installer.RemoveProgress  -= OnModRemoving;
                installer.RemoveProgress  += OnModRemoving;

                // this will be the final list of mods we want to install
                var toInstall   = new List<CkanModule>();
                var autoInstalled = new HashSet<CkanModule>();
                var toUninstall = new HashSet<CkanModule>();
                var toUpgrade   = new HashSet<CkanModule>();

                // Check whether we need an explicit Remove call for auto-removals.
                // If there's an Upgrade or a user-initiated Remove, they'll take care of it.
                var needRemoveForAuto = changes.All(ch => ch.ChangeType == GUIModChangeType.Install
                                                          || ch.IsAutoRemoval);

                var skipFiles = changes.OfType<ModReinstall>()
                                       .Where(ch => ch.SkipReinstallingFiles)
                                       .Select(ch => ch.Mod)
                                       .ToHashSet();

                // First compose sets of what the user wants installed, upgraded, and removed.
                foreach (ModChange change in changes)
                {
                    switch (change.ChangeType)
                    {
                        case GUIModChangeType.Remove:
                            // Let Upgrade and Remove handle auto-removals to avoid cascade-removal of depending mods.
                            // Unless auto-removal is the ONLY thing in the changeset, in which case
                            // filtering these out would give us a completely empty changeset.
                            if (needRemoveForAuto || !change.IsAutoRemoval)
                            {
                                toUninstall.Add(change.Mod);
                            }
                            break;
                        case GUIModChangeType.Update:
                            toUpgrade.Add(change is ModUpgrade mu ? mu.targetMod
                                                                  : change.Mod);
                            break;
                        case GUIModChangeType.Install:
                            toInstall.Add(change.Mod);
                            break;
                        case GUIModChangeType.Replace:
                            var repl = registry.GetReplacement(change.Mod, stabilityTolerance, CurrentInstance.VersionCriteria());
                            if (repl != null)
                            {
                                toUninstall.Add(repl.ToReplace);
                                if (!toInstall.Contains(repl.ReplaceWith))
                                {
                                    toInstall.Add(repl.ReplaceWith);
                                }
                            }
                            break;
                    }
                }

                // Version changes of installed mods go through Upgrade with the other upgrades,
                // so dependencies that are upgraded in the same changeset are seen (CWAN: upgrade-all + install bug)
                ModuleInstaller.MoveVersionChangesToUpgrades(registry, toInstall, toUninstall, toUpgrade);

                Util.Invoke(this, () => UseWaitCursor = true);
                try
                {
                    var sourceModules = changes.Where(ch => ch.ChangeType is GUIModChangeType.Install
                                                                          or GUIModChangeType.Update)
                                               .Select(ch => ch.Mod)
                                               .ToHashSet();
                    var shown = new HashSet<CkanModule>();
                    // Prompt for recommendations and suggestions, if any
                    var labels = ModuleLabelList.ModuleLabels
                                                .LabelsFor(CurrentInstance.Name)
                                                .ToList();
                    var coreConfig = ServiceLocator.Container.Resolve<IConfiguration>();
                    // The recommendations screen's conflicts check needs to know about all removals, auto or not
                    var allUninstalling = toUninstall.Concat(changes.Where(ch => ch.IsAutoRemoval)
                                                     .Select(ch => ch.Mod))
                                                     .Distinct()
                                                     .ToArray();
                    while (e.Argument is not InstallArgument { SkipRecommendations: true }
                           && ModuleInstaller.FindRecommendations(
                        CurrentInstance, sourceModules, toInstall, allUninstalling, shown, registry,
                        out Dictionary<CkanModule, Tuple<bool, List<string>>> recommendations,
                        out Dictionary<CkanModule, List<string>> suggestions,
                        out Dictionary<CkanModule, HashSet<string>> supporters)
                        && configuration != null)
                    {
                        tabController.ShowTab(ChooseRecommendedModsTabPage.Name, 3);
                        ChooseRecommendedMods.LoadRecommendations(
                            // CWAN fork: with the updates, or a new mod conflicts with a version that's replaced
                            registry, ModuleInstaller.AndUpgrades(toInstall, toUpgrade),
                            allUninstalling.Concat(ModuleInstaller.ReplacedBy(registry, toUpgrade)).ToArray(),
                            CurrentInstance.VersionCriteria(), Manager.Cache,
                            CurrentInstance.Game, labels, coreConfig, configuration,
                            recommendations, suggestions, supporters);
                        tabController.SetTabLock(true);
                        shown.UnionWith(recommendations.Keys);
                        shown.UnionWith(suggestions.Keys);
                        shown.UnionWith(supporters.Keys);
                        Util.Invoke(this, () => UseWaitCursor = false);

                        var result = ChooseRecommendedMods.Wait();

                        tabController.SetTabLock(false);
                        tabController.ShowTab(WaitTabPage.Name);
                        tabController.HideTab(ChooseRecommendedModsTabPage.Name);
                        if (result == null)
                        {
                            e.Result = new InstallResult(false, changes);
                            throw new CancelledActionKraken();
                        }
                        else
                        {
                            sourceModules.UnionWith(result);
                            toInstall = toInstall.Concat(result).Distinct().ToList();
                        }
                    }
                }
                finally
                {
                    // Make sure the progress tab always shows up with a normal cursor even if an exception is thrown
                    Util.Invoke(this, () => UseWaitCursor = false);
                    ShowWaitDialog();
                }

                // Now let's make all our changes.
                Util.Invoke(this, () =>
                {
                    // Need to be on the GUI thread to get the translated string
                    tabController.RenameTab(WaitTabPage.Name, Properties.Resources.MainInstallWaitTitle);
                });
                tabController.SetTabLock(true);

                var downloader = new NetAsyncModulesDownloader(currentUser, Manager.Cache, userAgent,
                                                               cancelTokenSrc.Token);
                downloader.DownloadProgress += OnModDownloading;
                downloader.StoreProgress    += OnModValidating;

                if (Manager.Instances.Count > 1)
                {
                    currentUser.RaiseMessage(Properties.Resources.MainInstallDeduplicateScanning);
                }
                var deduper = new InstalledFilesDeduplicator(CurrentInstance,
                                                             Manager.Instances.Values,
                                                             repoData);

                HashSet<string>? possibleConfigOnlyDirs = null;

                // CWAN fork: a game modded in place has its mods switched off until the
                // transactions below have committed or rolled back
                using var guard = LoaderGuard.Begin(CurrentInstance, registry_manager,
                                                    GuardOperation.Change, user: currentUser);

                // Checks if all actions were successful
                // Uninstall/installs/upgrades until every list is empty
                // If the queue is NOT empty, resolvedAllProvidedMods is false until the action is done
                for (bool resolvedAllProvidedMods = false; !resolvedAllProvidedMods;)
                {
                    // Treat whole changeset as atomic
                    using (var transaction = CkanTransaction.CreateTransactionScope())
                    {
                        // Don't repeat these steps within the same transaction
                        bool didUninstall = false;
                        bool didInstall   = false;
                        // Re-use the transaction for providing mod prompts
                        while (!resolvedAllProvidedMods
                               && Transaction.Current?.TransactionInformation.Status != TransactionStatus.Aborted)
                        {
                            try
                            {
                                e.Result = new InstallResult(false, changes);
                                // CWAN fork: recommended mods and modpacks can need updates that weren't in the change list
                                var held   = ModuleLabelList.ModuleLabels.HeldIdentifiers(CurrentInstance);
                                var needed = registry.UpgradeableModulesWithNeeded(
                                                          CurrentInstance, Array.Empty<string>(),
                                                          held.Concat(toUninstall.Concat(toUpgrade)
                                                                                 .Select(m => m.identifier))
                                                              .ToHashSet(),
                                                          null,
                                                          toInstall.Where(m => registry.InstalledModule(m.identifier) == null)
                                                                   .ToArray())
                                                     .Select(tuple => tuple.module)
                                                     .ToArray();
                                toUpgrade.UnionWith(needed);
                                if (!canceled && toUninstall.Count > 0 && !didUninstall)
                                {
                                    installer.UninstallList(toUninstall.Select(m => m.identifier),
                                        ref possibleConfigOnlyDirs, registry_manager, false, toInstall);
                                    didUninstall = true;
                                }
                                // CWAN fork: with updates, Upgrade installs the new mods too, they may need the updates
                                if (!canceled && toInstall.Count > 0 && !didInstall && toUpgrade.Count == 0)
                                {
                                    installer.InstallList(toInstall, options, registry_manager, ref possibleConfigOnlyDirs,
                                                          deduper, userAgent, downloader, autoInstalled, false);
                                    didInstall = true;
                                }
                                if (!canceled && toUpgrade.Count > 0)
                                {
                                    installer.Upgrade(ModuleInstaller.WithUpgrades(registry, toInstall, toUpgrade), downloader,
                                                      ref possibleConfigOnlyDirs, registry_manager,
                                                      deduper, autoInstalled, skipFiles, true, false, options);
                                }
                                if (canceled)
                                {
                                    e.Result = new InstallResult(false, changes);
                                    throw new CancelledActionKraken();
                                }
                                transaction.Complete();
                                resolvedAllProvidedMods = true;
                            }
                            catch (ModuleDownloadErrorsKraken k)
                            {
                                // Get full changeset (toInstall only includes user's selections, not dependencies)
                                var crit = CurrentInstance.VersionCriteria();
                                var fullChangeset = new RelationshipResolver(
                                    ModuleInstaller.AndUpgrades(toInstall, toUpgrade),
                                    // CWAN fork: this throws if an update conflicts with a version that's replaced
                                    toUninstall.Concat(ModuleInstaller.ReplacedBy(registry, toUpgrade)),
                                    options, registry, CurrentInstance.Game, crit
                                ).ModList().ToList();
                                DownloadsFailedDialog? dfd = null;
                                Util.Invoke(this, () =>
                                {
                                    dfd = new DownloadsFailedDialog(
                                        Properties.Resources.ModDownloadsFailedMessage,
                                        Properties.Resources.ModDownloadsFailedColHdr,
                                        Properties.Resources.ModDownloadsFailedAbortBtn,
                                        k.Exceptions.Select(kvp => new KeyValuePair<object[], Exception>(
                                            fullChangeset.Where(m => (m.download ?? Enumerable.Empty<Uri>())
                                                                         .IntersectsWith(kvp.Key.download ?? Enumerable.Empty<Uri>()))
                                                         .ToArray(),
                                            kvp.Value)),
                                        (m1, m2) => (m1 as CkanModule)?.download == (m2 as CkanModule)?.download);
                                     dfd.ShowDialog(this);
                                });
                                var skip  = (dfd?.Wait()?.OfType<CkanModule>() ?? Enumerable.Empty<CkanModule>())
                                                         .ToArray();
                                var abort = dfd?.Abort ?? false;
                                dfd?.Dispose();
                                if (abort)
                                {
                                    canceled = true;
                                    e.Result = new InstallResult(false, changes);
                                    throw new CancelledActionKraken();
                                }

                                if (skip.Length > 0)
                                {
                                    // Remove mods from changeset that user chose to skip
                                    // and any mods depending on them
                                    var dependers = Registry.FindReverseDependencies(
                                            skip.Select(s => s.identifier).ToList(),
                                            Array.Empty<CkanModule>(),
                                            registry.InstalledModules.Select(im => im.Module)
                                                                     .Concat(fullChangeset)
                                                                     .ToArray(),
                                            registry.InstalledDlls, registry.InstalledDlc,
                                            // Consider virtual dependencies satisfied so user can make a new choice if they skip
                                            rel => CanChooseAgain(rel, toInstall, registry, stabilityTolerance, crit))
                                        .ToHashSet();
                                    toInstall.RemoveAll(m => dependers.Contains(m.identifier));
                                }

                                // Now we loop back around again
                            }
                            catch (TooManyModsProvideKraken k)
                            {
                                // Prompt user to choose which mod to use
                                tabController.ShowTab(ChooseProvidedModsTabPage.Name, 3);
                                Util.Invoke(this, () => StatusProgress.Visible = false);
                                var repoData = ServiceLocator.Container.Resolve<RepositoryDataManager>();
                                ChooseProvidedMods.LoadProviders(
                                    k.Message,
                                    k.modules.OrderByDescending(Manager.Cache.IsCached)
                                             .ThenByDescending(m => repoData.GetDownloadCount(registry.Repositories.Values,
                                                                                              m.identifier)
                                                                    ?? 0)
                                             .ThenByDescending(m => m.identifier == k.requested)
                                             .ThenBy(m => m.name)
                                             .ToList(),
                                    Manager.Cache,
                                    ServiceLocator.Container.Resolve<IConfiguration>());
                                tabController.SetTabLock(true);
                                var chosen = ChooseProvidedMods.Wait();
                                // Close the selection prompt
                                tabController.SetTabLock(false);
                                if (chosen != null)
                                {
                                    // User picked a mod, queue it up for installation
                                    toInstall.Add(chosen);
                                    autoInstalled.Add(chosen);
                                    // DON'T return so we can loop around and try the above InstallList call again
                                    tabController.ShowTab(WaitTabPage.Name);
                                    tabController.HideTab(ChooseProvidedModsTabPage.Name);
                                    Util.Invoke(this, () => StatusProgress.Visible = true);
                                }
                                else
                                {
                                    tabController.HideTab(ChooseProvidedModsTabPage.Name);
                                    e.Result = new InstallResult(false, changes);
                                    throw new CancelledActionKraken();
                                }
                            }
                        }
                    }
                }
                guard.Complete();
                guard.Dispose();

                // The mods are installed by now, so a problem here is not a failed install
                try
                {
                    HandlePossibleConfigOnlyDirs(registry, possibleConfigOnlyDirs);
                }
                catch (Exception exc)
                {
                    log.Warn("Could not check for leftover folders", exc);
                }
                e.Result = new InstallResult(true, changes);
            }
        }

        [ForbidGUICalls]
        private void HandlePossibleConfigOnlyDirs(Registry registry, HashSet<string>? possibleConfigOnlyDirs)
        {
            if (CurrentInstance != null && possibleConfigOnlyDirs != null
                // CWAN fork: nothing of the player's is deleted there; Unmod moves it aside
                && !CopyMetadata.IsInPlaceGame(CurrentInstance.GameDir))
            {
                // Check again for registered files, since we may
                // just have installed or upgraded some
                possibleConfigOnlyDirs.RemoveWhere(
                    d => !Directory.Exists(d)
                         || Directory.EnumerateFileSystemEntries(d, "*", SearchOption.AllDirectories)
                                     .Select(absF => CurrentInstance.ToRelativeGameDir(absF))
                                     .Any(relF => registry.FileOwner(relF) != null));
                if (possibleConfigOnlyDirs.Count > 0)
                {
                    Util.Invoke(this, () => StatusLabel.ToolTipText = StatusLabel.Text = "");
                    tabController.ShowTab(DeleteDirectoriesTabPage.Name, 4);
                    tabController.SetTabLock(true);

                    DeleteDirectories.LoadDirs(CurrentInstance, possibleConfigOnlyDirs);

                    // Wait here for the GUI process to finish dealing with the user
                    if (DeleteDirectories.Wait(out HashSet<string>? toDelete))
                    {
                        foreach (string dir in toDelete)
                        {
                            try
                            {
                                Directory.Delete(dir, true);
                            }
                            catch
                            {
                                // Don't worry if it doesn't work, just keep going
                            }
                        }
                    }

                    tabController.ShowTab(WaitTabPage.Name);
                    tabController.HideTab(DeleteDirectoriesTabPage.Name);
                    tabController.SetTabLock(false);
                }
            }
        }

        /// <summary>
        /// React to data received for a module
        /// </summary>
        /// <param name="mod">The module that is being downloaded</param>
        /// <param name="remaining">Number of bytes left to download</param>
        /// <param name="total">Number of bytes in complete download</param>
        public void OnModDownloading(CkanModule mod, long remaining, long total)
        {
            if (total > 0)
            {
                Wait.SetProgress(string.Format(Properties.Resources.Downloading,
                                               mod.name),
                                 remaining, total);
            }
        }

        private void OnModValidating(CkanModule mod, long remaining, long total)
        {
            if (total > 0)
            {
                Wait.SetProgress(string.Format(Properties.Resources.ValidatingDownload,
                                               mod.name),
                                 remaining, total);
            }
        }

        private void OnModInstalling(CkanModule mod, long remaining, long total)
        {
            if (total > 0)
            {
                Wait.SetProgress(string.Format(Properties.Resources.MainInstallInstallingMod,
                                               mod.name),
                                 remaining, total);
            }
        }

        private void OnModRemoving(InstalledModule instMod, long remaining, long total)
        {
            if (total > 0)
            {
                Wait.SetProgress(string.Format(Properties.Resources.MainInstallRemovingMod,
                                               instMod.Module.name),
                                 remaining, total);
            }
        }

        private void OnModInstalled(CkanModule mod)
        {
            LabelsAfterInstall(mod);
        }

        /// <summary>
        /// CWAN fork: the line for after the list has loaded again, which clears the status bar
        /// </summary>
        private string? doneLine;

        /// <summary>CWAN fork: the mod whose "How to use it" that line links to</summary>
        private string? doneHowTo;

        /// <summary>The first mod installed that says how to use it, or null</summary>
        internal static string? HowToTarget(IEnumerable<ModChange> done)
            => done.FirstOrDefault(ch => ch.ChangeType == GUIModChangeType.Install
                                         && !IsLibrary(ch.Mod)
                                         && ch.Mod.howto is { Count: > 0 })
                   ?.Mod.identifier;

        /// <param name="done">What was changed</param>
        /// <param name="left">Installed mods that aren't libraries, counted after the change</param>
        internal static string DoneText(IReadOnlyCollection<ModChange> done, int left)
        {
            if (done.Count > 0 && done.All(ch => ch.ChangeType == GUIModChangeType.Remove))
            {
                // Libraries that go along aren't counted, unless nothing else goes
                var mods    = done.Where(ch => !IsLibrary(ch.Mod)).ToArray();
                var removed = mods.Length > 0 ? mods : done.ToArray();
                var format  = removed.Length > 1
                                  ? left == 0 ? Properties.Resources.MainRemovedSeveralNoneLeft
                                              : Properties.Resources.MainRemovedSeveralSomeLeft
                                  : left == 0 ? Properties.Resources.MainRemovedOneNoneLeft
                                  : left == 1 ? Properties.Resources.MainRemovedOneOneLeft
                                              : Properties.Resources.MainRemovedOneMoreLeft;
                return string.Format(format, removed[0].Mod.name, left);
            }
            // Only helpers so far, as after the first start
            return done.Count > 0 && left == 0
                   && done.All(ch => ch.ChangeType is GUIModChangeType.Install or GUIModChangeType.Update
                                     && IsLibrary(ch.Mod))
                       ? Properties.Resources.MainReadyForMods
                       : Properties.Resources.MainInstallSuccess;
        }

        /// <summary>A mod's name is in the line, and its braces aren't places to fill in</summary>
        internal static void SayDone(IUser user, string line)
            => user.RaiseMessage("{0}", line);

        /// <summary>
        /// CWAN fork: whether a dependency whose download was skipped is asked about again.
        /// Only if the skipped mod was the user's choice. Without a question,
        /// the next round would pick the same mod again.
        /// </summary>
        internal static bool CanChooseAgain(RelationshipDescriptor          rel,
                                            IReadOnlyCollection<CkanModule> toInstall,
                                            IRegistryQuerier                registry,
                                            StabilityToleranceConfig        stabilityTolerance,
                                            GameVersionCriteria             crit)
            => toInstall.Any(rel.WithinBounds)
               && rel.LatestAvailableWithProvides(registry, stabilityTolerance, crit).Count > 1;

        private static bool IsLibrary(CkanModule mod)
            => mod.Tags?.Contains("library") ?? false;

        private void PostInstallMods(object? sender, RunWorkerCompletedEventArgs? e)
        {
            if (e?.Error != null)
            {
                playAfterInstall = null;
                doneLine = null;
                // CWAN fork: with the mods of a game modded in place off, only that is said.
                // MainInstallFailedHelp would claim that all is as before.
                // A refusal's own text is out of date if the loader only goes off now, and a
                // refusal because the mods are off needs the same buttons. Any other one
                // (the game runs) says what to do itself.
                var switched = SwitchedOffBrokenLoader();
                var refusal  = e.Error as InPlaceRefusedKraken;
                if ((switched || refusal == null || refusal.Problem.Code == ProblemCode.T23)
                    && ModsOffProblem() is Problem off)
                {
                    if (e.Error is CancelledActionKraken)
                    {
                        // Its message is only a type name
                        ManageMods_ClearStatusBar();
                    }
                    else
                    {
                        currentUser.RaiseMessage("{0}", e.Error.Message);
                    }
                    // T30 has no choices to offer
                    if (off.Code == ProblemCode.T30)
                    {
                        Wait.RetryEnabled = e.Error is not CancelledActionKraken;
                        FailWaitDialog(Properties.Resources.MainFailedHeadline, off.Text);
                        return;
                    }
                    EnableMainWindow();
                    HideWaitDialog();
                    SayModsOff(off);
                    return;
                }
                switch (e.Error)
                {
                    case CancelledActionKraken:
                        // User already knows they cancelled, get out
                        EnableMainWindow();
                        HideWaitDialog();
                        ManageMods_ClearStatusBar();
                        return;

                    case RequestThrottledKraken exc:
                        string msg = exc.Message;
                        currentUser.RaiseMessage("{0}", msg);
                        if (configuration != null && CurrentInstance != null
                            && YesNoDialog(string.Format(Properties.Resources.MainInstallOpenSettingsPrompt, msg),
                                Properties.Resources.MainInstallOpenSettings,
                                Properties.Resources.MainInstallNo))
                        {
                            // Launch the URL describing this host's throttling practices, if any
                            if (exc.infoUrl != null)
                            {
                                Utilities.ProcessStartURL(exc.infoUrl.ToString());
                            }
                            // Now pretend they clicked the menu option for the settings
                            Enabled = false;
                            new SettingsDialog(ServiceLocator.Container.Resolve<IConfiguration>(),
                                               configuration,
                                               RegistryManager.Instance(CurrentInstance, repoData),
                                               updater,
                                               currentUser,
                                               userAgent)
                                .ShowDialog(this);
                            Enabled = true;
                        }
                        break;

                    case TransactionalKraken exc:
                        // Thrown when the Registry tries to enlist with multiple different transactions
                        // Want to see the stack trace for this one
                        currentUser.RaiseMessage("{0}", exc.ToString());
                        currentUser.RaiseError("{0}", exc.ToString());
                        break;

                    // CWAN fork: the text says it all, and nothing was changed or undone
                    case InPlaceRefusedKraken refused:
                        currentUser.RaiseMessage("{0}", refused.Message);
                        Wait.RetryEnabled = true;
                        FailWaitDialog(Properties.Resources.MainFailedHeadline, refused.Message);
                        return;

                    case Kraken kraken:
                        // Show nice message for mod problems
                        currentUser.RaiseMessage("{0}", kraken.Message);
                        currentUser.RaiseMessage(Properties.Resources.MainInstallGameDataReverted);
                        break;

                    default:
                        // Show stack trace for code problems
                        currentUser.RaiseMessage("{0}", e.Error.ToString());
                        currentUser.RaiseMessage(Properties.Resources.MainInstallGameDataReverted);
                        break;
                }

                Wait.RetryEnabled = true;
                FailWaitDialog(Properties.Resources.MainFailedHeadline,
                               Properties.Resources.MainInstallFailedHelp);
            }
            // The Result property throws if InstallMods threw (!!!)
            else if (e?.Result is (bool success, List<ModChange> done))
            {
                // CWAN fork: not a success if the mods are left off
                if (ModsOffProblem() is Problem off)
                {
                    doneLine = null;
                    // The refresh below would start the game
                    playAfterInstall = null;
                    if (off.Code == ProblemCode.T30)
                    {
                        currentUser.RaiseError("{0}", off.Text);
                    }
                    else
                    {
                        HideWaitDialog();
                        EnableMainWindow();
                        if (!SayModsOff(off))
                        {
                            return;
                        }
                        // The refresh below would only try a pending first install again
                        skipToolkitInstall = true;
                    }
                }
                else
                {
                    doneLine = DoneText(done,
                                        CurrentInstance == null
                                            ? 0
                                            : RegistryManager.Instance(CurrentInstance, repoData)
                                                             .registry.InstalledModules
                                                             .Count(im => !IsLibrary(im.Module)));
                    doneHowTo = doneLine == Properties.Resources.MainInstallSuccess
                                    ? HowToTarget(done)
                                    : null;
                    SayDone(currentUser, doneLine);
                    if (success)
                    {
                        SayModsAreOn();
                    }
                }
                // Rebuilds the list of GUIMods
                RefreshModList(false);
            }
        }
    }
}
