using System;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the queue of waiting changes, on the right of the window
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    internal class QueuePanel : UserControl
    {
        public QueuePanel()
        {
            TitleLabel = new Label()
            {
                AutoSize = true,
                Anchor   = AnchorStyles.Left,
                Text     = Properties.Resources.QueueTitle,
            };
            ClearAllLink = new LinkLabel()
            {
                AutoSize = true,
                Anchor   = AnchorStyles.Right,
                Text     = Properties.Resources.QueueClearAll,
                TabStop  = true,
                Enabled  = false,
            };
            ClearAllLink.LinkClicked += (sender, e) => ClearAll?.Invoke();
            ClearAllLink.KeepLinkReadable();
            HideButton = new Button()
            {
                AutoSize                = true,
                AutoSizeMode            = AutoSizeMode.GrowAndShrink,
                Anchor                  = AnchorStyles.Right,
                Text                    = Properties.Resources.QueueHide,
                AccessibleName          = Properties.Resources.QueueHide,
                UseVisualStyleBackColor = true,
                Visible                 = false,
            };
            HideButton.Click += (sender, e) => HideQueue?.Invoke();
            StylePlainButton(HideButton);

            IconColumn = new DataGridViewImageColumn()
            {
                ImageLayout = DataGridViewImageCellLayout.Normal,
                Visible     = false,
            };
            IconColumn.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            // CWAN fork: not a Fill column. Windows throws if a row's height is set while
            // it sizes one, so SetRowHeights sets this width itself
            TextColumn = new DataGridViewTextBoxColumn();
            UndoColumn = new DataGridViewTextBoxColumn();
            List = new DataGridView()
            {
                Dock                        = DockStyle.Fill,
                ReadOnly                    = true,
                ColumnHeadersVisible        = false,
                RowHeadersVisible           = false,
                CellBorderStyle             = DataGridViewCellBorderStyle.None,
                BorderStyle                 = BorderStyle.None,
                BackgroundColor             = SystemColors.Window,
                SelectionMode               = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect                 = false,
                StandardTab                 = true,
                ScrollBars                  = ScrollBars.Vertical,
                AllowUserToAddRows          = false,
                AllowUserToDeleteRows       = false,
                AllowUserToResizeRows       = false,
                AllowUserToResizeColumns    = false,
                AutoSizeRowsMode            = DataGridViewAutoSizeRowsMode.None,
                TabIndex                    = 0,
                AccessibleName              = Properties.Resources.QueueTitle,
            };
            List.Columns.AddRange(IconColumn, TextColumn, UndoColumn);
            // Reduce the grid's flickering
            List.GetType()
                .GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.SetValue(List, true, null);
            List.CellPainting        += List_CellPainting;
            List.CellFormatting      += List_CellFormatting;
            List.CellClick           += List_CellClick;
            List.SizeChanged         += (sender, e) => SetRowHeights();
            List.GotFocus            += (sender, e) => List.Invalidate();
            List.LostFocus           += (sender, e) => List.Invalidate();

            EmptyLabel = new Label()
            {
                Dock    = DockStyle.Fill,
                Text    = Properties.Resources.QueueEmpty,
                Visible = true,
            };
            ConflictLabel = new Label()
            {
                AutoSize    = true,
                Dock        = DockStyle.Fill,
                UseMnemonic = false,
                Visible     = false,
            };
            InfoLabel = new Label()
            {
                AutoSize    = true,
                Dock        = DockStyle.Fill,
                UseMnemonic = false,
            };
            ApplyButton = new Button()
            {
                AutoSize       = true,
                Dock           = DockStyle.Fill,
                Text           = Properties.Resources.QueueApply,
                AccessibleName = Properties.Resources.QueueApply,
                // First in the tab order, so the keyboard doesn't arrive at "Clear all"
                TabIndex       = 0,
            };
            ApplyButton.Click += (sender, e) => Apply?.Invoke();

            var header = new TableLayoutPanel()
            {
                AutoSize     = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock         = DockStyle.Fill,
                ColumnCount  = 3,
                RowCount     = 1,
                Margin       = new Padding(0),
                TabIndex     = 2,
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            header.Controls.Add(TitleLabel,   0, 0);
            header.Controls.Add(ClearAllLink, 1, 0);
            header.Controls.Add(HideButton,   2, 0);

            var middle = new Panel()
            {
                Dock     = DockStyle.Fill,
                Margin   = new Padding(0),
                TabIndex = 1,
            };
            middle.Controls.Add(List);
            middle.Controls.Add(EmptyLabel);

            Table = new TableLayoutPanel()
            {
                Dock        = DockStyle.Fill,
                ColumnCount = 1,
                RowCount    = 5,
            };
            Table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Table.Controls.Add(header,        0, 0);
            Table.Controls.Add(middle,        0, 1);
            Table.Controls.Add(ConflictLabel, 0, 2);
            Table.Controls.Add(InfoLabel,     0, 3);
            Table.Controls.Add(ApplyButton,   0, 4);
            Controls.Add(Table);

            ClearAllLink.ScaleFontsNoHandle();
            HideButton.ScaleFontsNoHandle();
            List.ScaleFontsNoHandle();
            EmptyLabel.ScaleFontsNoHandle();
            ConflictLabel.ScaleFontsNoHandle();
            InfoLabel.ScaleFontsNoHandle();
            ApplyButton.ScaleFontsNoHandle();
            TitleLabel.Font = new Font(TitleLabel.Font.FontFamily, TitleLabel.Font.Size * 1.2f,
                                       FontStyle.Bold);
            TitleLabel.ScaleFontsNoHandle();
            ClearAllLink.KeepLinkReadable();
            SetApplyEnabled(false);
            InfoLabel.Text = Properties.Resources.QueueNothingYet;
        }

        /// <summary>Milliseconds, for telling a double click on Undo</summary>
        internal Func<long> Clock = () => DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond;

        public event Action<ModChange>? Undo;
        public event Action?            ClearAll;
        public event Action?            Apply;
        public event Action?            HideQueue;

        /// <summary>The mod list's icon of a mod, or null</summary>
        [System.ComponentModel.DesignerSerializationVisibility(
            System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Func<string, Image?>? IconSource { get; set; }

        /// <summary>Size of the mod list's icons</summary>
        [System.ComponentModel.DesignerSerializationVisibility(
            System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public int IconSize
        {
            get => iconSize;
            set
            {
                if (iconSize != value)
                {
                    iconSize  = value;
                    blankIcon = null;
                    ApplyScale(scale);
                }
            }
        }

        [System.ComponentModel.DesignerSerializationVisibility(
            System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool ShowIcons
        {
            get => showIcons;
            set
            {
                if (showIcons != value)
                {
                    showIcons          = value;
                    IconColumn.Visible = value;
                    SetRowHeights();
                }
            }
        }

        /// <summary>The window is too narrow to keep the queue, so it can be hidden</summary>
        [System.ComponentModel.DesignerSerializationVisibility(
            System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Narrow
        {
            set
            {
                narrow             = value;
                HideButton.Visible = value;
            }
        }

        public void RefreshIcons()
        {
            if (IconColumn.Visible && List.Rows.Count > 0)
            {
                List.InvalidateColumn(IconColumn.Index);
            }
        }

        /// <summary>Where the focus goes when the queue is asked for</summary>
        public void FocusFirst()
        {
            if (ApplyButton.Enabled && ApplyButton.Visible)
            {
                ApplyButton.Focus();
            }
            else
            {
                FocusList();
            }
        }

        public void FocusList()
        {
            if (List.Visible)
            {
                List.Focus();
            }
            else
            {
                Focus();
            }
        }

        public new void Load(QueueModel model)
        {
            var at = List.CurrentCell?.RowIndex ?? -1;
            Table.SuspendLayout();
            var count = model.Own.Count;
            TitleLabel.Text = count > 0 ? string.Format(Properties.Resources.QueueTitleCount, count)
                                        : Properties.Resources.QueueTitle;
            List.Rows.Clear();
            foreach (var row in model.Own)
            {
                AddRow(row);
            }
            if (model.Along.Count > 0)
            {
                AddRow(null);
                foreach (var row in model.Along)
                {
                    AddRow(row);
                }
            }
            var empty = List.Rows.Count == 0;
            List.Visible         = !empty;
            EmptyLabel.Visible   = empty;
            ClearAllLink.Enabled = !empty;

            ConflictLabel.ForeColor = ConflictColor;
            ConflictLabel.Text = string.Join(Environment.NewLine,
                                             new string[] { Properties.Resources.QueueConflict }
                                                 .Concat(model.OtherConflicts));
            ConflictLabel.Visible = model.HasConflicts;

            var info = new List<string>();
            if (model.DownloadBytes > 0)
            {
                info.Add(string.Format(Properties.Resources.QueueDownload,
                                       CkanModule.FmtSize(model.DownloadBytes)));
            }
            info.Add(Properties.Resources.QueueNothingYet);
            if (model.Deletes)
            {
                info.Add(Properties.Resources.QueueCloseGame);
            }
            InfoLabel.Text = string.Join(Environment.NewLine, info);
            SetApplyEnabled(model.CanApply);
            Table.ResumeLayout(true);
            SetRowHeights();

            if (at >= 0 && !empty)
            {
                var index = Math.Min(at, List.Rows.Count - 1);
                if (List.Rows[index].Tag == null)
                {
                    index = Math.Min(index + 1, List.Rows.Count - 1);
                }
                List.CurrentCell = List.Rows[index].Cells[TextColumn.Index];
            }
        }

        public void ApplyScale(float s)
        {
            scale = s;
            int Px(float size) => (int)Math.Round(size * s);

            Padding = new Padding(1 + Px(6), Px(6), Px(6), Px(6));
            TitleLabel.Margin    = new Padding(0, 0, Px(6), Px(4));
            ClearAllLink.Margin  = new Padding(Px(3), 0, 0, Px(4));
            HideButton.Margin    = new Padding(Px(8), 0, 0, Px(4));
            ConflictLabel.Margin = new Padding(0, Px(4), 0, 0);
            InfoLabel.Margin     = new Padding(0, Px(4), 0, Px(4));
            ApplyButton.Margin   = new Padding(0);
            ApplyButton.MinimumSize = new Size(0, ApplyButton.Font.Height + Px(16));

            var font       = ListFont;
            var undoWidth  = new string[] { Properties.Resources.QueueUndo, Properties.Resources.QueueKeep }
                                 .Max(text => TextRenderer.MeasureText(text, font).Width);
            UndoColumn.Width = undoWidth + Px(20) + (2 * Px(4));
            IconColumn.Width = iconSize + 8;

            WrapLabels();
            SetRowHeights();
        }

        /// <returns>Height of a row whose text is that wide</returns>
        internal int RowHeightFor(QueueRow row, int textWidth)
            => PartsHeight(Parts(row), textWidth) + (int)Math.Round(10 * scale);

        private int PartsHeight(IEnumerable<Part> parts, int textWidth)
            => parts.Sum(part => Measure(part, textWidth));

        private static int Measure(Part part, int textWidth)
            => TextRenderer.MeasureText(part.Text, part.Font,
                                        new Size(Math.Max(1, textWidth), int.MaxValue),
                                        textFlags)
                           .Height;

        private readonly struct Part
        {
            public Part(string text, Font font, Color color)
            {
                Text  = text;
                Font  = font;
                Color = color;
            }

            public readonly string Text;
            public readonly Font   Font;
            public readonly Color  Color;
        }

        /// <summary>
        /// The lines of a row, for painting it and for measuring it
        /// </summary>
        private IEnumerable<Part> Parts(QueueRow? row)
        {
            var font = ListFont;
            if (row == null)
            {
                yield return new Part(Properties.Resources.QueueComeAlong, BoldFont,
                                      SystemColors.WindowText);
                yield break;
            }
            yield return new Part(row.Name,   BoldFont, SystemColors.WindowText);
            yield return new Part(row.Action, font,     SystemColors.WindowText);
            if (row.Detail != null)
            {
                yield return new Part(row.Detail, font, SystemColors.GrayText);
            }
            if (row.Conflict != null)
            {
                yield return new Part(row.Conflict, font, ConflictColor);
            }
        }

        internal static Color ConflictColor => Util.DarkColors ? Color.FromArgb(0xFF, 0x8A, 0x8A)
                                                               : Color.FromArgb(0xB0, 0x00, 0x20);

        /// <summary>
        /// CWAN fork: red text. Plain red can't be read on a dark window, and is too faint on
        /// a light grey one.
        /// </summary>
        internal static Color ErrorColor => ConflictColor;

        private Font ListFont => List.DefaultCellStyle.Font ?? List.Font;

        private Font BoldFont
        {
            get
            {
                if (boldFont == null || !Equals(boldOf, ListFont))
                {
                    boldFont?.Dispose();
                    boldOf   = ListFont;
                    boldFont = new Font(boldOf, FontStyle.Bold);
                }
                return boldFont;
            }
        }

        private void AddRow(QueueRow? row)
        {
            var gridRow = new QueueGridRow(row == null
                              ? Properties.Resources.QueueComeAlong
                              : string.Join(", ", Parts(row).Select(p => p.Text)))
            {
                Tag = row,
            };
            gridRow.Cells.AddRange(
                new DataGridViewImageCell(),
                new DataGridViewTextBoxCell()
                {
                    Value       = "",
                    ToolTipText = string.Join(Environment.NewLine, Parts(row).Select(p => p.Text)),
                },
                new DataGridViewTextBoxCell() { Value = "" });
            List.Rows.Add(gridRow);
        }

        private int TextWidth => TextWidthIn(TextColumn.Width);

        private int TextWidthIn(int columnWidth) => columnWidth - (2 * (int)Math.Round(4 * scale));

        private int HeightOf(DataGridViewRow gridRow, int columnWidth)
        {
            var height = PartsHeight(Parts(gridRow.Tag as QueueRow), TextWidthIn(columnWidth))
                         + (int)Math.Round(10 * scale);
            return showIcons ? Math.Max(height, iconSize + 4) : height;
        }

        private void SetRowHeights()
        {
            if (settingHeights)
            {
                return;
            }
            settingHeights = true;
            try
            {
                var rows  = List.Rows.Cast<DataGridViewRow>().ToList();
                var width = List.ClientSize.Width - UndoColumn.Width
                                                  - (showIcons ? IconColumn.Width : 0);
                var heights = rows.Select(r => HeightOf(r, width)).ToList();
                if (heights.Sum() > List.ClientSize.Height)
                {
                    // The scroll bar takes its width from the text
                    width  -= SystemInformation.VerticalScrollBarWidth;
                    heights = rows.Select(r => HeightOf(r, width)).ToList();
                }
                width = Math.Max(TextColumn.MinimumWidth, width);
                if (TextColumn.Width != width)
                {
                    TextColumn.Width = width;
                }
                for (var i = 0; i < rows.Count; ++i)
                {
                    if (rows[i].Height != heights[i])
                    {
                        rows[i].Height = heights[i];
                    }
                }
            }
            finally
            {
                settingHeights = false;
            }
        }

        private void WrapLabels()
        {
            // Labels keep an old MaximumSize, so set it again for each width
            var width = Math.Max(1, ClientSize.Width - Padding.Horizontal);
            ConflictLabel.MaximumSize = new Size(width, 0);
            InfoLabel.MaximumSize     = new Size(width, 0);
            // In a low window the button matters more
            InfoLabel.Visible = Height >= 260 * scale;
        }

        private void SetApplyEnabled(bool enabled)
        {
            ApplyButton.Enabled = enabled;
            StyleApplyButton(ApplyButton);
        }

        /// <summary>CWAN fork: a themed button stays light on a dark window where the theme has no dark look</summary>
        internal static void StylePlainButton(Button button)
        {
            if (Util.DarkColors)
            {
                // Give up any colour it had, or a disabled Apply button would stay blue
                button.UseVisualStyleBackColor = true;
                DarkTheme.Flatten(button);
            }
        }

        /// <summary>Blue while it can be pressed. Grey text on blue can't be read.</summary>
        internal static readonly Color ApplyBack = Color.FromArgb(0x1D, 0x5C, 0xB8);

        internal static void StyleApplyButton(Button button)
        {
            if (button.Enabled)
            {
                button.FlatStyle = FlatStyle.Flat;
                button.BackColor = ApplyBack;
                button.ForeColor = Color.White;
            }
            else if (Util.DarkColors)
            {
                StylePlainButton(button);
            }
            else
            {
                button.FlatStyle = FlatStyle.Standard;
                button.ResetBackColor();
                button.ResetForeColor();
                button.UseVisualStyleBackColor = true;
            }
        }

        private void List_CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.ColumnIndex == IconColumn.Index && e.RowIndex >= 0 && e.RowIndex < List.Rows.Count)
            {
                // Mono draws a red cross for a null image
                e.Value = (List.Rows[e.RowIndex].Tag is QueueRow row
                              ? IconSource?.Invoke(row.Identifier)
                              : null)
                          ?? (blankIcon ??= ModMediaImages.Blank(iconSize, iconSize));
                e.FormattingApplied = true;
            }
        }

        private void List_CellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.Graphics == null || e.CellStyle == null)
            {
                return;
            }
            var row      = List.Rows[e.RowIndex].Tag as QueueRow;
            // Only show the selection while the keyboard is in the list
            var selected = row != null && List.Focused
                           && (e.State & DataGridViewElementStates.Selected) != 0;
            // CWAN fork: filled here, as Mono's PaintBackground leaves the selection colour out
            using (var brush = new SolidBrush(selected ? e.CellStyle.SelectionBackColor
                                                       : e.CellStyle.BackColor))
            {
                e.Graphics.FillRectangle(brush, e.CellBounds);
            }
            int Px(float size) => (int)Math.Round(size * scale);
            if (e.ColumnIndex == IconColumn.Index)
            {
                e.PaintContent(e.CellBounds);
            }
            else if (e.ColumnIndex == TextColumn.Index)
            {
                var y = e.CellBounds.Top + Px(5);
                foreach (var part in Parts(row))
                {
                    var height = Measure(part, TextWidth);
                    TextRenderer.DrawText(e.Graphics, part.Text, part.Font,
                                          new Rectangle(e.CellBounds.Left + Px(4), y,
                                                        TextWidth, height),
                                          selected ? e.CellStyle.SelectionForeColor : part.Color,
                                          textFlags);
                    y += height;
                }
            }
            else if (row?.UndoChange is ModChange change)
            {
                var height = Math.Min(e.CellBounds.Height, ListFont.Height + Px(8));
                var button = new Rectangle(e.CellBounds.Left + Px(4),
                                           e.CellBounds.Top + ((e.CellBounds.Height - height) / 2),
                                           e.CellBounds.Width - (2 * Px(4)),
                                           height);
                e.Graphics.FillRectangle(Util.DarkColors ? SystemBrushes.Control : Brushes.White, button);
                ControlPaint.DrawBorder(e.Graphics, button, SystemColors.ControlDark,
                                        ButtonBorderStyle.Solid);
                TextRenderer.DrawText(e.Graphics, UndoText(change), ListFont, button,
                                      Util.DarkColors ? SystemColors.ControlText : Color.Black,
                                      TextFormatFlags.SingleLine
                                      | TextFormatFlags.HorizontalCenter
                                      | TextFormatFlags.VerticalCenter
                                      | TextFormatFlags.NoPrefix);
            }
            e.Handled = true;
        }

        private static string UndoText(ModChange change)
            => change.IsAutoRemoval ? Properties.Resources.QueueKeep
                                    : Properties.Resources.QueueUndo;

        private void List_CellClick(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.ColumnIndex == UndoColumn.Index)
            {
                UndoClicked(e.RowIndex);
            }
        }

        /// <summary>A click on a row's Undo button</summary>
        /// <returns>true if the row's change will be undone</returns>
        internal bool UndoClicked(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= List.Rows.Count
                || List.Rows[rowIndex].Tag is not QueueRow { UndoChange: ModChange change })
            {
                return false;
            }
            var now = Clock();
            // CWAN fork: Windows sends no CellClick for the second click of a double click,
            // but Mono does, and by then the row below is under the pointer
            if (undoPending || now - lastUndoClick < SystemInformation.DoubleClickTime)
            {
                return false;
            }
            lastUndoClick = now;
            undoPending = true;
            // Undoing rebuilds the rows, which the grid doesn't like in the middle of a click
            BeginInvoke((Action)(() => { undoPending = false; Undo?.Invoke(change); }));
            return true;
        }

        /// <returns>true if the key was for the queue</returns>
        internal bool HandleKey(Keys key)
        {
            if (key == Keys.Escape && narrow)
            {
                HideQueue?.Invoke();
                return true;
            }
            // CWAN fork: Mono's LinkLabel keeps Tab to itself, so the focus never left Clear all
            if (Platform.IsMono && ClearAllLink.Focused && key is Keys.Tab or (Keys.Tab | Keys.Shift))
            {
                SelectNextControl(ClearAllLink, key == Keys.Tab, true, true, true);
                return true;
            }
            if (List.Focused && key is Keys.Delete or Keys.Space or Keys.Enter)
            {
                UndoCurrent();
                return true;
            }
            return false;
        }

        /// <summary>Undo the selected row, if it can be</summary>
        internal void UndoCurrent()
        {
            if (List.CurrentCell is { RowIndex: >= 0 and var index }
                && List.Rows[index].Tag is QueueRow { UndoChange: ModChange change })
            {
                Undo?.Invoke(change);
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            => HandleKey(keyData) || base.ProcessCmdKey(ref msg, keyData);

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.DrawLine(SystemPens.ControlDark, 0, 0, 0, Height);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            // Table is null while the base constructor sizes itself
            if (Table != null)
            {
                WrapLabels();
                SetRowHeights();
                Invalidate();
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyScale(Util.ScaleOf(this) * Util.TextScaleFactor);
        }

        #if NET5_0_OR_GREATER
        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            ApplyScale(Util.ScaleOf(this) * Util.TextScaleFactor);
        }
        #endif

        private const TextFormatFlags textFlags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

        internal readonly Label                     TitleLabel;
        internal readonly LinkLabel                 ClearAllLink;
        internal readonly Button                    HideButton;
        internal readonly DataGridView              List;
        internal readonly Label                     EmptyLabel;
        internal readonly Label                     ConflictLabel;
        internal readonly Label                     InfoLabel;
        internal readonly Button                    ApplyButton;
        private  readonly TableLayoutPanel          Table;
        private  readonly DataGridViewImageColumn   IconColumn;
        private  readonly DataGridViewTextBoxColumn TextColumn;
        private  readonly DataGridViewTextBoxColumn UndoColumn;

        private float  scale    = 1;
        private int    iconSize = 20;
        private bool   showIcons;
        private bool   narrow;
        private bool   settingHeights;
        private bool   undoPending;
        private long   lastUndoClick = long.MinValue / 2;
        private Image? blankIcon;
        private Font?  boldFont;
        private Font?  boldOf;

        /// <summary>A row that screen readers can tell apart</summary>
        private class QueueGridRow : DataGridViewRow
        {
            public QueueGridRow()
            {
            }

            public QueueGridRow(string name)
            {
                accessibleName = name;
            }

            protected override AccessibleObject CreateAccessibilityInstance()
                => new NamedRow(this, accessibleName);

            public override object Clone()
            {
                var row = (QueueGridRow)base.Clone();
                row.accessibleName = accessibleName;
                return row;
            }

            private string accessibleName = "";

            private class NamedRow : DataGridViewRowAccessibleObject
            {
                public NamedRow(DataGridViewRow owner, string name)
                    : base(owner)
                {
                    this.name = name;
                }

                public override string Name => name;

                private readonly string name;
            }
        }
    }
}
