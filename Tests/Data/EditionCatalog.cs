using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Newtonsoft.Json.Linq;

namespace Tests.Data
{
    /// <summary>
    /// CWAN fork: Wobbly Life mods with a twin for each edition, with the dependencies of the
    /// real entries, and packs that accept either. All are metapackages, so nothing is downloaded.
    /// </summary>
    public static class EditionCatalog
    {
        public const string Script    = "WobblyScript";
        public const string Utilities = "WobblyScript-Utilities";

        /// <summary>The identifier of the edition's build</summary>
        public static string For(bool gamePass, string identifier)
            => gamePass ? $"{identifier}-IL2CPP" : identifier;

        /// <summary>The catalog entries</summary>
        public static string[] Mods
            => new bool[] { false, true }.SelectMany(gamePass => new string[]
               {
                   Mod(For(gamePass, "BepInEx"), "5.4", Need(gamePass ? "WobblyLife-IL2CPP"
                                                                      : "WobblyLife-Mono")),
                   Mod(For(gamePass, "ModdingToolkit"), "0.7.2",
                       Need(For(gamePass, "BepInEx"))),
                   Mod(For(gamePass, Script), "1.1",
                       Need(For(gamePass, "BepInEx")), Need(For(gamePass, "ModdingToolkit"))),
                   Mod(For(gamePass, Script), "1.2",
                       Need(For(gamePass, "BepInEx")), Need(For(gamePass, "ModdingToolkit"))),
                   Mod(For(gamePass, Utilities), "1.0",
                       Need(For(gamePass, "ModdingToolkit")), Need(For(gamePass, Script))),
               }).ToArray();

        /// <summary>A dependency on either edition of a mod</summary>
        public static JObject Pair(string identifier, string? minVersion = null)
            => new JObject()
               {
                   { "any_of", new JArray(Need(identifier, minVersion),
                                          Need($"{identifier}-IL2CPP", minVersion)) },
               };

        public static JObject Need(string identifier, string? minVersion = null)
        {
            var need = new JObject() { { "name", identifier } };
            if (minVersion != null)
            {
                need.Add("min_version", minVersion);
            }
            return need;
        }

        public static string Mod(string identifier, string version, params JObject[] depends)
            => Entry(identifier, version, depends, Array.Empty<JObject>());

        public static string Recommending(string identifier, params JObject[] recommends)
            => Entry(identifier, "1.0", Array.Empty<JObject>(), recommends);

        public static string Conflicting(string identifier, params JObject[] conflicts)
            => Entry(identifier, "1.0", Array.Empty<JObject>(), Array.Empty<JObject>(), conflicts);

        /// <summary>The entry, for another game version</summary>
        public static string ForGame(string gameVersion, string entry)
        {
            var json = JObject.Parse(entry);
            json["game_version"] = gameVersion;
            return json.ToString();
        }

        /// <summary>A mod with files of its own. What a metapackage needs never counts as auto-installed</summary>
        public static string WithFiles(string identifier, params JObject[] depends)
        {
            var json = JObject.Parse(Mod(identifier, "1.0", depends));
            json.Remove("kind");
            json.Add("download", $"https://example.com/{identifier}.zip");
            return json.ToString();
        }

        private static string Entry(string identifier, string version,
                                    JObject[] depends, JObject[] recommends,
                                    JObject[]? conflicts = null)
        {
            var json = new JObject()
            {
                { "spec_version", "v1.31" },
                { "identifier",   identifier },
                { "name",         identifier },
                { "abstract",     "A test mod" },
                { "author",       "test" },
                { "license",      "MIT" },
                { "version",      version },
                { "game_version", "1.2" },
                { "kind",         "metapackage" },
            };
            if (depends.Length > 0)
            {
                json.Add("depends", new JArray(depends.Cast<object>().ToArray()));
            }
            if (recommends.Length > 0)
            {
                json.Add("recommends", new JArray(recommends.Cast<object>().ToArray()));
            }
            if (conflicts != null)
            {
                json.Add("conflicts", new JArray(conflicts.Cast<object>().ToArray()));
            }
            return json.ToString();
        }

        /// <summary>Lay out the parts of a game folder that tell the edition apart</summary>
        public static void MakeInstall(string dir, bool gamePass)
        {
            File.WriteAllBytes(Path.Combine(dir, "Wobbly Life.exe"), new byte[1024]);
            File.WriteAllText(Path.Combine(dir, "version.txt"),
                              "STANDALONEWINDOWS64_1.2.0.0-e212af2372d\r\n");
            var managed = Path.Combine(dir, "Wobbly Life_Data", "Managed");
            Directory.CreateDirectory(managed);
            File.WriteAllBytes(gamePass ? Path.Combine(dir, "GameAssembly.dll")
                                        : Path.Combine(managed, "Game.dll"),
                               new byte[16]);
        }
    }
}
