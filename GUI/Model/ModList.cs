using System;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using Autofac;
using log4net;

using CKAN.Configuration;
using CKAN.Versioning;
using CKAN.Games;
using CKAN.IO;
using CKAN.Extensions;

namespace CKAN.GUI
{
    /// <summary>
    /// The holder of the list of mods to be shown.
    /// Should be a pure data model and avoid UI stuff, but it's not there yet.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public class ModList
    {
        /// <summary>
        /// Constructs the mod list suitable for display to the user.
        /// </summary>
        /// <param name="modules">A list of modules that may require updating</param>
        /// <param name="instance">Game instance for getting labels</param>
        /// <param name="allLabels">All label definitions</param>
        /// <param name="allTags">All tag definitions</param>
        /// <param name="guiConfig">GUI configuration</param>
        /// <param name="graphics">Graphics object for calculating word wrap</param>
        /// <param name="mc">Changes the user has made</param>
        /// <returns>The mod list</returns>
        public ModList(IReadOnlyCollection<GUIMod> modules,
                       GameInstance                instance,
                       ModuleLabelList             allLabels,
                       ModuleTagList               allTags,
                       GUIConfiguration            guiConfig,
                       Graphics                    graphics,
                       List<ModChange>?            mc = null)
        {
            this.allLabels        = allLabels;
            this.allTags          = allTags;
            this.guiConfig        = guiConfig;
            this.graphics         = graphics;
            activeSearches        = guiConfig.DefaultSearches
                                             ?.Select(s => ModSearch.Parse(allLabels, instance, s))
                                              .OfType<ModSearch>()
                                              .ToArray()
                                             ?? Array.Empty<ModSearch>();
            mergedSearches        = activeSearches;
            Modules               = modules;
            HasAnyInstalled       = Modules.Any(m => m.IsInstalled);
            full_list_of_mod_rows = Modules.AsParallel()
                                           .ToDictionary(gm => gm.Identifier,
                                                         gm => MakeRow(gm, mc, instance));
        }

        // identifier => row
        public readonly IReadOnlyCollection<GUIMod>         Modules;
        public readonly bool                                HasAnyInstalled;
        public readonly Dictionary<string, DataGridViewRow> full_list_of_mod_rows;
        public event    Action?                             ModFiltersUpdated;

        #region Building the mod list

        /// <summary>
        /// Get all the GUI mods for the given instance.
        /// </summary>
        /// <param name="registry">Registry of the instance</param>
        /// <param name="repoData">Repo data of the instance</param>
        /// <param name="inst">Game instance</param>
        /// <param name="allLabels">All label definitions</param>
        /// <param name="cache">Cache for checking if mods are cached</param>
        /// <param name="config">GUI config to use</param>
        /// <returns>Sequence of GUIMods</returns>
        public static IEnumerable<GUIMod> GetGUIMods(IRegistryQuerier      registry,
                                                     RepositoryDataManager repoData,
                                                     GameInstance          inst,
                                                     ModuleLabelList       allLabels,
                                                     NetModuleCache        cache,
                                                     GUIConfiguration?     config)
            => GetGUIMods(registry, repoData, inst,
                          registry.InstalledModules.Select(im => im.identifier)
                                                   .ToHashSet(),
                          allLabels,
                          cache,
                          config?.HideEpochs ?? false, config?.HideV ?? false);

        private static IEnumerable<GUIMod> GetGUIMods(IRegistryQuerier      registry,
                                                      RepositoryDataManager repoData,
                                                      GameInstance          inst,
                                                      HashSet<string>       installedIdents,
                                                      ModuleLabelList       allLabels,
                                                      NetModuleCache        cache,
                                                      bool                  hideEpochs,
                                                      bool                  hideV)
        {
            var upgradeability = registry.InstalledModulesByUpgradeability(inst,
                                                         allLabels.HeldIdentifiers(inst)
                                                                  .ToHashSet(),
                                                         allLabels.IgnoreMissingIdentifiers(inst)
                                                                  .ToHashSet());
            return WithUpdates(registry, inst, allLabels, upgradeability,
                       upgradeability.Select(tuple => registry.IsAutodetected(tuple.module.identifier)
                                            ? new GUIMod(tuple.module, repoData, registry,
                                                         inst.StabilityToleranceConfig,
                                                         inst, cache, null,
                                                         hideEpochs, hideV)
                                              {
                                                  HasUpdate = tuple.upgradeable,
                                              }
                                            : registry.InstalledModule(tuple.module.identifier)
                                              is InstalledModule found
                                                  ? new GUIMod(found, repoData, registry,
                                                               inst.StabilityToleranceConfig,
                                                               inst, cache, null,
                                                               hideEpochs, hideV)
                                                    {
                                                        HasUpdate = tuple.upgradeable,
                                                    }
                                                  : null)
                       .OfType<GUIMod>()
                       .ToArray())
                       .Concat(WithInstalls(registry, inst, allLabels,
                               registry.CompatibleModules(inst.StabilityToleranceConfig, inst.VersionCriteria())
                                       .Where(m => !installedIdents.Contains(m.identifier))
                                       .AsParallel()
                                       .Where(m => !m.IsDLC)
                                       .Select(m => new GUIMod(m, repoData, registry,
                                                               inst.StabilityToleranceConfig,
                                                               inst, cache, null,
                                                               hideEpochs, hideV))
                                       .ToArray()))
                       .Concat(registry.IncompatibleModules(inst.StabilityToleranceConfig, inst.VersionCriteria())
                                       .Where(m => !installedIdents.Contains(m.identifier))
                                       .AsParallel()
                                       .Where(m => !m.IsDLC)
                                       .Select(m => new GUIMod(m, repoData, registry,
                                                               inst.StabilityToleranceConfig,
                                                               inst, cache, true,
                                                               hideEpochs, hideV)));
        }

        /// <summary>
        /// CWAN fork: set what the installed mods can be updated to
        /// </summary>
        private static IReadOnlyCollection<GUIMod> WithUpdates(IRegistryQuerier            registry,
                                                               GameInstance                inst,
                                                               ModuleLabelList             allLabels,
                                                               (bool upgradeable, CkanModule module)[] upgradeability,
                                                               IReadOnlyCollection<GUIMod> mods)
        {
            var updates = FindUpdates(registry, inst, allLabels, upgradeability);
            foreach (var mod in mods)
            {
                SetUpdate(mod, updates);
            }
            return mods;
        }

        /// <summary>
        /// CWAN fork: pick the versions of the mods that aren't installed, which may need
        /// newer versions of installed ones
        /// </summary>
        private static IReadOnlyCollection<GUIMod> WithInstalls(IRegistryQuerier            registry,
                                                                GameInstance                inst,
                                                                ModuleLabelList             allLabels,
                                                                IReadOnlyCollection<GUIMod> mods)
        {
            var picker = new InstallPicker(registry, inst,
                                           allLabels.HeldIdentifiers(inst),
                                           allLabels.IgnoreMissingIdentifiers(inst));
            foreach (var mod in mods.Where(mod => mod.CanBePicked))
            {
                mod.SetInstall(picker.Pick(mod.Identifier));
            }
            return mods;
        }

        private static bool SetUpdate(GUIMod                                                       mod,
                                      Dictionary<string, (CkanModule?, CkanModule?, CkanModule[])> updates)
            => updates.TryGetValue(mod.Identifier, out var update)
                   ? mod.SetUpdate(update.Item1, update.Item2, update.Item3)
                   : mod.SetUpdate(null, null, Array.Empty<CkanModule>());

        /// <summary>
        /// CWAN fork: find the updates of the installed mods, and the ones that only a held mod is in the way of
        /// upgradeability is the registry's answer with the held mods left alone.
        /// </summary>
        private static Dictionary<string, (CkanModule?, CkanModule?, CkanModule[])> FindUpdates(
            IRegistryQuerier                        registry,
            GameInstance                            inst,
            ModuleLabelList                         allLabels,
            (bool upgradeable, CkanModule module)[] upgradeability)
        {
            var held          = allLabels.HeldIdentifiers(inst).ToHashSet();
            var ignoreMissing = allLabels.IgnoreMissingIdentifiers(inst).ToHashSet();
            var updates       = upgradeability.Where(tuple => tuple.upgradeable)
                                              .Select(tuple => tuple.module)
                                              .ToDictionary(m => m.identifier, m => m);
            var result        = updates.ToDictionary(
                                    kvp => kvp.Key,
                                    kvp => ((CkanModule?)kvp.Value, (CkanModule?)null, Array.Empty<CkanModule>()));
            if (registry.Installed(false).Keys.Any(held.Contains))
            {
                foreach (var module in registry.UpgradeableModules(inst, new HashSet<string>(), ignoreMissing)
                                               .Where(m => !held.Contains(m.identifier)))
                {
                    var target = updates.GetValueOrDefault(module.identifier);
                    var now    = target ?? registry.InstalledModule(module.identifier)?.Module;
                    if (now != null && now.version < module.version
                        && registry.UpgradeableModulesWithNeeded(inst, new string[] { module.identifier },
                                                                 new HashSet<string>(), ignoreMissing)
                                   .Where(tuple => held.Contains(tuple.module.identifier))
                                   .Select(tuple => tuple.module)
                                   .ToArray()
                           is { Length: > 0 } heldNeeded)
                    {
                        result[module.identifier] = (target, module, heldNeeded);
                    }
                }
            }
            return result;
        }

        private DataGridViewRow MakeRow(GUIMod           mod,
                                        List<ModChange>? changes,
                                        GameInstance     instance)
        {
            DataGridViewRow item = new DataGridViewRow() { Tag = mod };

            item.DefaultCellStyle.BackColor = GetRowBackground(mod, false, instance);
            item.DefaultCellStyle.ForeColor = item.DefaultCellStyle.BackColor.ForeColorForBackColor()
                                              ?? SystemColors.WindowText;
            item.DefaultCellStyle.SelectionBackColor = SelectionBlend(item.DefaultCellStyle.BackColor);
            item.DefaultCellStyle.SelectionForeColor = item.DefaultCellStyle.SelectionBackColor.ForeColorForBackColor()
                                                       ?? SystemColors.HighlightText;

            var myChange = changes?.FindLast(ch => ch.Mod.Equals(mod));

            var selecting = mod.IsAutodetected
                ? new DataGridViewTextBoxCell()
                {
                    Value = Properties.Resources.MainModListAutoDetected
                }
                : mod.IsInstallable()
                ? (DataGridViewCell) new DataGridViewCheckBoxCell()
                {
                    Value = myChange == null
                        ? mod.IsInstalled
                        : myChange.ChangeType == GUIModChangeType.Install
                          || (myChange.ChangeType != GUIModChangeType.Remove && mod.IsInstalled)
                }
                : new DataGridViewTextBoxCell()
                {
                    Value = "-"
                };

            var autoInstalled = mod.IsInstalled && !mod.IsAutodetected
                ? (DataGridViewCell) new DataGridViewCheckBoxCell()
                {
                    Value = mod.IsAutoInstalled,
                    ToolTipText = Properties.Resources.MainModListAutoInstalledToolTip,
                }
                : new DataGridViewTextBoxCell()
                {
                    Value = "-"
                };

            var updating = mod.IsInstallable() && (mod.HasUpdate || mod.HeldUpdate != null)
                ? (DataGridViewCell) new UpdateButtonCell()
                {
                    Value = myChange?.ChangeType == GUIModChangeType.Update
                }
                : new DataGridViewTextBoxCell()
                {
                    Value = "-"
                };

            var replacing = (mod.IsInstalled && mod.HasReplacement)
                ? (DataGridViewCell) new DataGridViewCheckBoxCell()
                {
                    Value = myChange?.ChangeType == GUIModChangeType.Replace
                }
                : new DataGridViewTextBoxCell()
                {
                    Value = "-"
                };

            var name           = new DataGridViewTextBoxCell { Value = ToGridText(
                                                 // CWAN fork: tells an other edition's entry from its twin
                                                 (mod.OtherEdition ? EditionTexts.WithName(mod.Name, mod.Edition)
                                                                   : mod.Name)
                                                 + mod.Delisted?.Suffix(mod.IsInstalled)) };
            var author         = new DataGridViewTextBoxCell { Value = ToGridText(string.Join(", ", mod.Authors))            };
            var installVersion = new DataGridViewTextBoxCell { Value = mod.InstalledVersion ?? ""                            };
            var latestVersion  = new DataGridViewTextBoxCell();
            var compat         = new DataGridViewTextBoxCell { Value = mod.GameCompatibility ?? ""                           };
            var downloadSize   = new DataGridViewTextBoxCell { Value = mod.DownloadSize ?? ""                                };
            var installSize    = new DataGridViewTextBoxCell { Value = mod.InstallSize                                       };
            var releaseDate    = new DataGridViewTextBoxCell { Value = (object?)mod.Module.release_date?.ToLocalTime() ?? "" };
            var installDate    = new DataGridViewTextBoxCell { Value = (object?)mod.InstallDate?.ToLocalTime() ?? ""         };
            var downloadCount  = new DataGridViewTextBoxCell { Value = $"{mod.DownloadCount:N0}"                             };
            var desc           = new DataGridViewTextBoxCell
                                 {
                                     Value       = ToGridText(mod.Abstract),
                                     ToolTipText = mod.Description is { Length: > 0 }
                                                       ? string.Join(Environment.NewLine,
                                                                     graphics.WordWrap(mod.Description, 600)
                                                                             .Prepend("")
                                                                             .Prepend(mod.Abstract))
                                                       : mod.Abstract,
                                 };

            item.Cells.AddRange(selecting, autoInstalled, updating, replacing,
                                // CWAN fork (D47): the icon, filled in by ManageMods from the media index
                                new DataGridViewImageCell(),
                                name,
                                // CWAN fork: the button that opens the details
                                new DetailsButtonCell() { Value = Properties.Resources.ManageModsDetailsButton },
                                author, installVersion, latestVersion, compat, downloadSize, installSize, releaseDate, installDate, downloadCount, desc);
            SetLatestVersionCell(item, mod);

            selecting.ReadOnly     = selecting     is DataGridViewTextBoxCell;
            autoInstalled.ReadOnly = autoInstalled is DataGridViewTextBoxCell;
            updating.ReadOnly      = updating      is DataGridViewTextBoxCell;

            return item;
        }

        /// <summary>
        /// CWAN fork: the latest version, with why it isn't the newest or what else it updates
        /// </summary>
        internal static void SetLatestVersionCell(DataGridViewRow row, GUIMod mod)
        {
            var cell = row.Cells[latestVersionCellIndex];
            cell.Value       = mod.LatestVersionText;
            cell.ToolTipText = mod.NotNewest ?? AlsoUpdates(mod) ?? "";
        }

        private static string? AlsoUpdates(GUIMod mod)
            => mod is { CanBePicked: true, ComesAlong: { Length: > 0 } updates }
                   ? string.Format(Properties.Resources.ModListAlsoUpdates,
                                   string.Join(", ", updates.Select(tuple =>
                                       string.Format(Properties.Resources.ModListFromTo,
                                                     tuple.module.name,
                                                     mod.InstalledVersionOf(tuple.module.identifier),
                                                     tuple.module.version))))
                   : null;

        // The cell's place in MakeRow
        private const int latestVersionCellIndex = 9;

        private static string ToGridText(string text)
            => Platform.IsMono ? text.Replace("&", "&&") : text;

        #endregion

        #region Search & filters

        /// <summary>CWAN fork: the player typed a search; a tab's own filter doesn't count</summary>
        public bool HasTypedSearch => activeSearches.Count > 0;

        public void SetSearches(List<ModSearch> newSearches)
        {
            if (!SearchesEqual(activeSearches, newSearches))
            {
                activeSearches = newSearches;
                MergeTabSearch();
                guiConfig.DefaultSearches = activeSearches.Select(s => s.Combined ?? "")
                                                          .ToList();
                ModFiltersUpdated?.Invoke();
            }
        }

        /// <summary>
        /// CWAN fork: show one tab's mods, without changing the saved searches
        /// </summary>
        /// <param name="search">What the tab shows, or null for everything</param>
        public void SetTab(ModSearch? search)
        {
            tabSearch = search;
            MergeTabSearch();
            ModFiltersUpdated?.Invoke();
        }

        /// <summary>
        /// CWAN fork: the typed searches, each inside the chosen tab
        /// </summary>
        public IReadOnlyCollection<ModSearch> MergedSearches => mergedSearches;

        // CWAN fork: MergedWith keeps the typed search's value where it has one
        private void MergeTabSearch()
            => mergedSearches = tabSearch == null         ? activeSearches
                              : activeSearches.Count == 0 ? new ModSearch[] { tabSearch }
                              : activeSearches.Select(s => s.MergedWith(allLabels, tabSearch))
                                              .ToArray();

        public static SavedSearch FilterToSavedSearch(GameInstance    instance,
                                                      GUIModFilter    filter,
                                                      ModuleLabelList allLabels,
                                                      ModuleTag?      tag   = null,
                                                      ModuleLabel?    label = null)
            => new SavedSearch()
            {
                Name   = FilterName(filter, tag, label),
                Values = new List<string>()
                         {
                             new ModSearch(allLabels, instance,
                                           filter, tag, label)
                                 .Combined
                             ?? ""
                         },
            };

        private static bool SearchesEqual(IReadOnlyCollection<ModSearch> a,
                                          IReadOnlyCollection<ModSearch> b)
            => a.SequenceEqual(b);

        private static string FilterName(GUIModFilter filter,
                                         ModuleTag?   tag   = null,
                                         ModuleLabel? label = null)
            => filter switch
               {
                   GUIModFilter.Compatible               => Properties.Resources.MainFilterCompatible,
                   GUIModFilter.Incompatible             => Properties.Resources.MainFilterIncompatible,
                   GUIModFilter.Installed                => Properties.Resources.MainFilterInstalled,
                   GUIModFilter.NotInstalled             => Properties.Resources.MainFilterNotInstalled,
                   GUIModFilter.InstalledUpdateAvailable => Properties.Resources.MainFilterUpgradeable,
                   GUIModFilter.Replaceable              => Properties.Resources.MainFilterReplaceable,
                   GUIModFilter.Cached                   => Properties.Resources.MainFilterCached,
                   GUIModFilter.Uncached                 => Properties.Resources.MainFilterUncached,
                   GUIModFilter.NewInRepository          => Properties.Resources.MainFilterNew,
                   GUIModFilter.All                      => Properties.Resources.MainFilterAll,
                   GUIModFilter.CustomLabel              => string.Format(Properties.Resources.MainFilterLabel,
                                                                          label?.Name ?? "CUSTOM"),
                   GUIModFilter.Tag                      => tag == null
                                                                ? Properties.Resources.MainFilterUntagged
                                                                : string.Format(Properties.Resources.MainFilterTag,
                                                                                tag.Name),
                   _                                     => "",
               };

        #endregion

        #region Visibility

        // Unlike GUIMod.IsInstalled, DataGridViewRow.Visible can change on the fly without notifying us
        public bool HasVisibleInstalled()
            => full_list_of_mod_rows.Values.Any(row => ((row.Tag as GUIMod)?.IsInstalled ?? false)
                                                       && row.Visible);

        /// <summary>
        /// CWAN fork: 0 for what a search finds by its name, 1 for what it finds in the
        /// other texts, and 0 for all without a plain search
        /// </summary>
        public int NameRank(GUIMod mod)
            => mergedSearches.Any(s => s.HasNameTerm) && !mergedSearches.Any(s => s.FoundByName(mod))
                   ? 1
                   : 0;

        public bool IsVisible(GUIMod mod, GameInstance instance, Registry registry)
            => mergedSearches.IsEmptyOrAny(s => s.Matches(mod))
               && !HiddenByTagsOrLabels(mod, instance, registry);

        private bool HiddenByTagsOrLabels(GUIMod m, GameInstance instance, Registry registry)
            // "Hide" labels apply to all non-custom filters
            => (allLabels?.LabelsFor(instance.Name)
                                             .Where(l => !LabelInSearches(l) && l.Hide)
                                             .Any(l => l.ContainsModule(instance.Game, m.Identifier))
                                            ?? false)
               || (registry.Tags?.Values
                                 .Where(t => !TagInSearches(t) && allTags.HiddenTags.Contains(t.Name))
                                 .Any(t => t.ModuleIdentifiers.Contains(m.Identifier))
                                ?? false);

        private bool TagInSearches(ModuleTag tag)
            => activeSearches.Any(s => s.TagNames.Contains(tag.Name));

        private bool LabelInSearches(ModuleLabel label)
            => activeSearches.Any(s => s.LabelNames.Contains(label.Name));

        #endregion

        public int CountModsBySearches(List<ModSearch> searches)
            => Modules.Count(mod => searches?.Any(s => s?.Matches(mod) ?? true) ?? true);

        public int CountModsByFilter(GameInstance inst, GUIModFilter filter)
            => CountModsBySearches(new List<ModSearch>() { new ModSearch(allLabels, inst, filter, null, null) });

        private Color GetRowBackground(GUIMod mod, bool conflicted, GameInstance instance)
            => conflicted
                   // CWAN fork (D112)
                   || mod is { IsInstalled: true, Delisted: { Reason: DelistReason.Harmful } }
                   ? ConflictBackColor
                   : Util.BlendColors(allLabels.LabelsFor(instance.Name)
                                               .Where(l => l.ContainsModule(instance.Game,
                                                                            mod.Identifier))
                                               .Select(l => l.Color)
                                               .OfType<Color>()
                                               // No transparent blending
                                               .Where(c => c.A == byte.MaxValue)
                                               .ToArray());

        /// <summary>
        /// Update the color and visible state of the given row
        /// after it has been added to or removed from a label group
        /// </summary>
        /// <param name="mod">The mod that needs an update</param>
        /// <param name="conflicted">True if mod should have a red background</param>
        /// <param name="instance">Game instance for finding labels</param>
        /// <param name="registry">Registry for finding mods</param>
        public DataGridViewRow? ReapplyLabels(GUIMod mod, bool conflicted,
                                              GameInstance instance, Registry registry)
        {
            if (full_list_of_mod_rows.TryGetValue(mod.Identifier, out DataGridViewRow? row))
            {
                row.DefaultCellStyle.BackColor = GetRowBackground(mod, conflicted, instance);
                row.DefaultCellStyle.ForeColor = row.DefaultCellStyle.BackColor.ForeColorForBackColor()
                                                 ?? SystemColors.WindowText;
                row.DefaultCellStyle.SelectionBackColor = SelectionBlend(row.DefaultCellStyle.BackColor);
                row.DefaultCellStyle.SelectionForeColor = row.DefaultCellStyle.SelectionBackColor.ForeColorForBackColor()
                                                          ?? SystemColors.HighlightText;
                row.Visible = IsVisible(mod, instance, registry);
                return row;
            }
            return null;
        }

        #region Changesets

        /// <summary>
        /// Get the changes the user has selected in the grid
        /// </summary>
        /// <param name="registry">Registry containing the installed and available mods</param>
        /// <param name="instance">The current game instance</param>
        /// <param name="upgradeCol">Column containing the upgrade checkboxes</param>
        /// <param name="replaceCol">Column containing the replace checkboxes</param>
        /// <returns>Hashset of changes</returns>
        public HashSet<ModChange> ComputeUserChangeSet(IRegistryQuerier    registry,
                                                       GameInstance        instance,
                                                       DataGridViewColumn? upgradeCol,
                                                       DataGridViewColumn? replaceCol)
        {
            log.Debug("Computing user changeset");
            var instFilters = ServiceLocator.Container
                                            .Resolve<IConfiguration>()
                                            .GetGlobalInstallFilters(instance.Game)
                                            .Concat(instance.InstallFilters)
                                            .ToHashSet();
            var modChanges = full_list_of_mod_rows.Values
                                                  .SelectMany(row => rowChanges(registry, row, upgradeCol, replaceCol,
                                                                                instance, instFilters))
                                                  .ToHashSet();

            // Inter-mod dependencies can block some upgrades, which can sometimes but not always
            // be overcome by upgrading both mods. Try to pick the right target versions.
            var upgrades = modChanges.OfType<ModUpgrade>()
                                     // Skip reinstalls
                                     .Where(upg => upg.Mod != upg.targetMod)
                                     .ToArray();
            // CWAN fork: new mods can need updates too
            ModChange[] NewInstalls()
                => modChanges.Where(ch => ch.ChangeType == GUIModChangeType.Install
                                          && registry.InstalledModule(ch.Mod.identifier) == null)
                             .ToArray();
            if (upgrades.Length > 0 || NewInstalls().Length > 0)
            {
                // CWAN fork: mods that weren't chosen are updated only if a chosen update needs it
                var chosen = upgrades.Select(ch => ch.Mod.identifier).ToHashSet();
                // Leave the held mods alone, unless the player agreed to update them too
                var held = allLabels.HeldIdentifiers(instance)
                                    .Except(chosen.Concat(NewInstalls().Select(ch => ch.Mod.identifier))
                                                  .Select(ident => full_list_of_mod_rows[ident].Tag)
                                                  .OfType<GUIMod>()
                                                  .Where(gmod => gmod.UpdateHeldToo)
                                                  .SelectMany(gmod => gmod.HeldNeeded)
                                                  .Select(m => m.identifier))
                                    // Same for mods the player is changing in another way
                                    .Concat(modChanges.Select(ch => ch.Mod.identifier)
                                                      .Except(chosen))
                                    .ToHashSet();
                var ignoreMissing = allLabels.IgnoreMissingIdentifiers(instance)
                                             .ToHashSet();
                PickAgain(registry, instance, modChanges, NewInstalls(), upgrades,
                          held.Except(chosen).ToHashSet(), ignoreMissing);
                var withNeeded = registry.UpgradeableModulesWithNeeded(
                                              instance, chosen, held, ignoreMissing,
                                              NewInstalls().Select(ch => ch.Mod)
                                                           .ToArray());
                var upgradeable = withNeeded.ToDictionary(tuple => tuple.module.identifier,
                                                          tuple => tuple.module);
                foreach (var change in upgrades)
                {
                    change.targetMod = upgradeable.TryGetValue(change.Mod.identifier,
                                                               out CkanModule? allowedMod)
                                           // Upgrade to the version the registry says we should
                                           ? allowedMod
                                           // Not upgradeable!
                                           : change.Mod;
                    if (change.Mod == change.targetMod)
                    {
                        // This upgrade was voided by dependencies or conflicts
                        modChanges.Remove(change);
                    }
                }
                foreach (var (module, neededBy) in withNeeded)
                {
                    if (neededBy.Length > 0
                        && registry.InstalledModule(module.identifier)?.Module is CkanModule old)
                    {
                        modChanges.Add(new ModUpgrade(old, module, neededBy,
                                                      ServiceLocator.Container.Resolve<IConfiguration>()));
                    }
                }
            }

            return modChanges;
        }

        /// <summary>
        /// CWAN fork: the version of a new mod was set when it was ticked. Unless the player
        /// picked it, work it out again, now that the other changes are known.
        /// </summary>
        private void PickAgain(IRegistryQuerier   registry,
                               GameInstance       instance,
                               HashSet<ModChange> modChanges,
                               ModChange[]        installs,
                               ModUpgrade[]       upgrades,
                               HashSet<string>    held,
                               HashSet<string>    ignoreMissing)
        {
            var automatic = installs.Where(ch => full_list_of_mod_rows[ch.Mod.identifier].Tag
                                                 is GUIMod { PickedByHand: false })
                                    .OrderBy(ch => ch.Mod.identifier, StringComparer.Ordinal)
                                    .ToArray();
            if (automatic.Length == 0)
            {
                return;
            }
            var leaving = modChanges.Where(ch => ch.ChangeType is GUIModChangeType.Remove
                                                              or GUIModChangeType.Replace)
                                    .Select(ch => ch.Mod.identifier)
                                    .ToHashSet();
            // The mods that need a removed one go too, unless another version of it comes back
            leaving.UnionWith(registry.FindReverseDependencies(
                                  leaving.Except(modChanges.Where(ch => ch.ChangeType == GUIModChangeType.Install)
                                                           .Select(ch => ch.Mod.identifier))
                                         .ToList(),
                                  Array.Empty<CkanModule>()));
            var picker = new InstallPicker(registry, instance, held, ignoreMissing, leaving);
            var with = modChanges.Where(ch => ch.ChangeType == GUIModChangeType.Install)
                                 .Except(automatic)
                                 .Select(ch => ch.Mod)
                                 .Concat(upgrades.Select(ch => ch.targetMod))
                                 .ToList();
            foreach (var change in automatic)
            {
                var pick  = picker.Pick(change.Mod.identifier, with);
                var newer = change;
                if (pick.Module != null)
                {
                    if (!pick.Module.Equals(change.Mod))
                    {
                        modChanges.Remove(change);
                        newer = new ModChange(pick.Module, GUIModChangeType.Install,
                                              ServiceLocator.Container.Resolve<IConfiguration>());
                        modChanges.Add(newer);
                    }
                    newer.Note = pick.WhyNotNewer;
                }
                with.Add(newer.Mod);
            }
        }

        private static IEnumerable<ModChange> rowChanges(IRegistryQuerier    registry,
                                                         DataGridViewRow     row,
                                                         DataGridViewColumn? upgradeCol,
                                                         DataGridViewColumn? replaceCol,
                                                         GameInstance        instance,
                                                         HashSet<string>     filters)
            => row.Tag is GUIMod gmod
                   ? gmod.GetModChanges(upgradeCol?.Visible == true
                                        && row.Cells[upgradeCol.Index] is DataGridViewCheckBoxCell upgradeCell
                                        && upgradeCell.Value is true,
                                        replaceCol?.Visible == true
                                        && row.Cells[replaceCol.Index] is DataGridViewCheckBoxCell replaceCell
                                        && replaceCell.Value is true,
                                        registry.MetadataChanged(gmod.Identifier, out bool installedFilesChanged),
                                        installedFilesChanged, instance, filters)
                   : Enumerable.Empty<ModChange>();

        public static Tuple<ICollection<ModChange>, Dictionary<CkanModule, string>, List<string>> ComputeFullChangeSetFromUserChangeSet(
            IRegistryQuerier         registry,
            HashSet<ModChange>       changeSet,
            IConfiguration           coreConfig,
            GameInstance             instance)
            => ComputeFullChangeSetFromUserChangeSet(registry, changeSet, coreConfig,
                                                     instance.Game, instance.StabilityToleranceConfig, instance.VersionCriteria());

        /// <summary>
        /// Returns a changeset and conflicts based on the selections of the user.
        /// </summary>
        /// <param name="registry">The registry for getting available mods</param>
        /// <param name="changeSet">User's choices of installation and removal</param>
        /// <param name="coreConfig">Core configuration</param>
        /// <param name="game">Game of the game instance</param>
        /// <param name="stabilityTolerance">Prerelease configuration</param>
        /// <param name="version">The version of the current game instance</param>
        /// <returns>
        /// Tuple of:
        /// 1. Full changeset, including auto-installed dependencies
        /// 2. Mapping from conflicting mods to description of the conflict
        /// 3. Descriptions of all conflicts
        /// </returns>
        public static Tuple<ICollection<ModChange>, Dictionary<CkanModule, string>, List<string>> ComputeFullChangeSetFromUserChangeSet(
            IRegistryQuerier         registry,
            HashSet<ModChange>       changeSet,
            IConfiguration           coreConfig,
            IGame                    game,
            StabilityToleranceConfig stabilityTolerance,
            GameVersionCriteria      version)
        {
            changeSet.UnionWith(changeSet.Where(ch => ch.ChangeType == GUIModChangeType.Replace)
                                         .Select(ch => registry.GetReplacement(ch.Mod, stabilityTolerance, version))
                                         .OfType<ModuleReplacement>()
                                         .GroupBy(repl => repl.ReplaceWith)
                                         .Select(grp => new ModChange(grp.Key, GUIModChangeType.Install,
                                                                      grp.Select(repl => new SelectionReason.Replacement(repl.ToReplace)),
                                                                      coreConfig)));

            // CWAN fork: a modpack can ask for the version that an installed mod is updated to anyway
            var updating = changeSet.OfType<ModUpgrade>()
                                    .Select(ch => ch.targetMod.identifier)
                                    .ToHashSet();
            changeSet.RemoveWhere(ch => ch.ChangeType == GUIModChangeType.Install
                                        && updating.Contains(ch.Mod.identifier));

            // CWAN fork: the notes of the Install entries, which are rebuilt below
            var notes = changeSet.Where(ch => ch.Note != null)
                                 .GroupBy(ch => ch.Mod)
                                 .ToDictionary(grp => grp.Key, grp => grp.First().Note);

            var toInstall     = new List<CkanModule>();
            var toRemove      = new HashSet<CkanModule>();
            var extraInstalls = new HashSet<CkanModule>();
            foreach (var change in changeSet)
            {
                switch (change.ChangeType)
                {
                    case GUIModChangeType.None:
                        break;
                    case GUIModChangeType.Update:
                        var mod = (change as ModUpgrade)?.targetMod ?? change.Mod;
                        toInstall.Add(mod);
                        extraInstalls.Add(mod);
                        break;
                    case GUIModChangeType.Install:
                        toInstall.Add(change.Mod);
                        break;
                    case GUIModChangeType.Remove:
                        toRemove.Add(change.Mod);
                        break;
                    case GUIModChangeType.Replace:
                        if (registry.GetReplacement(change.Mod, stabilityTolerance, version) is ModuleReplacement repl)
                        {
                            toRemove.Add(repl.ToReplace);
                            extraInstalls.Add(repl.ReplaceWith);
                        }
                        break;
                }
            }

            // Check for depending mods if any are still left
            if (!registry.InstalledModules.Select(im => im.Module)
                                          .All(toRemove.Contains))
            {
                var installedModules = registry.InstalledModules.ToDictionary(
                                           imod => imod.Module.identifier,
                                           imod => imod.Module);
                foreach (var dependent in registry.FindReverseDependencies(
                                              toRemove.Select(mod => mod.identifier)
                                                      .Except(toInstall.Select(m => m.identifier))
                                                      .ToList(),
                                              toInstall))
                {
                    if (!changeSet.Any(ch => ch.ChangeType == GUIModChangeType.Replace
                                             && ch.Mod.identifier == dependent)
                        && installedModules.TryGetValue(dependent, out CkanModule? depMod)
                        && (registry.GetModuleByVersion(depMod.identifier, depMod.version)
                            ?? registry.InstalledModule(dependent)?.Module)
                            is CkanModule modByVer)
                    {
                        changeSet.Add(new ModChange(modByVer, GUIModChangeType.Remove,
                                                    new SelectionReason.DependencyRemoved(),
                                                    coreConfig));
                        toRemove.Add(modByVer);
                    }
                }
                // Check for auto-installed dependencies if any mods are still left
                if (!registry.InstalledModules.Select(im => im.Module)
                                              .All(toRemove.Contains))
                {
                    foreach (var im in registry.FindRemovableAutoInstalled(
                        InstalledAfterChanges(registry, changeSet).ToArray(),
                        Array.Empty<CkanModule>(), game, stabilityTolerance, version))
                    {
                        changeSet.Add(new ModChange(im.Module, GUIModChangeType.Remove, new SelectionReason.NoLongerUsed(),
                                                    coreConfig));
                        toRemove.Add(im.Module);
                    }
                }
            }

            // Get as many dependencies as we can, but leave decisions and prompts for installation time
            // CWAN fork: not in toRemove, because the mods that need an updated one stay
            var replaced = ModuleInstaller.ReplacedBy(registry, changeSet.OfType<ModUpgrade>()
                                                                         .Select(ch => ch.targetMod));
            var resolver = new RelationshipResolver(toInstall, toRemove.Concat(replaced),
                                                    conflictOptions(stabilityTolerance),
                                                    registry, game, version);

            // Replace Install entries in changeset with the ones from resolver to get all the reasons
            return new Tuple<ICollection<ModChange>, Dictionary<CkanModule, string>, List<string>>(
                changeSet.Where(ch => !(ch.ChangeType is GUIModChangeType.Install
                                        // Leave in replacements
                                        && !ch.Reasons.Any(r => r is SelectionReason.Replacement)))
                         .OrderBy(ch => ch.Mod.identifier)
                         .Union(resolver.ModList()
                                        // Changeset already contains changes for these
                                        .Except(extraInstalls)
                                        .Select(m => new ModChange(m, GUIModChangeType.Install, resolver.ReasonsFor(m),
                                                                   coreConfig)
                                                     {
                                                         Note = notes.GetValueOrDefault(m),
                                                     }))
                         .ToArray(),
                resolver.ConflictList,
                resolver.ConflictDescriptions.ToList());
        }

        /// <summary>
        /// Get the InstalledModules that we'll have after the changeset,
        /// not including dependencies
        /// </summary>
        /// <param name="registry">Registry with currently installed modules</param>
        /// <param name="changeSet">Changes to be made to the installed modules</param>
        private static IEnumerable<InstalledModule> InstalledAfterChanges(
            IRegistryQuerier               registry,
            IReadOnlyCollection<ModChange> changeSet)
        {
            var removingIdents = changeSet
                .Where(ch => ch.ChangeType != GUIModChangeType.Install)
                .Select(ch => ch.Mod.identifier)
                .ToHashSet();
            return registry.InstalledModules
                .Where(im => !removingIdents.Contains(im.identifier))
                .Concat(changeSet
                    .Where(ch => ch.ChangeType is not GUIModChangeType.Remove
                                              and not GUIModChangeType.Replace)
                    .Select(ch => new InstalledModule(
                        null,
                        (ch as ModUpgrade)?.targetMod ?? ch.Mod,
                        Enumerable.Empty<string>(),
                        false)));
        }

        private static RelationshipResolverOptions conflictOptions(StabilityToleranceConfig stabilityTolerance)
            => new RelationshipResolverOptions(stabilityTolerance)
            {
                without_toomanyprovides_kraken = true,
                proceed_with_inconsistencies   = true,
                without_enforce_consistency    = true,
                with_recommends                = false
            };

        #endregion

        #region Upgradeability

        /// <summary>
        /// Check upgradeability of all rows and set GUIMod.HasUpdate appropriately
        /// </summary>
        /// <param name="inst">Current game instance</param>
        /// <param name="registry">Current instance's registry</param>
        /// <param name="ChangeSet">Currently pending changeset</param>
        /// <param name="rows">The grid rows in case we need to replace some</param>
        /// <returns>true if any mod can be updated, false otherwise</returns>
        public bool ResetHasUpdate(GameInstance              inst,
                                   IRegistryQuerier          registry,
                                   List<ModChange>?          ChangeSet,
                                   DataGridViewRowCollection rows)
        {
            var dlls = registry.InstalledDlls.ToList();
            bool hasUpgradeable = false;
            var upgradeability = registry.InstalledModulesByUpgradeability(
                                     inst,
                                     allLabels.HeldIdentifiers(inst)
                                              .ToHashSet(),
                                     allLabels.IgnoreMissingIdentifiers(inst)
                                              .ToHashSet());
            // CWAN fork
            var updates = FindUpdates(registry, inst, allLabels, upgradeability);
            foreach (var (upgradeable, module) in upgradeability)
            {
                hasUpgradeable = hasUpgradeable || upgradeable;
                dlls.Remove(module.identifier);
                CheckRowUpgradeable(inst, ChangeSet, rows, module.identifier, updates);
            }
            // CWAN fork: a hold on a mod decides whether installing a new one asks first
            WithInstalls(registry, inst, allLabels, Modules.ToArray());
            foreach (var gmod in Modules.Where(m => m.CanBePicked))
            {
                if (full_list_of_mod_rows.TryGetValue(gmod.Identifier, out var row))
                {
                    SetLatestVersionCell(row, gmod);
                }
            }
            // AD mods don't have CkanModules in the return value of CheckUpgradeable
            foreach (var ident in dlls)
            {
                CheckRowUpgradeable(inst, ChangeSet, rows, ident, updates);
            }
            return hasUpgradeable;
        }

        private void CheckRowUpgradeable(GameInstance              inst,
                                         List<ModChange>?          ChangeSet,
                                         DataGridViewRowCollection rows,
                                         string                    ident,
                                         Dictionary<string, (CkanModule?, CkanModule?, CkanModule[])> updates)
        {
            if (full_list_of_mod_rows.TryGetValue(ident, out DataGridViewRow? row)
                && row.Tag is GUIMod gmod
                && SetUpdate(gmod, updates))
            {
                if (row.Visible)
                {
                    // Swap whether the row has an upgrade checkbox
                    var newRow = full_list_of_mod_rows[ident] = MakeRow(gmod, ChangeSet, inst);
                    var rowIndex = row.Index;
                    var selected = row.Selected;
                    rows.Remove(row);
                    rows.Insert(rowIndex, newRow);
                    if (selected)
                    {
                        rows[rowIndex].Selected = true;
                    }
                }
            }
        }

        #endregion

        private static Color SelectionBlend(Color c)
            => c == Color.Empty
                ? SystemColors.Highlight
                : SystemColors.Highlight.AlphaBlendWith(selectionAlpha, c);

        private const float selectionAlpha = 0.4f;

        private readonly ModuleLabelList                allLabels;
        private readonly ModuleTagList                  allTags;
        private readonly GUIConfiguration               guiConfig;
        private readonly Graphics                       graphics;
        private          IReadOnlyCollection<ModSearch> activeSearches;
        private          ModSearch?                     tabSearch;
        private          IReadOnlyCollection<ModSearch> mergedSearches;

        public  static readonly Color ConflictBackColor = Color.FromArgb(255, 64, 64);
        public  static readonly Color ConflictForeColor = ConflictBackColor.ForeColorForBackColor() ?? SystemColors.WindowText;

        private static readonly ILog log = LogManager.GetLogger(typeof(ModList));
    }
}
