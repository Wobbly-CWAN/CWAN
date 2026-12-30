using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using log4net;
using Autofac;

using CKAN.IO;
using CKAN.Games;
using CKAN.Instances;
using CKAN.Versioning;
using CKAN.GUI.Attributes;
using CKAN.Configuration;

// Don't warn if we use our own obsolete properties
#pragma warning disable 0618

namespace CKAN.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class Main : Form, IMessageFilter
    {
        private static readonly ILog log = LogManager.GetLogger(typeof(Main));

        // Stuff we set in the constructor and never change
        public readonly IUser currentUser;
        public readonly GameInstanceManager Manager;
        public GameInstance? CurrentInstance => Manager.CurrentInstance;
        private readonly RepositoryDataManager repoData;
        private readonly string? userAgent;
        private readonly AutoUpdate updater;
        public bool Waiting => Wait.Busy;

        // Stuff we set when the game instance changes
        public GUIConfiguration? configuration;
        public PluginController? pluginController;

        private readonly TabController tabController;
        private string? focusIdent;

        private bool needRegistrySave = false;

        [Obsolete("Main.Instance is a global singleton. Find a better way to access this object.")]
        public static Main? Instance { get; private set; }

        /// <summary>
        /// Set up the main form's core properties quickly.
        /// This should have NO UI interactions!
        /// A constructor just initializes the object, it doesn't ask the user questions.
        /// That's the job of OnLoad or OnShown.
        /// </summary>
        /// <param name="cmdlineArgs">The strings from the command line that launched us</param>
        /// <param name="mgr">Game instance manager created by the cmdline handler</param>
        /// <param name="userAgent">User agent to use for web queries</param>
        public Main(string[]             cmdlineArgs,
                    GameInstanceManager? mgr,
                    string?              userAgent)
        {
            log.Info("Starting the GUI");
            if (//cmdlineArgs is [_, string focusIdent, ..]
                cmdlineArgs.Length > 1
                && cmdlineArgs[1] is string { Length: >= 2 } focusIdentArg)
            {
                focusIdent = focusIdentArg;

                // Strip any leading "//" or any leading "ckan://".
                if (//focusIdentArg is ['/', '/', .. var rest]
                    focusIdentArg.Length > 2
                    && focusIdentArg.StartsWith("//"))
                {
                    focusIdent = focusIdentArg[2..];
                }
                else if (//focusIdenArg is ['c', 'k', 'a', 'n', ':', '/', '/', .. var rest2]
                    focusIdentArg.Length > 7
                    && focusIdentArg.StartsWith("ckan://"))
                {
                    focusIdent = focusIdentArg[7..];
                }

                // Strip any trailing forward slashes.
                if (//focusIdent is [.. var start, '/']
                    focusIdent is { Length: > 1 }
                    && focusIdent.EndsWith("/"))
                {
                    focusIdent = focusIdent.TrimEnd('/');
                }
            }

            var mainConfig = ServiceLocator.Container.Resolve<IConfiguration>();

            // If the language is not set yet in the config, try to save the current language.
            // If it isn't supported, it'll still be null afterwards. Doesn't matter, .NET handles the resource selection.
            // Once the user chooses a language in the settings, the string will be no longer null, and we can change
            // CKAN's language here before any GUI components are initialized.
            if (string.IsNullOrEmpty(mainConfig.Language))
            {
                string runtimeLanguage = Thread.CurrentThread.CurrentUICulture.IetfLanguageTag;
                mainConfig.Language = runtimeLanguage;
            }
            else
            {
                CultureInfo.DefaultThreadCurrentUICulture = Thread.CurrentThread.CurrentUICulture = new CultureInfo(mainConfig.Language);
            }

            Application.AddMessageFilter(this);

            InitializeComponent();
            // CWAN fork: before the menu gets its fonts
            AddRemoveAllModsMenuItem();
            MainMenu.ScaleFonts();
            StatusLabel.ScaleFonts();
            howToLink = new DoneLink(statusStrip1, StatusLabel);
            StatusInstanceLabel.ScaleFonts();
            StatusProgress.ScaleFonts();
            minimizedContextMenuStrip.ScaleFonts();
            if (Platform.IsMono)
            {
                // This breaks ModInfo scaling on Windows
                this.ScaleFonts();
                // Mono's finalizer for it frees the bar's buffer twice and ends CWAN with an error
                GC.SuppressFinalize(StatusProgress);
            }
            // React when the user clicks a tag or filter link in mod info
            ModInfo.OnChangeFilter += ManageMods.Filter;
            ModInfo.ModuleDoubleClicked += ManageMods.ResetFilterAndSelectModOnList;
            repoData = ServiceLocator.Container.Resolve<RepositoryDataManager>();
            this.userAgent = userAgent;
            updater = new AutoUpdate(userAgent);

            Instance = this;

            MainMenu.Renderer = new FlatToolStripRenderer();
            FileToolStripMenuItem.DropDown.Renderer = new FlatToolStripRenderer();
            settingsToolStripMenuItem.DropDown.Renderer = new FlatToolStripRenderer();
            helpToolStripMenuItem.DropDown.Renderer = new FlatToolStripRenderer();
            minimizedContextMenuStrip.Renderer = new FlatToolStripRenderer();

            // Initialize all user interaction dialogs.
            RecreateDialogs();

            // WinForms on Mac OS X has a nasty bug where the UI thread hogs the CPU,
            // making our download speeds really slow unless you move the mouse while
            // downloading. Yielding periodically addresses that.
            // https://bugzilla.novell.com/show_bug.cgi?id=663433
            if (Platform.IsMac)
            {
                var timer = new Timer
                {
                    Interval = 2
                };
                timer.Tick += (sender, e) => Thread.Yield();
                timer.Start();
            }

            // Set the window name and class for X11
            if (Platform.IsX11)
            {
                HandleCreated += (sender, e) => X11.SetWMClass(Meta.ProductName,
                                                               Meta.ProductName, Handle);
            }

            currentUser = new GUIUser(this, Wait, StatusLabel, StatusProgress);
            if (mgr != null)
            {
                // With a working GUI, assign a GUIUser to the GameInstanceManager to replace the ConsoleUser
                mgr.User = currentUser;
                Manager = mgr;
            }
            else
            {
                Manager = new GameInstanceManager(currentUser, mainConfig);
            }

            Manager.CacheChanged += OnCacheChanged;
            OnCacheChanged(null);
            Manager.InstanceChanged += Manager_InstanceChanged;

            // CWAN fork: the pages switch without a row of tabs
            MainTabControl.HideHeaders = true;
            MainTabControl.TabStop     = false;
            tabController = new TabController(MainTabControl);
            tabController.ShowTab(ManageModsTabPage.Name);
            InitPageHeader();

            // CWAN fork
            InitQueue();
            InitDetails();

            // Disable the modinfo controls until a mod has been choosen. This has an effect if the modlist is empty.
            ActiveModInfo = null;
        }

        protected override void OnLoad(EventArgs e)
        {
            // Try to get an instance
            if (CurrentInstance == null)
            {
                // Maybe we can find an instance automatically (e.g., portable, only, default)
                Manager.GetPreferredInstance();
            }

            // We need a config object to get the window geometry, but we don't need the registry lock yet
            configuration = GUIConfigForInstance(
                Manager.SteamLibrary,
                // Find the most recently used instance if no default instance
                CurrentInstance ?? InstanceWithNewestGUIConfig(Manager.Instances.Values));

            // This must happen before Shown, and it depends on the configuration
            SetStartPosition();
            // CWAN fork: the saved geometry may be from another display scale
            var screenHere = Screen.FromControl(this);
            var (size, listWidth, maximized) = WindowGeometry.Restore(configuration,
                                                                      Util.DpiOf(this),
                                                                      screenHere.WorkingArea.Size);
            ScaleSplitterLimits(Util.ScaleOf(this));
            Size = size;
            if (!maximized && StartPosition != FormStartPosition.CenterScreen)
            {
                Location = Util.ClampedLocation(Location, size, screenHere);
            }
            WindowState = maximized ? FormWindowState.Maximized : FormWindowState.Normal;

            URLHandlers.RegisterURLHandler(configuration, CurrentInstance, currentUser);

            Util.Invoke(this, () => Text = $"{Meta.ProductName} {Meta.GetVersion()}");

            SetListWidth(listWidth);
            startListWidth = maximized ? listWidth : 0;
            log.DebugFormat("Geometry: dpi {0}, window {1}, list {2} (now {3}), maximized {4}, limits {5}/{6}/{7}",
                            Util.DpiOf(this), size, listWidth, splitContainer1.SplitterDistance, maximized,
                            splitContainer1.Panel1MinSize, splitContainer1.Panel2MinSize,
                            splitContainer1.SplitterWidth);

            log.Info("GUI started");
            base.OnLoad(e);
        }

        // CWAN fork: WinForms may leave these at their 96 DPI values (it does scale the
        // splitter's width, but not the panels' minimum sizes)
        private void ScaleSplitterLimits(float scale)
        {
            if (scale > 1)
            {
                if (splitContainer1.SplitterWidth == 10)
                {
                    splitContainer1.SplitterWidth = (int)(10 * scale);
                }
                if (splitContainer1.Panel1MinSize == 200)
                {
                    splitContainer1.Panel1MinSize = (int)(200 * scale);
                }
                if (splitContainer1.Panel2MinSize == 320)
                {
                    splitContainer1.Panel2MinSize = (int)(320 * scale);
                }
            }
        }

        // CWAN fork: the list width to set again once a maximized window has its full width
        private int startListWidth;

        private static GUIConfiguration GUIConfigForInstance(SteamLibrary steamLib, GameInstance? inst)
            => inst == null ? new GUIConfiguration()
                            : GUIConfiguration.LoadOrCreateConfiguration(inst, steamLib);

        private static GameInstance? InstanceWithNewestGUIConfig(IEnumerable<GameInstance> instances)
            => instances.Where(inst => inst.Valid)
                        .OrderByDescending(GUIConfiguration.LastWriteTime)
                        .ThenBy(inst => inst.Name)
                        .FirstOrDefault();

        /// <summary>
        /// Form.Visible says true even when the form hasn't shown yet.
        /// This value will tell the truth.
        /// </summary>
        public bool actuallyVisible { get; private set; } = false;

        protected override void OnShown(EventArgs e)
        {
            actuallyVisible = true;

            // CWAN fork: maximizing widened the list, the side panel being the fixed one
            if (startListWidth > 0)
            {
                SetListWidth(startListWidth);
                log.DebugFormat("Geometry shown: {0}, list {1} of {2}",
                                Size, splitContainer1.SplitterDistance, splitContainer1.Width);
            }

            // CWAN fork: not before the saved list width is back
            queueReady = true;
            UpdateSidePanels();

            tabController.RenameTab(WaitTabPage.Name, Properties.Resources.MainLoadingGameInstance);
            ShowWaitDialog();
            DisableMainWindow();
            Wait.StartWaiting(
                (sender, evt) =>
                {
                    if (evt != null)
                    {
                        currentUser.RaiseMessage(Properties.Resources.MainModListLoadingRegistry);
                        // Make sure we have a lockable instance
                        do
                        {
                            if (CurrentInstance == null && !InstancePromptAtStart())
                            {
                                // User cancelled, give up
                                evt.Result = false;
                                return;
                            }
                            for (RegistryManager? regMgr = null;
                                 CurrentInstance != null && regMgr == null;)
                            {
                                // We now have a tentative instance. Check if it's locked.
                                try
                                {
                                    // CWAN fork: finish or undo an interrupted upgrade first (D14)
                                    InstanceUpgrader.ResolveUnfinished(Manager, CurrentInstance, currentUser, repoData, FinishAnyway);
                                    // This will throw RegistryInUseKraken if locked by another process
                                    regMgr = OpenRegistryUnlessInPlace(CurrentInstance);
                                    if (regMgr == null)
                                    {
                                        // CWAN fork: CurrentInstanceUpdated looks at it, then opens it
                                        break;
                                    }
                                    // Tell the user their registry was reset if it was corrupted
                                    if (regMgr.previousCorruptedMessage != null
                                        && regMgr.previousCorruptedPath != null)
                                    {
                                        errorDialog.ShowErrorDialog(this,
                                            Properties.Resources.MainCorruptedRegistry,
                                            regMgr.previousCorruptedPath, regMgr.previousCorruptedMessage,
                                            Path.Combine(Path.GetDirectoryName(regMgr.previousCorruptedPath) ?? "", regMgr.LatestInstalledExportFilename()));
                                        regMgr.previousCorruptedMessage = null;
                                        regMgr.previousCorruptedPath    = null;
                                        // But the instance is actually fine because a new registry was just created
                                    }
                                }
                                catch (RegistryInUseKraken kraken)
                                {
                                    // CWAN fork: true loops back around to re-acquire the lock
                                    if (!LockQuestion(kraken))
                                    {
                                        // Couldn't get the lock, there is no current instance
                                        // CWAN fork: "Manage instances" opens even if every game is
                                        // invalid or locked, not an exit without a word
                                        Manager.SetCurrentInstance((GameInstance?)null);
                                    }
                                }
                                catch (RegistryVersionNotSupportedKraken kraken)
                                {
                                    currentUser.RaiseError("{0}", kraken.Message);
                                    if (CheckForCKANUpdate())
                                    {
                                        UpdateCKAN();
                                    }
                                    else
                                    {
                                        Manager.SetCurrentInstance((GameInstance?)null);
                                        if (Manager.Instances.Values.All(inst => !inst.Valid || inst.IsMaybeLocked))
                                        {
                                            // Everything's invalid or locked, give up
                                            evt.Result = false;
                                            return;
                                        }
                                    }
                                }
                            }
                        } while (CurrentInstance == null);
                        // We can only reach this point if CurrentInstance is not null
                        // AND we acquired the lock for it successfully
                        evt.Result = true;
                    }
                },
                (sender, evt) =>
                {
                    if (evt != null)
                    {
                        // Application.Exit doesn't work if the window is disabled!
                        EnableMainWindow();
                        if (evt.Error != null)
                        {
                            currentUser.RaiseError("{0}", evt.Error.Message);
                        }
                        else if (evt.Result is bool b && b)
                        {
                            HideWaitDialog();
                            CheckTrayState();
                            Console.CancelKeyPress += (sender2, evt2) =>
                            {
                                // Hide tray icon on Ctrl-C
                                minimizeNotifyIcon.Visible = false;
                            };
                            InitRefreshTimer();
                            CurrentInstanceUpdated();
                        }
                        else
                        {
                            Application.Exit();
                        }
                    }
                },
                false,
                null);

            base.OnShown(e);
        }

        internal T WhileChoosing<T>(Func<T> choose)
        {
            Wait.AskForChoice(Properties.Resources.MainChooseGame);
            tabController.RenameTab(WaitTabPage.Name, Properties.Resources.MainChooseGameTitle);
            ManageMods_ClearStatusBar();
            StatusProgress.Visible = false;
            var chosen = choose();
            tabController.RenameTab(WaitTabPage.Name, Properties.Resources.MainLoadingGameInstance);
            Wait.ChoiceMade();
            // The log and the bottom line
            currentUser.RaiseMessage(Properties.Resources.MainModListLoadingRegistry);
            StatusProgress.Visible = true;
            return chosen;
        }

        private bool InstancePromptAtStart()
        {
            bool gotInstance = false;
            Util.Invoke(this, () =>
            {
                var dialog = new ManageGameInstancesDialog(Manager, !actuallyVisible, currentUser, userAgent);
                gotInstance = WhileChoosing(() => dialog.ShowDialog(this)) == DialogResult.OK;
                // CWAN fork: the game that was open has no mods anymore
                if (dialog.CurrentInstanceRemoved && !gotInstance)
                {
                    LeaveGame();
                }
            });
            return gotInstance;
        }

        private void StabilityToleranceConfig_Changed(string? identifier, ReleaseStatus? relStat)
        {
            // null represents the overall setting, for which we'll refresh when the settings dialog closes
            if (identifier != null)
            {
                RefreshModList(false);
            }
        }

        private void UpdateStatusBar()
        {
            if (CurrentInstance != null)
            {
                var inPlace = CopyMetadata.IsInPlaceGame(CurrentInstance.GameDir);
                StatusInstanceLabel.Text = string.Format(
                    CurrentInstance.playTime != null
                    && CurrentInstance.playTime.Time > TimeSpan.Zero
                        ? (inPlace ? Properties.Resources.StatusInstanceLabelInPlaceTextWithPlayTime
                                   : Properties.Resources.StatusInstanceLabelTextWithPlayTime)
                        : (inPlace ? Properties.Resources.StatusInstanceLabelInPlaceText
                                   : Properties.Resources.StatusInstanceLabelText),
                    CurrentInstance.Name,
                    CurrentInstance.Game.ShortName,
                    CurrentInstance.Version()?.ToString(),
                    CurrentInstance.playTime?.ToString() ?? "");
            }
        }

        private void Manager_InstanceChanged(GameInstance? previous, GameInstance? current)
        {
            // CWAN fork: the details page is about the old instance
            DiscardModDetails();
            if (previous != null)
            {
                if (needRegistrySave)
                {
                    using (var transaction = CkanTransaction.CreateTransactionScope())
                    {
                        // Save registry
                        RegistryManager.Instance(previous, repoData).Save(false);
                        transaction.Complete();
                        needRegistrySave = false;
                    }
                }
                configuration?.Save(previous);
            }
            configuration = GUIConfigForInstance(Manager.SteamLibrary, current);
        }

        /// <summary>
        /// React to switching to a new game instance
        /// </summary>
        private void CurrentInstanceUpdated()
        {
            if (CurrentInstance == null || configuration == null)
            {
                return;
            }
            CurrentInstance.StabilityToleranceConfig.Changed += StabilityToleranceConfig_Changed;
            // CWAN fork: finish or undo an interrupted upgrade first (D14)
            InstanceUpgrader.ResolveUnfinished(Manager, CurrentInstance, currentUser, repoData, FinishAnyway);
            // CWAN fork (D35): copies' shortcuts start this CWAN, so follow it if it has moved
            var copies = Manager.Instances.Values.ToArray();
            Task.Run(() =>
            {
                foreach (var inst in copies)
                {
                    try
                    {
                        CopyShortcuts.Refresh(inst);
                    }
                    catch (Exception exc)
                    {
                        log.Warn($"Could not check the shortcuts of {inst.Name}", exc);
                    }
                }
            });
            // CWAN fork: that was about the game before
            skipToolkitInstall = false;
            // CWAN fork: there may be no mod list, after a game that couldn't be opened
            ManageMods.Enabled = true;
            // This will throw RegistryInUseKraken if locked by another process
            if (OpenRegistryUnlessInPlace(CurrentInstance) is RegistryManager opened)
            {
                CurrentInstanceOpened(opened);
            }
            else
            {
                OpenInPlaceGame(CurrentInstance);
            }
        }

        /// <summary>
        /// CWAN fork: the rest of switching to an instance, once its registry is open
        /// </summary>
        private void CurrentInstanceOpened(RegistryManager regMgr)
        {
            if (CurrentInstance == null || configuration == null)
            {
                return;
            }
            log.Debug("Current instance updated, scanning");

            Util.Invoke(this, () =>
            {
                Text = $"{Meta.ProductName} {Meta.GetVersion()} - {CurrentInstance.Game.ShortName} {CurrentInstance.Version()}    --    {Platform.FormatPath(CurrentInstance.GameDir)}";
                minimizeNotifyIcon.Text = $"{Meta.ProductName} - {CurrentInstance.Name}";
                UpdateStatusBar();
            });

            if (CurrentInstance.CompatibleVersionsAreFromDifferentGameVersion)
            {
                new CompatibleGameVersionsDialog(CurrentInstance, !actuallyVisible)
                    .ShowDialog(this);
            }

            var registry = regMgr.registry;
            if (regMgr.previousCorruptedMessage != null
                && regMgr.previousCorruptedPath != null)
            {
                errorDialog.ShowErrorDialog(this,
                    Properties.Resources.MainCorruptedRegistry,
                    regMgr.previousCorruptedPath, regMgr.previousCorruptedMessage,
                    Path.Combine(Path.GetDirectoryName(regMgr.previousCorruptedPath) ?? "", regMgr.LatestInstalledExportFilename()));
                regMgr.previousCorruptedMessage = null;
                regMgr.previousCorruptedPath = null;
            }

            var pluginsPath = Path.Combine(CurrentInstance.CkanDir, "Plugins");
            if (!Directory.Exists(pluginsPath))
            {
                Directory.CreateDirectory(pluginsPath);
            }
            pluginController = new PluginController(pluginsPath, true);

            CurrentInstance.Game.RebuildSubdirectories(CurrentInstance.GameDir);

            ManageMods.InstanceUpdated();
            // CWAN fork: that was about the game before
            listIsOld = false;
            HideListAge();
            // CWAN fork (D47)
            MediaInstanceUpdated();
            StartVersionCheck();

            AutoUpdatePrompts(ServiceLocator.Container
                                            .Resolve<IConfiguration>(),
                              configuration);

            gameDiscordToolStripMenuItem.Text = string.Format("{0} Discord",
                                                              CurrentInstance.Game.ShortName);
            // CWAN fork: we have no Discord yet, and one help page for everything
            var ownHelp = CurrentInstance.Game is ICopyBasedGame;
            gameDiscordToolStripMenuItem.Visible = modSupportToolStripMenuItem.Visible
                                                 = HelpToolStripSeparator.Visible
                                                 = !ownHelp;
            discordToolStripMenuItem.Visible = HelpURLs.CKANDiscord.Length > 0;

            if (configuration.CheckForUpdatesOnLaunch && CheckForCKANUpdate())
            {
                UpdateCKAN();
            }
            else
            {
                if (configuration.RefreshOnStartup)
                {
                    UpdateRepo(refreshWithoutChanges: true);
                }
                else
                {
                    RefreshModList(registry.Repositories.Count > 0);
                }
            }
        }

        /// <summary>
        /// Open the user guide when the user presses F1
        /// </summary>
        protected override void OnHelpRequested(HelpEventArgs evt)
        {
            evt.Handled = Util.TryOpenWebPage(HelpURLs.UserGuide);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (CurrentInstance != null)
            {
                RegistryManager.DisposeInstance(CurrentInstance);
            }

            // Stop all running play time timers
            foreach (var inst in Manager.Instances.Values)
            {
                if (inst.Valid)
                {
                    inst.playTime?.Stop(inst.CkanDir);
                }
            }
            Application.RemoveMessageFilter(this);
            actuallyVisible = false;
            base.OnFormClosed(e);
        }

        private void SetStartPosition()
        {
            if (configuration != null)
            {
                var screen = Util.FindScreen(configuration.WindowLoc, configuration.WindowSize);
                // CWAN fork: the size the window will really have
                var size = screen == null ? configuration.WindowSize
                                          : WindowGeometry.Restore(configuration, Util.DpiOf(this),
                                                                   screen.WorkingArea.Size).window;
                if (screen == null)
                {
                    // Start at center of screen if we have an invalid location saved in the config
                    // (such as -32000,-32000, which Windows uses when you're minimized)
                    StartPosition = FormStartPosition.CenterScreen;
                }
                else if (configuration.WindowLoc.X == -1 && configuration.WindowLoc.Y == -1)
                {
                    // Center on screen for first launch
                    StartPosition = FormStartPosition.CenterScreen;
                }
                else if (Platform.IsMac)
                {
                    // Make sure there's room at the top for the MacOSX menu bar
                    Location = Util.ClampedLocationWithMargins(
                        configuration.WindowLoc, size,
                        new Size(0, 30), new Size(0, 0),
                        screen
                    );
                }
                else
                {
                    // Just make sure it's fully on screen
                    Location = Util.ClampedLocation(configuration.WindowLoc, size, screen);
                }
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Only close the window, when the user has access to the "Exit" of the menu.
            if (!MainMenu.Enabled)
            {
                e.Cancel = true;
                return;
            }

            if (!ManageMods.AllowClose())
            {
                e.Cancel = true;
                return;
            }

            // CWAN fork
            RemoveQueueForClosing();

            if (configuration != null)
            {
                // Copy window location to app settings
                configuration.WindowLoc = WindowState == FormWindowState.Normal ? Location : RestoreBounds.Location;

                // Copy window size to app settings if not maximized
                configuration.WindowSize = WindowState == FormWindowState.Normal ? Size : RestoreBounds.Size;

                //copy window maximized state to app settings
                configuration.IsWindowMaximised = WindowState == FormWindowState.Maximized;

                // Copy panel position to app settings
                configuration.PanelPosition = splitContainer1.SplitterDistance;

                // CWAN fork: the scale these pixels belong to
                configuration.GeometryDpi = Util.DpiOf(this);

                // Save settings
                if (CurrentInstance != null)
                {
                    configuration.Save(CurrentInstance);
                }
            }

            if (needRegistrySave && CurrentInstance != null)
            {
                using (var transaction = CkanTransaction.CreateTransactionScope())
                {
                    // Save registry
                    RegistryManager.Instance(CurrentInstance, repoData).Save(false);
                    transaction.Complete();
                    needRegistrySave = false;
                }
            }

            // Remove the tray icon
            minimizeNotifyIcon.Visible = false;
            minimizeNotifyIcon.Dispose();

            base.OnFormClosing(e);
        }

        // https://learn.microsoft.com/en-us/windows/win32/winmsg/window-notifications
        private const int WM_PARENTNOTIFY = 0x210;

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (Platform.IsWindows)
            {
                switch (m.Msg)
                {
                    // Windows sends us this when you click outside the search dropdown
                    // Mono closes the dropdown automatically
                    case WM_PARENTNOTIFY:
                        ManageMods?.CloseSearch(
                            PointToScreen(new Point(m.LParam.ToInt32() & 0xffff,
                                                    m.LParam.ToInt32() >> 16)));
                        break;
                }
            }
        }

        protected override void OnMove(EventArgs e)
        {
            base.OnMove(e);
            ManageMods?.ParentMoved();
        }

        private IEnumerable<T> VisibleControls<T>()
            => (MainTabControl?.SelectedTab
                              ?.Controls
                               .OfType<T>()
                              ?? Enumerable.Empty<T>())
                  .Concat(!splitContainer1.Panel2Collapsed
                          && ModInfo is T t
                              ? Enumerable.Repeat(t, 1)
                              : Enumerable.Empty<T>())
                  // CWAN fork: the details page
                  .Concat(DetailsPageSelected && detailsPage?.Info is T d
                              ? Enumerable.Repeat(d, 1)
                              : Enumerable.Empty<T>());

        protected override void OnKeyDown(KeyEventArgs e)
        {
            switch (e.KeyData)
            {
                // CWAN fork: the page's Esc, also with the focus in the queue beside it
                case Keys.Escape when DetailsPageSelected:
                    CloseModDetails();
                    e.Handled = true;
                    break;
                // CWAN fork: the mod list takes this key itself; this is for the queue and the details
                case Keys.Control | Keys.S
                    when DetailsPageSelected
                         || (queuePanel?.ContainsFocus ?? false) || (queueStrip?.ContainsFocus ?? false):
                    ManageMods.ApplyPending();
                    e.Handled = true;
                    break;
                case Keys.Control | Keys.F:
                    VisibleControls<ISearchableControl>()
                        .FirstOrDefault()
                        ?.FocusSearch(false);
                    e.Handled = true;
                    break;
                case Keys.Control | Keys.Shift | Keys.F:
                    VisibleControls<ISearchableControl>()
                        .FirstOrDefault()
                        ?.FocusSearch(true);
                    e.Handled = true;
                    break;
                default:
                    base.OnKeyDown(e);
                    break;
            }
        }

        private void SetupDefaultSearch()
        {
            if (CurrentInstance != null && configuration != null)
            {
                var registry = RegistryManager.Instance(CurrentInstance, repoData).registry;
                var def = configuration.DefaultSearches;
                if (def == null || def.Count < 1)
                {
                    // CWAN fork: the All mods tab is the default, with nothing to search for
                    ManageMods.SetTab(ModTab.All);
                    ManageMods.SetSearches(new List<ModSearch>());
                    if (configuration.TagFilter != null || configuration.CustomLabelFilter != null)
                    {
                        // Fall back to old setting
                        ManageMods.Filter(
                            ModList.FilterToSavedSearch(
                                CurrentInstance,
                                (GUIModFilter)configuration.ActiveFilter, ModuleLabelList.ModuleLabels,
                                configuration.TagFilter == null
                                    ? null
                                    : registry.Tags.GetValueOrDefault(configuration.TagFilter),
                                ModuleLabelList.ModuleLabels.LabelsFor(CurrentInstance.Name)
                                    .FirstOrDefault(l => l.Name == configuration.CustomLabelFilter)),
                            false);
                    }
                    // Clear the old filter so it doesn't get pulled forward again
                    configuration.ActiveFilter = (int)GUIModFilter.All;
                }
                else
                {
                    // CWAN fork: what used to be the default search is the All mods tab now
                    var allTab   = new ModSearch(ModuleLabelList.ModuleLabels, CurrentInstance,
                                                 GUIModFilter.Compatible, null, null).Combined;
                    var searches = def.Where(s => s != allTab)
                                      .Select(s => ModSearch.Parse(ModuleLabelList.ModuleLabels, CurrentInstance, s))
                                      .OfType<ModSearch>()
                                      .ToList();
                    ManageMods.SetSearches(searches);
                }
            }
        }

        private void EditCommandLines()
        {
            if (CurrentInstance != null && configuration != null)
            {
                var dialog = new GameCommandLineOptionsDialog();
                var defaults = CurrentInstance.Game.DefaultCommandLines(Manager.SteamLibrary,
                                                                        new DirectoryInfo(CurrentInstance.GameDir));
                if (dialog.ShowGameCommandLineOptionsDialog(this, configuration.CommandLines, defaults) == DialogResult.OK)
                {
                    configuration.CommandLines = dialog.Results;
                    ManageMods.UpdatePlayTip();
                }
            }
        }

        private void InstallFromCkanFiles(string[] files)
        {
            if (CurrentInstance == null)
            {
                return;
            }
            // We'll need to make some registry changes to do this.
            var registry_manager = RegistryManager.Instance(CurrentInstance, repoData);
            var stabilityTolerance = CurrentInstance.StabilityToleranceConfig;
            var crit = CurrentInstance.VersionCriteria();

            var installed = registry_manager.registry.InstalledModules.Select(inst => inst.Module).ToList();
            var toInstall = new List<CkanModule>();
            // CWAN fork (D112): modpacks the player agreed to install without their delisted mods
            var withoutDelisted = new HashSet<CkanModule>();
            bool? overrideVersions = null;
            foreach (string path in files)
            {
                CkanModule module;

                try
                {
                    module = CkanModule.FromFile(path);
                    if (module.IsMetapackage && module.depends != null)
                    {
                        var numDepends = module.depends.Count;
                        if (!ReadyToInstallModpack(module, registry_manager.registry))
                        {
                            continue;
                        }
                        if (module.depends.Count < numDepends)
                        {
                            withoutDelisted.Add(module);
                        }
                        if (module.depends.OfType<ModuleRelationshipDescriptor>()
                                  .Where(rel => rel.version != null)
                                  .ToArray()
                            is { Length: > 0 } versionSpecificRels)
                        {
                            if (overrideVersions ??= YesNoDialog(Properties.Resources.MetapackageRelationshipVersionsPrompt,
                                                                 Properties.Resources.MetapackagePurgeRelationshipVersions,
                                                                 Properties.Resources.MetapackageKeepRelationshipVersions))
                            {
                                foreach (var rel in versionSpecificRels)
                                {
                                    rel.version = null;
                                }
                            }
                        }
                        // Add metapackage dependencies to the changeset so we can skip compat checks for them
                        toInstall.AddRange(module.depends
                            .Where(rel => !rel.MatchesAny(installed, null, null))
                            .Select(rel =>
                                // If there's a compatible match, return it
                                // Metapackages aren't intending to prompt users to choose providing mods
                                rel.ExactMatch(registry_manager.registry, stabilityTolerance, crit, installed, toInstall)
                                // Otherwise look for incompatible
                                ?? rel.ExactMatch(registry_manager.registry, stabilityTolerance, null, null, null))
                            .OfType<CkanModule>());
                    }
                    toInstall.Add(module);
                }
                catch (Kraken kraken)
                {
                    currentUser.RaiseError("{0}", kraken.InnerException == null
                        ? kraken.Message
                        : $"{kraken.Message}: {kraken.InnerException.Message}");
                    continue;
                }
                catch (Exception ex)
                {
                    currentUser.RaiseError("{0}", ex.Message);
                    continue;
                }

                if (module.IsDLC)
                {
                    currentUser.RaiseError(Properties.Resources.MainCantInstallDLC, module);
                    continue;
                }
            }

            if (toInstall.Count == 0)
            {
                // CWAN fork: every file was skipped, so there are no changes to show
                return;
            }

            if (toInstall.Where(m => m.IsMetapackage).ToArray()
                is { Length: > 0 } modpacks)
            {
                CkanModule.GetMinMaxVersions(modpacks,
                                             out _, out _,
                                             out GameVersion? minGame, out GameVersion? maxGame);
                var filesRange = new GameVersionRange(minGame ?? GameVersion.Any,
                                                      maxGame ?? GameVersion.Any);
                var instRanges = crit.Versions.Select(gv => gv.ToVersionRange())
                                              .ToList();
                if (CurrentInstance.Game
                                   .KnownVersions
                                   .Where(gv => filesRange.Contains(gv)
                                                && !instRanges.Any(ir => ir.Contains(gv)))
                                   // Use broad Major.Minor group for each specific version
                                   .Select(gv => new GameVersion(gv.Major, gv.Minor))
                                   .Distinct()
                                   .ToList()
                    is { Count: > 0 } missing
                    && YesNoDialog(string.Format(Properties.Resources.MetapackageAddCompatibilityPrompt,
                                                 filesRange.ToSummaryString(CurrentInstance.Game),
                                                 crit.ToSummaryString(CurrentInstance.Game)),
                                   Properties.Resources.MetapackageAddCompatibilityYes,
                                   Properties.Resources.MetapackageAddCompatibilityNo))
                {
                    CurrentInstance.SetCompatibleVersions(crit.Versions
                                                              .Concat(missing)
                                                              .ToList());
                    crit = CurrentInstance.VersionCriteria();
                }
            }

            // Get all recursively incompatible module identifiers (quickly)
            var allIncompat = registry_manager.registry.IncompatibleModules(stabilityTolerance, crit)
                .Select(mod => mod.identifier)
                .ToHashSet();
            // Get incompatible mods we're installing
            var myIncompat = toInstall.Where(mod => allIncompat.Contains(mod.identifier)
                                                    // The catalog's copy of these still needs the delisted mods
                                                    && !(withoutDelisted.Contains(mod) && mod.IsCompatible(crit)))
                                      .ToList();
            if (myIncompat.Count == 0
                // Confirm installation of incompatible like the Versions tab does
                || YesNoDialog(string.Format(Properties.Resources.ModpackInstallIncompatiblePrompt,
                                             string.Join(Environment.NewLine, myIncompat),
                                             crit.ToSummaryString(CurrentInstance.Game)),
                               Properties.Resources.AllModVersionsInstallYes,
                               Properties.Resources.AllModVersionsInstallNo))
            {
                // CWAN fork: show the updates that the new mods need, and ask about held ones
                if (NeededUpdates(registry_manager.registry, CurrentInstance, toInstall)
                    is not ModUpgrade[] needed)
                {
                    return;
                }
                var tuple = ModList.ComputeFullChangeSetFromUserChangeSet(
                    registry_manager.registry,
                    toInstall.Select(m => new ModChange(m, GUIModChangeType.Install,
                                                        ServiceLocator.Container.Resolve<IConfiguration>()))
                             .Concat(needed)
                             .ToHashSet(),
                    ServiceLocator.Container.Resolve<IConfiguration>(), CurrentInstance);
                UpdateChangesDialog(tuple.Item1.ToList(), tuple.Item2);
                tabController.ShowTab(ChangesetTabPage.Name, 1);
            }
        }

        /// <summary>
        /// CWAN fork: the updates of installed mods that new mods from .ckan files need
        /// </summary>
        /// <returns>The updates, or null if the player wants to keep a held mod's version</returns>
        private ModUpgrade[]? NeededUpdates(IRegistryQuerier                registry,
                                            GameInstance                    inst,
                                            IReadOnlyCollection<CkanModule> toInstall)
        {
            var held          = ModuleLabelList.ModuleLabels.HeldIdentifiers(inst).ToHashSet();
            var ignoreMissing = ModuleLabelList.ModuleLabels.IgnoreMissingIdentifiers(inst).ToHashSet();
            var newMods       = toInstall.Where(m => registry.InstalledModule(m.identifier) == null)
                                         .ToArray();
            var needed        = registry.UpgradeableModulesWithNeeded(inst, Array.Empty<string>(),
                                                                      new HashSet<string>(), ignoreMissing, newMods);
            var heldNeeded    = needed.Where(tuple => held.Contains(tuple.module.identifier))
                                      .ToArray();
            string Names(IEnumerable<CkanModule?> mods)
                => string.Join(", ", mods.OfType<CkanModule>()
                                         .Distinct()
                                         .Select(m => $"{m.name} {m.version}"));
            return heldNeeded.Length > 0
                   && !YesNoDialog(string.Format(Properties.Resources.ManageModsInstallNeedsHeld,
                                                 Names(heldNeeded.SelectMany(tuple => tuple.neededBy)),
                                                 Names(heldNeeded.Select(tuple => tuple.module)),
                                                 Names(heldNeeded.Select(tuple => registry.InstalledModule(tuple.module.identifier)?.Module))),
                                   Properties.Resources.ManageModsInstallNeedsHeldYes,
                                   Properties.Resources.ManageModsUpdateNeedsHeldNo)
                       ? null
                       : needed.Select(tuple => (tuple.module, tuple.neededBy,
                                                 old: registry.InstalledModule(tuple.module.identifier)?.Module))
                               .Where(tuple => tuple.old != null)
                               .Select(tuple => new ModUpgrade(tuple.old!, tuple.module, tuple.neededBy,
                                                               ServiceLocator.Container.Resolve<IConfiguration>()))
                               .ToArray();
        }

        private const int WM_XBUTTONDOWN = 0x20b;
        private const int MK_XBUTTON1    = 0x20;
        private const int MK_XBUTTON2    = 0x40;
        private const int WM_MOUSEWHEEL  = 0x020A;

        public bool PreFilterMessage(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_XBUTTONDOWN:
                    switch (m.WParam.ToInt32() & 0xffff)
                    {
                        case MK_XBUTTON1:
                            // CWAN fork: on a mod's page it is the back arrow
                            if (DetailsPageSelected)
                            {
                                CloseModDetails();
                            }
                            else
                            {
                                ManageMods.NavGoBackward();
                            }
                            break;

                        case MK_XBUTTON2:
                            if (!DetailsPageSelected)
                            {
                                ManageMods.NavGoForward();
                            }
                            break;
                    }
                    break;

                case WM_MOUSEWHEEL:
                    // CWAN fork: the wheel scrolls the tiles under the pointer, whatever has the focus
                    // (Mono sends it to the focused control, Windows may too)
                    if (ActiveForm == this
                        && ManageMods.WheelOverTiles(m.HWnd, (short)((m.WParam.ToInt64() >> 16) & 0xffff)))
                    {
                        return true;
                    }
                    break;
            }
            return false;
        }

        private void ManageMods_OnSelectedModuleChanged(GUIMod? m)
        {
            // CWAN fork: the list shows no details; the page follows the history and relationships
            if (m != null && DetailsPageSelected)
            {
                LoadModDetails(m);
            }
        }

        private GUIMod? ActiveModInfo
        {
            set {
                // CWAN fork: the queue can take the place of the details
                wantDetails = value?.Module != null;
                UpdateSidePanels();
                ModInfo.SelectedModule = value;
            }
        }

        private void ShowSelectionModInfo(CkanModule? module)
        {
            if (CurrentInstance != null && configuration != null && Manager.Cache != null)
            {
                ActiveModInfo = module == null ? null : new GUIMod(
                    module,
                    repoData,
                    RegistryManager.Instance(CurrentInstance, repoData).registry,
                    CurrentInstance.StabilityToleranceConfig,
                    CurrentInstance,
                    Manager.Cache,
                    null,
                    configuration.HideEpochs,
                    configuration.HideV);
            }
        }

        private void ShowSelectionModInfo(ListView.SelectedListViewItemCollection selection)
        {
            ShowSelectionModInfo(selection?.OfType<ListViewItem>()
                                           .FirstOrDefault()?.Tag as CkanModule);
        }

        private void ManageMods_OnChangeSetChanged(List<ModChange> changeset, Dictionary<GUIMod, string> conflicts)
        {
            if (changeset != null && changeset.Count != 0)
            {
                // CWAN fork: the queue shows these, so the Changeset tab doesn't appear by itself
                UpdateChangesDialog(
                    changeset,
                    conflicts?.ToDictionary(item => item.Key.Module,
                                            item => item.Value));
                AuditRecommendationsToolStripMenuItem.Enabled = false;
            }
            else
            {
                tabController.HideTab(ChangesetTabPage.Name);
                AuditRecommendationsToolStripMenuItem.Enabled = true;
            }
            LoadQueue(changeset,
                      conflicts?.ToDictionary(item => item.Key.Module,
                                              item => item.Value));
        }

        private void ManageMods_OnRegistryChanged()
        {
            needRegistrySave = true;
        }

        private void ManageMods_RaiseMessage(string message)
        {
            currentUser.RaiseMessage("{0}", message);
        }

        private void ManageMods_RaiseError(string error)
        {
            currentUser.RaiseError("{0}", error);
        }

        private void ManageMods_SetStatusBar(string message)
        {
            StatusLabel.ToolTipText = message;
            // Or a mod's "&" would underline the next letter instead of showing
            StatusLabel.Text        = message.Replace("&", "&&");
        }

        private void ShowHowToLink()
        {
            if (doneHowTo is string ident && ManageMods.ModFor(ident) is GUIMod mod)
            {
                doneHowTo = null;
                howToLink?.Put(() => ShowModDetails(mod));
            }
        }

        // CWAN fork
        private DoneLink? howToLink;

        private void ManageMods_ClearStatusBar()
        {
            StatusLabel.ToolTipText = StatusLabel.Text = "";
        }

        private void MainTabControl_OnSelectedIndexChanged(object? sender, EventArgs? e)
        {
            switch (MainTabControl.SelectedTab?.Name)
            {
                case "ManageModsTabPage":
                    ActiveModInfo = null;
                    ManageMods.FocusList();
                    break;

                // CWAN fork
                case detailsTabName:
                    ActiveModInfo = null;
                    break;

                case "ChangesetTabPage":
                    ShowSelectionModInfo(Changeset.SelectedItem);
                    break;

                case "ChooseRecommendedModsTabPage":
                    ShowSelectionModInfo(ChooseRecommendedMods.SelectedItems);
                    break;

                case "ChooseProvidedModsTabPage":
                    ShowSelectionModInfo(ChooseProvidedMods.SelectedItems);
                    break;

                default:
                    ShowSelectionModInfo(null as CkanModule);
                    break;
            }
            // CWAN fork
            UpdatePageHeader();
            // CWAN fork: the queue is only on the mod list
            UpdateSidePanels();
        }

        private void Main_Resize(object? sender, EventArgs? e)
        {
            UpdateTrayState();
        }

        private void LaunchGame(string command)
        {
            if (CurrentInstance != null)
            {
                // Before the toolkit check: the pending changes may add or remove it
                if (!ReadyToPlayWithPendingChanges(command))
                {
                    ManageMods.OnGameExit();
                    return;
                }
                // CWAN fork: before the registry is used, which the look may have to restore
                if (InPlaceHealth.Applies(CurrentInstance))
                {
                    LookBeforeLaunch(CurrentInstance, command);
                    return;
                }
                LaunchLookedAt(command);
            }
        }

        private void LaunchLookedAt(string command)
        {
            if (CurrentInstance != null)
            {
                var registry = RegistryManager.Instance(CurrentInstance, repoData).registry;
                if (!ToolkitReadyToPlay(registry, out bool warned))
                {
                    ManageMods.OnGameExit();
                    return;
                }
                if (!ReadyToPlayWithHarmful(registry))
                {
                    ManageMods.OnGameExit();
                    return;
                }
                var suppressedIdentifiers = CurrentInstance.GetSuppressedCompatWarningIdentifiers;
                var incomp = registry.IncompatibleInstalled(CurrentInstance.VersionCriteria())
                    .Where(m => !m.Module.IsDLC && !suppressedIdentifiers.Contains(m.identifier))
                    .ToList();
                // CWAN fork: not asked again after the warning about the toolkit
                if (!warned && incomp.Count != 0 && CurrentInstance.Version() is GameVersion gv)
                {
                    // Warn that it might not be safe to run game with incompatible modules installed
                    string incompatDescrip = string.Join(Environment.NewLine,
                                                         incomp.Select(m => $"{m.Module} ({m.Module.CompatibleGameVersions(CurrentInstance.Game)})"));
                    var result = SuppressableYesNoDialog(
                        string.Format(Properties.Resources.MainLaunchWithIncompatible,
                                      incompatDescrip),
                        string.Format(Properties.Resources.MainLaunchDontShow,
                                      CurrentInstance.Game.ShortName,
                                      gv.WithoutBuild),
                        Properties.Resources.MainLaunch,
                        Properties.Resources.MainGoBack);
                    if (result.Item1 != DialogResult.Yes)
                    {
                        ManageMods.OnGameExit();
                        return;
                    }
                    else if (result.Item2)
                    {
                        CurrentInstance.AddSuppressedCompatWarningIdentifiers(
                            incomp.Select(m => m.identifier)
                                  .ToHashSet());
                    }
                }

                // CWAN fork: the Xbox app's game asks before a start that takes long
                if (InPlaceHealth.SlowStartNotice(CurrentInstance) is string slow
                    && !YesNoDialog(slow,
                                    Properties.Resources.MainInPlaceStartGame,
                                    Properties.Resources.MainInPlaceGoBack))
                {
                    ManageMods.OnGameExit();
                    return;
                }

                // CWAN fork: checks that may wait (starting Steam) run off the UI thread
                var inst = CurrentInstance;
                // CWAN fork: nothing about the normal worlds is shown from here until the game quits
                PlayStarted();
                Task.Run(() => inst.PrepareLaunch(currentUser))
                    .ContinueWith(t => Util.Invoke(this, () =>
                    {
                        if (t.Status == TaskStatus.RanToCompletion && t.Result)
                        {
                            try
                            {
                                if (!inst.PlayGame(command,
                                                   currentUser,
                                                   () =>
                                                   {
                                                       ManageMods.OnGameExit();
                                                       UpdateStatusBar();
                                                       // CWAN fork: Play is back at once
                                                       PlayEnded();
                                                       LookAtWorldsAfterExit(inst);
                                                   }))
                                {
                                    // CWAN fork: nothing was started, so nothing will quit
                                    PlayEnded();
                                    ManageMods.OnGameExit();
                                }
                            }
                            catch (Exception exc)
                            {
                                PlayEnded();
                                currentUser.RaiseError("{0}", exc.Message);
                                ManageMods.OnGameExit();
                            }
                        }
                        else
                        {
                            if (t.Exception?.GetBaseException() is Exception exc)
                            {
                                currentUser.RaiseError("{0}", exc.Message);
                            }
                            PlayEnded();
                            ManageMods.OnGameExit();
                        }
                    }));
            }
        }

        // This is used by Reinstall
        private void ManageMods_StartChangeSet(List<ModChange> changeset, Dictionary<GUIMod, string> conflicts)
        {
            UpdateChangesDialog(changeset,
                                conflicts?.ToDictionary(item => item.Key.Module,
                                                        item => item.Value));
            tabController.ShowTab(ChangesetTabPage.Name, 1);
        }

        private void RefreshModList(bool                      allowAutoUpdate,
                                    Dictionary<string, bool>? oldModules = null)
        {
            tabController.RenameTab(WaitTabPage.Name,
                                    Properties.Resources.MainModListWaitTitle);
            DiscardModDetails();
            ShowWaitDialog();
            DisableMainWindow();
            ActiveModInfo = null;
            Wait.StartWaiting(
                ManageMods.Update,
                (sender, e) =>
                {
                    switch (e)
                    {
                        case { Error: Kraken k }:
                            currentUser.RaiseMessage("{0}", k.Message);
                            playAfterInstall = null;
                            doneLine = null;
                            EnableMainWindow();
                            FailWaitDialog(Properties.Resources.MainModListFailed,
                                           Properties.Resources.MainModListFailedHelp);
                            break;

                        case { Error: Exception exc }:
                            currentUser.RaiseMessage("{0}", exc.ToString());
                            playAfterInstall = null;
                            doneLine = null;
                            EnableMainWindow();
                            FailWaitDialog(Properties.Resources.MainModListFailed,
                                           Properties.Resources.MainModListFailedHelp);
                            break;

                        case { Result: false } when allowAutoUpdate:
                            UpdateRepo();
                            break;

                        default:
                            UpdateTrayInfo();
                            HideWaitDialog();
                            EnableMainWindow();
                            SetupDefaultSearch();
                            if (focusIdent != null)
                            {
                                log.Debug("Attempting to select mod from startup parameters");
                                ManageMods.FocusMod(focusIdent, true, true);
                                // Only do it the first time
                                focusIdent = null;
                            }
                            // CWAN fork: says so if the last refresh didn't work
                            ShowListAge();
                            // CWAN fork: what came after the last game was looked at
                            if (CurrentInstance is GameInstance opened)
                            {
                                LookAtWorldsAtOpen(opened);
                            }
                            // CWAN fork (D30): a new copy gets ModdingToolkit once the catalog is loaded
                            InstallToolkitIfPending();
                            // CWAN fork: hidden again while that install runs
                            UpdateModsOffStrip();
                            if (!ShowDelistedNotice())
                            {
                                ShowVersionNotice();
                            }
                            PlayIfPending();
                            // CWAN fork: the list's own lines have written over it
                            if (doneLine is string line)
                            {
                                doneLine = null;
                                ManageMods_SetStatusBar(line);
                                ShowHowToLink();
                            }
                            break;
                    }
                },
                false,
                oldModules);
        }

        [ForbidGUICalls]
        private void EnableMainWindow()
        {
            Util.Invoke(this, () =>
            {
                Enabled = true;
                MainMenu.Enabled = true;
                tabController.SetTabLock(false);
                /* Windows (7 & 8 only?) bug #1548 has extra facets.
                 * parent.childcontrol.Enabled = false seems to disable the parent,
                 * if childcontrol had focus. Depending on optimization steps,
                 * parent.childcontrol.Enabled = true does not necessarily
                 * re-enable the parent.*/
                Focus();
            });
        }

        [ForbidGUICalls]
        private void DisableMainWindow()
        {
            Util.Invoke(this, () =>
            {
                MainMenu.Enabled = false;
                tabController.SetTabLock(true);
            });
        }

    }
}
