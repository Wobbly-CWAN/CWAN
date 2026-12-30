using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using CKAN.Games.WobblyLife;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>CWAN fork: the buttons a tile can have</summary>
    public enum TileButton { None, Install, Update, Remove, Undo, Details }

    /// <summary>CWAN fork: the colour of a tile's state line</summary>
    public enum TileBand { Neutral, Update, Queued, Conflict }

    /// <summary>CWAN fork: what one tile says and offers</summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public sealed class TileInfo
    {
        private TileInfo(string name, string abstr, string status, string statusTip, TileBand band,
                         TileButton left, TileButton right, string updateLong,
                         ModChange? undo, Color? tint, string edition, string editionTip,
                         string by)
        {
            Name       = name;
            Abstract   = abstr;
            Status     = status;
            StatusTip  = statusTip;
            Band       = band;
            Left       = left;
            Right      = right;
            UpdateLong = updateLong;
            Undo       = undo;
            Tint       = tint;
            Edition    = edition;
            EditionTip = editionTip;
            By         = by;
        }

        public string     Name       { get; }
        public string     Abstract   { get; }
        public string     Status     { get; }
        public string     StatusTip  { get; }
        public TileBand   Band       { get; }
        /// <summary>The button that stretches</summary>
        public TileButton Left       { get; }
        public TileButton Right      { get; }
        /// <summary>Text of the Update button, with the version</summary>
        public string     UpdateLong { get; }
        public ModChange? Undo       { get; }
        /// <summary>The colour of a label or conflict, if any</summary>
        public Color?     Tint       { get; }
        /// <summary>"Steam", "PC Game Pass" or ""</summary>
        public string     Edition    { get; }
        public string     EditionTip { get; }
        /// <summary>"by ..." or ""</summary>
        public string     By         { get; }

        public string AccessibleName
            => string.Join(", ", new string[] { Name, By, Edition, Status }.Where(s => s.Length > 0));

        public static TileInfo For(string         name,
                                   string         abstr,
                                   string?        installedVersion,
                                   string         latestVersion,
                                   bool           incompatible,
                                   bool           autodetected,
                                   DetailsActions a,
                                   string?        conflictText,
                                   Color?         tint,
                                   ModEdition?    edition      = null,
                                   bool           otherEdition = false,
                                   IReadOnlyList<string>? authors = null)
        {
            var label      = EditionTexts.Label(edition);
            var editionTip = edition == null ? ""
                                             : string.Format(Properties.Resources.ModTileEditionTip, label);
            var (status, band, left, right) = a.Kind switch
            {
                DetailsActionKind.Queued when a.Undo != null
                    => (a.Status, TileBand.Queued, TileButton.Undo, TileButton.Details),
                DetailsActionKind.Queued or DetailsActionKind.ComesAlong
                    => (a.Status, TileBand.Queued, TileButton.Details, TileButton.None),
                DetailsActionKind.Install
                    => (string.Format(Properties.Resources.ModTileNotInstalled, latestVersion),
                        TileBand.Neutral, TileButton.Install, TileButton.Details),
                DetailsActionKind.UpdateAndRemove
                    => (string.Format(Properties.Resources.ModTileUpdate, installedVersion, latestVersion),
                        TileBand.Update, TileButton.Update, TileButton.Remove),
                DetailsActionKind.Remove
                    => (string.Format(Properties.Resources.ModTileInstalled, installedVersion),
                        TileBand.Neutral, TileButton.Details, TileButton.Remove),
                _   => (autodetected ? Properties.Resources.ModTileAutodetected
                        : otherEdition ? string.Format(Properties.Resources.ModTileOnlyFor, label)
                        : incompatible ? Properties.Resources.ModTileIncompatible
                        : Properties.Resources.ModTileUnavailable,
                        TileBand.Neutral, TileButton.Details, TileButton.None),
            };
            var statusTip = status;
            if (a.Kind == DetailsActionKind.None && otherEdition && !autodetected
                && edition is ModEdition its)
            {
                statusTip = string.Format(Properties.Resources.ModTileOnlyForTip, label,
                                          EditionTexts.Label(EditionTexts.Other(its)));
            }
            if (a.Conflict || conflictText != null)
            {
                band = TileBand.Conflict;
            }
            return new TileInfo(name, abstr, status, conflictText ?? statusTip, band,
                                left, right, a.UpdateText, a.Undo, tint, label, editionTip,
                                AuthorTexts.ByLine(authors));
        }
    }
}
