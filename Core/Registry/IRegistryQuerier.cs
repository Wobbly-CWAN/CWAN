using System;
using System.Linq;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

using Autofac;
using log4net;

using CKAN.Configuration;
using CKAN.Versioning;
using CKAN.Games;
using CKAN.Games.WobblyLife;

namespace CKAN
{
    /// <summary>
    /// Methods to query a registry.
    /// </summary>
    public interface IRegistryQuerier
    {
        ReadOnlyDictionary<string, Repository>      Repositories     { get; }
        IReadOnlyCollection<InstalledModule>        InstalledModules { get; }
        IReadOnlyCollection<string>                 InstalledDlls    { get; }
        IDictionary<string, UnmanagedModuleVersion> InstalledDlc     { get; }

        /// <summary>
        /// Returns a simple array of the latest compatible module for each identifier for
        /// the specified game version.
        /// </summary>
        IEnumerable<CkanModule> CompatibleModules(StabilityToleranceConfig stabilityTolerance,
                                                  GameVersionCriteria      ksp_version);

        /// <summary>
        /// Get full JSON metadata string for a mod's available versions
        /// </summary>
        /// <param name="identifier">Name of the mod to look up</param>
        /// <returns>
        /// JSON formatted string for all the available versions of the mod
        /// </returns>
        string GetAvailableMetadata(string identifier);

        /// <summary>
        /// Returns the latest available version of a module that satisfies the specified version.
        /// Returns null if there's simply no available version for this system.
        /// If no ksp_version is provided, the latest module for *any* KSP version is returned.
        /// <exception cref="ModuleNotFoundKraken">Throws if asked for a non-existent module.</exception>
        /// </summary>
        CkanModule? LatestAvailable(string                           identifier,
                                    StabilityToleranceConfig         stabilityTolerance,
                                    GameVersionCriteria?             ksp_version,
                                    RelationshipDescriptor?          relationship_descriptor = null,
                                    IReadOnlyCollection<CkanModule>? installed               = null,
                                    IReadOnlyCollection<CkanModule>? toInstall               = null);

        /// <summary>
        /// Returns the max game version that is compatible with the given mod.
        /// </summary>
        /// <param name="realVersions">List of game versions to check against</param>
        /// <param name="identifier">Name of mod to check</param>
        GameVersion? LatestCompatibleGameVersion(List<GameVersion> realVersions, string identifier);

        /// <summary>
        /// Returns all available versions of a module.
        /// <exception cref="ModuleNotFoundKraken">Throws if asked for a non-existent module.</exception>
        /// </summary>
        IEnumerable<CkanModule> AvailableByIdentifier(string identifier);

        IEnumerable<AvailableModule> AllAvailableByProvides(string identifier);

        /// <summary>
        /// Returns the latest available version of a module that satisfies the specified version and
        /// optionally a RelationshipDescriptor. Takes into account module 'provides', which may
        /// result in a list of alternatives being provided.
        /// Returns an empty list if nothing is available for our system, which includes if no such module exists.
        /// If no KSP version is provided, the latest module for *any* KSP version is given.
        /// </summary>
        List<CkanModule> LatestAvailableWithProvides(string                           identifier,
                                                     StabilityToleranceConfig         stabilityTolerance,
                                                     GameVersionCriteria?             ksp_version,
                                                     RelationshipDescriptor?          relationship_descriptor = null,
                                                     IReadOnlyCollection<CkanModule>? installed               = null,
                                                     IReadOnlyCollection<CkanModule>? toInstall               = null);

        /// <summary>
        /// Checks the sanity of the registry, to ensure that all dependencies are met,
        /// and no mods conflict with each other.
        /// <exception cref="InconsistentKraken">Thrown if a inconsistency is found</exception>
        /// </summary>
        void CheckSanity();

        /// <summary>
        /// Finds and returns all modules that could not exist without the listed modules installed, including themselves.
        /// </summary>
        IEnumerable<string> FindReverseDependencies(IReadOnlyCollection<string>         modulesToRemove,
                                                    IReadOnlyCollection<CkanModule>?    modulesToInstall = null,
                                                    Func<RelationshipDescriptor, bool>? satisfiedFilter  = null);

        /// <summary>
        /// Gets the installed version of a mod. Does not check for provided or autodetected mods.
        /// </summary>
        /// <returns>The module or null if not found</returns>
        CkanModule? GetInstalledVersion(string identifier);

        /// <summary>
        /// Attempts to find a module with the given identifier and version.
        /// </summary>
        /// <returns>The module if it exists, null otherwise.</returns>
        CkanModule? GetModuleByVersion(string identifier, ModuleVersion version);

        /// <summary>
        /// Returns a simple array of all incompatible modules for
        /// the specified version of KSP.
        /// </summary>
        IEnumerable<CkanModule> IncompatibleModules(StabilityToleranceConfig stabilityTolerance,
                                                    GameVersionCriteria      ksp_version);

        /// <summary>
        /// Returns a dictionary of all modules installed, along with their
        /// versions.
        /// This includes DLLs, which will have a version type of `DllVersion`.
        /// This includes Provides if set, which will have a version of `ProvidesVersion`.
        /// </summary>
        Dictionary<string, ModuleVersion> Installed(bool withProvides = true, bool withDLLs = true);

        /// <summary>
        /// Returns the InstalledModule, or null if it is not installed.
        /// Does *not* look up virtual modules.
        /// </summary>
        InstalledModule? InstalledModule(string identifier);

        /// <summary>
        /// Returns the installed version of a given mod.
        ///     If the mod was autodetected (but present), a version of type `DllVersion` is returned.
        ///     If the mod is provided by another mod (ie, virtual) a type of ProvidesVersion is returned.
        /// </summary>
        /// <param name="identifier">Identifier of mod</param>
        /// <param name="with_provides">If set to false will not check for provided versions.</param>
        /// <returns>The version of the mod or null if not found</returns>
        ModuleVersion? InstalledVersion(string identifier, bool with_provides = true);

        /// <summary>
        /// Check whether any versions of this mod are installable (including dependencies) on the given game versions
        /// </summary>
        /// <param name="identifier">Identifier of mod</param>
        /// <param name="stabilityTolerance">Stability tolerance for the game instance</param>
        /// <param name="crit">Game versions</param>
        /// <returns>true if any version is recursively compatible, false otherwise</returns>
        bool IdentifierCompatible(string identifier, StabilityToleranceConfig stabilityTolerance, GameVersionCriteria crit);
    }

    /// <summary>
    /// Helpers for <see cref="IRegistryQuerier"/>
    /// </summary>
    public static class IRegistryQuerierHelpers
    {
        /// <summary>
        /// Helper to call <see cref="IRegistryQuerier.GetModuleByVersion(string, ModuleVersion)"/>
        /// </summary>
        public static CkanModule? GetModuleByVersion(this IRegistryQuerier querier, string ident, string version)
            => querier.GetModuleByVersion(ident, new ModuleVersion(version));

        /// <summary>
        ///     Check if a mod is installed (either via CKAN, DLL, or virtually)
        ///     If withProvides is set to false then we skip the check for if the
        ///     mod has been provided (rather than existing as a real mod).
        /// </summary>
        /// <returns><c>true</c>, if installed<c>false</c> otherwise.</returns>
        public static bool IsInstalled(this IRegistryQuerier querier, string identifier, bool with_provides = true)
            => querier.InstalledVersion(identifier, with_provides) != null;

        /// <summary>
        ///     Check if a mod is autodetected.
        /// </summary>
        /// <returns><c>true</c>, if autodetected<c>false</c> otherwise.</returns>
        public static bool IsAutodetected(this IRegistryQuerier querier, string identifier)
            => querier.IsInstalled(identifier)
                && querier.InstalledVersion(identifier) is UnmanagedModuleVersion;

        #region Upgradeability

        /// <summary>
        /// Is the mod installed and does it have a newer version compatible with the game instance's version criteria
        /// </summary>
        /// <param name="querier">A registry</param>
        /// <param name="identifier">Identifier of mod to check</param>
        /// <param name="stabilityTolerance">Stability tolerance for the game instance</param>
        /// <param name="instance">The registry's game instance</param>
        /// <param name="filters">Install filters that will cause missing files to be skipped</param>
        /// <param name="checkMissingFiles">If true, check if any of the files or directories are missing</param>
        /// <param name="latestMod">The latest mod if an update is available</param>
        /// <param name="installed">The installed modules to check against</param>
        public static bool HasUpdate(this IRegistryQuerier            querier,
                                     string                           identifier,
                                     StabilityToleranceConfig         stabilityTolerance,
                                     GameInstance?                    instance,
                                     HashSet<string>                  filters,
                                     bool                             checkMissingFiles,
                                     [NotNullWhen(true)]
                                     out CkanModule?                  latestMod,
                                     IReadOnlyCollection<CkanModule>? installed = null)
        {
            // Check if it's installed (including manually!)
            var instVer = querier.InstalledVersion(identifier);
            if (instVer == null)
            {
                latestMod = null;
                return false;
            }
            // Check if it's available
            latestMod = Utilities.DefaultIfThrows(() =>
                            querier.LatestAvailable(identifier, stabilityTolerance,
                                                    instance?.VersionCriteria(), null, installed));
            return latestMod is { IsDLC: false }
                   && latestMod.version.CompareTo(instVer) switch
                      {
                          // Installed version is later, keep it
                          -1 => false,

                          // Same version, check if there's any reason to re-install
                          0  => querier.MetadataChanged(identifier, out _)
                                || (checkMissingFiles
                                    // Check if any of the files or directories are missing
                                    && instance != null
                                    && (!querier.InstalledModule(identifier)
                                                ?.AllFilesExist(instance, filters)
                                                // Manually installed, consider up to date
                                                ?? false)),

                          // Checking with a RelationshipResolver here would commit us to
                          // testing against the currently installed modules in the registry,
                          // which could block us from upgrading away from a problem.
                          // Trust our LatestAvailable call above.
                          _  => true,
                      };
        }

        public static IEnumerable<CkanModule> UpgradeableModules(this IRegistryQuerier querier,
                                                                 GameInstance          instance,
                                                                 HashSet<string>       heldIdents,
                                                                 HashSet<string>?      ignoreMissingIdents = null)
            => querier.InstalledModulesByUpgradeability(instance, heldIdents, ignoreMissingIdents)
                      .Where(tuple => tuple.upgradeable)
                      .Select(tuple => tuple.module);

        /// <summary>
        /// CWAN fork: the updates for the chosen mods, together with the updates of other
        /// installed mods that they can't do without (a mod's new version needs a newer
        /// Modding Toolkit than the installed one, say).
        /// </summary>
        /// <param name="querier">A registry</param>
        /// <param name="instance">The registry's game instance</param>
        /// <param name="chosen">Identifiers of the installed mods to update</param>
        /// <param name="heldIdents">Identifiers of mods that must stay at their version</param>
        /// <param name="ignoreMissingIdents">Identifiers of mods whose missing files don't matter</param>
        /// <param name="installing">New mods that are installed in the same go, and may need updates too</param>
        /// <returns>
        /// The modules to update to. neededBy is empty for the chosen mods. For the others
        /// it holds the updates that need them.
        /// </returns>
        public static (CkanModule module, CkanModule[] neededBy)[] UpgradeableModulesWithNeeded(
                this IRegistryQuerier       querier,
                GameInstance                instance,
                IReadOnlyCollection<string> chosen,
                HashSet<string>             heldIdents,
                HashSet<string>?            ignoreMissingIdents = null,
                IReadOnlyCollection<CkanModule>? installing     = null)
        {
            var installed = querier.InstalledModules.Select(im => im.Module)
                                                    .Where(m => !m.IsDLC)
                                                    .ToDictionary(m => m.identifier, m => m);

            Dictionary<string, CkanModule> UpdatesOf(ICollection<string> idents)
                => querier.UpgradeableModules(instance,
                                              querier.Installed(false).Keys
                                                                      .Except(idents)
                                                                      .ToHashSet(),
                                              ignoreMissingIdents)
                          .ToDictionary(m => m.identifier, m => m);

            // First without touching any other mod
            var alone = UpdatesOf(chosen.ToHashSet());
            // Then with every update that's allowed
            var all   = querier.UpgradeableModules(instance,
                                                   heldIdents.Except(chosen).ToHashSet(),
                                                   ignoreMissingIdents)
                               // A DLL put there by hand isn't updated on the way, the installer deals with it
                               .Where(m => installed.ContainsKey(m.identifier) || chosen.Contains(m.identifier))
                               .ToDictionary(m => m.identifier, m => m);

            bool Newer(Dictionary<string, CkanModule> a, Dictionary<string, CkanModule> b, string ident)
                => a.TryGetValue(ident, out CkanModule? mod)
                   && (!b.TryGetValue(ident, out CkanModule? other)
                       || mod.version > other.version);

            // The new mods with their dependencies, as they'd be with all the updates
            var adding = installing is { Count: > 0 } && all.Count > 0
                             ? querier.WithNewDependencies(instance, installing, all.Values)
                             : Array.Empty<CkanModule>();

            if (chosen.Any(ident => Newer(all, alone, ident))
                || adding.Any(m => !m.DependsAndConflictsOK(installed.Values)))
            {
                // Find the other updates that the chosen ones need, and the ones those need
                var after  = new Dictionary<string, CkanModule>(installed);
                var taken  = new HashSet<string>(chosen);
                var queue  = new Queue<CkanModule>(chosen.Where(all.ContainsKey)
                                                         .Select(ident => all[ident])
                                                         .Concat(adding));
                foreach (var module in queue)
                {
                    after[module.identifier] = module;
                }
                int Problems(CkanModule module, CkanModule other)
                    => module.BadRelationships(after.Values.Where(m => m.identifier != other.identifier)
                                                           .Append(other)
                                                           .ToArray())
                             .Count();
                while (queue.Count > 0)
                {
                    var module = queue.Dequeue();
                    while (Problems(module, module) is > 0 and int before
                           && all.Values.FirstOrDefault(other => !taken.Contains(other.identifier)
                                                                 && Problems(module, other) < before)
                              is CkanModule needed)
                    {
                        taken.Add(needed.identifier);
                        after[needed.identifier] = needed;
                        queue.Enqueue(needed);
                    }
                }
                var together = UpdatesOf(taken);
                if (!chosen.Any(ident => Newer(alone, together, ident)))
                {
                    return together.Values
                                   .Select(m => (module:   m,
                                                 neededBy: chosen.Contains(m.identifier)
                                                           || !installed.TryGetValue(m.identifier, out CkanModule? old)
                                                               ? Array.Empty<CkanModule>()
                                                               : together.Values
                                                                         .Concat(adding)
                                                                         .Where(other => other.identifier != m.identifier
                                                                                         && Problems(other, old) > Problems(other, m))
                                                                         .OrderBy(other => other.identifier)
                                                                         .ToArray()))
                                   .Where(tuple => tuple.neededBy.Length > 0
                                                   || chosen.Contains(tuple.module.identifier))
                                   .ToArray();
                }
            }
            return alone.Values.Select(m => (m, Array.Empty<CkanModule>()))
                               .ToArray();
        }

        /// <summary>
        /// CWAN fork: the new mods, and the ones that get installed because these depend on them
        /// </summary>
        private static CkanModule[] WithNewDependencies(this IRegistryQuerier           querier,
                                                        GameInstance                    instance,
                                                        IReadOnlyCollection<CkanModule> installing,
                                                        IReadOnlyCollection<CkanModule> updates)
        {
            try
            {
                var idents = updates.Select(m => m.identifier).ToHashSet();
                return new RelationshipResolver(
                               installing.Concat(updates).ToArray(),
                               querier.InstalledModules.Select(im => im.Module)
                                                       .Where(m => idents.Contains(m.identifier)),
                               RelationshipResolverOptions.ConflictsOpts(instance.StabilityToleranceConfig),
                               querier, instance.Game, instance.VersionCriteria())
                           .ModList()
                           .Where(m => querier.InstalledModule(m.identifier) == null)
                           .Union(installing)
                           .ToArray();
            }
            catch (Kraken)
            {
                // Something is missing altogether. The installation says what.
                return installing.ToArray();
            }
        }

        /// <summary>
        /// CWAN fork: the installed mods as they'd be with every update that's allowed
        /// </summary>
        public static CkanModule[] InstalledWithUpdates(this IRegistryQuerier querier,
                                                        GameInstance          instance,
                                                        HashSet<string>       heldIdents,
                                                        HashSet<string>?      ignoreMissingIdents = null)
        {
            var updates = querier.UpgradeableModules(instance, heldIdents, ignoreMissingIdents)
                                 .ToDictionary(m => m.identifier, m => m);
            return querier.InstalledModules
                          .Select(im => updates.GetValueOrDefault(im.identifier) ?? im.Module)
                          .ToArray();
        }

        /// <summary>
        /// CWAN fork: say in plain words why a mod that isn't installed can't be installed.
        /// Not for delisted mods, see DelistedMods.
        /// </summary>
        /// <returns>The reason, or null if the mod isn't in the catalog at all or no reason was found</returns>
        public static string? WhyNotInstallable(this IRegistryQuerier querier,
                                                GameInstance          instance,
                                                string                identifier)
        {
            var stability = instance.StabilityToleranceConfig;
            var crit      = instance.VersionCriteria();
            if (Utilities.DefaultIfThrows(() => querier.LatestAvailable(identifier, stability, null))
                is not CkanModule any)
            {
                return null;
            }
            // CWAN fork: an entry for the other edition of the game says so, whatever else is in the way
            if (instance.Game is CKAN.Games.WobblyLife.WobblyLife
                && ModEditions.OfInstance(querier.InstalledDlc.Keys) is ModEdition mine
                && ModEditions.Of(any, id => Utilities.DefaultIfThrows(
                                           () => querier.LatestAvailable(id, stability, null)))
                   is ModEdition its
                && its != mine)
            {
                return string.Format(its == ModEdition.GamePass ? Properties.Resources.NotInstallableGamePass
                                                                : Properties.Resources.NotInstallableSteam,
                                     any.name);
            }
            var game = $"{instance.Game.ShortName} {instance.Version()}";
            if (querier.LatestAvailable(identifier, stability, crit) is not CkanModule module)
            {
                return string.Format(Properties.Resources.NotInstallableGameVersion, any.name, game);
            }
            return querier.WhyNotThisVersion(instance, module, module.name,
                                             querier.InstalledWithUpdates(instance, new HashSet<string>()));
        }

        /// <summary>
        /// CWAN fork: why this version, for the game's version, doesn't go with the installed mods
        /// </summary>
        /// <param name="querier">A registry</param>
        /// <param name="instance">The registry's game instance</param>
        /// <param name="module">A version for this game</param>
        /// <param name="shownAs">What to call it</param>
        /// <param name="after">The installed mods as they'd be with the updates</param>
        /// <returns>The reason, or null if none was found</returns>
        internal static string? WhyNotThisVersion(this IRegistryQuerier querier,
                                                  GameInstance          instance,
                                                  CkanModule            module,
                                                  string                shownAs,
                                                  CkanModule[]          after)
        {
            var stability = instance.StabilityToleranceConfig;
            var crit      = instance.VersionCriteria();
            var game      = $"{instance.Game.ShortName} {instance.Version()}";
            // The player knows the version that's installed now
            string NameAndVersion(CkanModule m)
                => (querier.InstalledModule(m.identifier)?.Module ?? m) is CkanModule now
                       ? $"{now.name} {now.version}" : "";
            foreach (var rel in (module.depends ?? Enumerable.Empty<RelationshipDescriptor>())
                                    .Where(rel => !rel.MatchesAny(after, querier.InstalledDlls, querier.InstalledDlc)))
            {
                if (rel.ContainsAny(new string[] { Il2CppFlavour }))
                {
                    return string.Format(Properties.Resources.NotInstallableGamePass, shownAs);
                }
                var old      = after.FirstOrDefault(m => rel.ContainsAny(m.ProvidesList));
                var name     = old?.name
                               ?? (rel is ModuleRelationshipDescriptor { name: string ident }
                                       ? Utilities.DefaultIfThrows(() => querier.LatestAvailable(ident, stability, null))?.name
                                       : null);
                var needed   = rel is ModuleRelationshipDescriptor modRel && name != null
                                   ? new ModuleRelationshipDescriptor()
                                     {
                                         name        = name,
                                         version     = modRel.version,
                                         min_version = modRel.min_version,
                                         max_version = modRel.max_version,
                                     }.ToString()
                                   : rel.ToString();
                var fitting  = Utilities.DefaultIfThrows(() => rel.LatestAvailableWithProvides(querier, stability, crit));
                if (fitting == null
                    || !fitting.Any(m => querier.IdentifierCompatible(m.identifier, stability, crit)))
                {
                    return string.Format(Properties.Resources.NotInstallableDependency, shownAs, needed, game);
                }
                if (old != null)
                {
                    return string.Format(Properties.Resources.NotInstallableStuck, shownAs, needed,
                                         NameAndVersion(old));
                }
            }
            return module.BadRelationships(after).FirstOrDefault() is Relationship bad
                   && (bad.Source.identifier == module.identifier
                           ? after.FirstOrDefault(m => bad.Descriptor.ContainsAny(m.ProvidesList))
                           : bad.Source)
                      is CkanModule other
                       ? string.Format(Properties.Resources.NotInstallableConflict, shownAs,
                                       NameAndVersion(other))
                       : null;
        }

        // Il2CppFlavourDetector's identifier. Every Game Pass entry of the catalog depends on it.
        private const string Il2CppFlavour = ModEditions.Il2CppFlavour;

        public static IEnumerable<CkanModule> UpgradeableModulesWithConstraints(
                this IRegistryQuerier           querier,
                GameInstance                    instance,
                IReadOnlyCollection<CkanModule> limiters,
                HashSet<string>                 heldIdents,
                HashSet<string>?                ignoreMissingIdents = null)
            => querier.InstalledModulesByUpgradeabilityWithConstraints(instance, limiters, heldIdents,
                                                                       ServiceLocator.Container
                                                                                     .Resolve<IConfiguration>()
                                                                                     .GetGlobalInstallFilters(instance.Game)
                                                                                     .Concat(instance.InstallFilters)
                                                                                     .ToHashSet(),
                                                                       ignoreMissingIdents)
                      .Where(tuple => tuple.upgradeable)
                      .Select(tuple => tuple.module);

        public static (bool upgradeable, CkanModule module)[] InstalledModulesByUpgradeability(
                this IRegistryQuerier querier,
                GameInstance          instance,
                HashSet<string>       heldIdents,
                HashSet<string>?      ignoreMissingIdents = null)
            => querier.InstalledModulesByUpgradeability(instance,
                                                        ServiceLocator.Container
                                                                      .Resolve<IConfiguration>()
                                                                      .GetGlobalInstallFilters(instance.Game)
                                                                      .Concat(instance.InstallFilters)
                                                                      .ToHashSet(),
                                                        heldIdents, ignoreMissingIdents);

        private static (bool upgradeable, CkanModule module)[] InstalledModulesByUpgradeability(
                this IRegistryQuerier querier,
                GameInstance          instance,
                HashSet<string>       filters,
                HashSet<string>       heldIdents,
                HashSet<string>?      ignoreMissingIdents = null)
            => querier.FindUpgradeabilitySolutions(instance,
                                                   querier.Installed(false).Keys,
                                                   Array.Empty<(bool, CkanModule)>(),
                                                   filters, heldIdents, ignoreMissingIdents)
                      // The solutions should already be valid and sorted best to worst, so just take the first
                      .FirstOrDefault()
                      // CWAN fork: there's none if the installed mods don't go together to begin with
                      ?? querier.Installed(false).Keys
                                .Select(querier.GetInstalledVersion)
                                .OfType<CkanModule>()
                                .Where(m => !m.IsDLC)
                                .Select(m => (upgradeable: false, module: m))
                                .ToArray();

        private static IEnumerable<(bool upgradeable, CkanModule module)[]> FindUpgradeabilitySolutions(
                this IRegistryQuerier                   querier,
                GameInstance                            instance,
                IReadOnlyCollection<string>             startingIdents,
                (bool upgradeable, CkanModule module)[] initialSolution,
                HashSet<string>                         filters,
                HashSet<string>                         heldIdents,
                HashSet<string>?                        ignoreMissingIdents = null)
        {
            // Find non-upgradeable mods so we can skip looping over them
            var initialMods    = initialSolution.Select(tuple => tuple.module).ToArray();
            var notUpgradeable = startingIdents.Where(ident => heldIdents.Contains(ident)
                                                               || !querier.HasUpdate(ident,
                                                                                     instance.StabilityToleranceConfig,
                                                                                     instance, filters,
                                                                                     !ignoreMissingIdents?.Contains(ident)
                                                                                                         ?? true,
                                                                                     out CkanModule? latest,
                                                                                     initialMods))
                                               .Select(querier.GetInstalledVersion)
                                               .OfType<CkanModule>()
                                               .ToArray();
            var remainingIdents = startingIdents.Except(notUpgradeable.Select(m => m.identifier)).ToArray();
            var partialSolution = initialSolution.Concat(notUpgradeable.Where(m => !m.IsDLC)
                                                                       .Select(m => (upgradeable: false,
                                                                                     module:      m)))
                                                 .ToArray();
            var partialMods     = partialSolution.Select(tuple => tuple.module).ToArray();
            if (notUpgradeable.Where(m => !m.DependsAndConflictsOK(partialMods))
                              .ToArray()
                is { Length: > 0 } incompatInst)
            {
                log.DebugFormat("Installed {0} not compatible with partial solution, rejecting {1}",
                                string.Join(", ", incompatInst.Select(m => m.ToString())),
                                string.Join(", ", partialSolution.Select(m => m.ToString())));
                yield break;
            }

            if (remainingIdents.Length == 0)
            {
                log.DebugFormat("Found upgradability solution: {0}",
                                string.Join(", ", partialSolution.Select(m => m.ToString())));
                // We are a leaf node, return whatever we received
                yield return partialSolution;
            }
            else
            {
                foreach (var ident in remainingIdents)
                {
                    var imod = querier.GetInstalledVersion(ident);
                    var otherIdents = remainingIdents.Where(i => i != ident)
                                                     .ToArray();
                    // Have to check HasUpdate again to account for the additions to partialSolution
                    if (!heldIdents.Contains(ident)
                        && querier.HasUpdate(ident, instance.StabilityToleranceConfig, instance, filters,
                                             !ignoreMissingIdents?.Contains(ident) ?? true,
                                             out CkanModule? latest,
                                             partialMods))
                    {
                        // Upgrading this mod is allowed so far, use it to check the remaining mods
                        foreach (var solution in querier.FindUpgradeabilitySolutions(
                                                     instance, otherIdents,
                                                     partialSolution.Concat(Enumerable.Repeat((upgradeable: true,
                                                                                               module:      latest),
                                                                                              1))
                                                                    .ToArray(),
                                                     filters, heldIdents, ignoreMissingIdents))
                        {
                            yield return solution;
                        }
                        if (imod == latest)
                        {
                            log.DebugFormat("Update for {0} is a re-install, skipping installed branch",
                                            imod);
                            continue;
                        }
                    }

                    if (imod is { IsDLC: false} && !imod.DependsAndConflictsOK(partialMods))
                    {
                        log.DebugFormat("Installed {0} not compatible with partial solution, rejecting installed branch",
                                        imod);
                        continue;
                    }

                    foreach (var solution in querier.FindUpgradeabilitySolutions(
                                                 instance, otherIdents,
                                                 imod is { IsDLC: false }
                                                     ? partialSolution.Append((false, imod))
                                                                      .ToArray()
                                                     : partialSolution,
                                                 filters, heldIdents, ignoreMissingIdents))
                    {
                        yield return solution;
                    }
                }
            }
        }

        private static IEnumerable<(bool upgradeable, CkanModule module)> InstalledModulesByUpgradeabilityWithConstraints(
                this IRegistryQuerier           querier,
                GameInstance                    instance,
                IReadOnlyCollection<CkanModule> limiters,
                HashSet<string>                 filters,
                HashSet<string>                 heldIdents,
                HashSet<string>?                ignoreMissingIdents = null)
            => limiters.Select(module => !heldIdents.Contains(module.identifier)
                                         && querier.HasUpdate(module.identifier,
                                                              instance.StabilityToleranceConfig,
                                                              instance, filters,
                                                              !ignoreMissingIdents?.Contains(module.identifier) ?? true,
                                                              out CkanModule? latest,
                                                              limiters)
                                            ? (true,  latest)
                                            : (false, querier.InstalledModule(module.identifier)
                                                      is { Module: { IsDLC: false } imod }
                                                          ? imod : null))
                      .Where(tuple => tuple.Item2 != null)
                      .OfType<(bool upgradeable, CkanModule module)>();

        /// <summary>
        /// Check if any important metadata of a module has changed since it was installed
        /// </summary>
        /// <param name="querier">A registry</param>
        /// <param name="identifier">Identifier of mod to check</param>
        /// <param name="installedFilesChanged">Set to true if the changed properties affect how/which files get installed</param>
        /// <returns>True if any property has changed that can affect how the mod is installed</returns>
        public static bool MetadataChanged(this IRegistryQuerier querier, string identifier,
                                                                          out bool installedFilesChanged)
        {
            installedFilesChanged = false;
            try
            {
                return querier.InstalledModule(identifier)?.Module is CkanModule installed
                       && (!querier.GetModuleByVersion(identifier, installed.version)
                                   ?.MetadataEquals(installed, out installedFilesChanged)
                                   ?? false);
            }
            catch
            {
                // Treat exceptions as not-changed
                return false;
            }
        }

        #endregion Upgradeability

        /// <summary>
        /// Generate a string describing the range of game versions
        /// compatible with the given module.
        /// </summary>
        /// <param name="querier">A registry</param>
        /// <param name="game">Game to represent</param>
        /// <param name="identifier">Mod name to findDependencyShallow</param>
        /// <returns>
        /// String describing range of compatible game versions.
        /// </returns>
        public static string CompatibleGameVersions(this IRegistryQuerier querier,
                                                    IGame                 game,
                                                    string                identifier)
        {
            CkanModule[]? releases = null;
            try
            {
                releases = querier.AvailableByIdentifier(identifier)
                                  .ToArray();
            }
            catch
            {
                var instMod = querier.InstalledModule(identifier);
                if (instMod != null)
                {
                    releases = Enumerable.Repeat(instMod.Module, 1)
                                         .ToArray();
                }
            }
            if (releases is { Length: > 0 })
            {
                CkanModule.GetMinMaxVersions(releases, out _, out _,
                                             out GameVersion? minKsp, out GameVersion? maxKsp);
                return GameVersionRange.VersionSpan(game,
                                                    minKsp ?? GameVersion.Any,
                                                    maxKsp ?? GameVersion.Any);
            }
            return "";
        }

        /// <summary>
        /// Generate a string describing the range of game versions
        /// compatible with the given module.
        /// </summary>
        /// <param name="game">Game to represent</param>
        /// <param name="module">Mod to findDependencyShallow</param>
        /// <returns>
        /// String describing range of compatible game versions.
        /// </returns>
        public static string CompatibleGameVersions(this CkanModule module, IGame game)
        {
            CkanModule.GetMinMaxVersions(new CkanModule[] { module },
                                         out _, out _,
                                         out GameVersion? minKsp, out GameVersion? maxKsp);
            return GameVersionRange.VersionSpan(game,
                                                minKsp ?? GameVersion.Any,
                                                maxKsp ?? GameVersion.Any);
        }

        /// <summary>
        /// Is the mod installed and does it have a replaced_by relationship with a compatible version
        /// Check latest information on installed version of mod "identifier" and if it has a "replaced_by"
        /// value, check if there is a compatible version of the linked mod
        /// Given a mod identifier, return a ModuleReplacement containing the relevant replacement
        /// if compatibility matches.
        /// </summary>
        public static ModuleReplacement? GetReplacement(this IRegistryQuerier    querier,
                                                        string                   identifier,
                                                        StabilityToleranceConfig stabilityTolerance,
                                                        GameVersionCriteria      version)
        // We only care about the installed version
            => querier.GetInstalledVersion(identifier) is CkanModule mod
                ? Utilities.DefaultIfThrows(() => querier.GetReplacement(mod, stabilityTolerance, version))
                : null;

        public static ModuleReplacement? GetReplacement(this IRegistryQuerier    querier,
                                                        CkanModule               installedVersion,
                                                        StabilityToleranceConfig stabilityTolerance,
                                                        GameVersionCriteria      version)
        {
            // No replaced_by relationship
            if (installedVersion.replaced_by == null)
            {
                return null;
            }

            // Get the identifier from the replaced_by relationship, if it exists
            var replacedBy = installedVersion.replaced_by;

            // Now we need to see if there is a compatible version of the replacement
            try
            {
                if (installedVersion.replaced_by.version != null)
                {
                    if (querier.GetModuleByVersion(installedVersion.replaced_by.name, installedVersion.replaced_by.version)
                        is CkanModule replacement && replacement.IsCompatible(version))
                    {
                        return new ModuleReplacement(installedVersion, replacement);
                    }
                }
                else if (querier.LatestAvailable(installedVersion.replaced_by.name, stabilityTolerance, version, replacedBy)
                         is CkanModule replacement && replacement.IsCompatible(version))
                {
                    return new ModuleReplacement(installedVersion, replacement);
                }
                return null;
            }
            catch (ModuleNotFoundKraken)
            {
                return null;
            }
        }

        /// <summary>
        /// Find auto-installed modules that have no depending modules
        /// or only auto-installed depending modules.
        /// </summary>
        /// <param name="querier">A registry</param>
        /// <param name="installed">The modules currently installed</param>
        /// <param name="installing">The modules to be installed</param>
        /// <param name="game">The registry's game instance</param>
        /// <param name="stabilityTolerance">Stability tolerance for the game instance</param>
        /// <param name="crit">Version criteria for resolving relationships</param>
        /// <returns>
        /// Sequence of removable auto-installed modules, if any
        /// </returns>
        public static IEnumerable<InstalledModule> FindRemovableAutoInstalled(
            this IRegistryQuerier                querier,
            IReadOnlyCollection<InstalledModule> installed,
            IReadOnlyCollection<CkanModule>      installing,
            IGame                                game,
            StabilityToleranceConfig             stabilityTolerance,
            GameVersionCriteria                  crit)
        {
            log.DebugFormat("Finding removable autoInstalled for: {0}",
                            string.Join(", ", installed.Select(im => im.identifier)));

            var opts = RelationshipResolverOptions.DependsOnlyOpts(stabilityTolerance);
            opts.without_toomanyprovides_kraken = true;
            opts.without_enforce_consistency    = true;
            opts.proceed_with_inconsistencies   = true;

            // Calculate the full changeset for the mods we're installing
            // (the already installed ones already have their dependencies in the registry)
            var resolver = new RelationshipResolver(
                               installing,
                               querier.InstalledModules.Except(installed.Where(im => !im.AutoInstalled))
                                                       .Select(other => other.Module),
                               opts, querier, game, crit);
            // Keep the mods that are not auto-installed
            var keeping = installed.Where(im => !im.AutoInstalled)
                                   .Select(im => im.Module)
                                   // Don't remove anything we still need for newly installed mods
                                   .Concat(resolver.ModList())
                                   .Distinct()
                                   .ToHashSet();
            // Treat any auto-installed mods that aren't marked as needed as initially removable
            var removable = installed.Where(im => im.AutoInstalled
                                                  && !keeping.Contains(im.Module))
                                     .ToList();
            // Get the unsatisfied relationships of mods we're installing or not removing
            var depends = keeping.SelectMany(m => m.depends
                                                  ?? Enumerable.Empty<RelationshipDescriptor>())
                                 .Distinct()
                                 .Where(dep => !dep.MatchesAny(keeping, null, null))
                                 .ToArray();
            if (depends.Length > 0)
            {
                while (true)
                {
                    // Find previously-removable modules that satisfy previously unsatisfied relationships
                    var stillNeeded = removable.Select(im => depends.Where(dep => dep.MatchesAny(new CkanModule[] { im.Module },
                                                                                                 null, null))
                                                                    .ToArray()
                                                             is { Length: > 0 } deps
                                                                 ? (KeyValuePair<InstalledModule, RelationshipDescriptor[]>?)
                                                                   new KeyValuePair<InstalledModule, RelationshipDescriptor[]>(im, deps)
                                                                 : null)
                                               .OfType<KeyValuePair<InstalledModule, RelationshipDescriptor[]>>()
                                               .ToDictionary();
                    if (stillNeeded.Count > 0)
                    {
                        // Move this pass of mods we still need from removable into keeping
                        removable.RemoveAll(stillNeeded.ContainsKey);
                        keeping.UnionWith(stillNeeded.Keys.Select(im => im.Module));

                        // Remove relationships that are satisfied by this pass of mods we still need
                        depends = depends.Except(stillNeeded.Values.SelectMany(deps => deps))
                                         // Add relationships from this pass of mods...
                                         .Concat(stillNeeded.Keys.SelectMany(im => im.Module.depends
                                                                                   ?? Enumerable.Empty<RelationshipDescriptor>())
                                                            // ... except for ones that are already satisfied
                                                            .Where(dep => !dep.MatchesAny(keeping, null, null)))
                                         .Distinct()
                                         .ToArray();
                        // If no relationships still need to be satisfied, we are done
                        if (depends.Length < 1)
                        {
                            return removable;
                        }
                    }
                    else
                    {
                        break;
                    }
                }
            }
            return removable;
        }

        /// <summary>
        /// Find auto-installed modules that have no depending modules
        /// or only auto-installed depending modules.
        /// </summary>
        /// <param name="querier">A registry</param>
        /// <param name="instance">The game instance</param>
        /// <returns>
        /// Sequence of removable auto-installed modules, if any
        /// </returns>
        public static IEnumerable<InstalledModule> FindRemovableAutoInstalled(
            this IRegistryQuerier querier,
            GameInstance          instance)
            => querier.FindRemovableAutoInstalled(querier.InstalledModules,
                                                  Array.Empty<CkanModule>(),
                                                  instance.Game,
                                                  instance.StabilityToleranceConfig,
                                                  instance.VersionCriteria());

        public static IEnumerable<InstalledModule> FindRemovableAutoInstalled(
            this IRegistryQuerier           querier,
            IReadOnlyCollection<CkanModule> installing,
            HashSet<string>                 removingIdentifiers,
            GameInstance                    instance)
            => querier.FindRemovableAutoInstalled(
                   querier.InstalledModules
                          .Where(im => !removingIdentifiers.Contains(im.identifier))
                          .ToArray(),
                   installing,
                   instance.Game,
                   instance.StabilityToleranceConfig,
                   instance.VersionCriteria());

        private static readonly ILog log = LogManager.GetLogger(typeof(IRegistryQuerierHelpers));
    }
}
