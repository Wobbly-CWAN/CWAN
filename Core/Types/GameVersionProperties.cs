using System.Collections.Generic;
using System.Linq;

using Newtonsoft.Json.Linq;

namespace CKAN
{
    /// <summary>
    /// Names of the metadata properties for a module's game version compatibility.
    /// Spec v1.37 renamed them from ksp_version* to game_version*.
    /// The old names are still read as aliases of the new ones, but only the new names are written.
    /// A module must not use both names of the same property.
    /// </summary>
    public static class GameVersionProperties
    {
        public const string Version = "game_version";
        public const string Min     = "game_version_min";
        public const string Max     = "game_version_max";
        public const string Strict  = "game_version_strict";

        public const string OldVersion = "ksp_version";
        public const string OldMin     = "ksp_version_min";
        public const string OldMax     = "ksp_version_max";
        public const string OldStrict  = "ksp_version_strict";

        /// <summary>
        /// The pre-v1.37 names, mapped to the names that replaced them
        /// </summary>
        public static readonly IReadOnlyDictionary<string, string> Aliases =
            new Dictionary<string, string>
            {
                { OldVersion, Version },
                { OldMin,     Min     },
                { OldMax,     Max     },
                { OldStrict,  Strict  },
            };

        /// <summary>
        /// The current names: game_version, game_version_min, game_version_max, game_version_strict
        /// </summary>
        public static readonly string[] Names = Aliases.Values.ToArray();

        /// <summary>
        /// Get the current name of a property
        /// </summary>
        /// <param name="name">A property name, possibly a pre-v1.37 alias</param>
        /// <returns>The name that replaced name if it's an alias, otherwise name</returns>
        public static string CurrentName(string name)
            => Aliases.TryGetValue(name, out string? current) ? current : name;

        /// <summary>
        /// Rename the pre-v1.37 properties in a module's metadata to their current names,
        /// in place and keeping their position
        /// </summary>
        /// <param name="json">The module's metadata</param>
        /// <exception cref="BadMetadataKraken">Both names of a property are present</exception>
        public static void Normalize(JObject json)
        {
            foreach ((string oldName, string newName) in Aliases)
            {
                if (json.Property(oldName) is JProperty oldProp)
                {
                    if (json.ContainsKey(newName))
                    {
                        throw new BadMetadataKraken(null, BothNamesMessage(oldName, newName));
                    }
                    oldProp.Replace(new JProperty(newName, oldProp.Value));
                }
            }
        }

        /// <summary>
        /// Rename the pre-v1.37 properties in a set of metadata properties to their current names
        /// </summary>
        /// <param name="properties">Metadata properties, such as a netkan override stanza</param>
        /// <exception cref="BadMetadataKraken">Both names of a property are present</exception>
        public static void Normalize(IDictionary<string, JToken> properties)
        {
            foreach ((string oldName, string newName) in Aliases)
            {
                if (properties.TryGetValue(oldName, out JToken? val))
                {
                    if (properties.ContainsKey(newName))
                    {
                        throw new BadMetadataKraken(null, BothNamesMessage(oldName, newName));
                    }
                    properties.Remove(oldName);
                    properties.Add(newName, val);
                }
            }
        }

        /// <summary>
        /// Check whether a module's metadata uses any of the current names
        /// </summary>
        /// <param name="json">The module's metadata</param>
        /// <returns>true if game_version, game_version_min, game_version_max or game_version_strict is present</returns>
        public static bool HasCurrentNames(JObject json)
            => Names.Any(json.ContainsKey);

        /// <summary>
        /// Error message for a module that uses both names of a property
        /// </summary>
        /// <param name="oldName">The pre-v1.37 name</param>
        /// <param name="newName">The current name</param>
        /// <returns>The message</returns>
        public static string BothNamesMessage(string oldName, string newName)
            => string.Format(Properties.Resources.GameVersionPropertiesBothNames, oldName, newName);
    }
}
