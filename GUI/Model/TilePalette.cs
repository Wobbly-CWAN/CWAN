using System.Drawing;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the colours of the mod tiles. Built from the Control colours, never from Window:
    /// a dark Mono desktop reports dark Control colours and a white Window.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public sealed class TilePalette
    {
        public Color Page            { get; private set; }
        public Color Card            { get; private set; }
        public Color CardBorder      { get; private set; }
        public Color Text            { get; private set; }
        /// <summary>The abstract</summary>
        public Color Dim             { get; private set; }
        public Color Placeholder     { get; private set; }
        public Color PlaceholderText { get; private set; }
        /// <summary>The border of the current tile, and the dragged scroll thumb</summary>
        public Color Current         { get; private set; }

        public Color NeutralBack     { get; private set; }
        public Color NeutralText     { get; private set; }
        public Color UpdateBandBack  { get; private set; }
        public Color UpdateBandText  { get; private set; }
        public Color QueuedBandBack  { get; private set; }
        public Color QueuedBandText  { get; private set; }
        public Color ConflictBack    { get; private set; }
        public Color ConflictText    { get; private set; }
        /// <summary>A border around every band, in high contrast only</summary>
        public Color? BandBorder     { get; private set; }

        public Color InstallBack     { get; private set; }
        public Color InstallText     { get; private set; }
        public Color UpdateBack      { get; private set; }
        public Color UpdateBorder    { get; private set; }
        public Color UpdateText      { get; private set; }
        public Color PlainBack       { get; private set; }
        public Color PlainBorder     { get; private set; }
        public Color PlainText       { get; private set; }
        public Color PlainHot        { get; private set; }
        public Color PlainPressed    { get; private set; }

        /// <summary>The tag that says which edition of the game an entry is for</summary>
        public Color EditionBack     { get; private set; }
        public Color EditionText     { get; private set; }

        public Color Thumb           { get; private set; }
        public Color ThumbHot        { get; private set; }

        public static TilePalette From(Color control, Color controlText, bool highContrast,
                                       Color window, Color windowText,
                                       Color highlight, Color highlightText)
        {
            if (highContrast)
            {
                return new TilePalette()
                {
                    Page = control, Card = window, CardBorder = windowText,
                    Text = windowText, Dim = windowText,
                    Placeholder = window, PlaceholderText = windowText,
                    Current = highlight,
                    NeutralBack = window, NeutralText = windowText,
                    UpdateBandBack = window, UpdateBandText = windowText,
                    QueuedBandBack = window, QueuedBandText = windowText,
                    ConflictBack = window, ConflictText = windowText,
                    BandBorder = windowText,
                    InstallBack = highlight, InstallText = highlightText,
                    UpdateBack = highlight, UpdateBorder = windowText, UpdateText = highlightText,
                    PlainBack = window, PlainBorder = windowText, PlainText = windowText,
                    PlainHot = window, PlainPressed = window,
                    EditionBack = window, EditionText = windowText,
                    Thumb = windowText, ThumbHot = highlight,
                };
            }

            var dark = control.GetBrightness() < 0.5f;
            var card = Blend(control, Color.White, dark ? 0.08f : 0.85f);
            var placeholder = Blend(control, controlText, 0.10f);
            return new TilePalette()
            {
                Page            = control,
                Card            = card,
                CardBorder      = Blend(control, controlText, 0.18f),
                Text            = controlText,
                Dim             = Blend(controlText, card, 0.35f),
                Placeholder     = placeholder,
                PlaceholderText = Blend(controlText, card, 0.5f),
                Current         = dark ? UpdateButtonCell.queuedDarkBorder : UpdateButtonCell.queuedBack,
                NeutralBack     = Blend(card, controlText, 0.07f),
                NeutralText     = controlText,
                UpdateBandBack  = dark ? Rgb(0x4A3A10) : Rgb(0xFFF1CC),
                UpdateBandText  = dark ? Rgb(0xFFD875) : Color.Black,
                QueuedBandBack  = dark ? UpdateButtonCell.queuedDarkBorder : UpdateButtonCell.queuedBack,
                QueuedBandText  = dark ? Color.Black : Color.White,
                ConflictBack    = dark ? Rgb(0x4A1F1F) : Rgb(0xFDE7E7),
                ConflictText    = dark ? Rgb(0xFF8A8A) : Rgb(0xB00020),
                BandBorder      = null,
                InstallBack     = QueuePanel.ApplyBack,
                InstallText     = Color.White,
                UpdateBack      = UpdateButtonCell.updateBack,
                UpdateBorder    = UpdateButtonCell.updateBorder,
                UpdateText      = Color.Black,
                PlainBack       = card,
                PlainBorder     = Blend(card, controlText, 0.35f),
                PlainText       = controlText,
                PlainHot        = Blend(card, controlText, 0.08f),
                PlainPressed    = Blend(card, controlText, 0.16f),
                EditionBack     = Blend(card, controlText, 0.12f),
                EditionText     = controlText,
                Thumb           = Blend(control, controlText, 0.35f),
                ThumbHot        = Blend(control, controlText, 0.5f),
            };
        }

        /// <summary>a, moved t of the way to b</summary>
        public static Color Blend(Color a, Color b, float t)
            => Color.FromArgb(Mix(a.R, b.R, t), Mix(a.G, b.G, t), Mix(a.B, b.B, t));

        private static int Mix(int a, int b, float t)
            => (int)System.Math.Round(a + ((b - a) * t));

        private static Color Rgb(int rgb)
            => Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
    }
}
