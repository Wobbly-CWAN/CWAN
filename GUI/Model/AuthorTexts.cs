using System.Collections.Generic;
using System.Linq;

namespace CKAN.GUI
{
    /// <summary>CWAN fork: the line that credits a mod's authors, as on the web site</summary>
    public static class AuthorTexts
    {
        /// <returns>"by A", "by A and B", "by A, B and C" or "" if nobody is named</returns>
        public static string ByLine(IEnumerable<string>? authors)
        {
            var names = (authors ?? Enumerable.Empty<string>())
                        .Select(a => a?.Trim() ?? "")
                        .Where(a => a.Length > 0)
                        .ToList();
            if (names.Count == 0)
            {
                return "";
            }
            var all = names.Count == 1
                          ? names[0]
                          : string.Format(Properties.Resources.ModByAnd,
                                          string.Join(", ", names.Take(names.Count - 1)),
                                          names[names.Count - 1]);
            return string.Format(Properties.Resources.ModBy, all);
        }
    }
}
