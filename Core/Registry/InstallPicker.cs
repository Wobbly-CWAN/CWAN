// CWAN fork (cwan.11): which version of a new mod to install

using System;
using System.Collections.Generic;
using System.Linq;

using CKAN.IO;
using CKAN.Versioning;

namespace CKAN
{
    /// <summary>
    /// What <see cref="InstallPicker.Pick"/> found out about a mod that isn't installed
    /// </summary>
    public sealed class InstallPick
    {
        public InstallPick(CkanModule?                                   module,
                           (CkanModule module, CkanModule[] neededBy)[]? updates      = null,
                           CkanModule?                                   ifHeldUpdated = null,
                           CkanModule[]?                                 heldNeeded    = null,
                           CkanModule?                                   newer         = null,
                           string?                                       whyNotNewer   = null)
        {
            Module        = module;
            Updates       = updates    ?? Array.Empty<(CkanModule, CkanModule[])>();
            IfHeldUpdated = ifHeldUpdated;
            HeldNeeded    = heldNeeded ?? Array.Empty<CkanModule>();
            Newer         = newer;
            WhyNotNewer   = whyNotNewer;
        }

        /// <summary>What to install, held mods left alone</summary>
        public CkanModule?                                  Module        { get; }
        /// <summary>The updates of installed mods that come along with Module</summary>
        public (CkanModule module, CkanModule[] neededBy)[] Updates       { get; }
        /// <summary>Newer than Module, but it needs an update of a held mod</summary>
        public CkanModule?                                  IfHeldUpdated { get; }
        /// <summary>The updates of held mods that IfHeldUpdated needs</summary>
        public CkanModule[]                                 HeldNeeded    { get; }
        /// <summary>The newer version the player doesn't get</summary>
        public CkanModule?                                  Newer         { get; }
        /// <summary>A full sentence, null if Module is the newest</summary>
        public string?                                      WhyNotNewer   { get; }
    }

    /// <summary>
    /// Picks the newest version of a new mod that can be installed, together with the updates
    /// of installed mods that it needs. Made for many picks: the registry is asked once.
    /// </summary>
    public sealed class InstallPicker
    {
        public InstallPicker(IRegistryQuerier     registry,
                             GameInstance         instance,
                             IEnumerable<string>  held,
                             IEnumerable<string>? ignoreMissing = null,
                             IEnumerable<string>? removing      = null)
        {
            this.registry      = registry;
            this.instance      = instance;
            this.held          = held.ToHashSet();
            // Missing files don't matter for the choice, and looking for them is slow
            this.ignoreMissing = registry.Installed(false).Keys.ToHashSet();
            this.removing      = removing?.ToHashSet() ?? new HashSet<string>();

            now   = new Lazy<CkanModule[]>(() =>
                        Staying(this.registry.InstalledModules.Select(im => im.Module)
                                                              .Where(m => !m.IsDLC)));
            after = new Lazy<CkanModule[]>(() =>
                        Staying(this.registry.InstalledWithUpdates(this.instance,
                                                                   this.held.ToHashSet(),
                                                                   this.ignoreMissing)));
            afterAll = new Lazy<CkanModule[]?>(() =>
                           this.registry.Installed(false).Keys.Any(this.held.Contains)
                               ? Staying(this.registry.InstalledWithUpdates(this.instance,
                                                                            new HashSet<string>(),
                                                                            this.ignoreMissing))
                               : null);
        }

        /// <param name="identifier">A mod that isn't installed</param>
        /// <param name="with">The other new mods in the same round</param>
        public InstallPick Pick(string identifier, IReadOnlyCollection<CkanModule>? with = null)
        {
            var (all, fitting) = Versions(identifier);

            var (module, updates) = Newest(fitting, with);
            if (module == null && with is { Count: > 0 })
            {
                // Nothing goes with the others. The change list shows the clash.
                (module, updates) = Newest(fitting, null);
            }

            CkanModule?  ifHeld     = null;
            CkanModule[] heldNeeded = Array.Empty<CkanModule>();
            if (afterAll.Value is CkanModule[] everything)
            {
                var none = new HashSet<string>();
                foreach (var candidate in NewerThan(fitting, module)
                                              .Where(m => m.DependsAndConflictsOK(everything)))
                {
                    if (Fits(candidate, none, out var needed)
                        && needed.Select(tuple => tuple.module)
                                 .Where(m => held.Contains(m.identifier)
                                             && !removing.Contains(m.identifier))
                                 .ToArray()
                           is { Length: > 0 } heldOnes)
                    {
                        ifHeld     = candidate;
                        heldNeeded = heldOnes;
                        break;
                    }
                }
            }

            CkanModule? newer = null;
            string?     why   = null;
            if (module != null)
            {
                newer = NewerThan(fitting, module).FirstOrDefault()
                        ?? NewerThan(all, module).FirstOrDefault();
                if (newer != null)
                {
                    why = string.Format(Properties.Resources.PickerNotNewer,
                                        module.name, module.version, newer.version)
                          + Why(newer, fitting.Contains(newer), ifHeld, heldNeeded);
                }
            }
            return new InstallPick(module, updates, ifHeld, heldNeeded, newer, why);
        }

        /// <summary>
        /// Can this version be installed, with the updates that it needs?
        /// </summary>
        public bool CanInstall(CkanModule module)
            => WithinTolerance(module)
               && module.IsCompatible(instance.VersionCriteria())
               && (ModuleInstaller.CanInstall(new CkanModule[] { module },
                                              Array.Empty<CkanModule>(),
                                              Options, registry, instance.Game,
                                              instance.VersionCriteria())
                   || Fits(module, held, out _));

        /// <summary>
        /// All versions within the stability tolerance, and the ones of those for this game, newest first
        /// </summary>
        private (CkanModule[] all, CkanModule[] fitting) Versions(string identifier)
        {
            try
            {
                var all  = registry.AvailableByIdentifier(identifier)
                                   .Where(WithinTolerance)
                                   .ToArray();
                var crit = instance.VersionCriteria();
                return (all, all.Where(m => m.IsCompatible(crit)).ToArray());
            }
            catch (ModuleNotFoundKraken)
            {
                return (Array.Empty<CkanModule>(), Array.Empty<CkanModule>());
            }
        }

        private (CkanModule?, (CkanModule module, CkanModule[] neededBy)[]) Newest(
            CkanModule[]                     candidates,
            IReadOnlyCollection<CkanModule>? with)
        {
            var none = Array.Empty<(CkanModule, CkanModule[])>();
            bool GoesWith(CkanModule m) => with == null || m.DependsAndConflictsOK(with);

            var fitNow = candidates.Where(m => m.DependsAndConflictsOK(now.Value) && GoesWith(m))
                                   .ToArray();
            // Its new dependencies have to exist and fit too
            var direct = fitNow.FirstOrDefault(InstallableNow);
            var updated = NewerThan(candidates, direct)
                              .Where(m => m.DependsAndConflictsOK(after.Value) && GoesWith(m))
                              .ToArray();
            foreach (var candidate in updated)
            {
                if (Fits(candidate, held, out var needed))
                {
                    return (candidate, needed);
                }
            }
            if (direct != null)
            {
                return (direct, none);
            }
            // As before: the installation says why it can't
            if (fitNow.FirstOrDefault() is CkanModule broken)
            {
                return (broken, none);
            }
            if (updated.FirstOrDefault() is CkanModule first)
            {
                Fits(first, held, out var needed);
                return (first, needed);
            }
            return (null, none);
        }

        /// <summary>
        /// Can this version be installed without any update?
        /// </summary>
        private bool InstallableNow(CkanModule module)
            => (module.depends?.All(rel => rel.MatchesAny(now.Value, registry.InstalledDlls, registry.InstalledDlc))
                              ?? true)
               || ModuleInstaller.CanInstall(new CkanModule[] { module },
                                             removing.Select(ident => registry.InstalledModule(ident)?.Module)
                                                     .OfType<CkanModule>()
                                                     .ToArray(),
                                             Options, registry, instance.Game, instance.VersionCriteria());

        /// <param name="module">The version to try</param>
        /// <param name="heldIdents">Mods that must stay as they are</param>
        /// <param name="needed">The updates of installed mods that it needs</param>
        private bool Fits(CkanModule      module,
                          HashSet<string> heldIdents,
                          out (CkanModule module, CkanModule[] neededBy)[] needed)
        {
            needed = registry.UpgradeableModulesWithNeeded(instance, Array.Empty<string>(),
                                                           heldIdents.ToHashSet(), ignoreMissing,
                                                           new CkanModule[] { module });
            var replaced = needed.Select(tuple => tuple.module.identifier)
                                 .Concat(removing)
                                 .Distinct()
                                 .Select(ident => registry.InstalledModule(ident)?.Module)
                                 .OfType<CkanModule>()
                                 .ToArray();
            return ModuleInstaller.CanInstall(needed.Select(tuple => tuple.module)
                                                    .Prepend(module)
                                                    .ToArray(),
                                              replaced, Options, registry, instance.Game,
                                              instance.VersionCriteria());
        }

        private string Why(CkanModule   newer,
                           bool         forThisGame,
                           CkanModule?  ifHeld,
                           CkanModule[] heldNeeded)
            => newer.Equals(ifHeld)
                   ? string.Format(Properties.Resources.PickerHeld,
                                   string.Join(", ", heldNeeded.Select(m => $"{m.name} {m.version}")),
                                   string.Join(", ", heldNeeded.Select(m => $"{registry.InstalledModule(m.identifier)?.Module.version}")))
             : !forThisGame
                   ? string.Format(Properties.Resources.PickerOtherGame, newer.version)
             : registry.WhyNotThisVersion(instance, newer, $"{newer.name} {newer.version}", after.Value)
               ?? Properties.Resources.PickerDoesntGoTogether;

        private static IEnumerable<CkanModule> NewerThan(CkanModule[] versions, CkanModule? than)
            => than == null ? versions
                            : versions.TakeWhile(m => m.version > than.version);

        private bool WithinTolerance(CkanModule module)
            => module.release_status
               <= (instance.StabilityToleranceConfig.ModStabilityTolerance(module.identifier)
                   ?? instance.StabilityToleranceConfig.OverallStabilityTolerance);

        private CkanModule[] Staying(IEnumerable<CkanModule> modules)
            => modules.Where(m => !removing.Contains(m.identifier)).ToArray();

        private RelationshipResolverOptions Options
            => RelationshipResolverOptions.DependsOnlyOpts(instance.StabilityToleranceConfig);

        private readonly IRegistryQuerier     registry;
        private readonly GameInstance         instance;
        private readonly HashSet<string>      held;
        private readonly HashSet<string>?     ignoreMissing;
        private readonly HashSet<string>      removing;
        private readonly Lazy<CkanModule[]>   now;
        private readonly Lazy<CkanModule[]>   after;
        private readonly Lazy<CkanModule[]?>  afterAll;
    }
}
