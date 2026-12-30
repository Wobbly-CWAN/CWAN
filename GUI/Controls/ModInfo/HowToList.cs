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
    /// CWAN fork: a mod's "How to use it" as a numbered list. Text between backticks is
    /// typed, and shows in the fixed-width font.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    internal sealed class HowToList : Control
    {
        public HowToList()
        {
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw
                     | ControlStyles.SupportsTransparentBackColor, true);
            TabStop        = false;
            AccessibleRole = AccessibleRole.StaticText;
            Height         = 0;
        }

        /// <summary>The steps, or nothing to hide the list</summary>
        public void Show(string heading, IReadOnlyList<string>? steps)
        {
            this.heading = heading;
            this.steps   = steps ?? Array.Empty<string>();
            AccessibleName = Text = this.steps.Count == 0
                ? ""
                : string.Join(Environment.NewLine,
                              this.steps.Select((s, i) => $"{i + 1}. {s.Replace("`", "")}")
                                        .Prepend(heading));
            Visible = this.steps.Count > 0;
            Fit();
            Invalidate();
        }

        /// <summary>As tall as the steps need at this width</summary>
        /// <returns>true if the height changed</returns>
        public bool Fit()
        {
            var height = steps.Count == 0 ? 0 : Arrange(Width).height;
            if (height == Height)
            {
                return false;
            }
            Height = height;
            return true;
        }

        /// <summary>A word and where it goes</summary>
        internal readonly struct Piece
        {
            public Piece(string text, Font font, Point at)
            {
                Text = text;
                Font = font;
                At   = at;
            }

            public readonly string Text;
            public readonly Font   Font;
            public readonly Point  At;
        }

        internal (IReadOnlyList<Piece> pieces, int height) Arrange(int width)
        {
            fixedFont ??= new Font(FontFamily.GenericMonospace, Font.Size, Font.Style);
            headingFont ??= new Font(Font, FontStyle.Bold);
            var pieces = new List<Piece>();
            var line   = Math.Max(Font.Height, fixedFont.Height);
            pieces.Add(new Piece(heading, headingFont, Point.Empty));
            var y      = line + (line / 4);
            var indent = Measure($"{Math.Max(9, steps.Count)}. ", Font) + Measure("0", Font);
            for (int i = 0; i < steps.Count; ++i)
            {
                pieces.Add(new Piece($"{i + 1}.", Font, new Point(0, y)));
                var x = indent;
                foreach (var (words, space) in Words(steps[i]))
                {
                    var gap  = x > indent && space ? Measure("a a", Font) - Measure("aa", Font) : 0;
                    var wide = words.Sum(w => Measure(w.text, w.typed ? fixedFont : Font));
                    // A web address or such can be wider than a whole line, then it's split
                    var split = wide > width - indent;
                    if (x > indent && x + gap + wide > width)
                    {
                        x   = indent;
                        y  += line;
                        gap = 0;
                    }
                    x += gap;
                    foreach (var (text, typed) in words)
                    {
                        var font = typed ? fixedFont : Font;
                        var rest = text;
                        while (split && rest.Length > 0 && x + Measure(rest, font) > width)
                        {
                            var fits = rest.Length - 1;
                            while (fits > 0 && x + Measure(rest.Substring(0, fits), font) > width)
                            {
                                --fits;
                            }
                            if (fits == 0 && x == indent)
                            {
                                fits = 1;
                            }
                            if (fits > 0)
                            {
                                pieces.Add(new Piece(rest.Substring(0, fits), font, new Point(x, y)));
                                rest = rest.Substring(fits);
                            }
                            x  = indent;
                            y += line;
                        }
                        if (rest.Length > 0)
                        {
                            pieces.Add(new Piece(rest, font, new Point(x, y)));
                            x += Measure(rest, font);
                        }
                    }
                }
                y += line;
            }
            return (pieces, y);
        }

        // The words of a step. One word can be partly typed, as in "`flood`." which
        // must not be broken before the full stop.
        private static IEnumerable<(List<(string text, bool typed)> words, bool space)> Words(string step)
        {
            var word  = new List<(string text, bool typed)>();
            var space = false;
            var parts = step.Split('`');
            for (int p = 0; p < parts.Length; ++p)
            {
                var bits = parts[p].Split(' ');
                for (int b = 0; b < bits.Length; ++b)
                {
                    if (b > 0)
                    {
                        if (word.Count > 0)
                        {
                            yield return (word, space);
                            word = new List<(string text, bool typed)>();
                        }
                        space = true;
                    }
                    if (bits[b].Length > 0)
                    {
                        word.Add((bits[b], p % 2 == 1));
                    }
                }
            }
            if (word.Count > 0)
            {
                yield return (word, space);
            }
        }

        private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix
                                              | TextFormatFlags.SingleLine;

        private static int Measure(string text, Font font)
            => TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), Flags).Width;

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (steps.Count > 0)
            {
                foreach (var piece in Arrange(Width).pieces)
                {
                    TextRenderer.DrawText(e.Graphics, piece.Text, piece.Font, piece.At, ForeColor, Flags);
                }
            }
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            Fit();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            DisposeFonts();
            Fit();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeFonts();
            }
            base.Dispose(disposing);
        }

        private void DisposeFonts()
        {
            fixedFont?.Dispose();
            headingFont?.Dispose();
            fixedFont = headingFont = null;
        }

        private string                heading = "";
        private IReadOnlyList<string> steps   = Array.Empty<string>();
        private Font?                 fixedFont;
        private Font?                 headingFont;
    }
}
