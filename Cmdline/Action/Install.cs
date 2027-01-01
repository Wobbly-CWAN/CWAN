using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;

using CommandLine;
using log4net;

using CKAN.Instances;
using CKAN.IO;

namespace CKAN.CmdLine
{
    public class Install : ICommand
    {
        /// <summary>
        /// Initialize the install command object
        /// </summary>
        /// <param name="mgr">GameInstanceManager containing our instances</param>
        /// <param name="user">IUser object for interaction</param>
        public Install(GameInstanceManager mgr, RepositoryDataManager repoData, IUser user)
        {
            manager       = mgr;
            this.repoData = repoData;
            this.user     = user;
        }

        /// <summary>
        /// Installs a module, if available
        /// </summary>
        /// <param name="instance">Game instance into which to install</param>
        /// <param name="raw_options">Command line options object</param>
        /// <returns>
        /// Exit code for shell environment
        /// </returns>
        public int RunCommand(CKAN.GameInstance instance, object raw_options)
        {
            var regMgr = RegistryManager.Instance(instance, repoData, headless: user.Headless);
            regMgr.ScanUnmanagedFiles();

            var options = raw_options as InstallOptions;
            if (options?.modules?.Count == 0 && options.ckan_files == null)
            {
                user.RaiseError(Properties.Resources.ArgumentMissing);
                foreach (var h in Actions.GetHelp("install"))
                {
                    user.RaiseError("{0}", h);
                }
                return Exit.BADOPT;
            }

            List<CkanModule>? modules = null;

            if (options?.ckan_files != null)
            {
                // Install from CKAN files
                try
                {
                    var targets = options.ckan_files
                                         .Select(arg => new NetAsyncDownloader.DownloadTargetFile(getUri(arg)))
                                         .ToArray();
                    log.DebugFormat("Urls: {0}", targets.SelectMany(t => t.urls));
                    new NetAsyncDownloader(new NullUser(), () => null, options.NetUserAgent).DownloadAndWait(targets);
                    log.DebugFormat("Files: {0}", targets.Select(t => t.filename));
                    modules = targets.Select(t => CkanModule.FromFile(t.filename))
                                     .ToList();
                }
                catch (FileNotFoundKraken kraken)
                {
                    user.RaiseError(Properties.Resources.InstallNotFound,
                                    kraken.file ?? "");
                    return Exit.ERROR;
                }
                catch (Kraken kraken)
                {
                    user.RaiseError("{0}",
                        kraken.InnerException == null
                            ? kraken.Message
                            : $"{kraken.Message}: {kraken.InnerException.Message}");
                    return Exit.ERROR;
                }
            }
            else
            {
                var identifiers = options?.modules ?? new List<string> { };
                var registry    = regMgr.registry;
                var installed   = registry.InstalledModules
                                          .Select(im => im.Module)
                                          .ToArray();
                var crit        = instance.VersionCriteria();
                Search.AdjustModulesCase(instance, registry, identifiers);
                // CWAN fork (D112): say why, instead of failing to find it
                if (DelistedMods.ForGame(instance.Game) is { } delisted)
                {
                    DelistedMod? Find(string arg)
                        => delisted.Find(arg.Split('=')[0], repoData, registry.Repositories.Values);
                    var gone = identifiers.Select(Find)
                                          .OfType<DelistedMod>()
                                          .Where(why => registry.InstalledModule(why.Identifier) == null)
                                          .ToArray();
                    if (gone.Length > 0)
                    {
                        foreach (var why in gone)
                        {
                            user.RaiseError("{0}", why.CantInstall());
                        }
                        return Exit.ERROR;
                    }
                    // The ones left are installed, and the catalog has nothing to install over them
                    var stay = identifiers.Where(arg => Find(arg) != null).ToArray();
                    foreach (var why in stay.Select(Find)
                                            .OfType<DelistedMod>()
                                            .Distinct())
                    {
                        user.RaiseMessage("{0}", why.AlreadyInstalled(
                            registry.InstalledModule(why.Identifier)?.Module.name ?? why.Identifier));
                    }
                    identifiers = identifiers.Except(stay).ToList();
                    if (stay.Length > 0 && identifiers.Count == 0)
                    {
                        return Exit.OK;
                    }
                }
                try
                {
                    // CWAN fork: a new mod may need updates of installed ones
                    var updated = new Lazy<CkanModule[]>(() => registry.InstalledWithUpdates(instance, new HashSet<string>()));
                    // No version for this game, or none whose dependencies exist for it
                    bool NoVersionFits(string arg)
                        => !(options?.allow_incompatible ?? false)
                           && !arg.Contains('=')
                           && registry.InstalledModule(arg) == null
                           // Throws if the catalog doesn't have it
                           && registry.AvailableByIdentifier(arg).Any()
                           && !registry.IdentifierCompatible(arg, instance.StabilityToleranceConfig, crit);
                    // CWAN fork: for a new mod, the newest version that can be installed with
                    // the updates it needs. The window's holds aren't known here.
                    var picker = new InstallPicker(registry, instance, Array.Empty<string>());
                    var with   = identifiers.Where(arg => arg.Contains('='))
                                            .Select(arg => CkanModule.FromIDandVersion(registry, arg, crit))
                                            .OfType<CkanModule>()
                                            .ToList();
                    CkanModule? Pick(string arg)
                    {
                        if ((options?.allow_incompatible ?? false)
                            || arg.Contains('=')
                            || registry.InstalledModule(arg) != null)
                        {
                            return null;
                        }
                        var pick = picker.Pick(arg, with);
                        if (pick.Module != null)
                        {
                            with.Add(pick.Module);
                            if (pick.WhyNotNewer != null)
                            {
                                user.RaiseMessage("{0}", pick.WhyNotNewer);
                            }
                        }
                        return pick.Module;
                    }
                    var found   = identifiers.Select(arg => (arg, module:
                                                        NoVersionFits(arg) ? null :
                                                        Pick(arg) ??
                                                        CkanModule.FromIDandVersion(
                                                            registry, arg,
                                                            (options?.allow_incompatible ?? false)
                                                                ? null
                                                                : crit)
                                                        ?? registry.LatestAvailable(arg,
                                                                                    instance.StabilityToleranceConfig,
                                                                                    crit, null, installed)
                                                        ?? registry.InstalledModule(arg)?.Module
                                                        ?? registry.LatestAvailable(arg,
                                                                                    instance.StabilityToleranceConfig,
                                                                                    crit, null, updated.Value)))
                                             .ToArray();
                    // CWAN fork: don't leave out what can't be installed without a word
                    var refused = found.Where(tuple => tuple.module == null)
                                       .Select(tuple => tuple.arg)
                                       .ToArray();
                    if (refused.Length > 0)
                    {
                        foreach (var arg in refused)
                        {
                            user.RaiseError("{0}", registry.WhyNotInstallable(instance, arg)
                                                   ?? string.Format(Properties.Resources.InstallNotPossible, arg));
                        }
                        return Exit.ERROR;
                    }
                    modules = found.Select(tuple => tuple.module)
                                   .OfType<CkanModule>()
                                   .ToList();
                }
                catch (ModuleNotFoundKraken kraken)
                {
                    // CWAN fork: a mod the catalog doesn't have, for example when delisted.json is missing
                    user.RaiseError("{0}", kraken.Message);
                    user.RaiseMessage("{0}", Properties.Resources.InstallTryAgain);
                    return Exit.ERROR;
                }
            }

            if (manager.Cache == null)
            {
                return Exit.ERROR;
            }

            var installer   = new ModuleInstaller(instance, manager.Cache,
                                                  manager.Configuration, user);
            var install_ops = new RelationshipResolverOptions(instance.StabilityToleranceConfig)
            {
                with_all_suggests              = options?.with_all_suggests ?? false,
                with_suggests                  = options?.with_suggests ?? false,
                with_recommends                = !options?.no_recommends ?? true,
                allow_incompatible             = options?.allow_incompatible ?? false,
                without_toomanyprovides_kraken = user.Headless,
                // CWAN fork: never install without a needed mod
                choice_needed_for_depends      = user.Headless,
                without_enforce_consistency    = user.Headless,
            };

            var autoInstalled = new HashSet<CkanModule>();
            for (bool done = false; !done; )
            {
                // Install everything requested. :)
                try
                {
                    HashSet<string>? possibleConfigOnlyDirs = null;
                    installer.InstallWithNeededUpdates(modules, install_ops, regMgr,
                                                       ref possibleConfigOnlyDirs,
                                                       new InstalledFilesDeduplicator(instance,
                                                                                      manager.Instances.Values,
                                                                                      repoData),
                                                       options?.NetUserAgent, autoInstalled);
                    user.RaiseMessage("");
                    done = true;
                }
                catch (TooManyModsProvideKraken ex)
                {
                    // CWAN fork: nothing has been changed yet, nobody can be asked
                    if (user.Headless)
                    {
                        user.RaiseError(Properties.Resources.InstallHeadlessChoice,
                                        ex.requester.name,
                                        string.Join(", ", ex.modules.Select(m => m.identifier)));
                        return Exit.ERROR;
                    }

                    // Request the user selects one of the mods
                    int result;
                    var choices = ex.modules.OrderByDescending(m => repoData.GetDownloadCount(regMgr.registry.Repositories.Values,
                                                                                              m.identifier)
                                                                    ?? 0)
                                            .ThenByDescending(m => m.identifier == ex.requested)
                                            .ThenBy(m => m.identifier)
                                            .ToArray();
                    try
                    {
                        result = user.RaiseSelectionDialog(
                            ex.Message,
                            choices.Select(m => string.Format("{0} ({1})",
                                                              m.identifier, m.name))
                                   .ToArray());
                    }
                    catch (Kraken e)
                    {
                        user.RaiseMessage("{0}", e.Message);
                        return Exit.ERROR;
                    }

                    if (result < 0)
                    {
                        user.RaiseMessage("");
                        return Exit.ERROR;
                    }

                    // Add the module to the list.
                    modules.Add(choices[result]);
                    autoInstalled.Add(choices[result]);
                    // DON'T return so we can loop around and try again
                }
                catch (InPlaceRefusedKraken ex)
                {
                    // CWAN fork
                    return InPlaceRefusal.Report(user, ex);
                }
                catch (CancelledActionKraken k)
                {
                    user.RaiseError(Properties.Resources.InstallAborted,
                                    k.Message);
                    return Exit.ERROR;
                }
                catch (RequestThrottledKraken kraken)
                {
                    user.RaiseError("{0}", kraken.Message);
                    user.RaiseMessage(Properties.Resources.InstallTryAuthToken,
                                      kraken.infoUrl);
                    return Exit.ERROR;
                }
                catch (Kraken kraken)
                {
                    // Show nice message for mod problems
                    user.RaiseError("{0}", kraken.Message);
                    if (kraken is DependenciesNotSatisfiedKraken unsatisfied)
                    {
                        foreach (var why in DelistedNotices.Needed(unsatisfied, instance,
                                                                   regMgr.registry, repoData))
                        {
                            user.RaiseMessage("{0}", why.Needed());
                        }
                    }
                    user.RaiseMessage("{0}", kraken switch
                    {
                        DependenciesNotSatisfiedKraken or ModuleNotFoundKraken => Properties.Resources.InstallTryAgain,
                        _ => Properties.Resources.InstallCancelled,
                    });
                    return Exit.ERROR;
                }
                catch (Exception exc)
                {
                    // Show stack trace for code problems
                    user.RaiseError("{0}", exc.ToString());
                    user.RaiseMessage(Properties.Resources.InstallCancelled);
                    return Exit.ERROR;
                }
            }

            return Exit.OK;
        }

        private static Uri getUri(string arg)
            => Uri.IsWellFormedUriString(arg, UriKind.Absolute)
                ? new Uri(arg)
                : File.Exists(arg)
                    ? new Uri(Path.GetFullPath(arg))
                    : throw new FileNotFoundKraken(arg);

        private readonly GameInstanceManager   manager;
        private readonly RepositoryDataManager repoData;
        private readonly IUser                 user;

        private static readonly ILog log = LogManager.GetLogger(typeof(Install));
    }

    internal class InstallOptions : InstanceSpecificOptions
    {
        [OptionArray('c', "ckanfiles", HelpText = "Local CKAN files or URLs to process")]
        public string[]? ckan_files { get; set; }

        [Option("no-recommends", DefaultValue = false, HelpText = "Do not install recommended modules")]
        public bool no_recommends { get; set; }

        [Option("with-suggests", DefaultValue = false, HelpText = "Install suggested modules")]
        public bool with_suggests { get; set; }

        [Option("with-all-suggests", DefaultValue = false, HelpText = "Install suggested modules all the way down")]
        public bool with_all_suggests { get; set; }

        [Option("allow-incompatible", DefaultValue = false, HelpText = "Install modules that are not compatible with the current game version")]
        public bool allow_incompatible { get; set; }

        [ValueList(typeof(List<string>))]
        [AvailableIdentifiers]
        public List<string>? modules { get; set; }
    }

}
