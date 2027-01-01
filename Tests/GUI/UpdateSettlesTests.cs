#if NETFRAMEWORK || WINDOWS

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using Newtonsoft.Json.Linq;
using NUnit.Framework;

using CKAN;
using CKAN.Configuration;
using CKAN.IO;
using CKAN.GUI;
using CKAN.Versioning;
using Tests.Core.Configuration;
using Tests.Data;

namespace Tests.GUI
{
    /// <summary>
    /// CWAN fork: whatever kind of update is offered, after installing it nothing is offered any more
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class UpdateSettlesTests
    {
        public enum Way { Window, WindowAfterUndo, WindowReinstall, CommandLine, CommandLineAll }

        // What the catalog says now about Mod 1.0, which was installed as Mod(...) below
        private static readonly Dictionary<string, Action<JObject>> Changes =
            new Dictionary<string, Action<JObject>>
            {
                { "NewVersion",     m => m["version"] = "2.0" },
                { "NewerKitNeeded", m => m["depends"] = Rel("Kit", "2.0") },
                { "NewDependency",  m => ((JArray)m["depends"]!).Add(new JObject { { "name", "Extra" } }) },
                { "FewerDepends",   m => m.Remove("depends") },
                { "Conflicts",      m => m["conflicts"]   = Rel("NotInstalled") },
                { "Recommends",     m => m["recommends"]  = Rel("Extra") },
                { "Provides",       m => m["provides"]    = new JArray("Virtual") },
                { "ReplacedBy",     m => m["replaced_by"] = new JObject { { "name", "NotThere" } } },
                { "InstallSection", m => m["install"]![0]!["as"] = "Moved" },
                { "InstallSize",    m => m["install_size"]  = 12345 },
                { "Hash",           m => m["download_hash"] = new JObject { { "sha256", Sha256 } } },
                { "MissingFiles",   m => { } },
            };

        private const string Sha256    = "EC955DB772FBA8CAA62BF61C180D624C350D792C6F573D35A5EAEE3898DCF7C1";
        private const string OldSha256 = "0000000000000000000000000000000000000000000000000000000000000000";

        private static JArray Rel(string name, string? min = null)
        {
            var rel = new JObject { { "name", name } };
            if (min != null)
            {
                rel["min_version"] = min;
            }
            return new JArray(rel);
        }

        private static JObject Entry(string identifier, string version)
            => new JObject
            {
                { "spec_version", "v1.31" },
                { "identifier",   identifier },
                { "name",         identifier },
                { "abstract",     "A test mod" },
                { "author",       "test" },
                { "license",      "MIT" },
                { "version",      version },
                { "ksp_version",  "any" },
                { "kind",         "metapackage" },
            };

        private static JObject Mod()
        {
            var mod = Entry("Mod", "1.0");
            mod.Remove("kind");
            mod["download"]      = "https://example.com/Mod.zip";
            mod["download_hash"] = new JObject { { "sha256", OldSha256 } };
            mod["install_size"]  = 52043;
            mod["depends"]       = Rel("Kit", "1.0");
            mod["install"]       = new JArray(new JObject
            {
                { "file",       "DogeCoinFlag-1.01/GameData/DogeCoinFlag" },
                { "install_to", "GameData" },
            });
            return mod;
        }

        private static IEnumerable<TestCaseData> Cases
            => from change in Changes.Keys
               from way in (Way[])Enum.GetValues(typeof(Way))
               // The menu only reinstalls the version that's there
               where way != Way.WindowReinstall || change != "NewVersion"
               select new TestCaseData(change, way).SetName($"Update_{change}_{way}_NothingLeft");

        [TestCaseSource(nameof(Cases))]
        public void Update_Applied_NothingLeft(string change, Way way)
        {
            var user = new NullUser();
            var now  = Mod();
            Changes[change](now);

            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var manager  = new GameInstanceManager(user, config))
            using (var repo     = new TemporaryRepository(new JObject[]
                                  {
                                      now, Entry("Kit", "1.0"), Entry("Kit", "2.0"), Entry("Extra", "1.0"),
                                  }.Select(m => m.ToString()).ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                manager.SetCurrentInstance(inst.KSP);
                var cache = manager.Cache!;
                HashSet<string>? dirs = null;
                using (var regMgr = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                             new Repository[] { repo.repo }))
                {
                    // Arrange: installed when the catalog said something else
                    var registry  = regMgr.registry;
                    var installer = new ModuleInstaller(inst.KSP, cache, config, user);
                    var old       = CkanModule.FromJson(Mod().ToString());
                    cache.Store(old, TestData.DogeCoinFlagZip(), null, validate: false);
                    installer.InstallList(new CkanModule[]
                                          {
                                              old, registry.GetModuleByVersion("Kit", new ModuleVersion("1.0"))!,
                                          },
                                          RelationshipResolverOptions.DependsOnlyOpts(inst.KSP.StabilityToleranceConfig),
                                          regMgr, ref dirs);
                    if (change == "MissingFiles")
                    {
                        File.Delete(Path.Combine(inst.KSP.GameDir, "GameData/DogeCoinFlag/Flags/dogecoin.png"));
                    }
                    CollectionAssert.Contains(Offered(registry, inst.KSP), "Mod", "offered before");

                    // Act
                    Apply(way, installer, regMgr, repoData.Manager, inst.KSP, cache, config);
                    Assert.IsEmpty(Offered(registry, inst.KSP).Except(new string[] { "Kit" }), "offered after");
                }
                // Assert: also after a restart
                using (var regMgr = RegistryManager.Instance(inst.KSP, repoData.Manager))
                {
                    var registry = regMgr.registry;
                    Assert.IsEmpty(Offered(registry, inst.KSP).Except(new string[] { "Kit" }), "offered after a restart");
                    Assert.IsFalse(ModList.GetGUIMods(registry, repoData.Manager, inst.KSP,
                                                      ModuleLabelList.GetDefaultLabels(), cache, new GUIConfiguration())
                                          .Single(m => m.Identifier == "Mod").HasUpdate);
                    Assert.AreEqual(change == "NewDependency",
                                    registry.InstalledModule("Extra") != null, "Extra");
                    Assert.IsTrue(registry.InstalledModule("Mod")!.Module.DependsAndConflictsOK(
                                      registry.InstalledModules.Select(im => im.Module).ToArray()));
                    FileAssert.Exists(Path.Combine(inst.KSP.GameDir, "GameData",
                                                   change == "InstallSection" ? "Moved" : "DogeCoinFlag",
                                                   "Flags/dogecoin.png"));
                }
            }
        }

        // Installed, AutoInstalled, UpdateCol, ReplaceCol: ModList.MakeRow
        private const int UpdateCell = 2;

        private static string[] Offered(IRegistryQuerier registry, CKAN.GameInstance inst)
            => registry.UpgradeableModules(inst, new HashSet<string>())
                       .Select(m => m.identifier)
                       .ToArray();

        private static void Apply(Way way, ModuleInstaller installer, RegistryManager regMgr,
                                  RepositoryDataManager repoData, CKAN.GameInstance inst,
                                  NetModuleCache cache, IConfiguration config)
        {
            var registry = regMgr.registry;
            HashSet<string>? dirs = null;
            CkanModule[] modules;
            HashSet<CkanModule>? skipFiles = null;
            switch (way)
            {
                case Way.CommandLine:
                    modules = registry.UpgradeableModulesWithNeeded(inst, new string[] { "Mod" }, new HashSet<string>())
                                      .Select(tuple => tuple.module).ToArray();
                    break;
                case Way.CommandLineAll:
                    modules = registry.UpgradeableModules(inst, new HashSet<string>()).ToArray();
                    break;
                default:
                    var changes = way == Way.WindowReinstall
                        ? new HashSet<ModChange>
                          {
                              // As ManageMods.reinstallToolStripMenuItem_Click
                              new ModReinstall(registry.GetModuleByVersion("Mod", new ModuleVersion("1.0"))!,
                                               true, false, true, config),
                          }
                        : Ticked(way == Way.WindowAfterUndo, registry, repoData, inst, cache);
                    var full = ModList.ComputeFullChangeSetFromUserChangeSet(registry, changes, config, inst).Item1;
                    // As Main.InstallMods
                    skipFiles = full.OfType<ModReinstall>().Where(ch => ch.SkipReinstallingFiles)
                                    .Select(ch => ch.Mod).ToHashSet();
                    var toUpgrade = full.Where(ch => ch.ChangeType == GUIModChangeType.Update)
                                        .Select(ch => ch is ModUpgrade mu ? mu.targetMod : ch.Mod).ToHashSet();
                    modules = ModuleInstaller.WithUpgrades(
                                  registry,
                                  full.Where(ch => ch.ChangeType == GUIModChangeType.Install).Select(ch => ch.Mod),
                                  toUpgrade);
                    break;
            }
            installer.Upgrade(modules, new NetAsyncModulesDownloader(new NullUser(), cache), ref dirs, regMgr,
                              null, null, skipFiles, true, false);
        }

        private static HashSet<ModChange> Ticked(bool afterUndo, CKAN.Registry registry, RepositoryDataManager repoData,
                                                 CKAN.GameInstance inst, NetModuleCache cache)
        {
            var labels    = ModuleLabelList.GetDefaultLabels();
            var guiConfig = new GUIConfiguration();
            using (var bitmap   = new Bitmap(1, 1))
            using (var graphics = Graphics.FromImage(bitmap))
            using (var grid     = new DataGridView())
            {
                var modlist = new ModList(ModList.GetGUIMods(registry, repoData, inst, labels, cache, guiConfig).ToArray(),
                                          inst, labels, new ModuleTagList(), guiConfig, graphics);
                var row = modlist.full_list_of_mod_rows["Mod"];
                grid.Columns.AddRange(row.Cells.Cast<DataGridViewCell>()
                                               .Select(_ => (DataGridViewColumn)new DataGridViewTextBoxColumn())
                                               .ToArray());
                grid.Rows.AddRange(modlist.full_list_of_mod_rows.Values.ToArray());
                var gmod = (GUIMod)row.Tag!;
                if (afterUndo)
                {
                    // Remove, then Undo: ManageMods.RemoveChangesetItem
                    gmod.SelectedMod = null;
                    gmod.SelectedMod = gmod.InstalledMod?.Module;
                }
                // ManageMods.CellValueChanged, a tick in UpdateCol
                gmod.SelectedMod = gmod.ChosenUpdate;
                row.Cells[UpdateCell].Value = true;
                return modlist.ComputeUserChangeSet(registry, inst, grid.Columns[UpdateCell], grid.Columns[UpdateCell + 1]);
            }
        }
    }
}

#endif
