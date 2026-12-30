using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the mod list as tiles. A second view of the grid: the grid stays the model,
    /// the tiles show its rows in its order, and the current tile is its current row.
    /// </summary>
    public partial class ManageMods
    {
        internal bool TilesShown { get; private set; }

        private void InitTiles()
        {
            TileView = new ModTileView()
            {
                Dock     = DockStyle.Fill,
                TabIndex = ModGrid.TabIndex,
                Visible  = false,
                IconSize = IconSize,
                Tips     = ToolTip,
            };
            TileView.InfoSource = TileInfoFor;
            TileView.IconSource = IconFor;
            TileView.MediaSource = () => media;
            TileView.Images      = new ModTileImages(TileView, url => TileView.Invalidate());
            Controls.Add(TileView);
            Controls.SetChildIndex(TileView, Controls.GetChildIndex(ModGrid));

            TileView.CurrentChanged += SelectRow;
            TileView.ButtonClicked    += TileButtonClicked;
            TileView.ContextRequested += (mod, at) => ShowModContextMenu(at);
            // Typing a name works as in the list
            TileView.KeyPress += ModGrid_KeyPress;
            IconsChanged      += () => TileView.Invalidate();
            ModGrid.SelectionChanged   += GridMoved;
            // .NET raises only this one when the current cell is cleared
            ModGrid.CurrentCellChanged += GridMoved;

            ViewTilesButton.Text = Properties.Resources.ManageModsViewTiles;
            ViewTableButton.Text = Properties.Resources.ManageModsViewTable;
            foreach (var (button, tiles, tip) in new (BarButton, bool, string)[]
            {
                (ViewTilesButton, true,  Properties.Resources.ManageModsViewTilesTip),
                (ViewTableButton, false, Properties.Resources.ManageModsViewTableTip),
            })
            {
                button.AccessibleRole = AccessibleRole.RadioButton;
                button.Selected       = tiles == TilesShown;
                button.Click         += (sender, e) => SetView(tiles);
                ToolTip.SetToolTip(button, tip);
            }
        }

        /// <summary>A wheel turn over the tiles that another control was sent</summary>
        internal bool WheelOverTiles(IntPtr target, int delta)
            => TilesShown && TileView.WheelFromElsewhere(target, MousePosition, delta);

        /// <summary>The player wants a queued change out of the queue</summary>
        internal event Action<ModChange>? UndoRequested;

        /// <summary>A tile's button does what the same button of the details page does</summary>
        private void TileButtonClicked(GUIMod mod, TileButton button)
        {
            switch (button)
            {
                case TileButton.Install:
                    SetInstalledBox(mod, true);
                    break;
                case TileButton.Update:
                    SetUpdateBox(mod, true);
                    break;
                case TileButton.Remove:
                    SetInstalledBox(mod, false);
                    break;
                case TileButton.Details:
                    OpenDetailsOf(mod);
                    break;
                case TileButton.Undo:
                    if (TileInfoFor(mod).Undo is ModChange change)
                    {
                        UndoRequested?.Invoke(change);
                    }
                    break;
            }
            TileView.InfoChanged();
        }

        private void GridMoved(object? sender, EventArgs e)
        {
            if (TilesShown && !syncingSelection)
            {
                ShowCurrentTile();
            }
        }

        /// <summary>Show the list as tiles or as the table</summary>
        /// <param name="tiles">true for tiles</param>
        /// <param name="save">true if it's the player's choice, to remember</param>
        internal void SetView(bool tiles, bool save = true)
        {
            if (tiles != TilesShown)
            {
                var hadFocus = (TilesShown ? (Control)TileView : ModGrid).Focused;
                var row      = ModGrid.CurrentRow;
                TilesShown = tiles;
                // The hidden grid would show its own tool tip for the current cell (.NET)
                ModGrid.ShowCellToolTips = !tiles;
                SuspendLayout();
                // The incoming one first, so the parent never shows through
                if (tiles)
                {
                    TileView.Visible = true;
                    ModGrid.Visible  = false;
                }
                else
                {
                    ModGrid.Visible  = true;
                    TileView.Visible = false;
                }
                ResumeLayout();
                if (tiles)
                {
                    // The tiles show one current mod, so it's the only selected one
                    if (ModGrid.SelectedRows.Count > 1 && row != null)
                    {
                        SelectRow(row);
                    }
                    SyncTiles();
                    TileView.EnsureVisible(TileView.Current);
                }
                else
                {
                    ModGrid.PerformLayout();
                    if (row?.DataGridView == ModGrid)
                    {
                        // Mono moves to the first row when a grid appears for the first time
                        if (ModGrid.CurrentRow != row)
                        {
                            SelectRow(row);
                        }
                        try
                        {
                            ModGrid.FirstDisplayedScrollingRowIndex = row.Index;
                        }
                        catch (InvalidOperationException)
                        {
                            // No room for a row
                        }
                    }
                }
                ViewTilesButton.Selected = tiles;
                ViewTableButton.Selected = !tiles;
                ColumnsButton.Visible    = !tiles;
                TabBar.PerformLayout();
                if (hadFocus)
                {
                    FocusList();
                }
            }
            if (save && guiConfig != null)
            {
                guiConfig.ModListTiles = tiles;
            }
        }

        /// <summary>Give the tiles the grid's rows</summary>
        private void SyncTiles()
        {
            TileView.EmptyText = MainModList?.HasTypedSearch == true
                ? Properties.Resources.ModTilesNoMatch
                : Properties.Resources.ModTilesEmpty;
            TileView.SetItems(ModGrid.Rows.Cast<DataGridViewRow>()
                                          .Where(row => row.Visible)
                                          .Select(row => row.Tag)
                                          .OfType<GUIMod>()
                                          .ToArray());
            ShowCurrentTile(false);
        }

        private void ShowCurrentTile(bool scrollThere = true)
        {
            TileView.Current = ModGrid.CurrentRow?.Tag is GUIMod mod ? TileView.IndexOf(mod.Identifier)
                                                                     : -1;
            if (scrollThere)
            {
                TileView.EnsureVisible(TileView.Current);
            }
        }

        /// <summary>The player moved to a tile: make its row the current one</summary>
        private void SelectRow(int index)
        {
            if (TileView.CurrentMod is GUIMod mod
                && ModGrid.Rows.Cast<DataGridViewRow>()
                               .FirstOrDefault(r => (r.Tag as GUIMod)?.Identifier == mod.Identifier)
                   is DataGridViewRow row)
            {
                SelectRow(row);
            }
        }

        private void SelectRow(DataGridViewRow row)
        {
            syncingSelection = true;
            try
            {
                ModGrid.ClearSelection();
                row.Selected        = true;
                ModGrid.CurrentCell = row.Cells[SelectableColumnIndex()];
            }
            finally
            {
                syncingSelection = false;
            }
        }

        /// <summary>No mods at all</summary>
        internal void ClearList()
        {
            ModGrid.Rows.Clear();
            SyncTiles();
        }

        /// <summary>What the queue holds, for the tiles' state lines</summary>
        internal void SetQueue(QueueModel? model)
        {
            queueRows.Clear();
            if (model != null)
            {
                foreach (var queued in model.Own.Concat(model.Along))
                {
                    if (!queueRows.ContainsKey(queued.Identifier))
                    {
                        queueRows.Add(queued.Identifier, queued);
                    }
                }
            }
            TileView.InfoChanged();
        }

        /// <summary>What a mod's tile says, worked out when it's painted</summary>
        internal TileInfo TileInfoFor(GUIMod mod)
        {
            queueRows.TryGetValue(mod.Identifier, out var queued);
            var row = RowOf(mod.Identifier);
            var gm  = row?.Tag as GUIMod ?? mod;
            var conflict = Conflicts != null && Conflicts.TryGetValue(gm, out var c) ? c
                                                                                     : queued?.Conflict;
            return TileInfo.For(gm.Name + gm.Delisted?.Suffix(gm.IsInstalled), gm.Abstract,
                                gm.InstalledVersion, gm.LatestVersion, gm.IsIncompatible,
                                gm.IsAutodetected, DetailsActionsFor(gm, queued), conflict,
                                TintOf(row), gm.Edition, gm.OtherEdition, gm.Authors);
        }

        private static Color? TintOf(DataGridViewRow? row)
            => row is { HasDefaultCellStyle: true }
               && row.DefaultCellStyle.BackColor is { IsEmpty: false, A: > 0 } color
               && color != SystemColors.Window
                   ? color
                   : (Color?)null;

        private ModTileView TileView = null!;
        private bool        syncingSelection;

        private readonly Dictionary<string, QueueRow> queueRows       = new Dictionary<string, QueueRow>();
        private readonly BarButton                    ViewTilesButton = new BarButton();
        private readonly BarButton                    ViewTableButton = new BarButton();
    }
}
