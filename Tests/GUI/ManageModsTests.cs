#if NETFRAMEWORK || WINDOWS

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN;
using CKAN.GUI;
using Tests.Core.Configuration;
using Tests.Core.Relationships;
using Tests.Data;

// The WinForms designer namespaces have a CategoryAttribute too
using CategoryAttribute = NUnit.Framework.CategoryAttribute;

namespace Tests.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class ManageModsTests
    {
        [Test]
        [Category("Display")]
        public void Constructor_HidesInstallAllCheckbox()
        {
            using (var manageMods = new ManageMods())
            {
                // The designer doesn't name this control, so Controls.Find can't
                var box = (CheckBox)typeof(ManageMods).GetField("InstallAllCheckbox",
                                                                BindingFlags.NonPublic | BindingFlags.Instance)!
                                                      .GetValue(manageMods)!;

                Assert.IsFalse(box.Visible);
                // Visible also reads false under a hidden parent, so make sure it can read true here
                box.Visible = true;
                Assert.IsTrue(box.Visible);
            }
        }

        // CWAN fork: Update all leaves a mod alone if its only update needs a held one
        [Test]
        [Category("Display")]
        public void MarkAllUpdates_OnlyUpdateNeedsHeldMod_Skipped()
        {
            var user = new NullUser();
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repo     = new TemporaryRepository(
                                      RelationshipResolverTests.MergeWithDefaults(
                                          @"{ ""identifier"": ""Kit"", ""version"": ""1.0"" }",
                                          @"{ ""identifier"": ""Kit"", ""version"": ""2.0"" }",
                                          @"{ ""identifier"": ""Mod"", ""version"": ""1.0"",
                                              ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""1.0"" } ] }",
                                          @"{ ""identifier"": ""Mod"", ""version"": ""2.0"",
                                              ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""2.0"" } ] }",
                                          @"{ ""identifier"": ""Other"", ""version"": ""1.0"" }",
                                          @"{ ""identifier"": ""Other"", ""version"": ""2.0"" }")
                                      .ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            using (var gameDirs = new GameInstanceManager(user, config))
            using (var graphics = Graphics.FromImage(EmbeddedImages.apply))
            {
                var registry = regMgr.registry;
                foreach (var module in repoData.Manager
                                               .GetAllAvailableModules(Enumerable.Repeat(repo.repo, 1))
                                               .Select(am => am.module_version.Values.First()))
                {
                    registry.RegisterModule(module, Array.Empty<string>(), inst.KSP, false);
                }
                var labels = ModuleLabelList.GetDefaultLabels();
                labels.LabelsFor(inst.KSP.Name).First(l => l.HoldVersion).Add(inst.KSP.Game, "Kit");
                var guiConfig = new GUIConfiguration();
                var list      = new ModList(ModList.GetGUIMods(registry, repoData.Manager, inst.KSP,
                                                               labels, cache, guiConfig)
                                                   .ToArray(),
                                            inst.KSP, labels, new ModuleTagList(),
                                            guiConfig, graphics);
                var messages = new List<string>();
                WithMainWindowFor(gameDirs, () =>
                {
                    using (var manageMods = new ManageMods())
                    {
                        typeof(ManageMods).GetProperty(nameof(ManageMods.MainModList))!
                                          .SetValue(manageMods, list);
                        manageMods.SetStatusBar += messages.Add;

                        manageMods.MarkAllUpdates();

                        var column = (DataGridViewColumn)typeof(ManageMods)
                                        .GetField("UpdateCol", BindingFlags.NonPublic | BindingFlags.Instance)!
                                        .GetValue(manageMods)!;
                        object? Ticked(string ident)
                            => list.full_list_of_mod_rows[ident].Cells[column.Index].Value;
                        Assert.AreEqual(true,  Ticked("Other"));
                        Assert.AreEqual(false, Ticked("Mod"));
                    }
                });
                Assert.AreEqual(string.Format(CKAN.GUI.Properties.Resources.ManageModsNotUpdatedHeld,
                                              // The name MergeWithDefaults gives every mod
                                              "A mod or modpack 2.0", "A mod or modpack 2.0"),
                                messages.Single());
            }
        }

        /// <summary>
        /// MarkAllUpdates asks the main window which mods are held and ticks nothing without
        /// one. The window can't be built here, so this stands in an empty one.
        /// </summary>
        private static void WithMainWindowFor(GameInstanceManager manager, Action action)
        {
            #pragma warning disable CS0618
            var instance = typeof(Main).GetProperty(nameof(Main.Instance))!;
            #pragma warning restore CS0618
            var before   = instance.GetValue(null);
            #pragma warning disable SYSLIB0050
            var window   = (Main)FormatterServices.GetUninitializedObject(typeof(Main));
            #pragma warning restore SYSLIB0050
            GC.SuppressFinalize(window);
            typeof(Main).GetField(nameof(Main.Manager))!.SetValue(window, manager);
            instance.GetSetMethod(true)!.Invoke(null, new object[] { window });
            try
            {
                action();
            }
            finally
            {
                instance.GetSetMethod(true)!.Invoke(null, new object?[] { before });
            }
        }
    }
}

#endif
