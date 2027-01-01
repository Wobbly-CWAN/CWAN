using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using ICSharpCode.SharpZipLib.Zip;
using Mono.Cecil;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using CKAN;

namespace Tests.Data
{
    /// <summary>
    /// CWAN fork: a local catalog of small mods for both editions of Wobbly Life,
    /// written into a temporary folder as .ckan files and zips
    /// </summary>
    public sealed class GamePassCatalog : IDisposable
    {
        public const string Loader   = "BepInEx-IL2CPP";
        public const string Toolkit  = "ModdingToolkit-IL2CPP";
        public const string TestMod  = "TestMod-IL2CPP";
        public const string LooseMod = "LooseMod-IL2CPP";

        /// <summary>Sorts before the loader, so it's uninstalled while winhttp.dll is still owned</summary>
        public const string EarlyMod = "AEarlyMod-IL2CPP";

        /// <summary>CKAN takes a DLL with a mod's identifier for a hand install of it</summary>
        public const string ManualMod = "ManualMod";

        /// <summary>Comes with a settings file</summary>
        public const string SettingsMod = "SettingsMod-IL2CPP";

        /// <summary>
        /// A script pack: one entry for both editions, needs TestMod of either.
        /// 1.1 drops server/old.lua and adds server/new.lua
        /// </summary>
        public const string Pack = "GameMode-Test";

        /// <param name="testModNeedsLoader">
        /// The oldest loader that TestMod 1.1 accepts, null for any
        /// </param>
        public GamePassCatalog(string? testModNeedsLoader = null)
        {
            foreach (var v in new[] { "6.0.0-be.1", "6.0.0-be.2" })
            {
                Add(Loader, v, "WobblyLife-IL2CPP",
                    new JArray(Stanza("file", "winhttp.dll",         "GameRoot"),
                               Stanza("file", "doorstop_config.ini", "GameRoot"),
                               Stanza("file", ".doorstop_version",   "GameRoot"),
                               Stanza("find", "BepInEx",             "GameRoot"),
                               Stanza("find", "dotnet",              "GameRoot")),
                    ("winhttp.dll",                             Text($"doorstop {v}")),
                    ("doorstop_config.ini",                     Text("[General]")),
                    (".doorstop_version",                       Text("4.3.0")),
                    ("BepInEx/core/BepInEx.Unity.IL2CPP.dll",   Text($"loader {v}")),
                    ("BepInEx/config/BepInEx.cfg",              Text(LoaderCfg(v))),
                    ("dotnet/coreclr.dll",                      Text($"runtime {v}")));
            }
            foreach (var v in new[] { "0.4.9", "0.4.10", "0.4.11" })
            {
                Add(Toolkit, v, Loader,
                    new JArray(Stanza("find", "ModdingToolkit", "BepInEx/plugins")),
                    ("ModdingToolkit/ModdingToolkit.dll", Assembly("ModdingToolkit", v)));
            }
            Add(TestMod, "1.0", Toolkit,
                new JArray(Stanza("find", "TestMod", "BepInEx/plugins")),
                ("TestMod/TestMod.dll",  Assembly("TestMod", "1.0.0")),
                ("TestMod/big.assets",   Big()));
            Add(TestMod, "1.1", Toolkit,
                new JArray(Stanza("find", "TestMod", "BepInEx/plugins")),
                ("TestMod/TestMod.dll",  Assembly("TestMod", "1.1.0")),
                ("TestMod/new.assets",   Text("new in 1.1")));
            if (testModNeedsLoader != null)
            {
                AlsoNeeds(TestMod, "1.1", Loader, testModNeedsLoader);
            }
            Add(LooseMod, "1.0", Loader,
                new JArray(Stanza("find", "LooseMod", "BepInEx/plugins")),
                ("LooseMod/LooseMod.dll", Assembly("LooseMod", "1.0.0")));

            Add(EarlyMod, "1.0", Toolkit,
                new JArray(Stanza("find", "EarlyMod", "BepInEx/plugins")),
                ("EarlyMod/EarlyMod.dll", Assembly("EarlyMod", "1.0.0")));

            Add(SettingsMod, "1.0", Toolkit,
                new JArray(Stanza("find", "BepInEx", "GameRoot")),
                ("BepInEx/config/settings.cfg", Text("volume = 1")));

            Add(ManualMod, "1.0", Toolkit,
                new JArray(Stanza("find", "ManualMod", "BepInEx/plugins")),
                ("ManualMod/ManualMod.dll", Assembly("ManualMod", "1.0.0")));

            Add("BepInEx", "5.4.23", "WobblyLife-Mono",
                new JArray(Stanza("file", "winhttp.dll",         "GameRoot"),
                           Stanza("file", "doorstop_config.ini", "GameRoot"),
                           Stanza("find", "BepInEx",             "GameRoot")),
                ("winhttp.dll",                          Text("doorstop")),
                ("doorstop_config.ini",                  Text("[General]")),
                ("BepInEx/core/BepInEx.Preloader.dll",   Text("preloader")));
            Add("ModdingToolkit", "0.2.0", "BepInEx",
                new JArray(Stanza("find", "ModdingToolkit", "BepInEx/plugins")),
                ("ModdingToolkit/ModdingToolkit.dll", Assembly("ModdingToolkit", "0.2.0")));
            Add("TestMod", "1.0", "ModdingToolkit",
                new JArray(Stanza("find", "TestMod", "BepInEx/plugins")),
                ("TestMod/TestMod.dll", Assembly("TestMod", "1.0.0")),
                ("TestMod/big.assets",  Big()));

            foreach (var (v, extra) in new[] { ("1.0", "old"), ("1.1", "new") })
            {
                Add(Pack, v,
                    new JArray(new JObject()
                    {
                        { "any_of", new JArray(new JObject() { { "name", "TestMod" } },
                                               new JObject() { { "name", TestMod } }) },
                    }),
                    new JArray(Stanza("find", "football", "CWAN/scripts")),
                    ("football/wobblyscript.json",  Text($"{{ \"version\": \"{v}\" }}")),
                    ("football/server/main.lua",    Text($"-- main {v}")),
                    ($"football/server/{extra}.lua", Text($"-- {extra}")));
            }
        }

        /// <summary>The BepInEx.cfg that a loader version ships</summary>
        public static string LoaderCfg(string version)
            => "[Logging.Console]\n\n# Setting type: Boolean\n# Default value: true\nEnabled = false\n\n"
               + $"[Shipped]\n\nWith = {version}\n";

        /// <summary>The .ckan files' contents, e.g. for a <see cref="TemporaryRepository"/></summary>
        public string[] Json => entries.Select(e => e.json).ToArray();

        public CkanModule Module(string identifier, string version)
            => entries.Single(e => e.module.identifier == identifier
                                   && e.module.version.ToString() == version)
                      .module;

        public string Zip(CkanModule module)
            => entries.Single(e => e.module.Equals(module)).zip;

        /// <summary>Put every download in a cache, so nothing is fetched</summary>
        public void FillCache(NetModuleCache cache)
        {
            foreach (var (_, module, zip) in entries)
            {
                cache.Store(module, zip, null);
            }
        }

        /// <summary>No network: the downloads aren't there until this is disposed</summary>
        public IDisposable Offline(params string[] identifiers)
            => new Gone(entries.Where(e => identifiers.Length == 0 || identifiers.Contains(e.module.identifier))
                               .Select(e => e.zip)
                               .ToArray());

        private sealed class Gone : IDisposable
        {
            public Gone(string[] zips)
            {
                this.zips = zips;
                foreach (var zip in zips)
                {
                    File.Move(zip, zip + ".gone");
                }
            }

            public void Dispose()
            {
                foreach (var zip in zips)
                {
                    File.Move(zip + ".gone", zip);
                }
            }

            private readonly string[] zips;
        }

        public void Dispose()
        {
            dir.Dispose();
        }

        private void Add(string identifier, string version, string depends, JArray install,
                         params (string path, byte[] content)[] files)
            => Add(identifier, version,
                   new JArray(new JObject() { { "name", depends } }),
                   install, files);

        private void Add(string identifier, string version, JArray depends, JArray install,
                         params (string path, byte[] content)[] files)
        {
            var zip = Path.Combine(dir, $"{identifier}-{version}.zip");
            using (var stream = new ZipOutputStream(File.Create(zip)))
            {
                foreach (var (path, content) in files)
                {
                    stream.PutNextEntry(new ZipEntry(path) { Size = content.Length });
                    stream.Write(content, 0, content.Length);
                    stream.CloseEntry();
                }
            }
            var json = new JObject()
            {
                { "spec_version", "v1.37" },
                { "identifier",   identifier },
                { "name",         identifier },
                { "abstract",     "A test mod" },
                { "author",       "test" },
                { "license",      "MIT" },
                { "version",      version },
                { "game_version", "1.2" },
                { "download",     new Uri(zip).AbsoluteUri },
                { "depends",      depends },
                { "install",      install },
            }.ToString(Formatting.Indented);
            File.WriteAllText(Path.Combine(dir, $"{identifier}-{version}.ckan"), json);
            entries.Add((json, CkanModule.FromJson(json), zip));
        }

        private void AlsoNeeds(string identifier, string version, string needed, string minVersion)
        {
            var i    = entries.FindIndex(e => e.module.identifier == identifier
                                              && e.module.version.ToString() == version);
            var json = JObject.Parse(entries[i].json);
            ((JArray)json["depends"]!).Add(new JObject() { { "name",        needed },
                                                           { "min_version", minVersion } });
            var text = json.ToString(Formatting.Indented);
            File.WriteAllText(Path.Combine(dir, $"{identifier}-{version}.ckan"), text);
            entries[i] = (text, CkanModule.FromJson(text), entries[i].zip);
        }

        private static JObject Stanza(string kind, string what, string installTo)
            => new JObject() { { kind, what }, { "install_to", installTo } };

        private static byte[] Text(string text)
            => System.Text.Encoding.UTF8.GetBytes(text);

        // Bigger than the 128 KiB the deduplicator starts at
        private static byte[] Big()
            => Enumerable.Repeat((byte)7, 256 * 1024).ToArray();

        /// <summary>An empty DLL with the version given</summary>
        private static byte[] Assembly(string name, string version)
        {
            using (var assembly = AssemblyDefinition.CreateAssembly(
                                      new AssemblyNameDefinition(name, System.Version.Parse(version + ".0")),
                                      name, Mono.Cecil.ModuleKind.Dll))
            using (var stream = new MemoryStream())
            {
                assembly.Write(stream);
                return stream.ToArray();
            }
        }

        private readonly TemporaryDirectory dir = new TemporaryDirectory();
        private readonly List<(string json, CkanModule module, string zip)> entries
            = new List<(string json, CkanModule module, string zip)>();
    }
}
