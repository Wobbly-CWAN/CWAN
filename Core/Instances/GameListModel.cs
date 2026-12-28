using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using log4net;

using CKAN.Games;
using CKAN.Games.WobblyLife;
using CKAN.IO;
using CKAN.Versioning;

namespace CKAN.Instances
{
    /// <summary>CWAN fork: what a row of the games list stands for</summary>
    public enum GameRowKind
    {
        /// <summary>A vanilla install that CWAN writes nothing into</summary>
        Source,

        /// <summary>A game instance: a modded copy, or any other one</summary>
        Copy,

        /// <summary>A game with mods in its own folder</summary>
        InPlace,

        /// <summary>An entry of the list whose folder is gone</summary>
        Unavailable,
    }

    /// <summary>CWAN fork: what the big button does with a row</summary>
    public enum GameRowAction
    {
        None,
        ModInPlace,
        MakeCopy,
        Open,
        Finish,

        /// <summary>Look for the game again: it is installing, another user's, or gone</summary>
        LookAgain,
    }

    /// <summary>CWAN fork: one row of the games list</summary>
    public sealed class GameRow
    {
        internal GameRow(GameRowKind kind, string title, string folder)
        {
            Kind   = kind;
            Title  = title;
            Folder = folder;
        }

        public GameRowKind   Kind      { get; }
        public string        Title     { get; }
        public string        Version   { get; internal set; } = "";
        public string        Status    { get; internal set; } = "";
        public string        Folder    { get; }

        /// <summary>Base game, modded instance, or why it is neither</summary>
        public string        Type      { get; internal set; } = "";

        public GameRowAction Primary   { get; internal set; }
        public bool          CanUnmod  { get; internal set; }
        public bool          CanRename { get; internal set; }
        public bool          CanForget { get; internal set; }
        public GameInstance? Instance  { get; internal set; }

        /// <summary>The source of a source row, and the one a copy is listed under</summary>
        public GameSource?   Source    { get; internal set; }

        /// <summary>The metadata of a copy or a game modded in place</summary>
        public CopyMetadata? Meta      { get; internal set; }
    }

    /// <summary>
    /// CWAN fork: the rows of the games list, one per folder. It writes nothing, takes no
    /// lock and doesn't throw for one bad row.
    /// </summary>
    public static class GameListModel
    {
        /// <summary>For tests: fail while a row is made</summary>
        internal static Action<string>? BeforeRow;

        public static IReadOnlyList<GameRow> Rows(GameInstanceManager   manager,
                                                  RepositoryDataManager repoData)
        {
            var mirror    = InPlaceMirror.Default();
            var sources   = manager.FindSources();
            var instances = manager.Instances.Values
                                   .OrderByDescending(inst => inst.Game.FirstReleaseDate)
                                   .ThenByDescending(inst => Utilities.DefaultIfThrows(() => inst.Version()))
                                   .ThenBy(inst => inst.Name)
                                   .Select(inst => Entry.Of(manager, inst, mirror))
                                   .ToList();
            var unavailable = manager.Unavailable.ToList();
            var rows        = new List<GameRow>();
            var listed      = new HashSet<GameInstance>();

            foreach (var src in sources)
            {
                var gone = unavailable.FirstOrDefault(u => SameFolder(u.Item2, src.GameDir));
                unavailable.RemoveAll(u => SameFolder(u.Item2, src.GameDir));
                // A half installed game says more than "can't find it"
                if (gone != null && !(src.Kind == GameSourceKind.Xbox && !src.Complete))
                {
                    var missing = UnavailableRow(gone, mirror);
                    missing.Source = src;
                    rows.Add(missing);
                    continue;
                }
                var here = instances.Where(e => src.IsAt(e.Inst.GameDir)).ToList();
                if (here.FirstOrDefault(e => e.InPlace) is Entry inPlace)
                {
                    rows.Add(Row(manager, repoData, inPlace, src));
                    listed.UnionWith(here.Select(e => e.Inst));
                }
                else
                {
                    rows.Add(SourceRow(manager, src));
                    if (src.Kind == GameSourceKind.Xbox)
                    {
                        // An entry without mods for the Xbox app's own folder, from an
                        // older CWAN: adding mods replaces it
                        listed.UnionWith(here.Where(e => e.Meta == null).Select(e => e.Inst));
                    }
                }
                foreach (var copy in instances.Where(e => !listed.Contains(e.Inst)
                                                          && e.Meta?.SourcePath is string p
                                                          && src.IsAt(p)))
                {
                    rows.Add(Row(manager, repoData, copy, src));
                    listed.Add(copy.Inst);
                }
            }
            var inPlaceFolders = new HashSet<string>(rows.Where(r => r.Kind == GameRowKind.InPlace)
                                                         .Select(r => r.Folder),
                                                     Platform.PathComparer);
            foreach (var entry in instances.Where(e => !listed.Contains(e.Inst)))
            {
                if (!entry.InPlace || inPlaceFolders.Add(entry.Inst.GameDir))
                {
                    rows.Add(Row(manager, repoData, entry, null));
                }
            }
            rows.AddRange(unavailable.Select(u => UnavailableRow(u, mirror)));
            return rows;
        }

        /// <summary>An instance and what its folder says about it</summary>
        private sealed class Entry
        {
            private Entry(GameInstance inst)
            {
                Inst = inst;
            }

            public readonly GameInstance Inst;
            public CopyMetadata?         Meta;

            /// <summary>A hand copy of the Xbox game, or a copy made of it</summary>
            public bool                  HandCopy;

            public bool                  InPlace;

            /// <summary>Set if the folder couldn't be read</summary>
            public bool                  Bad;

            /// <summary>What instance.json says, null if it wasn't looked at</summary>
            public FolderState?          State;

            public static Entry Of(GameInstanceManager manager, GameInstance inst, InPlaceMirror mirror)
            {
                var entry = new Entry(inst);
                if (inst.Game is not ICopyBasedGame)
                {
                    return entry;
                }
                try
                {
                    BeforeRow?.Invoke(inst.GameDir);
                    var dir     = inst.GameDir;
                    var applies = InPlaceHealth.Applies(inst, mirror);
                    var (state, meta) = CopyMetadata.Read(dir);
                    entry.State = state;
                    entry.Meta = state is FolderState.InPlace or FolderState.Copy ? meta : null;
                    entry.HandCopy = (applies || WobblyLife.IsXboxFolder(dir))
                                     && Directory.Exists(dir)
                                     && (manager.InPlaceFolderAt(dir) == InPlaceFolder.HandCopy
                                         || state == FolderState.Copy && WobblyLife.HasXboxConfig(dir));
                    entry.InPlace = applies && !entry.HandCopy;
                }
                catch (Exception exc)
                {
                    log.Warn($"Could not look at {inst.GameDir}", exc);
                    entry.Bad = true;
                }
                return entry;
            }
        }

        private static GameRow SourceRow(GameInstanceManager manager, GameSource src)
        {
            var row = new GameRow(GameRowKind.Source,
                                  string.Format(src.Kind switch
                                                {
                                                    GameSourceKind.Steam => Properties.Resources.ManageGameInstancesSourceSteam,
                                                    GameSourceKind.Xbox  => Properties.Resources.GameRowSourceXbox,
                                                    _                    => Properties.Resources.ManageGameInstancesSourceAdded,
                                                },
                                                src.Game.DisplayName),
                                  src.GameDir)
            {
                Source = src,
                Type   = Properties.Resources.GameRowTypeBase,
            };
            try
            {
                BeforeRow?.Invoke(src.GameDir);
                row.Version = src.VersionDescription;
                if (src.Kind == GameSourceKind.Xbox)
                {
                    if (!src.Complete)
                    {
                        row.Status  = Properties.Resources.XboxStillInstalling;
                        row.Primary = GameRowAction.LookAgain;
                    }
                    else if (!src.RegisteredForThisUser)
                    {
                        row.Status  = Properties.Resources.XboxOtherUser;
                        row.Primary = GameRowAction.LookAgain;
                    }
                    else
                    {
                        row.Status  = string.Format(Properties.Resources.GameRowNoMods, row.Version);
                        row.Primary = GameRowAction.ModInPlace;
                    }
                }
                else if (WobblyLife.IsXboxFolder(src.GameDir)
                         && manager.InPlaceFolderAt(src.GameDir) != InPlaceFolder.TheGame)
                {
                    row.Type   = Properties.Resources.GameRowTypeUnusable;
                    row.Status = Properties.Resources.XboxCopyOfGame;
                }
                else
                {
                    row.Status  = Properties.Resources.ManageGameInstancesStatusSource;
                    row.Primary = GameRowAction.MakeCopy;
                }
            }
            catch (Exception exc)
            {
                log.Warn($"Could not look at {src.GameDir}", exc);
                row.Status  = Properties.Resources.GameRowUnreadable;
                row.Primary = GameRowAction.Open;
            }
            return row;
        }

        private static GameRow Row(GameInstanceManager   manager,
                                   RepositoryDataManager repoData,
                                   Entry                 entry,
                                   GameSource?           source)
        {
            var inst = entry.Inst;
            var row  = new GameRow(entry.InPlace ? GameRowKind.InPlace : GameRowKind.Copy,
                                   inst.Name, inst.GameDir)
            {
                Instance  = inst,
                Source    = source,
                Meta      = entry.Meta,
                CanRename = true,
                // Forgetting would leave mods in the game that nobody looks after
                CanForget = !entry.InPlace,
            };
            try
            {
                if (entry.Bad)
                {
                    row.CanForget = false;
                    row.Type      = Properties.Resources.GameRowTypeUnknown;
                    row.Status    = Properties.Resources.GameRowUnreadable;
                    row.Primary   = GameRowAction.Open;
                    return row;
                }
                if (entry.InPlace)
                {
                    InPlaceRow(row, repoData);
                    return row;
                }
                row.Version = entry.Meta != null
                                  ? GameSource.DescribeVersion(entry.Meta.Version, entry.Meta.BuildHash)
                                  : inst.Version()?.WithoutBuildUnlessUsedBy(inst.Game).ToString() ?? "";
                if (entry.HandCopy)
                {
                    row.Type   = Properties.Resources.GameRowTypeUnusable;
                    row.Status = Properties.Resources.XboxCopyOfGame;
                    return row;
                }
                row.Type    = Properties.Resources.GameRowTypeInstance;
                row.Primary = GameRowAction.Open;
                if (entry.Meta is CopyMetadata meta)
                {
                    row.Status = CopyStatus(meta, source);
                }
                // No instance.json means no saves of its own
                else if (entry.State == FolderState.Missing)
                {
                    row.Status = Properties.Resources.GameRowByHand;
                }
            }
            catch (Exception exc)
            {
                log.Warn($"Could not look at {inst.GameDir}", exc);
                if (row.Type.Length == 0)
                {
                    row.Type = Properties.Resources.GameRowTypeUnknown;
                }
                row.Status  = Properties.Resources.GameRowUnreadable;
                row.Primary = GameRowAction.Open;
            }
            return row;
        }

        private static string CopyStatus(CopyMetadata meta, GameSource? source)
            => string.Join("; ",
                           new string?[]
                           {
                               source == null
                                   ? Properties.Resources.ManageGameInstancesStatusSourceMissing
                                   : UpdateAvailable(meta, source)
                                       ? string.Format(Properties.Resources.ManageGameInstancesStatusUpdate,
                                                       source.VersionDescription)
                                       : Properties.Resources.ManageGameInstancesStatusUpToDate,
                               meta.PendingToolkitInstall
                                   ? Properties.Resources.ManageGameInstancesStatusNoToolkit
                                   : null,
                           }.OfType<string>());

        public static bool UpdateAvailable(CopyMetadata meta, GameSource source)
            => source is { Valid: true, Version: GameVersion v }
               && (meta.Version != v.ToString()
                   || (meta.BuildHash != null && source.BuildHash != null
                       && meta.BuildHash != source.BuildHash));

        private static void InPlaceRow(GameRow row, RepositoryDataManager repoData)
        {
            var inst = row.Instance!;
            row.Version = row.Meta?.Version ?? inst.Version()?.ToString() ?? "";
            if (!Directory.Exists(inst.GameDir))
            {
                row.Type    = Properties.Resources.GameRowTypeNotFound;
                row.Status  = Properties.Resources.XboxFolderGone;
                row.Primary = GameRowAction.LookAgain;
                return;
            }
            var state = LoaderSwitch.State(inst);
            row.CanUnmod = state is not (LoaderState.Unmodding or LoaderState.CannotSwitchOff);
            row.Type     = state == LoaderState.NoMods
                               ? Properties.Resources.GameRowTypeBase
                               : Properties.Resources.GameRowTypeBaseModded;
            (row.Status, row.Primary) = state switch
            {
                LoaderState.On              => (OnStatus(inst, repoData, row.Version), GameRowAction.Open),
                LoaderState.NoMods          => (string.Format(Properties.Resources.GameRowNoMods,
                                                              row.Version),
                                                GameRowAction.Open),
                LoaderState.NotFinished     => (Properties.Resources.XboxRowNotFinished,
                                                GameRowAction.Finish),
                LoaderState.Interrupted     => (Properties.Resources.XboxRowModsOff,
                                                GameRowAction.Finish),
                LoaderState.Unmodding       => (Properties.Resources.XboxRowUnmodUnfinished,
                                                GameRowAction.Finish),
                LoaderState.CannotSwitchOff => (Properties.Resources.GameRowCannotSwitchOff,
                                                GameRowAction.Open),
                _                           => (Properties.Resources.GameRowModsOffOpen,
                                                GameRowAction.Open),
            };
        }

        /// <summary>How many mods are on, not counting the toolkit and the loader</summary>
        private static string OnStatus(GameInstance inst, RepositoryDataManager repoData, string version)
        {
            if (RegistryManager.ReadOnlyRegistry(inst, repoData) is not Registry reg)
            {
                return Properties.Resources.GameRowModsOffOpen;
            }
            var protection = LoaderSwitch.ProtectionModules(inst, reg);
            var count      = reg.InstalledModules.Count(m => !m.Module.IsDLC && !protection.Contains(m));
            return count == 1
                       ? string.Format(Properties.Resources.GameRowOneMod, version)
                       : string.Format(Properties.Resources.GameRowMods, count, version);
        }

        private static GameRow UnavailableRow(Tuple<string, string, string> entry, InPlaceMirror mirror)
        {
            var row = new GameRow(GameRowKind.Unavailable, entry.Item1, entry.Item2)
            {
                Type    = Properties.Resources.GameRowTypeNotFound,
                Status  = Properties.Resources.XboxFolderGone,
                Primary = GameRowAction.LookAgain,
            };
            try
            {
                if (mirror.ForFolder(entry.Item2) != null)
                {
                    row.Status = Properties.Resources.XboxFolderGoneRemoved;
                }
                // A copy the player deleted would stay in the list for good. A game modded
                // in place stays: its mods would be in the game with nobody to look after them.
                else if (CopyMetadata.Read(entry.Item2).State is FolderState.Missing or FolderState.Copy
                         && !WobblyLife.MayBeXbox(entry.Item2))
                {
                    row.Status    = Properties.Resources.GameRowFolderGone;
                    row.CanForget = true;
                }
            }
            catch (Exception exc)
            {
                log.Warn($"Could not look for {entry.Item2} in the mirror", exc);
            }
            return row;
        }

        private static bool SameFolder(string path, string gameDir)
            => Utilities.DefaultIfThrows(() => CKANPathUtils.NormalizePath(Path.GetFullPath(path)))
               ?.Equals(gameDir, Platform.PathComparison) ?? false;

        private static readonly ILog log = LogManager.GetLogger(typeof(GameListModel));
    }
}
