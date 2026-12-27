using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;

using Newtonsoft.Json.Linq;
using NUnit.Framework;

using CKAN;
using CKAN.Games.WobblyLife;
using CKAN.Instances;
using CKAN.IO;

using Tests.Core.Configuration;

namespace Tests.Data
{
    /// <summary>A user who gives the answer set here</summary>
    public sealed class AnsweringUser : IUser
    {
        public bool         Answer    = true;
        public List<string> Questions = new List<string>();
        public List<string> Messages  = new List<string>();
        public List<string> Errors    = new List<string>();

        /// <summary>False: the installer asks before it replaces files it doesn't own</summary>
        public bool Headless { get; set; } = true;

        /// <summary>Called with every progress message, may throw</summary>
        public Action<string>? OnProgress;

        public bool RaiseYesNoDialog(string question)
        {
            Questions.Add(question);
            return Answer;
        }

        public int RaiseSelectionDialog(string message, params object[] args) => 0;
        public void RaiseError(string message, params object[] args)
            => Errors.Add(string.Format(message, args));
        public void RaiseProgress(string message, int percent)
            => OnProgress?.Invoke(message);
        public void RaiseProgress(ByteRateCounter rateCounter) { }

        public void RaiseMessage(string message, params object[] args)
        {
            Messages.Add(string.Format(message, args));
        }
    }

    /// <summary>
    /// CWAN fork: every folder and file as they were at one moment, except the lock, which a
    /// crash leaves stale. Read whole at that moment and kept in memory: writing thousands of
    /// small files takes many minutes on Windows. Written to a folder when a test looks at it.
    /// </summary>
    public sealed class CrashCopy : IDisposable
    {
        /// <param name="from">The folder to copy</param>
        /// <param name="previous">The copy before this one, to hold equal contents only once</param>
        public CrashCopy(string from, CrashCopy? previous)
        {
            var root = new DirectoryInfo(from);
            foreach (var dir in root.EnumerateDirectories("*", SearchOption.AllDirectories))
            {
                dirs.Add(dir.FullName.Substring(root.FullName.Length + 1));
            }
            foreach (var file in root.EnumerateFiles("*", SearchOption.AllDirectories)
                                     .Where(f => f.Name != "registry.locked"))
            {
                var rel      = file.FullName.Substring(root.FullName.Length + 1);
                var contents = Read(file.FullName);
                files.Add(rel, new Entry(previous != null
                                         && previous.files.TryGetValue(rel, out Entry? old)
                                         && Same(old.Contents, contents)
                                             ? old.Contents
                                             : contents,
                                         file.LastWriteTimeUtc, file.Attributes));
            }
        }

        /// <summary>The copy in a folder of its own, written the first time and then kept</summary>
        public DirectoryInfo Directory
        {
            get
            {
                if (written == null)
                {
                    written = new TemporaryDirectory();
                    WriteTo(written.Directory.FullName);
                }
                return written.Directory;
            }
        }

        public static implicit operator string(CrashCopy copy)
            => copy.Directory.FullName;

        /// <summary>Write the copy to an empty folder of the caller's</summary>
        /// <param name="to">The folder</param>
        /// <param name="downloads">False: without the files in the client's download cache</param>
        public void WriteTo(string to, bool downloads = true)
        {
            foreach (var dir in dirs)
            {
                System.IO.Directory.CreateDirectory(Path.Combine(to, dir));
            }
            foreach (var kvp in files.Where(f => downloads
                                                 || Path.GetDirectoryName(f.Key) != "downloads"))
            {
                var path = Path.Combine(to, kvp.Key);
                File.WriteAllBytes(path, kvp.Value.Contents);
                // What File.Copy keeps too
                File.SetLastWriteTimeUtc(path, kvp.Value.LastWrite);
                if ((kvp.Value.Attributes & (FileAttributes.ReadOnly | FileAttributes.Hidden)) != 0)
                {
                    File.SetAttributes(path, kvp.Value.Attributes);
                }
            }
        }

        public void Dispose()
        {
            written?.Dispose();
        }

        private static byte[] Read(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                                               FileShare.ReadWrite | FileShare.Delete))
            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                return memory.ToArray();
            }
        }

        private static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length)
            {
                return false;
            }
            for (var i = 0; i < a.Length; ++i)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }
            return true;
        }

        private sealed class Entry
        {
            public Entry(byte[] contents, DateTime lastWrite, FileAttributes attributes)
            {
                Contents   = contents;
                LastWrite  = lastWrite;
                Attributes = attributes;
            }

            public readonly byte[]         Contents;
            public readonly DateTime       LastWrite;
            public readonly FileAttributes Attributes;
        }

        private readonly List<string>              dirs  = new List<string>();
        private readonly Dictionary<string, Entry> files = new Dictionary<string, Entry>();
        private TemporaryDirectory? written;
    }

    /// <summary>
    /// CWAN fork: a fake Xbox install of the game with a catalog, mirror and saves,
    /// all below one temporary folder, so it can be copied as a crash would leave it
    /// </summary>
    public sealed class InPlaceFixture : IDisposable
    {
        public const string Family = "10192RubberBandGames.WobblyLife_cy31b6rjjkmkj";

        /// <param name="testModNeedsLoader">See <see cref="GamePassCatalog"/></param>
        public InPlaceFixture(string? testModNeedsLoader = null)
        {
            Catalog = new GamePassCatalog(testModNeedsLoader);
            Drive   = Path.Combine(root, "drive");
            Game    = CKANPathUtils.NormalizePath(FakeXboxSystem.Install(Drive));
            Xbox    = new FakeXboxSystem(Drive);
            repo     = new TemporaryRepository(Catalog.Json);
            repoData = new TemporaryRepositoryData(User, repo.repo);
            var downloads = Path.Combine(root, "downloads");
            Directory.CreateDirectory(downloads);
            Config  = new FakeConfiguration(new List<Tuple<string, string, string>>(), null, downloads);
            // Before the first manager: loading the list reads it, and never the real one
            InPlaceMirror.DefaultOverride = Mirror;
            Manager = NewManager(root, Config);
            Catalog.FillCache(Manager.Cache!);
            LoaderGuard.RunningCheck = dir => Running;
            LoaderSwitch.RetryDelay  = TimeSpan.Zero;
            // Never the real server
            UnityLibs.Download       = (url, size, cancel) => throw new WebException("offline");
        }

        public readonly string              Drive;
        public readonly string              Game;
        public readonly FakeXboxSystem      Xbox;
        public readonly GamePassCatalog     Catalog;
        public readonly AnsweringUser       User    = new AnsweringUser();
        public readonly FakeConfiguration   Config;
        public readonly GameInstanceManager Manager;
        public bool Running;

        public string Root => root.Directory.FullName;
        public RepositoryDataManager RepoData => repoData.Manager;
        public Repository[] Repos => new Repository[] { repo.repo };

        public static string UserDataIn(string root) => Path.Combine(root, "LocalLow", "Wobbly Life");
        public string UserData => UserDataIn(Root);

        public InPlaceMirror Mirror => new InPlaceMirror(Path.Combine(Root, "appdata"),
                                                         Path.Combine(Root, "shared"));

        public InPlaceModding Modding => new InPlaceModding(Manager, RepoData, Mirror, Repos);

        public GameSource Source => Manager.FindSources().Single();

        public string InGame(string rel) => Path.Combine(Game, rel);

        public Guid Id => CopyMetadata.Load(Game)!.Id;

        public GameInstance Enable() => Modding.Enable(Source);

        public RegistryManager Registry(GameInstance inst)
            => RegistryManager.Instance(inst, RepoData, Repos);

        /// <summary>Install mods as a command would</summary>
        public void Install(GameInstance inst, params (string id, string version)[] mods)
        {
            HashSet<string>? dirs = null;
            new ModuleInstaller(inst, Manager.Cache!, Config, User)
                .InstallList(mods.Select(m => Catalog.Module(m.id, m.version)).ToArray(),
                             new RelationshipResolverOptions(inst.StabilityToleranceConfig),
                             Registry(inst), ref dirs, ConfirmPrompt: false);
        }

        public void Upgrade(GameInstance inst, string identifier, string version)
        {
            HashSet<string>? dirs = null;
            new ModuleInstaller(inst, Manager.Cache!, Config, User)
                .Upgrade(new CkanModule[] { Catalog.Module(identifier, version) },
                         new NetAsyncModulesDownloader(User, Manager.Cache!), ref dirs,
                         Registry(inst), ConfirmPrompt: false);
        }

        /// <summary>A game with mods on: the toolkit, TestMod and their record</summary>
        public GameInstance Modded()
        {
            var inst = Enable();
            Install(inst, (GamePassCatalog.Loader,  "6.0.0-be.2"),
                          (GamePassCatalog.Toolkit, "0.4.10"),
                          (GamePassCatalog.TestMod, "1.0"));
            CopyToolkit.MarkDone(inst);
            Assert.IsNull(LoaderSwitch.TryOn(inst, Registry(inst).registry, false));
            return inst;
        }

        /// <summary>A loader and a mod the player put there without CWAN</summary>
        public Dictionary<string, string> AddHandLoader()
        {
            var files = new Dictionary<string, string>
            {
                { "winhttp.dll",                           "hand proxy"  },
                { "doorstop_config.ini",                   "hand config" },
                { ".doorstop_version",                     "4.0"         },
                { "BepInEx/core/BepInEx.Unity.IL2CPP.dll", "hand loader" },
                { "BepInEx/plugins/Mine/Mine.dll",         "my mod"      },
                { "BepInEx/config/mine.cfg",               "my settings" },
                { "dotnet/coreclr.dll",                    "hand dotnet" },
            };
            foreach (var kvp in files)
            {
                Write(InGame(kvp.Key), kvp.Value);
            }
            return files;
        }

        public static void Write(string path, string contents)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, contents);
        }

        public static void AddWorld(string saveRoot, string name)
            => Write(Path.Combine(saveRoot, "account", "GameSaves", "SaveSlot_0", "SlotInfo.sav"), name);

        /// <summary>Every file below a folder, with a hash of its contents</summary>
        public static SortedDictionary<string, string> Snapshot(string dir)
        {
            var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
            if (Directory.Exists(dir))
            {
                foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                                              .Where(f => Path.GetFileName(f) != "registry.locked"))
                {
                    result.Add(CKANPathUtils.NormalizePath(file.Substring(dir.Length + 1)), Hash(file));
                }
            }
            return result;
        }

        public SortedDictionary<string, string> GameFiles() => Snapshot(Game);

        private static string Hash(string file)
        {
            using (var sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(file))).Replace("-", "");
            }
        }

        /// <summary>
        /// Run the action, copying everything after each change on disk: a copy is exactly
        /// what a crash, or a start from the Xbox app, would find at that moment
        /// </summary>
        /// <returns>What happened before each copy, and the copy</returns>
        public List<(string step, CrashCopy root)> Crashes(Action action, string? of = null)
        {
            var copies = new List<(string, CrashCopy)>();
            LoaderSwitch.Step = step =>
            {
                copies.Add(($"{copies.Count}: {step}",
                            new CrashCopy(of ?? Root, copies.LastOrDefault().Item2)));
            };
            try
            {
                action();
            }
            finally
            {
                LoaderSwitch.Step = null;
                snapshots.AddRange(copies.Select(c => c.Item2));
            }
            return copies;
        }

        /// <summary>Everything but the lock, which a crash leaves stale</summary>
        public static void Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            {
                Directory.CreateDirectory(Path.Combine(to, dir.Substring(from.Length + 1)));
            }
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories)
                                          .Where(f => Path.GetFileName(f) != "registry.locked"))
            {
                File.Copy(file, Path.Combine(to, file.Substring(from.Length + 1)));
            }
        }

        public static string GameIn(string root)
            => Path.Combine(root, "drive", "XboxGames", "Wobbly Life", "Content");

        /// <summary>
        /// The rule: no winhttp.dll in place, or the whole save protection on disk.
        /// Checked with the test's own code, not the client's.
        /// </summary>
        /// <param name="root">The fixture's folder, or a copy of it</param>
        /// <param name="untouched">
        /// For a loader installed by hand: how everything was before. With the same
        /// loader, instance.json and Game Pass saves, nothing is CWAN's yet.
        /// </param>
        /// <param name="step">For the failure message</param>
        public static void AssertInvariant(string                            root,
                                           SortedDictionary<string, string>? untouched,
                                           string                            step)
        {
            var game = GameIn(root);
            if (!File.Exists(Path.Combine(game, "winhttp.dll"))
                || (untouched != null && untouched.SequenceEqual(HandState(root))))
            {
                return;
            }
            var json = Path.Combine(game, "CWAN", "instance.json");
            Assert.IsTrue(File.Exists(json), $"{step}: instance.json");
            var meta = JObject.Parse(File.ReadAllText(json));
            Assert.IsTrue((bool?)meta["inPlace"] == true && (bool?)meta["unmodded"] != true,
                          $"{step}: in place");
            Assert.IsTrue(Guid.TryParse((string?)meta["id"], out _), $"{step}: id");

            var registry = Path.Combine(game, "CWAN", "registry.json");
            Assert.IsTrue(File.Exists(registry), $"{step}: registry");
            var installed = (JObject)JObject.Parse(File.ReadAllText(registry))["installed_modules"]!;
            var toolkit = installed[GamePassCatalog.Toolkit];
            Assert.IsNotNull(toolkit, $"{step}: toolkit installed");
            Assert.GreaterOrEqual(Version.Parse((string)toolkit!["source_module"]!["version"]!),
                                  new Version(0, 4, 10), $"{step}: toolkit version");
            var loader = installed[GamePassCatalog.Loader];
            Assert.IsNotNull(loader?["installed_files"]?["winhttp.dll"], $"{step}: owner of winhttp.dll");

            var record = Path.Combine(game, "CWAN", "protection.json");
            Assert.IsTrue(File.Exists(record), $"{step}: record");
            var recorded = JObject.Parse(File.ReadAllText(record))["protection"]!
                                  .SelectMany(m => m["files"]!)
                                  .ToDictionary(f => (string)f["path"]!, f => f);
            foreach (var module in new JToken[] { toolkit!, loader! })
            {
                foreach (var file in ((JObject)module["installed_files"]!).Properties().Select(p => p.Name))
                {
                    var path = Path.Combine(game, file);
                    if (file.StartsWith("BepInEx/config/") || Directory.Exists(path))
                    {
                        continue;
                    }
                    Assert.IsTrue(File.Exists(path), $"{step}: {file}");
                    Assert.IsTrue(recorded.ContainsKey(file), $"{step}: {file} in the record");
                    Assert.AreEqual((string?)recorded[file]["sha256"], Hash(path), $"{step}: {file} hash");
                }
            }
            var dll = Path.Combine(game, "BepInEx", "plugins", "ModdingToolkit", "ModdingToolkit.dll");
            Assert.GreaterOrEqual(AssemblyName.GetAssemblyName(dll).Version!,
                                  new Version(0, 4, 10), $"{step}: toolkit DLL");
        }

        /// <summary>The loader's files, instance.json and the Game Pass saves</summary>
        public static SortedDictionary<string, string> HandState(string root)
        {
            var game   = GameIn(root);
            var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var kvp in Snapshot(game))
            {
                if (kvp.Key.StartsWith("BepInEx/") || kvp.Key.StartsWith("dotnet/")
                    || kvp.Key is "winhttp.dll" or "doorstop_config.ini" or ".doorstop_version"
                               or "CWAN/instance.json")
                {
                    result.Add(kvp.Key, kvp.Value);
                }
            }
            foreach (var kvp in Snapshot(Path.Combine(UserDataIn(root), "CWAN", "GamePass")))
            {
                result.Add($"GamePass/{kvp.Key}", kvp.Value);
            }
            return result;
        }

        /// <summary>A client on the fixture's folder or a copy of it</summary>
        public GameInstanceManager NewManager(string at, FakeConfiguration config)
        {
            var manager = new GameInstanceManager(User, config, null,
                                                  new FakeXboxSystem(Path.Combine(at, "drive")));
            manager.userDataDirOverride = g => UserDataIn(at);
            return manager;
        }

        public void Dispose()
        {
            InPlaceMirror.DefaultOverride = null;
            InPlaceHealth.AtLaunch    = null;
            LoaderGuard.RunningCheck  = null;
            LoaderSwitch.Step         = null;
            LoaderSwitch.RenameFails  = null;
            LoaderSwitch.RetryDelay   = TimeSpan.FromSeconds(1);
            InPlaceModding.SameVolume = null;
            UnityLibs.Download        = UnityLibs.Fetch;
            XboxConstants.ToolkitMinOverride = null;
            RegistryManager.DisposeAll();
            Manager.Dispose();
            Config.Dispose();
            Catalog.Dispose();
            repoData.Dispose();
            repo.Dispose();
            foreach (var copy in snapshots)
            {
                copy.Dispose();
            }
            root.Dispose();
        }

        private readonly TemporaryDirectory      root = new TemporaryDirectory();
        private readonly TemporaryRepository     repo;
        private readonly TemporaryRepositoryData repoData;
        private readonly List<CrashCopy>         snapshots = new List<CrashCopy>();
    }
}
