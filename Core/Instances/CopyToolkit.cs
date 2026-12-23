using System.Collections.Generic;
using System.Linq;

using log4net;

using CKAN.Configuration;
using CKAN.Games;
using CKAN.IO;
using CKAN.Versioning;

namespace CKAN.Instances
{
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
            => inst.Game is ICopyBasedGame game
                   ? Module(game, inst.GameDir, registry,
                            inst.StabilityToleranceConfig, inst.VersionCriteria())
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
