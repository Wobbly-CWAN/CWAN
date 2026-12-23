using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace CKAN
{
    /// <summary>
    /// CWAN fork: a release of this client, such as v1.36.5-cwan.8.
    /// ModuleVersion and SameClientVersion don't know these tags.
    /// </summary>
    public sealed class ClientRelease : IComparable<ClientRelease>
    {
        /// <returns>The release with this tag, or null if this isn't a release tag</returns>
        public static ClientRelease? Parse(string? tag)
        {
            if (tag == null
                || pattern.Match(tag.Trim()) is not { Success: true } match)
            {
                return null;
            }
            var numbers = new int[4];
            for (int i = 0; i < numbers.Length; ++i)
            {
                if (!int.TryParse(match.Groups[i + 1].Value,
                                  NumberStyles.None, CultureInfo.InvariantCulture,
                                  out numbers[i]))
                {
                    return null;
                }
            }
            return new ClientRelease(numbers);
        }

        // Declared before Running, which uses it during static initialization
        private static readonly Regex pattern =
            new Regex(@"^v?(\d+)\.(\d+)\.(\d+)-cwan\.(\d+)$", RegexOptions.CultureInvariant);

        /// <summary>
        /// The release this CWAN was built as, or null in a development build
        /// </summary>
        public static readonly ClientRelease? Running =
            Parse(typeof(ClientRelease).Assembly
                                       .GetCustomAttributes<AssemblyMetadataAttribute>()
                                       .FirstOrDefault(attr => attr.Key == "CwanRelease")
                                       ?.Value);

        public int CompareTo(ClientRelease? other)
            => other == null
                   ? 1
                   : numbers.Zip(other.numbers, (mine, theirs) => mine.CompareTo(theirs))
                            .FirstOrDefault(result => result != 0);

        /// <returns>The tag, with its "v"</returns>
        public override string ToString()
            => $"v{numbers[0]}.{numbers[1]}.{numbers[2]}-cwan.{numbers[3]}";

        private ClientRelease(int[] numbers)
        {
            this.numbers = numbers;
        }

        private readonly int[] numbers;
    }
}
