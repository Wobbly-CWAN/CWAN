using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using log4net;

using CKAN.Games;
using CKAN.IO;
using CKAN.Versioning;

namespace CKAN.Instances
{
    /// <summary>What a warning at Play offers instead of playing</summary>
    public enum SaferStep { GoBack, Install, Reinstall, Update, RollBack }

    /// <summary>Why starting a copy could change the Steam worlds</summary>
    public sealed class PlayWarning
    {
        public bool          FilesMissing { get; set; }
        public bool          NotInstalled { get; set; }
        public ToolkitFit    Fit          { get; set; }
        public SaferStep     Step         { get; set; }
        public GameVersion?  Version      { get; set; }
        public RollbackInfo? WayBack      { get; set; }
        /// <summary>The release that fits the copy's version, for Install and Update</summary>
        public CkanModule?   Toolkit      { get; set; }
    }

    /// <summary>
    /// CWAN fork (D130): what every Play button checks on a copy. The player is warned and
    /// decides; only a half done upgrade or rollback doesn't start.
    /// </summary>
    public static class PlayGuard
    {
        /// <summary>
        /// A modded copy's metadata; null for a game modded in place, which has its own
        /// checks (InPlaceHealth) and whose worlds aren't Steam's
        /// </summary>
        private static CopyMetadata? CopyOf(GameInstance inst)
            => CopyMetadata.LoadActive(inst.GameDir) is { InPlace: false } meta ? meta : null;

        /// <summary>
        /// Why a copy can't start at all, or null
        /// </summary>
        public static string? Refusal(GameInstance inst)
        {
            if (inst.Game is not ICopyBasedGame || CopyOf(inst) == null
                || !File.Exists(UpgradeJournal.PathIn(inst.GameDir)))
            {
                return null;
            }
            return Utilities.DefaultIfThrows(() => UpgradeJournal.Load(inst.GameDir)) switch
            {
                null => string.Format(Properties.Resources.CopyUnreadableUpgrade, inst.Name),
                // Every new file is in place then, and no worlds are touched later
                { Operation: UpgradeOperation.Upgrade, Phase: UpgradePhase.Finishing } => null,
                _    => string.Format(Properties.Resources.CopyUnfinishedUpgrade, inst.Name),
            };
        }

        /// <summary>
        /// What to warn about before starting a copy, or null
        /// </summary>
        public static PlayWarning? Check(GameInstance inst, IRegistryQuerier? registry)
        {
            if (inst.Game is not ICopyBasedGame game || CopyOf(inst) == null)
            {
                return null;
            }
            var missing = game.PlayProblem(inst.GameDir);
            if (missing != null)
            {
                log.Info(missing);
            }
            var installed = registry != null && CopyToolkit.Installed(inst, registry);
            // A toolkit put in by hand has its files and no registry entry
            var fit = missing == null && !installed
                          ? ToolkitFit.Fits
                          : CopyToolkit.Fit(inst, registry, inst.Version());
            if (missing == null && fit == ToolkitFit.Fits)
            {
                return null;
            }
            var warning = new PlayWarning()
            {
                NotInstalled = missing != null && registry != null && !installed,
                Fit          = fit,
                Version      = inst.Version(),
                Toolkit      = registry == null
                                   ? null
                                   : CopyToolkit.Module(inst, registry,
                                                        new GameVersionCriteria(inst.Version())),
                WayBack      = WayBackFor(inst),
            };
            warning.FilesMissing = missing != null && !warning.NotInstalled;
            warning.Step = fit == ToolkitFit.NotReady && warning.WayBack != null ? SaferStep.RollBack
                         : warning.FilesMissing && installed                     ? SaferStep.Reinstall
                         : warning.NotInstalled && warning.Toolkit != null       ? SaferStep.Install
                         : missing == null && fit == ToolkitFit.UpdateFirst      ? SaferStep.Update
                         :                                                         SaferStep.GoBack;
            return warning;
        }

        /// <summary>
        /// What to warn about before changing a copy to a game version, or null.
        /// Going back to an older one never warns, and nor does a toolkit that only needs an update.
        /// </summary>
        public static string? UpgradeProblem(GameInstance      inst,
                                             IRegistryQuerier? registry,
                                             GameVersion?      target)
        {
            if (target == null || CopyOf(inst) is not CopyMetadata meta)
            {
                return null;
            }
            var current = meta.Version;
            if (GameVersion.TryParse(current, out GameVersion? mine) && target.CompareTo(mine) <= 0)
            {
                return null;
            }
            return CopyToolkit.Fit(inst, registry, target) == ToolkitFit.NotReady
                       ? string.Format(Properties.Resources.CopyUpgradeNoToolkit, inst.Name, target, current)
                       : null;
        }

        /// <summary>
        /// What to say before finishing an interrupted upgrade or rollback, or null
        /// </summary>
        public static string? FinishProblem(GameInstance      inst,
                                            IRegistryQuerier? registry,
                                            UpgradeJournal    journal)
            => journal.Phase != UpgradePhase.Finishing
               && GameVersion.TryParse(journal.ToVersion, out GameVersion? target)
               && UpgradeProblem(inst, registry, target) != null
                   ? string.Format(Properties.Resources.CopyFinishNoToolkit,
                                   inst.Name, target, CopyOf(inst)?.Version)
                   : null;

        /// <summary>
        /// The kept version a copy could roll back to, if it's older than the current one
        /// </summary>
        public static RollbackInfo? WayBackFor(GameInstance inst)
            => InstanceUpgrader.LatestRollback(inst.GameDir) is RollbackInfo info
               && GameVersion.TryParse(info.Version, out GameVersion? kept)
               && inst.Version() is GameVersion current
               && current.CompareTo(kept) > 0
                   ? info
                   : null;

        /// <summary>
        /// The installed modules to reinstall or update for those steps, as (installed, target)
        /// </summary>
        public static IReadOnlyList<(CkanModule from, CkanModule to)> Repairs(PlayWarning      warning,
                                                                            GameInstance     inst,
                                                                            IRegistryQuerier registry)
        {
            var repairs = new List<(CkanModule from, CkanModule to)>();
            if (inst.Game is not ICopyBasedGame game
                || registry.GetInstalledVersion(game.RequiredMod(inst.GameDir).Identifier) is not CkanModule toolkit)
            {
                return repairs;
            }
            CkanModule Latest(CkanModule mod)
                => registry.GetModuleByVersion(mod.identifier, mod.version) ?? mod;
            if (warning.Step == SaferStep.Reinstall)
            {
                repairs.AddRange((toolkit.depends ?? new List<RelationshipDescriptor>())
                                     .OfType<ModuleRelationshipDescriptor>()
                                     .Select(rel => registry.GetInstalledVersion(rel.name))
                                     .OfType<CkanModule>()
                                     .Select(mod => (mod, Latest(mod))));
            }
            repairs.Add((toolkit, warning is { Fit: ToolkitFit.UpdateFirst, Toolkit: CkanModule newer }
                                      ? newer
                                      : Latest(toolkit)));
            return repairs;
        }

        /// <summary>
        /// Back up the Steam worlds as they are now, before a risky start
        /// </summary>
        public static WorldsBackup Backup(GameInstance inst)
        {
            try
            {
                return inst.Game is ICopyBasedGame game
                           ? SteamWorldsBackup.BeforeRiskyPlay(
                                 inst.GameDir, CopySaves.UserDataDir(game, new SteamLibrary()))
                           : new WorldsBackup(WorldsBackupState.Failed);
            }
            catch (Exception exc)
            {
                log.Warn("Could not back up the Steam worlds", exc);
                return new WorldsBackup(WorldsBackupState.Failed);
            }
        }

        /// <summary>The warning's text; the window can take the safer step itself</summary>
        public static string Text(PlayWarning  warning,
                                  GameInstance inst,
                                  WorldsBackup backup,
                                  bool         window)
        {
            var version    = warning.Version?.ToString() ?? "";
            var paragraphs = new List<string>
            {
                string.Join(" ", new string?[]
                {
                    warning.NotInstalled ? string.Format(Properties.Resources.PlayGuardNotInstalled, inst.Name)
                    : warning.FilesMissing ? string.Format(Properties.Resources.PlayGuardFilesMissing, inst.Name)
                    : null,
                    warning.Fit == ToolkitFit.UpdateFirst ? string.Format(Properties.Resources.PlayGuardNeedsUpdate, version)
                    : warning.Fit == ToolkitFit.NotReady ? string.Format(Properties.Resources.PlayGuardNotSupported, version)
                    : null,
                }.OfType<string>()),
                backup.State == WorldsBackupState.NothingThere ? Properties.Resources.PlayGuardRiskNoWorlds
                                                               : Properties.Resources.PlayGuardRisk,
            };
            if (backup.State is not (WorldsBackupState.Made or WorldsBackupState.NothingThere))
            {
                paragraphs.Add(Properties.Resources.PlayGuardNoBackup);
            }
            var advice = warning.Step switch
            {
                SaferStep.Install   => Properties.Resources.PlayGuardInstall,
                SaferStep.Reinstall => Properties.Resources.PlayGuardReinstall,
                SaferStep.Update    => Properties.Resources.PlayGuardUpdate,
                SaferStep.RollBack  => string.Format(Properties.Resources.PlayGuardRollBack,
                                                     inst.Name, warning.WayBack?.Version),
                _                   => warning.Fit == ToolkitFit.NotReady
                                           ? Properties.Resources.PlayGuardWait
                                           : Properties.Resources.PlayGuardRefresh,
            };
            var last = !window ? Properties.Resources.PlayGuardOpenCwan
                     : warning.Step is SaferStep.Reinstall or SaferStep.Update
                           ? Properties.Resources.PlayGuardApply
                     : warning.Step == SaferStep.RollBack ? Properties.Resources.PlayGuardPick
                     : null;
            paragraphs.Add(last == null ? advice : $"{advice} {last}");
            // The path goes last, so the advice is read first
            if (backup is { State: WorldsBackupState.Made, Path: string path })
            {
                paragraphs.Add(string.Format(Properties.Resources.PlayGuardBackup, Platform.FormatPath(path)));
            }
            return string.Join(Environment.NewLine + Environment.NewLine, paragraphs);
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(PlayGuard));
    }
}
