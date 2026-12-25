using System;
using System.Collections.Generic;
using System.Linq;

using log4net;

using CKAN.Configuration;
using CKAN.Games;
using CKAN.IO;
using CKAN.Versioning;

namespace CKAN.Instances
{
    public enum ToolkitFit { Fits, UpdateFirst, NotReady }

    /// <summary>
    /// CWAN fork: every modded copy has the mod that keeps its saves apart (ModdingToolkit,
    /// which brings BepInEx). The client installs it right after making a copy (D30).
    /// </summary>
    public static class CopyToolkit
    {
        /// <summary>
        /// True if the instance needs the toolkit, i.e. it's a modded copy or a game
        /// modded in place
        /// </summary>
        public static bool Applies(GameInstance inst)
            => inst.Game is ICopyBasedGame
               && (CopyMetadata.LoadActive(inst.GameDir) != null
                   || CopyMetadata.DamagedInXboxFolder(inst.GameDir));

        /// <summary>
        /// True if a modded copy has a version of the toolkit that keeps its saves apart.
        /// Always true for anything that isn't a modded copy.
        /// </summary>
        public static bool Installed(GameInstance inst, IRegistryQuerier registry)
        {
            if (inst.Game is not ICopyBasedGame game)
            {
                return true;
            }
            if (CopyMetadata.LoadActive(inst.GameDir) == null)
            {
                // A damaged instance.json in the Xbox game never counts as protected
                return !CopyMetadata.DamagedInXboxFolder(inst.GameDir);
            }
            var (identifier, minVersion) = game.RequiredMod(inst.GameDir);
            return registry.InstalledVersion(identifier, false) is ModuleVersion v
                   && v is not UnmanagedModuleVersion
                   && v.CompareTo(minVersion) >= 0;
        }

        /// <summary>
        /// The toolkit release to install into a copy: the newest one compatible with
        /// the copy's game version, if it's new enough to keep saves apart
        /// </summary>
        public static CkanModule? Module(GameInstance inst, IRegistryQuerier registry)
            => Module(inst, registry, inst.VersionCriteria());

        /// <summary>
        /// The newest toolkit release for a game version, if it's new enough to keep saves apart
        /// </summary>
        public static CkanModule? Module(GameInstance        inst,
                                         IRegistryQuerier    registry,
                                         GameVersionCriteria criteria)
            => inst.Game is ICopyBasedGame game
                   ? Module(game, inst.GameDir, registry, inst.StabilityToleranceConfig, criteria)
                   : null;

        /// <summary>The same for a folder that isn't an instance yet</summary>
        public static CkanModule? Module(ICopyBasedGame           game,
                                         string                   gameDir,
                                         IRegistryQuerier         registry,
                                         StabilityToleranceConfig stabilityTolerance,
                                         GameVersionCriteria      versionCriteria)
        {
            var (identifier, minVersion) = game.RequiredMod(gameDir);
            try
            {
                return registry.LatestAvailable(identifier, stabilityTolerance, versionCriteria)
                               is CkanModule mod
                       && mod.version.CompareTo(minVersion) >= 0
                           ? mod
                           : null;
            }
            catch (ModuleNotFoundKraken)
            {
                return null;
            }
        }

        /// <summary>
        /// Whether a copy's toolkit, or the one it would get, supports a game version.
        /// Fits whenever that can't be told, and for anything that isn't a modded copy.
        /// </summary>
        public static ToolkitFit Fit(GameInstance inst, IRegistryQuerier? registry, GameVersion? target)
        {
            if (inst.Game is not ICopyBasedGame game || CopyMetadata.LoadActive(inst.GameDir) == null
                || registry == null || target == null)
            {
                return ToolkitFit.Fits;
            }
            try
            {
                var id       = game.RequiredMod(inst.GameDir).Identifier;
                var criteria = new GameVersionCriteria(target);
                var release  = Module(inst, registry, criteria);
                if (!Installed(inst, registry))
                {
                    // An empty catalog says nothing about the version
                    return release != null || !InCatalog(registry, id) ? ToolkitFit.Fits
                                                                       : ToolkitFit.NotReady;
                }
                if (registry.GetInstalledVersion(id) is not CkanModule mine
                    // The catalog's entry wins, so a wider or narrower game_version_max counts at once
                    || (registry.GetModuleByVersion(id, mine.version) ?? mine).IsCompatible(criteria))
                {
                    return ToolkitFit.Fits;
                }
                return release != null && release.version.IsGreaterThan(mine.version)
                           ? ToolkitFit.UpdateFirst : ToolkitFit.NotReady;
            }
            catch (Exception exc)
            {
                log.Warn($"Can't tell whether the toolkit fits {inst.Name}", exc);
                return ToolkitFit.Fits;
            }
        }

        private static bool InCatalog(IRegistryQuerier registry, string identifier)
            => Utilities.DefaultIfThrows(() => registry.AvailableByIdentifier(identifier).ToArray())
                   is { Length: > 0 };

        /// <summary>
        /// Install the toolkit (and what it depends on, not what it recommends) into a copy,
        /// with no questions, then mark the copy as done
        /// </summary>
        /// <returns>false if the catalog has no suitable toolkit release, e.g. before the first refresh</returns>
        public static bool Install(GameInstance          inst,
                                   RegistryManager       regMgr,
                                   NetModuleCache        cache,
                                   IConfiguration        config,
                                   IUser                 user,
                                   InstalledFilesDeduplicator? deduper,
                                   string?               userAgent)
        {
            if (Installed(inst, regMgr.registry))
            {
                MarkDone(inst);
                return true;
            }
            if (Module(inst, regMgr.registry) is not CkanModule mod)
            {
                log.WarnFormat("No {0} release in the catalog for {1}",
                               ((ICopyBasedGame)inst.Game).RequiredMod(inst.GameDir).Identifier, inst.Name);
                return false;
            }
            var installer = new ModuleInstaller(inst, cache, config, user);
            HashSet<string>? possibleConfigOnlyDirs = null;
            installer.InstallList(new List<CkanModule> { mod },
                                  RelationshipResolverOptions.DependsOnlyOpts(inst.StabilityToleranceConfig),
                                  regMgr, ref possibleConfigOnlyDirs, deduper, userAgent,
                                  null, null, false);
            MarkDone(inst);
            return true;
        }

        public static void MarkDone(GameInstance inst)
        {
            if (CopyMetadata.LoadActive(inst.GameDir) is CopyMetadata { PendingToolkitInstall: true } meta)
            {
                meta.PendingToolkitInstall = false;
                meta.Save(inst.GameDir);
                LoaderSwitch.OnStep("instance.json written");
            }
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(CopyToolkit));
    }
}
