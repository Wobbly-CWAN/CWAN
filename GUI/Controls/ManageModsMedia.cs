using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork (D47): an icon column in the mod list, filled from the media index
    /// </summary>
    public partial class ManageMods
    {
        /// <summary>Name of the icon column, for the saved column settings</summary>
        public const string IconColumnName = "Icon";

        /// <summary>
        /// The media index of the current game, or null if it has none (then the column is hidden)
        /// </summary>
        [System.ComponentModel.DesignerSerializationVisibility(
            System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public ModMedia? Media
        {
            get => media;
            set
            {
                media = value;
                Util.Invoke(this, () =>
                {
                    ShowHideIconColumn();
                    MediaChanged();
                });
            }
        }

        /// <summary>
        /// Redraw the icons after the media index changed
        /// </summary>
        public void MediaChanged()
        {
            Util.Invoke(this, () =>
            {
                icons.Clear();
                TileView.Images?.Clear();
                if (IconColumn.Visible)
                {
                    ModGrid.InvalidateColumn(IconColumn.Index);
                }
                IconsChanged?.Invoke();
            });
        }

        /// <summary>Icons were loaded or the media index changed, also with the column hidden</summary>
        internal event Action? IconsChanged;

        internal bool HasMedia => media != null;

        internal int IconSize => iconSize;

        private void InitIconColumn()
        {
            iconSize   = Math.Max(20, ModGrid.Font.Height + 4);
            IconColumn = new DataGridViewImageColumn()
            {
                Name         = IconColumnName,
                HeaderText   = Properties.Resources.ManageModsIconColumnHeader,
                ToolTipText  = Properties.Resources.ManageModsIconColumnHeader,
                ImageLayout  = DataGridViewImageCellLayout.Normal,
                Resizable    = DataGridViewTriState.False,
                SortMode     = DataGridViewColumnSortMode.Programmatic,
                ValueType    = typeof(Image),
                Width        = iconSize + 8,
                Visible      = false,
            };
            IconColumn.DefaultCellStyle.NullValue = ModMediaImages.Blank(iconSize, iconSize);
            IconColumn.HeaderCell.Style.WrapMode  = DataGridViewTriState.False;
            IconColumn.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            // Just before the name. Mono's grid ignores DisplayIndex, so the column itself goes there,
            // and ModList.MakeRow puts the icon cell at the same place.
            ModGrid.Columns.Insert(ModName.Index, IconColumn);
            ModGrid.CellFormatting += ModGrid_IconFormatting;
        }

        private bool IsIconColumn(int columnIndex)
            => IconColumn != null && columnIndex == IconColumn.Index;

        /// <summary>
        /// Called after the columns are shown or hidden from the saved settings
        /// </summary>
        private void ShowHideIconColumn()
        {
            IconColumn.Visible = media != null
                                 && !(guiConfig?.HiddenColumnNames.Contains(IconColumnName) ?? false);
        }

        private void ModGrid_IconFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (IsIconColumn(e.ColumnIndex)
                && e.RowIndex >= 0 && e.RowIndex < ModGrid.Rows.Count
                && ModGrid.Rows[e.RowIndex].Tag is GUIMod gmod)
            {
                // Mono draws a red cross for a null image, whatever NullValue says
                e.Value = IconFor(gmod.Identifier) ?? ModMediaImages.Blank(iconSize, iconSize);
                e.FormattingApplied = true;
            }
        }

        /// <summary>
        /// The icon of a mod if it's loaded; otherwise starts loading it and returns null
        /// </summary>
        internal Image? IconFor(string identifier)
        {
            if (media?.For(identifier)?.Icon is not Uri url)
            {
                return null;
            }
            if (icons.TryGetValue(url, out var loaded))
            {
                return loaded;
            }
            if (iconsLoading.TryAdd(url, true))
            {
                var m    = media;
                var size = iconSize;
                MediaWorker.Enqueue(() =>
                {
                    var bmp = ModMediaImages.FetchFitted(m, url, new Size(size, size));
                    icons[url] = bmp;
                    iconsLoading.TryRemove(url, out _);
                    // Rows get rebuilt when the filters change, so redraw the column, not a row
                    Util.AsyncInvoke(this, () =>
                    {
                        if (IconColumn.Visible && ModGrid.Rows.Count > 0)
                        {
                            ModGrid.InvalidateColumn(IconColumn.Index);
                        }
                        IconsChanged?.Invoke();
                    });
                });
            }
            return null;
        }

        private ModMedia?                media;
        private int                      iconSize = 20;
        private DataGridViewImageColumn  IconColumn = null!;
        private readonly ConcurrentDictionary<Uri, Image?> icons        = new ConcurrentDictionary<Uri, Image?>();
        private readonly ConcurrentDictionary<Uri, bool>   iconsLoading = new ConcurrentDictionary<Uri, bool>();
    }
}
