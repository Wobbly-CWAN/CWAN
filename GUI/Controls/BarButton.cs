using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: a button of a WrapBar, with a picture that follows the font,
    /// possibly a menu, and colours for a chosen tab or for something to do
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public class BarButton : DropdownMenuButton
    {
        public BarButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 1;
            UseMnemonic = false;
            this.ScaleFontsNoHandle();
            UpdateColors();
        }

        /// <summary>The picture, at any size</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Image? Glyph
        {
            get => glyph;
            set
            {
                glyph = value;
                DrawGlyph();
            }
        }

        /// <summary>A chosen tab</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool Selected
        {
            get => selected;
            set
            {
                selected = value;
                if (AccessibleRole == AccessibleRole.PageTab)
                {
                    AccessibleDescription = value ? "selected" : "";
                }
                UpdateColors();
            }
        }

        /// <summary>The background when enabled and not selected</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color? Accent
        {
            get => accent;
            set
            {
                accent = value;
                UpdateColors();
            }
        }

        /// <summary>The text on the accent, if not black</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color? AccentFore
        {
            get => accentFore;
            set
            {
                accentFore = value;
                UpdateColors();
            }
        }

        /// <summary>Nothing but the menu's triangle</summary>
        [DefaultValue(false)]
        public bool ArrowOnly { get; set; }

        internal void ApplyScale(float s)
        {
            scale = s;
            DrawGlyph();
        }

        internal Size Measure()
        {
            var height = Font.Height + (int)(12 * scale);
            if (ArrowOnly)
            {
                return new Size((int)(22 * scale), height);
            }
            var width = Text.Length > 0
                            ? TextRenderer.MeasureText(Text, Font, Size.Empty,
                                                       TextFormatFlags.NoPrefix).Width
                            : 0;
            if (Image != null)
            {
                width += Image.Width + (width > 0 ? (int)(6 * scale) : 0);
            }
            width += (int)(16 * scale) + (Menu != null ? (int)(14 * scale) : 0);
            return new Size(width, height);
        }

        private void DrawGlyph()
        {
            var old = Image;
            if (glyph == null)
            {
                Image = null;
            }
            else
            {
                var side   = (int)Math.Round(Font.Height * 1.2);
                var bitmap = new Bitmap(side, side);
                using (var g = Graphics.FromImage(bitmap))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(glyph, 0, 0, side, side);
                }
                Image             = bitmap;
                TextImageRelation = TextImageRelation.ImageBeforeText;
            }
            old?.Dispose();
        }

        private void UpdateColors()
        {
            UseVisualStyleBackColor = false;
            if (Enabled && selected)
            {
                var dark  = Util.DarkColors;
                BackColor = dark ? UpdateButtonCell.queuedDarkBorder : UpdateButtonCell.queuedBack;
                ForeColor = dark ? Color.Black : Color.White;
                FlatAppearance.BorderColor = BackColor;
            }
            else if (Enabled && accent is Color back)
            {
                BackColor = back;
                ForeColor = accentFore ?? Color.Black;
                FlatAppearance.BorderColor = accentFore == null ? UpdateButtonCell.updateBorder : back;
            }
            else
            {
                BackColor = SystemColors.Control;
                ForeColor = SystemColors.ControlText;
                FlatAppearance.BorderColor = SystemColors.ControlDark;
            }
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            UpdateColors();
        }

        // Down arrow would move the focus instead of reaching OnKeyDown
        protected override bool IsInputKey(Keys keyData)
            => (Menu != null && keyData == Keys.Down) || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs kevent)
        {
            base.OnKeyDown(kevent);
            if (Menu != null && kevent.KeyData == Keys.Down)
            {
                kevent.Handled = true;
                Menu.Show(this, new Point(0, Height));
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Image?.Dispose();
            }
            base.Dispose(disposing);
        }

        private float  scale = 1;
        private Image? glyph;
        private bool   selected;
        private Color? accent;
        private Color? accentFore;
    }
}
