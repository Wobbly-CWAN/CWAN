using System;
using System.Linq;
using System.Collections.Generic;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using CKAN.Games;
using CKAN.Versioning;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: one mod in the queue of waiting changes
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public sealed class QueueRow
    {
        public QueueRow(string     identifier,
                        string     name,
                        string     action,
                        string?    detail,
                        string?    conflict,
                        bool       own,
                        ModChange? undoChange)
        {
            Identifier = identifier;
            Name       = name;
            Action     = action;
            Detail     = detail;
            Conflict   = conflict;
            Own        = own;
            UndoChange = undoChange;
        }

        public string     Identifier { get; }
        public string     Name       { get; }
        public string     Action     { get; }
        public string?    Detail     { get; }
        public string?    Conflict   { get; }
        public bool       Own        { get; }
        /// <summary>The change to take out to undo this row, or null</summary>
        public ModChange? UndoChange { get; }
    }

    /// <summary>
    /// CWAN fork: what the queue shows, worked out from the list of changes
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public sealed class QueueModel
    {
        private QueueModel(IReadOnlyList<QueueRow> own,
                           IReadOnlyList<QueueRow> along,
                           IReadOnlyList<string>   otherConflicts,
                           long                    downloadBytes,
                           bool                    deletes,
                           bool                    hasConflicts,
                           bool                    canApply)
        {
            Own            = own;
            Along          = along;
            OtherConflicts = otherConflicts;
            DownloadBytes  = downloadBytes;
            Deletes        = deletes;
            HasConflicts   = hasConflicts;
            CanApply       = canApply;
        }

        /// <summary>The mods the player picked</summary>
        public IReadOnlyList<QueueRow> Own            { get; }
        /// <summary>The mods that change because of those</summary>
        public IReadOnlyList<QueueRow> Along          { get; }
        /// <summary>Conflicts of mods that have no row</summary>
        public IReadOnlyList<string>   OtherConflicts { get; }
        public long                    DownloadBytes  { get; }
        /// <summary>true if applying deletes files of the game</summary>
        public bool                    Deletes        { get; }
        public bool                    HasConflicts   { get; }
        public bool                    CanApply       { get; }

        public static QueueModel Build(IReadOnlyCollection<ModChange>?          changes,
                                       IReadOnlyDictionary<CkanModule, string>? conflicts,
                                       IReadOnlyCollection<ModuleLabel>         alertLabels,
                                       IGame?                                   game,
                                       Func<string, ModuleVersion?>             installedVersion,
                                       Func<CkanModule, bool>                   isCached)
        {
            var all          = changes ?? Array.Empty<ModChange>();
            var groups       = all.GroupBy(ch => ch.Mod.identifier)
                                  .Select(grp => grp.ToArray())
                                  .ToArray();
            var hasConflicts = conflicts is { Count: > 0 };

            var rows = groups.Select(grp => MakeRow(grp, conflicts, alertLabels, game, installedVersion))
                             .OrderBy(row => row.Name, StringComparer.CurrentCulture)
                             .ThenBy(row => row.Identifier, StringComparer.Ordinal)
                             .ToArray();

            var shown = all.SelectMany(Modules).ToHashSet();
            var other = conflicts?.Where(kvp => !shown.Contains(kvp.Key))
                                  .Select(kvp => kvp.Value)
                                  .Distinct()
                                  .ToArray()
                        ?? Array.Empty<string>();

            return new QueueModel(
                rows.Where(row => row.Own).ToArray(),
                rows.Where(row => !row.Own).ToArray(),
                other,
                all.Select(NewModule)
                   .OfType<CkanModule>()
                   .Where(m => !m.IsMetapackage && !isCached(m))
                   .Sum(m => m.download_size),
                all.Any(ch => ch.ChangeType is GUIModChangeType.Remove
                                            or GUIModChangeType.Update
                                            or GUIModChangeType.Replace),
                hasConflicts,
                all.Count > 0 && !hasConflicts);
        }

        /// <summary>The version that a change puts into the game, if any</summary>
        private static CkanModule? NewModule(ModChange change)
            => change switch
               {
                   ModUpgrade upgrade     => upgrade.targetMod,
                   ModReinstall reinstall => reinstall.SkipReinstallingFiles ? null : reinstall.Mod,
                   _                      => change.ChangeType == GUIModChangeType.Install
                                                 ? change.Mod
                                                 : null,
               };

        private static IEnumerable<CkanModule> Modules(ModChange change)
            => change is ModUpgrade upgrade ? new CkanModule[] { change.Mod, upgrade.targetMod }
                                            : new CkanModule[] { change.Mod };

        private static QueueRow MakeRow(ModChange[]                              group,
                                        IReadOnlyDictionary<CkanModule, string>? conflicts,
                                        IReadOnlyCollection<ModuleLabel>         alertLabels,
                                        IGame?                                   game,
                                        Func<string, ModuleVersion?>             installedVersion)
        {
            // The change that says what the mod becomes
            var main       = group.FirstOrDefault(ch => ch is ModUpgrade)
                             ?? group.FirstOrDefault(ch => ch.ChangeType == GUIModChangeType.Install)
                             ?? group[0];
            var identifier = main.Mod.identifier;
            var own        = group.Any(ch => ch.Reasons.Any(r => r is SelectionReason.UserRequested));
            // Undoing the removal of a changed version brings the installed one back
            var undo       = group.Where(ch => ch.IsRemovable)
                                  .OrderBy(ch => ch.ChangeType == GUIModChangeType.Remove ? 0 : 1)
                                  .FirstOrDefault();

            var detail = own ? group.Select(ch => ch.Note).FirstOrDefault(note => note != null)
                             : AlongDetail(group, main);
            if (game != null
                && alertLabels.FirstOrDefault(l => l.ContainsModule(game, identifier))
                   is ModuleLabel label)
            {
                detail = string.Format(Properties.Resources.MainChangesetWarningInstallingModuleWithLabel,
                                       label.Name, detail ?? main.Description);
            }

            var conflict = conflicts == null
                               ? null
                               : group.SelectMany(Modules)
                                      .Select(m => conflicts.TryGetValue(m, out var text) ? text : null)
                                      .FirstOrDefault(text => text != null);

            return new QueueRow(identifier,
                                (main is ModUpgrade upg ? upg.targetMod : main.Mod).name,
                                ActionText(group, main, installedVersion(identifier)),
                                detail, conflict, own, undo);
        }

        private static string AlongDetail(ModChange[] group, ModChange main)
        {
            var reasons = group.SelectMany(ch => ch.Reasons).ToArray();
            if (reasons.All(r => r is SelectionReason.Depends))
            {
                var parents = reasons.OfType<SelectionReason.Depends>()
                                     .Select(r => r.Parent.name)
                                     .Distinct()
                                     .OrderBy(name => name, StringComparer.CurrentCulture)
                                     .ToArray();
                return string.Format(parents.Length == 1 ? Properties.Resources.QueueNeededBy
                                                         : Properties.Resources.QueueNeededByMany,
                                     string.Join(", ", parents));
            }
            return main.Description;
        }

        private static string ActionText(ModChange[]    group,
                                         ModChange      main,
                                         ModuleVersion? installed)
        {
            if (main is ModReinstall)
            {
                return main.Description;
            }
            if (main is ModUpgrade upgrade)
            {
                return string.Format(Properties.Resources.QueueActionUpdate,
                                     installed ?? upgrade.Mod.version, upgrade.targetMod.version);
            }
            if (main.ChangeType == GUIModChangeType.Install)
            {
                var removal = group.FirstOrDefault(ch => ch.ChangeType == GUIModChangeType.Remove);
                if (removal == null)
                {
                    return string.Format(Properties.Resources.QueueActionInstall, main.Mod.version);
                }
                var old        = installed ?? removal.Mod.version;
                var difference = main.Mod.version.CompareTo(old);
                return difference > 0 ? string.Format(Properties.Resources.QueueActionUpdate,
                                                      old, main.Mod.version)
                     : difference < 0 ? string.Format(Properties.Resources.QueueActionGoBack,
                                                      old, main.Mod.version)
                     : string.Format(Properties.Resources.QueueActionReinstall, main.Mod.version);
            }
            return main.ChangeType == GUIModChangeType.Replace
                       ? Properties.Resources.ChangeTypeReplace
                       : Properties.Resources.ChangeTypeRemove;
        }
    }
}
