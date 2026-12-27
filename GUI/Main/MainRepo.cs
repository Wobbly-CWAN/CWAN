using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Timers;
using System.Threading;
using System.Linq;
using System.Windows.Forms;
using Timer = System.Timers.Timer;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using Autofac;

using CKAN.Configuration;
using CKAN.Extensions;
using CKAN.GUI.Attributes;

// Don't warn if we use our own obsolete properties
#pragma warning disable 0618

namespace CKAN.GUI
{
    using RepoArgument = Tuple<bool, bool>;
    using RepoResult   = Tuple<RepositoryDataManager.UpdateResult, Dictionary<string, bool>, bool>;

    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class Main
    {
        public Timer? refreshTimer;

        public void UpdateRepo(bool forceFullRefresh = false, bool refreshWithoutChanges = false)
        {
            tabController.RenameTab(WaitTabPage.Name, Properties.Resources.MainRepoWaitTitle);
            savedListAfterOk = false;

            try
            {
                Wait.StartWaiting(UpdateRepo, PostUpdateRepo, true,
                                  new RepoArgument(forceFullRefresh, refreshWithoutChanges));
            }
            catch (Exception exc)
            {
                log.Error("Failed to start repo update!", exc);
            }

            DisableMainWindow();

            Wait.SetDescription(Properties.Resources.MainRepoContacting);
            ShowWaitDialog();
        }

        [ForbidGUICalls]
        private void UpdateRepo(object? sender, DoWorkEventArgs? e)
        {
            if (e?.Argument is (bool forceFullRefresh, bool refreshWithoutChanges)
                && CurrentInstance != null)
            {
                // Don't repeat this stuff if downloads fail
                currentUser.RaiseMessage(Properties.Resources.MainRepoScanning);
                log.Debug("Scanning before repo update");
                var regMgr = RegistryManager.Instance(CurrentInstance, repoData);
                bool scanChanged = regMgr.ScanUnmanagedFiles();

                // Note the current mods' compatibility for the NewlyCompatible filter
                var registry = regMgr.registry;
                var stabilityTolerance = CurrentInstance.StabilityToleranceConfig;

                var cancelTokenSrc = new CancellationTokenSource();
                Wait.OnCancel += cancelTokenSrc.Cancel;

                // Load cached data with progress bars instead of without if not already loaded
                // (which happens if auto-update is enabled, otherwise this is a no-op).
                // We need the old data to alert the user of newly compatible modules after update.
                repoData.Prepopulate(
                    registry.Repositories.Values.ToList(),
                    new ProgressImmediate<int>(p => currentUser.RaiseProgress(Properties.Resources.LoadingCachedRepoData, p)));

                var versionCriteria = CurrentInstance.VersionCriteria();
                var oldModules = registry.CompatibleModules(stabilityTolerance, versionCriteria)
                                         .ToDictionary(m => m.identifier, m => false);
                registry.IncompatibleModules(stabilityTolerance, versionCriteria)
                        .Where(m => !oldModules.ContainsKey(m.identifier))
                        .ToList()
                        .ForEach(m => oldModules.Add(m.identifier, true));

                using (var transaction = CkanTransaction.CreateTransactionScope())
                {
                    // Only way out is to return or throw
                    while (true)
                    {
                        var repos = registry.Repositories.Values.ToArray();
                        try
                        {
                            var downloader = new NetAsyncDownloader(currentUser, () => null, userAgent,
                                                                    cancelTokenSrc.Token);
                            downloader.TargetProgress += (target, remaining, total) =>
                            {
                                var repo = repos.FirstOrDefault(r => target.urls.Contains(r.uri));
                                if (repo != null && total > 0)
                                {
                                    Wait.SetProgress(repo.name, remaining, total);
                                }
                            };

                            currentUser.RaiseMessage(Properties.Resources.MainRepoUpdating);

                            var updateResult = repoData.Update(repos, CurrentInstance.Game,
                                                               forceFullRefresh, downloader, currentUser, userAgent);

                            // CWAN fork: the new list is saved by now, so a late cancel changes nothing.
                            // Throwing here left the old rows up with the new list's date.

                            if (updateResult == RepositoryDataManager.UpdateResult.NoChanges && scanChanged)
                            {
                                updateResult = RepositoryDataManager.UpdateResult.Updated;
                            }
                            e.Result = new RepoResult(updateResult, oldModules, refreshWithoutChanges);

                            // If we make it to the end, we are done
                            transaction.Complete();
                            return;
                        }
                        catch (DownloadErrorsKraken k)
                        {
                            log.Debug("Caught download errors kraken");
                            DownloadsFailedDialog? dfd = null;
                            Util.Invoke(this, () =>
                            {
                                dfd = new DownloadsFailedDialog(
                                    Properties.Resources.RepoDownloadsFailedMessage,
                                    Properties.Resources.RepoDownloadsFailedColHdr,
                                    // CWAN fork: aborting doesn't leave an empty list
                                    registry.HasAnyAvailable()
                                        ? Properties.Resources.RepoDownloadsFailedUseSavedBtn
                                        : Properties.Resources.RepoDownloadsFailedAbortBtn,
                                    k.Exceptions.Select(kvp => new KeyValuePair<object[], Exception>(
                                        repos.Where(r => kvp.Key.urls.Contains(r.uri))
                                             .ToArray(),
                                        kvp.Value)),
                                    // Rows are only linked to themselves
                                    (r1, r2) => r1 == r2);
                                dfd.ShowDialog(this);
                            });
                            var skip  = dfd?.Wait()?.Select(r => r as Repository)
                                                    .OfType<Repository>()
                                                    .ToArray();
                            var abort = dfd?.Abort;
                            dfd?.Dispose();
                            if (abort ?? false)
                            {
                                e.Result = new RepoResult(RepositoryDataManager.UpdateResult.Failed,
                                                          oldModules, refreshWithoutChanges);
                                throw new CancelledActionKraken();
                            }
                            if (skip != null && skip.Length > 0)
                            {
                                foreach (var r in skip)
                                {
                                    registry.RepositoriesRemove(r.name);
                                    needRegistrySave = true;
                                }
                            }

                            // Loop back around to retry
                        }
                    }
                }
            }
        }

        private void PostUpdateRepo(object? sender, RunWorkerCompletedEventArgs? e)
        {
            // CWAN fork (D47): images can change without a catalog change
            RefreshMediaInBackground();
            StartVersionCheck();
            if (e?.Error != null)
            {
                // CWAN fork: the refresh may have failed because this CWAN is too old
                ShowVersionNotice();
                // CWAN fork: the saved list will do, if there is one
                var then = FailedRefresh.Then(e.Error, HasSavedList(), SavedListOnScreen);
                switch (e.Error)
                {
                    case CancelledActionKraken k:
                        break;

                    case AggregateException exc:
                        foreach (var inner in exc.InnerExceptions
                                                 .SelectMany(inner =>
                                                     inner.TraverseNodes(ex => ex.InnerException)
                                                          .Reverse()))
                        {
                            log.Error(inner.Message, inner);
                            currentUser.RaiseMessage("{0}", inner.Message);
                        }
                        currentUser.RaiseMessage(Properties.Resources.MainRepoFailed);
                        break;

                    case Kraken kraken:
                        // Show nice message for known problems
                        log.Error(kraken.Message, kraken);
                        currentUser.RaiseMessage("{0}", kraken.Message);
                        currentUser.RaiseMessage(Properties.Resources.MainRepoFailed);
                        break;

                    case Exception exc:
                        // Show stack trace for code problems
                        log.Error(exc.Message, exc);
                        currentUser.RaiseMessage("{0}", exc.ToString());
                        currentUser.RaiseMessage(Properties.Resources.MainRepoFailed);
                        break;
                }
                switch (then)
                {
                    case AfterFailedRefresh.KeepList:
                    case AfterFailedRefresh.LoadSavedList:
                        ShowSavedList();
                        break;

                    case AfterFailedRefresh.SayNoList:
                        EnableMainWindow();
                        HideWaitDialog();
                        listIsOld = true;
                        ShowListAge();
                        break;

                    default:
                        EnableMainWindow();
                        savedListAfterOk = then == AfterFailedRefresh.FailurePageThenSavedList;
                        FailWaitDialog(Properties.Resources.MainFailedHeadline,
                                       Properties.Resources.MainRepoFailedHelp);
                        break;
                }
            }
            else if (e?.Result is (RepositoryDataManager.UpdateResult updateResult,
                                   Dictionary<string, bool>           oldModules,
                                   bool                               refreshWithoutChanges))
            {
                // CWAN fork: the list is as new as it gets
                listIsOld = false;
                HideListAge();
                switch (updateResult)
                {
                    case RepositoryDataManager.UpdateResult.NoChanges:
                        currentUser.RaiseMessage(Properties.Resources.MainRepoUpToDate);
                        // Reload rows if user added a cached repo repo
                        // CWAN fork (D112): or if the list of delisted mods changed
                        if (refreshWithoutChanges || DelistedChanged())
                        {
                            RefreshModList(false, oldModules);
                        }
                        else
                        {
                            // Nothing changed, just go back
                            EnableMainWindow();
                            HideWaitDialog();
                            Util.Invoke(this, ManageMods.ModGrid.Select);
                            // CWAN fork: the list isn't reloaded, so this is the chance to show it
                            ShowVersionNotice();
                        }
                        break;


                    case RepositoryDataManager.UpdateResult.OutdatedClient:
                        currentUser.RaiseMessage(Properties.Resources.MainRepoOutdatedClient);
                        if (CheckForCKANUpdate())
                        {
                            UpdateCKAN();
                        }
                        else
                        {
                            // No update available or user said no. Proceed as normal.
                            ShowRefreshQuestion();
                            UpgradeNotification();
                            RefreshModList(false, oldModules);
                        }
                        break;

                    case RepositoryDataManager.UpdateResult.Updated:
                    default:
                        currentUser.RaiseMessage(Properties.Resources.MainRepoSuccess);
                        ShowRefreshQuestion();
                        UpgradeNotification();
                        RefreshModList(false, oldModules);
                        break;
                }
            }
        }

        private void ShowRefreshQuestion()
        {
            if (configuration != null && !configuration.RefreshOnStartupNoNag)
            {
                configuration.RefreshOnStartupNoNag = true;
                if (!currentUser.RaiseYesNoDialog(Properties.Resources.MainRepoAutoRefreshPrompt))
                {
                    configuration.RefreshOnStartup = false;
                }
            }
        }

        public void InitRefreshTimer()
        {
            if (refreshTimer == null)
            {
                refreshTimer = new Timer
                {
                    AutoReset = true,
                    Enabled = true
                };
                refreshTimer.Elapsed += OnRefreshTimer;
            }
            UpdateRefreshTimer();
        }

        public void UpdateRefreshTimer()
        {
            refreshTimer?.Stop();
            IConfiguration cfg = ServiceLocator.Container.Resolve<IConfiguration>();

            // Interval is set to 1 minute * RefreshRate
            if (cfg.RefreshRate > 0 && refreshTimer != null)
            {
                refreshTimer.Interval = 1000 * 60 * cfg.RefreshRate;
                refreshTimer?.Start();
            }
        }

        private void OnRefreshTimer(object? sender, ElapsedEventArgs e)
        {
            // CWAN fork: there may be no instance, after a game that couldn't be opened
            if (CurrentInstance != null && MainMenu.Enabled && configuration != null && !configuration.RefreshPaused)
            {
                // Just a safety check
                UpdateRepo();
            }
        }

        private void UpgradeNotification()
        {
            if (ManageMods.MainModList?.Modules.Count(mod => mod.HasUpdate) is > 0 and int numUpgradeable)
            {
                Util.Invoke(this, () =>
                {
                    minimizeNotifyIcon.ShowBalloonTip(
                        10000,
                        string.Format(Properties.Resources.MainRepoBalloonTipDetails, numUpgradeable),
                        Properties.Resources.MainRepoBalloonTipTooltip,
                        ToolTipIcon.Info
                    );
                });
            }
        }
    }
}
