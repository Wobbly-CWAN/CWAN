using System;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: wraps a text onto two lines with "…", which Mono doesn't do by itself
    /// </summary>
    public static class TileText
    {
        private const string Ellipsis = "…";

        /// <param name="text">What to wrap</param>
        /// <param name="measure">The width of a string</param>
        /// <param name="width">The width of a line</param>
        public static (string First, string Second) TwoLines(string text, Func<string, int> measure, int width)
            => TwoLines(text, measure, width, width);

        /// <summary>The same where the first line is not as wide as the second</summary>
        public static (string First, string Second) TwoLines(string text, Func<string, int> measure,
                                                             int firstWidth, int secondWidth)
        {
            var rest = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            var first = TakeLine(ref rest, measure, firstWidth);
            if (measure(rest) <= secondWidth)
            {
                return (first, rest);
            }
            // Text is left over: the second line ends with "…"
            var second = rest;
            while (second.Length > 0 && measure(second + Ellipsis) > secondWidth)
            {
                var space = second.LastIndexOf(' ');
                second = space > 0 ? second.Substring(0, space)
                                   : second.Substring(0, second.Length - 1);
            }
            return (first, second.TrimEnd() + Ellipsis);
        }

        /// <summary>
        /// The text if it fits, else its longest start that fits with "…" after it
        /// </summary>
        public static string OneLine(string text, Func<string, int> measure, int width)
        {
            if (measure(text) <= width)
            {
                return text;
            }
            var low  = 0;
            var high = text.Length - 1;
            while (low < high)
            {
                var mid = (low + high + 1) / 2;
                if (measure(text.Substring(0, mid).TrimEnd() + Ellipsis) <= width)
                {
                    low = mid;
                }
                else
                {
                    high = mid - 1;
                }
            }
            return text.Substring(0, low).TrimEnd() + Ellipsis;
        }

        /// <summary>Take the words that fit on a line, breaking a word that is wider than the line</summary>
        private static string TakeLine(ref string rest, Func<string, int> measure, int width)
        {
            if (measure(rest) <= width)
            {
                var all = rest;
                rest = "";
                return all;
            }
            var end = 0;
            for (var space = rest.IndexOf(' ');
                 space >= 0 && measure(rest.Substring(0, space)) <= width;
                 space = rest.IndexOf(' ', space + 1))
            {
                end = space;
            }
            if (end == 0)
            {
                end = 1;
                while (end < rest.Length && measure(rest.Substring(0, end + 1)) <= width)
                {
                    ++end;
                }
            }
            var line = rest.Substring(0, end);
            rest = rest.Substring(end).TrimStart();
            return line;
        }
    }
}
