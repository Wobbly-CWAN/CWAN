using System;
using System.Collections.Generic;
using System.Drawing;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: where the items of a bar that wraps go
    /// </summary>
    public static class BarLayout
    {
        /// <summary>
        /// Lay out items left to right, starting a new row for what doesn't fit
        /// </summary>
        /// <param name="width">The bar's width</param>
        /// <param name="items">The sizes of the items</param>
        /// <param name="stretch">The item that takes the rest of its row, or -1. The last one before rightFrom.</param>
        /// <param name="minStretch">The least width that's worth taking the rest of a row</param>
        /// <param name="rightFrom">The first item of the group at the right end, or -1</param>
        /// <param name="gap">Between items and rows</param>
        /// <param name="pad">Around the whole</param>
        public static (Rectangle[] bounds, int height) Arrange(int                 width,
                                                               IReadOnlyList<Size> items,
                                                               int                 stretch,
                                                               int                 minStretch,
                                                               int                 rightFrom,
                                                               int                 gap,
                                                               int                 pad)
        {
            var bounds = new Rectangle[items.Count];
            var rows   = new List<List<int>>();
            var leftCount = rightFrom < 0 ? items.Count : rightFrom;
            var row = new List<int>();
            var x   = pad;

            void NewRow()
            {
                if (row.Count > 0)
                {
                    rows.Add(row);
                    row = new List<int>();
                }
                x = pad;
            }

            void Place(int i, int w)
            {
                bounds[i] = new Rectangle(x, 0, w, items[i].Height);
                row.Add(i);
                x += w + gap;
            }

            void PlaceWrapping(int i)
            {
                if (x + items[i].Width > width - pad)
                {
                    NewRow();
                }
                Place(i, items[i].Width);
            }

            for (int i = 0; i < leftCount; ++i)
            {
                if (i == stretch)
                {
                    if (width - pad - x < minStretch)
                    {
                        NewRow();
                    }
                    Place(i, Math.Max(0, width - pad - x));
                }
                else
                {
                    PlaceWrapping(i);
                }
            }

            if (leftCount < items.Count)
            {
                var group = gap * (items.Count - leftCount - 1);
                for (int i = leftCount; i < items.Count; ++i)
                {
                    group += items[i].Width;
                }
                if (group > width - (2 * pad))
                {
                    for (int i = leftCount; i < items.Count; ++i)
                    {
                        PlaceWrapping(i);
                    }
                }
                else
                {
                    if (x + group > width - pad)
                    {
                        NewRow();
                    }
                    x = width - pad - group;
                    for (int i = leftCount; i < items.Count; ++i)
                    {
                        Place(i, items[i].Width);
                    }
                }
            }
            NewRow();

            var y = pad;
            foreach (var r in rows)
            {
                var rowHeight = 0;
                foreach (var i in r)
                {
                    rowHeight = Math.Max(rowHeight, items[i].Height);
                }
                foreach (var i in r)
                {
                    bounds[i].Y = y + ((rowHeight - items[i].Height) / 2);
                }
                y += rowHeight + gap;
            }
            return (bounds, rows.Count > 0 ? y - gap + pad : 2 * pad);
        }
    }
}
