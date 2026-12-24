using System.Collections.Generic;
using System.IO;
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
        /// True if the instance needs the toolkit, i.e. it's a modded copy of a copy-based game
        /// </summary>
        public static bool Applies(GameInstance inst)
            => inst.Game is ICopyBasedGame
               && CopyMetadata.Load(inst.GameDir) != null;

        /// <summary>
        /// True if a modded copy has a version of the toolkit that keeps its saves apart.
        /// Always true for anything that isn't a modded copy.
        /// </summary>
        public static bool Installed(GameInstance inst, IRegistryQuerier registry)
            => inst.Game is not ICopyBasedGame game
               || CopyMetadata.Load(inst.GameDir) == null
               || (registry.InstalledVersion(game.RequiredModIdentifier, false) is ModuleVersion v
                   && v is not UnmanagedModuleVersion
                   && v.CompareTo(game.RequiredModMinVersion) >= 0);

        /// <summary>
        /// Why a copy can't start, judged by its files, or null. Null for anything that isn't a copy.
        /// </summary>
        public static string? FileProblem(GameInstance inst)
            => inst.Game is not ICopyBasedGame game || CopyMetadata.Load(inst.GameDir) == null
                   ? null
                   // Halfway through, the folder has files of two game versions. Only CWAN's
                   // window asks what to do about it.
                   : File.Exists(UpgradeJournal.PathIn(inst.GameDir))
                       ? string.Format(Properties.Resources.CopyUnfinishedUpgrade, inst.Name)
                       : game.PlayProblem(inst.GameDir);

        /// <summary>
        /// The toolkit release to install into a copy: the newest one compatible with
        /// the copy's game version, if it's new enough to keep saves apart
        /// </summary>
        public static CkanModule? Module(GameInstance inst, IRegistryQuerier registry)
        {
            if (inst.Game is not ICopyBasedGame game)
            {
                return null;
            }
            try
            {
                return registry.LatestAvailable(game.RequiredModIdentifier,
                                                inst.StabilityToleranceConfig,
                                                inst.VersionCriteria())
                               is CkanModule mod
                       && mod.version.CompareTo(game.RequiredModMinVersion) >= 0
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
                               ((ICopyBasedGame)inst.Game).RequiredModIdentifier, inst.Name);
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
            if (CopyMetadata.Load(inst.GameDir) is CopyMetadata { PendingToolkitInstall: true } meta)
            {
                meta.PendingToolkitInstall = false;
                meta.Save(inst.GameDir);
            }
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(CopyToolkit));
    }
}
