#if NETFRAMEWORK || WINDOWS

using System;
using System.Collections.Generic;
using System.ComponentModel;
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

        // CWAN fork (cwan.11): the TV case on the real control, both orders
        [TestCase(true,  TestName = "Tick_ModThenUpdateAll_Newest"),
         TestCase(false, TestName = "UpdateAll_ThenTickMod_Newest")]
        [Category("Display")]
        public void TickAndUpdateAll_Newest(bool tickFirst)
        {
            WithWindow((manageMods, list, registry) =>
            {
                var installed = Column(manageMods, "Installed");
                void Tick()
                    => list.full_list_of_mod_rows["Multi"].Cells[installed.Index].Value = true;

                if (tickFirst)
                {
                    Tick();
                    manageMods.MarkAllUpdates();
                }
                else
                {
                    manageMods.MarkAllUpdates();
                    Tick();
                }

                CollectionAssert.AreEquivalent(new string[] { "Install Multi 2.0", "Update Kit 2.0" },
                                               manageMods.PendingChangeSet.Select(Describe));
            });
        }

        [Test]
        [Category("Display")]
        public void VersionsTab_PickThenUpdateAll_Stays()
        {
            WithWindow((manageMods, list, registry) =>
            {
                var multi = list.Modules.Single(m => m.Identifier == "Multi");
                using (var versions = new Versions())
                {
                    const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
                    typeof(Versions).GetField("visibleGuiModule", hidden)!.SetValue(versions, multi);
                    var view = (ListView)typeof(Versions).GetField("VersionsListView", hidden)!
                                                         .GetValue(versions)!;
                    var item = new ListViewItem("1.0")
                    {
                        Tag = registry.AvailableByIdentifier("Multi")
                                      .Single(m => m.version.ToString() == "1.0"),
                    };
                    view.Items.Add(item);
                    typeof(Versions).GetMethod("VersionsListView_ItemCheck", hidden)!
                                    .Invoke(versions, new object[]
                                    {
                                        view, new ItemCheckEventArgs(0, CheckState.Checked,
                                                                     CheckState.Unchecked),
                                    });
                }
                Assert.IsTrue(multi.PickedByHand);

                manageMods.MarkAllUpdates();

                CollectionAssert.AreEquivalent(new string[] { "Install Multi 1.0", "Update Kit 2.0" },
                                               manageMods.PendingChangeSet.Select(Describe));
            });
        }

        [TestCase(true,  "Install Multi 2.0", "Update Kit 2.0", TestName = "VersionsTab_NeedsHeldKitYes_Both"),
         TestCase(false, "Install Multi 1.0",                   TestName = "VersionsTab_NeedsHeldKitNo_OlderAndKitStays")]
        [Category("Display")]
        public void VersionsTab_NeedsHeldKit_Asks(bool answer, params string[] expected)
        {
            var ask   = ManageMods.AskYesNo;
            var asked = 0;
            ManageMods.AskYesNo = (text, yes, no) =>
            {
                ++asked;
                return answer;
            };
            try
            {
                WithWindow((manageMods, list, registry) =>
                {
                    var multi = list.Modules.Single(m => m.Identifier == "Multi");

                    multi.PickedByHand = true;
                    multi.SelectedMod  = registry.AvailableByIdentifier("Multi").First();

                    Assert.AreEqual(1, asked);
                    CollectionAssert.AreEquivalent(expected, manageMods.PendingChangeSet.Select(Describe));
                }, held: "Kit");
            }
            finally
            {
                ManageMods.AskYesNo = ask;
            }
        }

        // The box is ticked already, no version goes with the held Kit, or the mod is installed
        [TestCase("Multi", "2.0", true,  true,  "Install Multi 2.0", "Update Kit 2.0",
                  TestName = "VersionsTab_TickedThenNeedsHeldKitYes_Both"),
         TestCase("Multi", "2.0", true,  false, "Install Multi 1.0",
                  TestName = "VersionsTab_TickedThenNeedsHeldKitNo_OlderAndKitStays"),
         TestCase("Only",  "1.5", false, true,  "Install Only 1.5", "Update Kit 2.0",
                  TestName = "VersionsTab_AllNeedHeldKitYes_Both"),
         TestCase("Only",  "1.5", false, false,
                  TestName = "VersionsTab_AllNeedHeldKitNo_Nothing"),
         TestCase("Inst",  "2.0", false, false,
                  TestName = "VersionsTab_InstalledNeedsHeldKitNo_Nothing"),
         TestCase("Inst",  "2.0", false, true,  "Update Inst 2.0", "Update Kit 2.0",
                  TestName = "VersionsTab_InstalledNeedsHeldKitYes_Both")]
        [Category("Display")]
        public void VersionsTab_HeldKit_NeverUpdatedUnasked(string ident, string version, bool tickedBefore,
                                                            bool answer, params string[] expected)
        {
            var ask   = ManageMods.AskYesNo;
            var asked = 0;
            ManageMods.AskYesNo = (text, yes, no) =>
            {
                ++asked;
                return answer;
            };
            try
            {
                WithWindow((manageMods, list, registry) =>
                {
                    var gmod = list.Modules.Single(m => m.Identifier == ident);
                    void Pick(string v)
                    {
                        gmod.PickedByHand = true;
                        gmod.SelectedMod  = registry.AvailableByIdentifier(ident)
                                                    .Single(m => m.version.ToString() == v);
                    }
                    if (tickedBefore)
                    {
                        Pick("1.0");
                    }
                    Assert.AreEqual(0, asked);

                    Pick(version);

                    Assert.AreEqual(1, asked);
                    CollectionAssert.AreEquivalent(expected, manageMods.PendingChangeSet.Select(Describe));
                }, held: "Kit", installedToo: "Inst",
                @"{ ""identifier"": ""Only"", ""version"": ""1.5"",
                    ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""1.5"" } ] }",
                @"{ ""identifier"": ""Only"", ""version"": ""2.0"",
                    ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""2.0"" } ] }",
                @"{ ""identifier"": ""Inst"", ""version"": ""1.0"" }",
                @"{ ""identifier"": ""Inst"", ""version"": ""2.0"",
                    ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""2.0"" } ] }");
            }
            finally
            {
                ManageMods.AskYesNo = ask;
            }
        }

        // The box is set twice for one press: by us, then by the grid committing the current cell
        [TestCase(false, false, "Install Multi 1.0",
                  TestName = "HeldInstall_Tile_OlderInstead_AskedOnce"),
         TestCase(true,  false, "Install Multi 1.0",
                  TestName = "HeldInstall_Page_OlderInstead_AskedOnce"),
         TestCase(false, true,  "Install Multi 2.0", "Update Kit 2.0",
                  TestName = "HeldInstall_Tile_Yes_AskedOnce")]
        [Category("Display")]
        public void HeldInstall_AskedOnce(bool page, bool answer, params string[] expected)
        {
            var ask   = ManageMods.AskYesNo;
            var asked = 0;
            ManageMods.AskYesNo = (text, yes, no) =>
            {
                ++asked;
                return answer;
            };
            try
            {
                WithWindow((manageMods, list, registry) =>
                {
                    using (var form = new Form() { ClientSize = new Size(900, 500) })
                    {
                        form.Controls.Add(manageMods);
                        form.Show();
                        Application.DoEvents();
                        var multi = list.Modules.Single(m => m.Identifier == "Multi");
                        var cell  = InstalledCell(manageMods, list, "Multi");
                        cell.DataGridView!.CurrentCell = cell;
                        void Tick(bool value)
                        {
                            if (page)
                            {
                                manageMods.SetInstalledBox(multi, value);
                            }
                            else
                            {
                                typeof(ManageMods).GetMethod("TileButtonClicked",
                                                             BindingFlags.NonPublic | BindingFlags.Instance)!
                                                  .Invoke(manageMods, new object[]
                                                  {
                                                      multi, value ? TileButton.Install : TileButton.Remove,
                                                  });
                            }
                        }

                        Tick(true);

                        Assert.AreEqual(1, asked);
                        CollectionAssert.AreEquivalent(expected,
                                                       manageMods.PendingChangeSet.Select(Describe));

                        Tick(false);
                        Tick(true);

                        Assert.AreEqual(2, asked);
                        form.Controls.Remove(manageMods);
                        form.Close();
                    }
                }, held: "Kit");
            }
            finally
            {
                ManageMods.AskYesNo = ask;
            }
        }

        [Test]
        [Category("Display")]
        public void VersionsTab_NeedsMissingMod_UntickedOthersStay()
        {
            WithWindow((manageMods, list, registry) =>
            {
                var installed = Column(manageMods, "Installed");
                var errors    = new List<string>();
                manageMods.RaiseError += errors.Add;
                list.full_list_of_mod_rows["Multi"].Cells[installed.Index].Value = true;
                var broken = list.Modules.Single(m => m.Identifier == "Broken");

                broken.PickedByHand = true;
                broken.SelectedMod  = registry.AvailableByIdentifier("Broken").First();

                Assert.IsNull(broken.SelectedMod);
                Assert.AreEqual(1, errors.Count);
                CollectionAssert.AreEquivalent(new string[] { "Install Multi 2.0", "Update Kit 2.0" },
                                               manageMods.PendingChangeSet.Select(Describe));
            });
        }

        [Test]
        [Category("Display")]
        public void InstanceUpdated_OtherGame_ListCleared()
        {
            WithWindow((manageMods, list, registry) =>
            {
                var rows   = Column(manageMods, "Installed").DataGridView!.Rows;
                var loaded = typeof(ManageMods).GetProperty("LoadedInstance",
                                                            BindingFlags.NonPublic | BindingFlags.Instance)!;
                Assert.IsNotEmpty(rows);

                // The same game again keeps its list
                #pragma warning disable CS0618
                loaded.SetValue(manageMods, Main.Instance!.CurrentInstance);
                #pragma warning restore CS0618
                manageMods.InstanceUpdated();
                Assert.IsNotNull(manageMods.MainModList);
                Assert.IsNotEmpty(rows);

                using (var other = new DisposableKSP())
                {
                    loaded.SetValue(manageMods, other.KSP);
                    manageMods.InstanceUpdated();
                }

                Assert.IsNull(manageMods.MainModList);
                Assert.IsEmpty(rows);
                Assert.IsNull(loaded.GetValue(manageMods));
            });
        }

        // CWAN fork (cwan.11): the columns follow the display scale
        [Test]
        [Category("Display")]
        public void ApplyColumnScale_Factors_WidthsFollow()
        {
            using (var manageMods = new ManageMods())
            {
                var update = Column(manageMods, "UpdateCol");
                var name   = Column(manageMods, "ModName");
                var minimum = name.MinimumWidth;
                foreach (var factor in new float[] { 3, 1, 1.5f, 2.5f, 2 })
                {
                    manageMods.ApplyColumnScale(factor);

                    var header = TextRenderer.MeasureText(update.HeaderText,
                                                          update.DataGridView!.ColumnHeadersDefaultCellStyle.Font
                                                              ?? update.DataGridView.Font).Width
                                 + update.DataGridView.ColumnHeadersDefaultCellStyle.Padding.Horizontal
                                 + 8 * factor;
                    // CWAN fork: and the whole update button
                    var button = new string[] { CKAN.GUI.Properties.Resources.ManageModsUpdateButton,
                                                CKAN.GUI.Properties.Resources.ManageModsUpdateQueued }
                                     .Max(text => TextRenderer.MeasureText(text, update.DataGridView.Font).Width)
                                 + (int)Math.Round(20 * factor);
                    var expected = Math.Max(Math.Max(46 * factor, Math.Min(header, 80 * factor)), button);
                    Assert.That((float)update.Width, Is.EqualTo(expected).Within(1), $"factor {factor}");
                    Assert.That((float)name.MinimumWidth, Is.EqualTo(minimum * factor).Within(1));
                    Assert.GreaterOrEqual(name.Width, name.MinimumWidth);
                }
            }
        }

        // CWAN fork (cwan.11)
        [Test]
        [Category("Display")]
        public void ApplyColumnScale_Twice_SameWidths()
        {
            using (var manageMods = new ManageMods())
            {
                var grid = Column(manageMods, "Installed").DataGridView!;
                manageMods.ApplyColumnScale(2);
                var widths = grid.Columns.Cast<DataGridViewColumn>().Select(c => c.Width).ToArray();

                manageMods.ApplyColumnScale(2);

                CollectionAssert.AreEqual(widths,
                                          grid.Columns.Cast<DataGridViewColumn>().Select(c => c.Width));
            }
        }

        // CWAN fork: the two rows of buttons over the list
        [TestCase(650, false),
         TestCase(300, true)]
        [Category("Display")]
        public void Bars_AtListWidth_EveryButtonInsideBar(int width, bool wraps)
        {
            WithShown(width, (manageMods, scale) =>
            {
                AssertInsideBars(manageMods);
                if (wraps)
                {
                    var bar = Field<WrapBar>(manageMods, "ActionBar");
                    Assert.Greater(bar.Height, 2 * Field<BarButton>(manageMods, "PlayButton").Height);
                }
            });
        }

        [Test]
        [Category("Display")]
        public void Bars_LongTexts_StayInside()
        {
            WithShown(650, (manageMods, scale) =>
            {
                foreach (var name in new string[] { "PlayButton", "RefreshButton", "UpdateAllButton" })
                {
                    Field<BarButton>(manageMods, name).Text = new string('W', 30);
                }
                Field<WrapBar>(manageMods, "ActionBar").PerformLayout();

                AssertInsideBars(manageMods);
            });
        }

        // CWAN fork: the search shares the row with the buttons
        [TestCase(650),
         TestCase(300)]
        [Category("Display")]
        public void Bars_AtListWidth_SearchBoxWideEnough(int width)
        {
            WithShown(width, (manageMods, scale) =>
            {
                var search = Field<EditModSearches>(manageMods, "EditModSearches");
                // The first search row comes with the instance's saved searches
                search.SetSearches(new List<ModSearch>());
                Application.DoEvents();
                var all    = Descendants(search).ToArray();
                var box    = all.OfType<TextBox>().First();
                var plus   = all.First(c => c.Name == "AddSearchButton");

                Assert.GreaterOrEqual(box.Width, (int)(120 * scale));
                Assert.LessOrEqual(search.PointToClient(plus.Parent!.PointToScreen(plus.Location)).X + plus.Width,
                                   search.Width);
            });
        }

        // CWAN fork: at every width, not only the two above. Next to the buttons the box was as
        // narrow as 105 where the font left the search between 220 and about 235 of the row
        [Test]
        [Category("Display")]
        public void Bars_EveryListWidth_SearchBoxWideEnough()
        {
            WithShown(1000, (manageMods, scale) =>
            {
                var search = Field<EditModSearches>(manageMods, "EditModSearches");
                search.SetSearches(new List<ModSearch>());
                Application.DoEvents();
                var box  = Descendants(search).OfType<TextBox>().First();
                var form = manageMods.FindForm()!;
                for (var width = 1000; width >= 300; width -= 3)
                {
                    form.ClientSize = new Size((int)(width * scale), form.ClientSize.Height);
                    Application.DoEvents();

                    Assert.GreaterOrEqual(box.Width, (int)(120 * scale), $"at {width}");
                }
            });
        }

        // CWAN fork: the detailed search is wide enough for its toggles
        [TestCase(650),
         TestCase(300)]
        [Category("Display")]
        public void SearchDetails_AtListWidth_TogglesWhole(int width)
        {
            WithShown(width, (manageMods, scale) =>
            {
                var search = Field<EditModSearches>(manageMods, "EditModSearches");
                // The first search row comes with the instance's saved searches
                search.SetSearches(new List<ModSearch>());
                Application.DoEvents();
                var editor = Descendants(search).OfType<EditModSearch>().First();
                editor.ExpandCollapse();
                Application.DoEvents();
                var details = (EditModSearchDetails)typeof(EditModSearch)
                    .GetField("SearchDetails", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .GetValue(editor)!;
                var toggles = details.Controls.OfType<TriStateToggle>().ToArray();

                Assert.IsNotEmpty(toggles);
                foreach (var t in toggles)
                {
                    Assert.LessOrEqual(t.Right, details.ClientSize.Width, t.Name);
                }
                editor.ExpandCollapse();
            });
        }

        private static IEnumerable<Control> Descendants(Control parent)
            => parent.Controls.Cast<Control>()
                              .SelectMany(c => Enumerable.Repeat(c, 1).Concat(Descendants(c)));

        private static void WithShown(int width, Action<ManageMods, float> test)
        {
            using (var form = new Form() { StartPosition = FormStartPosition.Manual,
                                           Location      = new Point(0, 0) })
            using (var manageMods = new ManageMods())
            {
                float scale;
                using (var g = form.CreateGraphics())
                {
                    scale = g.DpiX / 96;
                }
                form.ClientSize = new Size((int)(width * scale), (int)(400 * scale));
                manageMods.Dock = DockStyle.Fill;
                form.Controls.Add(manageMods);
                form.Show();
                Application.DoEvents();
                test(manageMods, scale);
                form.Close();
            }
        }

        // CWAN fork: the toolbar
        [TestCase(650),
         TestCase(300)]
        [Category("Display")]
        public void Bars_PlayAndItsMenu_Touch(int width)
        {
            WithShown(width, (manageMods, scale) =>
            {
                var play  = Field<BarButton>(manageMods, "PlayButton");
                var arrow = Field<BarButton>(manageMods, "PlayMenuButton");

                Assert.AreEqual(play.Right - 1, arrow.Left);
                Assert.AreEqual(play.Top, arrow.Top);
                Assert.AreEqual(play.Height, arrow.Height);
            });
        }

        [TestCase(900, false),
         TestCase(300, true)]
        [Category("Display")]
        public void Bars_SearchRow_CentredOnButtons(int width, bool ownRow)
        {
            WithShown(width, (manageMods, scale) =>
            {
                var search = Field<EditModSearches>(manageMods, "EditModSearches");
                search.SetSearches(new List<ModSearch>());
                Application.DoEvents();
                var bar    = Field<WrapBar>(manageMods, "ActionBar");
                var play   = Field<BarButton>(manageMods, "PlayButton");
                var all    = Descendants(search).ToArray();
                var box    = all.OfType<TextBox>().First();
                var editor = (Control)all.OfType<EditModSearch>().First();
                var label  = Descendants(editor).OfType<Label>().First(l => l.Visible);
                var expand = Descendants(editor).OfType<CheckBox>().First();
                var plus   = all.First(c => c.Name == "AddSearchButton");

                Rectangle In(Control c, Control where)
                    => where.RectangleToClient(c.Parent!.RectangleToScreen(c.Bounds));
                double Middle(Rectangle r) => r.Top + (r.Height / 2.0);

                if (ownRow)
                {
                    Assert.AreEqual(Middle(editor.ClientRectangle), Middle(box.Bounds), 1);
                }
                else
                {
                    Assert.AreEqual(Middle(In(play, bar)), Middle(In(box, bar)), 1);
                    Assert.AreEqual(Middle(In(play, bar)), Middle(In(label, bar)), 2);
                }
                Assert.AreEqual(box.Top, expand.Top);
                Assert.AreEqual(In(box, search).Top, In(plus, search).Top);
            });
        }

        [Test]
        [Category("Display")]
        public void Bars_ManageInstances_RaisesEvent()
        {
            WithShown(900, (manageMods, scale) =>
            {
                var raised = 0;
                manageMods.ManageInstances += () => ++raised;
                var button = Field<BarButton>(manageMods, "InstancesButton");
                var bar    = Field<WrapBar>(manageMods, "ActionBar");

                button.PerformClick();

                Assert.AreEqual(1, raised);
                Assert.AreEqual(bar.Controls.IndexOf(Field<BarButton>(manageMods, "PlayMenuButton")) + 1,
                                bar.Controls.IndexOf(button));
                Assert.AreEqual(CKAN.GUI.Properties.Resources.ManageModsInstancesButton, button.Text);
            });
        }

        private static void AssertInsideBars(ManageMods manageMods)
        {
            var grid = Column(manageMods, "Installed").DataGridView!;
            foreach (var name in new string[] { "ActionBar", "TabBar" })
            {
                var bar = Field<WrapBar>(manageMods, name);
                foreach (Control child in bar.Controls)
                {
                    Assert.IsTrue(bar.ClientRectangle.Contains(child.Bounds),
                                  $"{name} {child.GetType().Name} '{child.Text}' {child.Bounds} in {bar.ClientRectangle}");
                }
                Assert.LessOrEqual(bar.Bottom, grid.Top, name);
            }
        }

        private static T Field<T>(ManageMods manageMods, string name)
            => (T)typeof(ManageMods).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!
                                    .GetValue(manageMods)!;

        // CWAN fork: the tabs
        [Test]
        [Category("Display")]
        public void TabClick_Installed_FiltersListAndLeavesSearchBoxEmpty()
        {
            WithTabs((manageMods, list, grid) =>
            {
                typeof(Button).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance)!
                              .Invoke(Field<BarButton>(manageMods, "TabInstalledButton"),
                                      new object[] { EventArgs.Empty });

                Assert.AreEqual(ModTab.Installed, manageMods.CurrentTab);
                Assert.IsTrue(Field<BarButton>(manageMods, "TabInstalledButton").Selected);
                Assert.IsFalse(Field<BarButton>(manageMods, "TabAllButton").Selected);
                CollectionAssert.AreEquivalent(new string[] { "Kit" }, Shown(grid));
                Assert.IsEmpty(list.MergedSearches.Where(s => s.Installed != true));
            });
        }

        [TestCase(false, ModTab.All),
         TestCase(true,  ModTab.Installed)]
        [Category("Display")]
        public void MoreFilter_ClickedOnInstalledTab_GoesToAllTab(bool merge, ModTab expected)
        {
            WithTabs((manageMods, list, grid) =>
            {
                manageMods.SetTab(ModTab.Installed);

                #pragma warning disable CS0618
                var inst = Main.Instance!.CurrentInstance!;
                #pragma warning restore CS0618
                manageMods.Filter(ModList.FilterToSavedSearch(inst,
                                                              GUIModFilter.Uncached,
                                                              ModuleLabelList.ModuleLabels),
                                  merge);

                Assert.AreEqual(expected, manageMods.CurrentTab);
            });
        }

        [Test]
        [Category("Display")]
        public void FilterAll_ShowsIncompatible_NoTabSelected()
        {
            WithTabs((manageMods, list, grid) =>
            {
                manageMods.SetTab(ModTab.All);
                CollectionAssert.DoesNotContain(Shown(grid), "Ancient");

                typeof(ManageMods).GetMethod("FilterAllButton_Click",
                                             BindingFlags.NonPublic | BindingFlags.Instance)!
                                  .Invoke(manageMods, new object?[] { null, null });

                Assert.AreEqual(ModTab.Everything, manageMods.CurrentTab);
                CollectionAssert.Contains(Shown(grid), "Ancient");
                foreach (var name in new string[] { "TabAllButton", "TabAvailableButton",
                                                    "TabInstalledButton", "TabUpdatesButton" })
                {
                    Assert.IsFalse(Field<BarButton>(manageMods, name).Selected, name);
                }
            });
        }

        [Test]
        [Category("Display")]
        public void ResetFilterAndSelect_IncompatibleMod_Visible()
        {
            WithTabs((manageMods, list, grid) =>
            {
                manageMods.SetTab(ModTab.Installed);

                manageMods.ResetFilterAndSelectModOnList(
                    ((GUIMod)list.full_list_of_mod_rows["Ancient"].Tag!).Module);

                Assert.AreEqual(ModTab.Everything, manageMods.CurrentTab);
                CollectionAssert.Contains(Shown(grid), "Ancient");
            });
        }

        [Test]
        [Category("Display")]
        public void UpdateAll_NoUpdates_DisabledAndUncoloured()
        {
            using (var manageMods = new ManageMods())
            {
                SetUpdateAll(manageMods, 0);

                var button = Field<BarButton>(manageMods, "UpdateAllButton");
                Assert.IsFalse(button.Enabled);
                Assert.AreEqual(SystemColors.Control, button.BackColor);
            }
        }

        [Test]
        [Category("Display")]
        public void UpdateAll_TwoUpdates_TextHasCount()
        {
            using (var manageMods = new ManageMods())
            {
                SetUpdateAll(manageMods, 2);

                var button = Field<BarButton>(manageMods, "UpdateAllButton");
                Assert.AreEqual(string.Format(CKAN.GUI.Properties.Resources.ManageModsUpdateAllCount, 2),
                                button.Text);
                StringAssert.Contains("2", button.Text);
            }
        }

        private static void SetUpdateAll(ManageMods manageMods, int count)
            => typeof(ManageMods).GetMethod("SetUpdateAll", BindingFlags.NonPublic | BindingFlags.Instance)!
                                 .Invoke(manageMods, new object[] { count });

        [Test]
        [Category("Display")]
        public void BarButton_Selected_TextContrastsWithBack()
        {
            using (var button = new BarButton() { Selected = true })
            {
                Assert.Greater(Math.Abs(button.BackColor.GetBrightness() - button.ForeColor.GetBrightness()),
                               0.5f);
            }
        }

        [Test]
        [Category("Display")]
        public void BarButton_Accent_TextIsBlack()
        {
            using (var button = new BarButton() { Accent = Color.Yellow })
            {
                Assert.AreEqual(Color.Yellow, button.BackColor);
                Assert.AreEqual(Color.Black, button.ForeColor);
            }
        }

        [Test]
        [Category("Display")]
        public void BarButton_Disabled_SystemColours()
        {
            using (var button = new BarButton() { Accent = Color.Yellow, Selected = true })
            {
                button.Enabled = false;

                Assert.AreEqual(SystemColors.Control, button.BackColor);
                Assert.AreEqual(SystemColors.ControlText, button.ForeColor);
            }
        }

        /// <summary>
        /// The window's mod list with a mod for another game version, redrawn by the tabs
        /// </summary>
        private static void WithTabs(Action<ManageMods, ModList, DataGridView> test)
        {
            WithWindow((manageMods, list, registry) =>
            {
                var grid = Column(manageMods, "Installed").DataGridView!;
                list.ModFiltersUpdated +=
                    (Action)Delegate.CreateDelegate(typeof(Action), manageMods, "UpdateFilters");
                test(manageMods, list, grid);
            },
            moreMods: new string[]
            {
                @"{ ""identifier"": ""Ancient"", ""version"": ""1.0"", ""ksp_version"": ""0.1"" }",
            });
        }

        private static string[] Shown(DataGridView grid)
            => grid.Rows.Cast<DataGridViewRow>()
                        .Select(row => ((GUIMod)row.Tag!).Identifier)
                        .ToArray();

        // CWAN fork: the update button
        [Test]
        [Category("Display")]
        public void UpdateCell_ModWithUpdate_IsUpdateButton()
        {
            WithWindow((manageMods, list, registry) =>
            {
                var cell = UpdateCell(manageMods, list, "Kit");

                Assert.AreEqual(UpdateButtonCell.Look.Update, cell.CurrentLook);
                Assert.AreEqual(CKAN.GUI.Properties.Resources.ManageModsUpdateButton, cell.ButtonText);
            });
        }

        [Test]
        [Category("Display")]
        public void UpdateCell_TickedAndBack_QueuedThenUpdate()
        {
            WithWindow((manageMods, list, registry) =>
            {
                var cell = UpdateCell(manageMods, list, "Kit");

                cell.Value = true;

                CollectionAssert.AreEquivalent(new string[] { "Update Kit 2.0" },
                                               manageMods.PendingChangeSet.Select(Describe));
                Assert.AreEqual(UpdateButtonCell.Look.Queued, cell.CurrentLook);
                Assert.AreEqual(CKAN.GUI.Properties.Resources.ManageModsUpdateQueuedToolTip,
                                cell.ToolTipText);

                cell.Value = false;

                Assert.IsEmpty(manageMods.PendingChangeSet);
                Assert.AreEqual(UpdateButtonCell.Look.Update, cell.CurrentLook);
                Assert.AreEqual(string.Format(CKAN.GUI.Properties.Resources.ManageModsUpdateButtonToolTip,
                                              // The name MergeWithDefaults gives every mod
                                              "A mod or modpack", "2.0"),
                                cell.ToolTipText);
            });
        }

        [Test]
        [Category("Display")]
        public void UpdateCell_NeededByNewMod_ComesAlong()
        {
            WithWindow((manageMods, list, registry) =>
            {
                var cell  = UpdateCell(manageMods, list, "Kit");
                var multi = list.full_list_of_mod_rows["Multi"].Cells[Column(manageMods, "Installed").Index];

                multi.Value = true;

                Assert.AreEqual(UpdateButtonCell.Look.Queued, cell.CurrentLook);
                Assert.AreEqual(false, cell.Value);
                Assert.AreEqual(string.Format(CKAN.GUI.Properties.Resources.ManageModsUpdateComesAlongToolTip,
                                              "A mod or modpack"),
                                cell.ToolTipText);

                multi.Value = false;

                Assert.AreEqual(UpdateButtonCell.Look.Update, cell.CurrentLook);
                Assert.IsNull(cell.ComesAlongFor);
            });
        }

        // CWAN fork: the details page is opened from the list
        [Test]
        [Category("Display")]
        public void DoubleClick_OnName_RaisesOpenDetails_InstalledUnchanged()
        {
            WithWindow((manageMods, list, registry) =>
            {
                var opened = Opened(manageMods);
                var row    = list.full_list_of_mod_rows["Kit"];

                DoubleClick(manageMods, row, "ModName");

                CollectionAssert.AreEqual(new string[] { "Kit" }, opened);
                Assert.AreEqual(true, InstalledCell(manageMods, list, "Kit").Value);
                Assert.IsEmpty(manageMods.PendingChangeSet);
            });
        }

        [Test]
        [Category("Display")]
        public void DoubleClick_OnInstalledBox_StillToggles()
        {
            WithWindow((manageMods, list, registry) =>
            {
                var opened = Opened(manageMods);

                DoubleClick(manageMods, list.full_list_of_mod_rows["Kit"], "Installed");

                Assert.AreEqual(false, InstalledCell(manageMods, list, "Kit").Value);
                Assert.IsEmpty(opened);
            });
        }

        [Test]
        [Category("Display")]
        public void DoubleClick_OnUpdateCell_NoOpenDetails()
        {
            WithWindow((manageMods, list, registry) =>
            {
                var opened = Opened(manageMods);

                DoubleClick(manageMods, list.full_list_of_mod_rows["Kit"], "UpdateCol");

                Assert.AreEqual(true, InstalledCell(manageMods, list, "Kit").Value);
                Assert.IsEmpty(opened);
            });
        }

        [Test]
        [Category("Display")]
        public void Enter_InList_RaisesOpenDetails()
        {
            WithTabs((manageMods, list, grid) =>
            {
                using (var form = new Form() { ClientSize = new Size(700, 400) })
                {
                    manageMods.Dock = DockStyle.Fill;
                    form.Controls.Add(manageMods);
                    form.Show();
                    manageMods.SetTab(ModTab.All);
                    var opened = Opened(manageMods);
                    grid.CurrentCell = list.full_list_of_mod_rows["Multi"]
                                           .Cells[Column(manageMods, "ModName").Index];
                    grid.Focus();

                    var handled = (bool)typeof(ManageMods)
                                        .GetMethod("ProcessCmdKey",
                                                   BindingFlags.NonPublic | BindingFlags.Instance)!
                                        .Invoke(manageMods, new object[] { new Message(), Keys.Enter })!;

                    Assert.IsTrue(handled);
                    CollectionAssert.AreEqual(new string[] { "Multi" }, opened);
                    form.Controls.Remove(manageMods);
                }
            });
        }

        [Test]
        [Category("Display")]
        public void DetailsCell_Click_RaisesOpenDetails()
        {
            WithTabs((manageMods, list, grid) =>
            {
                manageMods.SetTab(ModTab.All);
                var opened = Opened(manageMods);
                var row    = list.full_list_of_mod_rows["Multi"];
                Assert.IsInstanceOf<DetailsButtonCell>(row.Cells[Column(manageMods, "DetailsCol").Index]);
                void Click(MouseButtons button)
                    => typeof(ManageMods).GetMethod("ModGrid_DetailsClick",
                                                    BindingFlags.NonPublic | BindingFlags.Instance)!
                                         .Invoke(manageMods, new object[]
                                         {
                                             grid, CellMouse(manageMods, row, "DetailsCol", button),
                                         });

                Click(MouseButtons.Right);
                Assert.IsEmpty(opened);
                Click(MouseButtons.Left);

                CollectionAssert.AreEqual(new string[] { "Multi" }, opened);
            });
        }

        [Test]
        [Category("Display")]
        public void ContextMenu_FirstItemIsDetails()
        {
            WithTabs((manageMods, list, grid) =>
            {
                manageMods.SetTab(ModTab.All);
                var opened = Opened(manageMods);
                grid.ClearSelection();
                list.full_list_of_mod_rows["Multi"].Selected = true;
                var menu = Field<ContextMenuStrip>(manageMods, "ModListContextMenuStrip");

                Assert.AreEqual(CKAN.GUI.Properties.Resources.ManageModsDetailsButton, menu.Items[0].Text);
                Assert.IsInstanceOf<ToolStripSeparator>(menu.Items[1]);
                menu.Items[0].PerformClick();

                CollectionAssert.AreEqual(new string[] { "Multi" }, opened);
            });
        }

        [Test]
        [Category("Display")]
        public void DetailsColumn_AfterNameAndFitsTextAtScales()
        {
            using (var manageMods = new ManageMods())
            {
                var details = Column(manageMods, "DetailsCol");
                var name    = Column(manageMods, "ModName");
                Assert.AreEqual(name.Index + 1, details.Index);
                Assert.AreEqual(name.DisplayIndex + 1, details.DisplayIndex);
                foreach (var factor in new float[] { 1, 1.5f, 3 })
                {
                    manageMods.ApplyColumnScale(factor);

                    var text = TextRenderer.MeasureText(CKAN.GUI.Properties.Resources.ManageModsDetailsButton,
                                                        details.DataGridView!.Font).Width;
                    Assert.AreEqual(text + (int)Math.Round(20 * factor), details.Width, $"factor {factor}");
                }
            }
        }

        private static List<string> Opened(ManageMods manageMods)
        {
            var opened = new List<string>();
            manageMods.OpenDetails += mod => opened.Add(mod.Identifier);
            return opened;
        }

        private static DataGridViewCellMouseEventArgs CellMouse(ManageMods      manageMods,
                                                                DataGridViewRow row,
                                                                string          column,
                                                                MouseButtons    button)
            => new DataGridViewCellMouseEventArgs(Column(manageMods, column).Index, row.Index, 0, 0,
                                                  new MouseEventArgs(button, 1, 0, 0, 0));

        private static void DoubleClick(ManageMods manageMods, DataGridViewRow row, string column)
            => typeof(ManageMods).GetMethod("ModGrid_CellMouseDoubleClick",
                                            BindingFlags.NonPublic | BindingFlags.Instance)!
                                 .Invoke(manageMods, new object[]
                                 {
                                     Column(manageMods, "Installed").DataGridView!,
                                     CellMouse(manageMods, row, column, MouseButtons.Left),
                                 });

        [Test]
        [Category("Display")]
        public void ApplyColumnScale_UpdateColumn_FitsButton()
        {
            using (var manageMods = new ManageMods())
            {
                var update = Column(manageMods, "UpdateCol");
                foreach (var factor in new float[] { 1, 1.5f, 2, 3 })
                {
                    manageMods.ApplyColumnScale(factor);

                    var text = new string[] { CKAN.GUI.Properties.Resources.ManageModsUpdateButton,
                                              CKAN.GUI.Properties.Resources.ManageModsUpdateQueued }
                                   .Max(t => TextRenderer.MeasureText(t, update.DataGridView!.Font).Width);
                    Assert.GreaterOrEqual(update.Width, text + (int)Math.Round(20 * factor),
                                          $"factor {factor}");
                }
            }
        }

        [Test]
        [Category("Display")]
        public void ApplyColumnScale_IconColumn_FitsItsHeader()
        {
            using (var manageMods = new ManageMods())
            {
                var icon = Column(manageMods, "IconColumn");
                foreach (var factor in new float[] { 1, 1.25f, 2 })
                {
                    manageMods.ApplyColumnScale(factor);

                    var grid = icon.DataGridView!;
                    var text = TextRenderer.MeasureText(icon.HeaderText,
                                                        grid.ColumnHeadersDefaultCellStyle.Font
                                                            ?? grid.Font).Width;
                    Assert.GreaterOrEqual(icon.Width, text, $"factor {factor}");
                    Assert.AreEqual(DataGridViewTriState.False, icon.HeaderCell.Style.WrapMode);
                }
            }
        }

        [Test]
        [Category("Display")]
        public void AllowClose_TickedAndNo_StaysOpen()
        {
            var ask  = ManageMods.AskQuit;
            var text = "";
            ManageMods.AskQuit = t =>
            {
                text = t;
                return false;
            };
            try
            {
                WithWindow((manageMods, list, registry) =>
                {
                    Assert.IsTrue(manageMods.AllowClose());
                    Assert.AreEqual("", text);

                    InstalledCell(manageMods, list, "Multi").Value = true;

                    Assert.IsFalse(manageMods.AllowClose());
                    StringAssert.StartsWith("These changes aren't in your game yet:", text);
                    StringAssert.EndsWith("Close CWAN anyway?", text);
                });
            }
            finally
            {
                ManageMods.AskQuit = ask;
            }
        }

        // CWAN fork: the play time notes only where a Steam line is there to choose
        [Test]
        [Category("Display")]
        public void PlayMenu_NotesOnlyBesideASteamLine()
        {
            using (var steam = new SteamFixture())
            {
                WithWindow((manageMods, list, registry) =>
                {
                    #pragma warning disable CS0618
                    var window = Main.Instance!;
                    #pragma warning restore CS0618
                    window.Manager.NewSteamLibrary = () => steam.Manager.SteamLibrary;
                    window.configuration = new GUIConfiguration()
                    {
                        CommandLines = new List<string>() { "Wobbly Life.exe", "./Wobbly Life_EOS.exe" },
                    };
                    var menu = Field<ContextMenuStrip>(manageMods, "PlayMenu");
                    ToolStripMenuItem[] Lines()
                    {
                        typeof(ManageMods).GetMethod("FillPlayMenu",
                                                     BindingFlags.NonPublic | BindingFlags.Instance)!
                                          .Invoke(manageMods, null);
                        return menu.Items.OfType<ToolStripMenuItem>()
                                         .Where(item => item.Tag is string)
                                         .ToArray();
                    }

                    var exes = Lines();
                    Assert.AreEqual(2, exes.Length);
                    Assert.IsTrue(exes.All(item => string.IsNullOrEmpty(item.ShortcutKeyDisplayString)));
                    CollectionAssert.AreEqual(window.configuration.CommandLines,
                                              exes.Select(item => item.ToolTipText));

                    window.configuration.CommandLines.Add("steam://rungameid/1211020");
                    var beside = Lines();
                    CollectionAssert.AreEqual(
                        new string[]
                        {
                            "",
                            "",
                            CKAN.GUI.Properties.Resources.ManageModsSteamPlayTimeYesTooltip,
                        },
                        beside.Select(item => item.ShortcutKeyDisplayString));
                    foreach (var item in beside.Take(2))
                    {
                        StringAssert.EndsWith(CKAN.GUI.Properties.Resources.ManageModsPlayNoPlayTime,
                                              item.ToolTipText);
                    }
                });
            }
        }

        private static UpdateButtonCell UpdateCell(ManageMods manageMods, ModList list, string ident)
        {
            var cell = list.full_list_of_mod_rows[ident].Cells[Column(manageMods, "UpdateCol").Index];
            Assert.IsInstanceOf<UpdateButtonCell>(cell);
            return (UpdateButtonCell)cell;
        }

        // CWAN fork: the queue
        [Test]
        [Category("Display")]
        public void ApplyPending_WithChanges_RaisesApplyNotStart()
        {
            WithWindow((manageMods, list, registry) =>
            {
                var applied = new List<List<ModChange>>();
                var started = 0;
                var shown   = 0;
                manageMods.ApplyChangeSet += applied.Add;
                manageMods.StartChangeSet += (changes, conflicts) => ++started;
                manageMods.ShowQueue      += () => ++shown;

                manageMods.ApplyPending();
                Assert.IsEmpty(applied);

                UpdateCell(manageMods, list, "Kit").Value = true;
                manageMods.ApplyPending();

                Assert.AreEqual(1, applied.Count);
                CollectionAssert.AreEqual(manageMods.PendingChangeSet, applied[0]);
                Assert.AreEqual(0, started);
                Assert.AreEqual(0, shown);
            });
        }

        [Test]
        [Category("Display")]
        public void ApplyPending_WithConflicts_ShowsQueue()
        {
            WithWindow((manageMods, list, registry) =>
            {
                var applied = 0;
                var shown   = 0;
                manageMods.ApplyChangeSet += changes => ++applied;
                manageMods.ShowQueue      += () => ++shown;

                InstalledCell(manageMods, list, "Left").Value  = true;
                InstalledCell(manageMods, list, "Right").Value = true;

                Assert.IsTrue(manageMods.HasConflicts);
                manageMods.ApplyPending();

                Assert.AreEqual(0, applied);
                Assert.AreEqual(1, shown);
            },
            moreMods: new string[]
            {
                @"{ ""identifier"": ""Left"", ""version"": ""1.0"",
                    ""conflicts"": [ { ""name"": ""Right"" } ] }",
                @"{ ""identifier"": ""Right"", ""version"": ""1.0"" }",
            });
        }

        [Test]
        [Category("Display")]
        public void CtrlS_StillApplies()
        {
            WithWindow((manageMods, list, registry) =>
            {
                var applied = 0;
                manageMods.ApplyChangeSet += changes => ++applied;
                UpdateCell(manageMods, list, "Kit").Value = true;

                typeof(ManageMods).GetMethod("ProcessCmdKey", BindingFlags.NonPublic | BindingFlags.Instance)!
                                  .Invoke(manageMods, new object[] { new Message(), Keys.Control | Keys.S });

                Assert.AreEqual(1, applied);
            });
        }

        [TestCase("install"),
         TestCase("update"),
         TestCase("removal"),
         TestCase("older")]
        [Category("Display")]
        public void Undo_EachKind_ListAsBefore(string kind)
        {
            WithWindow((manageMods, list, registry) =>
            {
                switch (kind)
                {
                    case "install":
                        InstalledCell(manageMods, list, "Multi").Value = true;
                        break;
                    case "update":
                        UpdateCell(manageMods, list, "Kit").Value = true;
                        break;
                    case "removal":
                        InstalledCell(manageMods, list, "Kit").Value = false;
                        break;
                    case "older":
                        var gmod = list.Modules.Single(m => m.Identifier == "Kit");
                        gmod.SelectedMod = registry.GetModuleByVersion("Kit", "0.5");
                        break;
                }
                Assert.IsNotEmpty(manageMods.PendingChangeSet);
                var model = QueueModel.Build(manageMods.PendingChangeSet, null,
                                             Array.Empty<ModuleLabel>(), null,
                                             manageMods.InstalledVersionOf, m => false);
                var row = model.Own.Single();
                if (kind == "older")
                {
                    Assert.AreEqual("Go back from 1.0 to 0.5", row.Action);
                }

                manageMods.RemoveChangesetItem(row.UndoChange!);

                Assert.IsEmpty(manageMods.PendingChangeSet);
            },
            moreMods: new string[] { @"{ ""identifier"": ""Kit"", ""version"": ""0.5"" }" });
        }

        // CWAN fork: the buttons of the details page
        private static GUIMod Mod(ModList list, string identifier)
            => list.Modules.Single(m => m.Identifier == identifier);

        [Test]
        [Category("Display")]
        public void SetInstalledBox_True_SameChangeSetAsTickingTheBox()
        {
            WithWindow((manageMods, list, registry) =>
            {
                var cell = InstalledCell(manageMods, list, "Multi");
                cell.Value = true;
                var ticked = manageMods.PendingChangeSet.Select(Describe).ToArray();
                cell.Value = false;

                manageMods.SetInstalledBox(Mod(list, "Multi"), true);

                Assert.IsNotEmpty(ticked);
                CollectionAssert.AreEquivalent(ticked, manageMods.PendingChangeSet.Select(Describe));
            });
        }

        [Test]
        [Category("Display")]
        public void SetUpdateBox_True_SameChangeSetAsUpdateCell()
        {
            WithWindow((manageMods, list, registry) =>
            {
                manageMods.SetUpdateBox(Mod(list, "Kit"), true);

                CollectionAssert.AreEquivalent(new string[] { "Update Kit 2.0" },
                                               manageMods.PendingChangeSet.Select(Describe));
            });
        }

        [Test]
        [Category("Display")]
        public void SetInstalledBox_False_QueuesRemoval()
        {
            WithWindow((manageMods, list, registry) =>
            {
                manageMods.SetInstalledBox(Mod(list, "Kit"), false);

                CollectionAssert.AreEquivalent(new string[] { "Remove Kit 1.0" },
                                               manageMods.PendingChangeSet.Select(Describe));
            });
        }

        [Test]
        [Category("Display")]
        public void SetInstalledBox_ThenRemoveChangesetItem_ChangeSetEmpty()
        {
            WithWindow((manageMods, list, registry) =>
            {
                manageMods.SetInstalledBox(Mod(list, "Multi"), true);

                manageMods.RemoveChangesetItem(
                    manageMods.PendingChangeSet.Single(ch => ch.Mod.identifier == "Multi"));

                Assert.IsEmpty(manageMods.PendingChangeSet);
            });
        }

        [Test]
        [Category("Display")]
        public void SetInstalledBox_RowFilteredOut_StillQueues()
        {
            WithTabs((manageMods, list, grid) =>
            {
                manageMods.SetTab(ModTab.Installed);
                Assert.IsNull(list.full_list_of_mod_rows["Multi"].DataGridView);

                manageMods.SetInstalledBox(Mod(list, "Multi"), true);

                Assert.IsTrue(manageMods.PendingChangeSet.Any(ch => ch.Mod.identifier == "Multi"
                                                                    && ch.ChangeType == GUIModChangeType.Install));
            });
        }

        [Test]
        [Category("Display")]
        public void SetInstalledBox_NoBox_DoesNothing()
        {
            WithTabs((manageMods, list, grid) =>
            {
                manageMods.SetInstalledBox(Mod(list, "Ancient"), true);

                Assert.IsEmpty(manageMods.PendingChangeSet);
            });
        }

        [Test]
        [Category("Display")]
        public void DetailsActionsFor_EachKindOfRow()
        {
            WithTabs((manageMods, list, grid) =>
            {
                DetailsActionKind Kind(string identifier)
                    => manageMods.DetailsActionsFor(Mod(list, identifier), null).Kind;

                Assert.AreEqual(DetailsActionKind.Install,         Kind("Multi"));
                Assert.AreEqual(DetailsActionKind.UpdateAndRemove, Kind("Kit"));
                Assert.AreEqual(DetailsActionKind.None,            Kind("Ancient"));
            });
        }

        private static DataGridViewCell InstalledCell(ManageMods manageMods, ModList list, string identifier)
            => list.full_list_of_mod_rows[identifier]
                   .Cells[Column(manageMods, "Installed").Index];

        private static string Describe(ModChange ch)
            => ch is ModUpgrade upg ? $"Update {ch.Mod.identifier} {upg.targetMod.version}"
                                    : $"{ch.ChangeType} {ch.Mod.identifier} {ch.Mod.version}";

        private static DataGridViewColumn Column(ManageMods manageMods, string name)
            => (DataGridViewColumn)typeof(ManageMods)
                   .GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!
                   .GetValue(manageMods)!;

        /// <summary>
        /// The mod list with Kit 1.0 installed, Kit 2.0 and two versions of Multi to be had
        /// </summary>
        // CWAN fork: the tiles view
        [Test]
        [Category("Display")]
        public void SetView_TilesAndBack_ShowsOneOfTheTwo()
        {
            WithTiles((manageMods, list, grid, tiles) =>
            {
                var columns = Field<BarButton>(manageMods, "ColumnsButton");
                Assert.IsTrue(grid.Visible);
                Assert.IsFalse(tiles.Visible);

                manageMods.SetView(true);

                Assert.IsTrue(tiles.Visible);
                Assert.IsFalse(grid.Visible);
                Assert.IsFalse(columns.Visible);
                Assert.IsTrue(Field<BarButton>(manageMods, "ViewTilesButton").Selected);
                Assert.IsFalse(Field<BarButton>(manageMods, "ViewTableButton").Selected);
                Assert.AreEqual(grid.Rows.Count, tiles.ItemCount);

                manageMods.SetView(false);

                Assert.IsTrue(grid.Visible);
                Assert.IsFalse(tiles.Visible);
                Assert.IsTrue(columns.Visible);
                Assert.IsTrue(Field<BarButton>(manageMods, "ViewTableButton").Selected);
            });
        }

        [Test]
        [Category("Display")]
        public void TileMove_SelectedModuleFollows()
        {
            WithTiles((manageMods, list, grid, tiles) =>
            {
                manageMods.SetView(true);
                Press(tiles, Keys.Home);
                Press(tiles, Keys.Right);
                Press(tiles, Keys.Right);

                Assert.AreEqual(2, tiles.Current);
                Assert.AreEqual(tiles.CurrentMod!.Identifier, manageMods.SelectedModule!.Identifier);
                Assert.AreEqual(1, manageMods.SelectedModules.Count());
            });
        }

        [Test]
        [Category("Display")]
        public void FocusMod_TilesShown_CurrentTileMoves()
        {
            WithTiles((manageMods, list, grid, tiles) =>
            {
                manageMods.SetView(true);

                manageMods.FocusMod("Multi", true);

                Assert.AreEqual("Multi", tiles.CurrentMod!.Identifier);
                Assert.AreEqual("Multi", manageMods.SelectedModule!.Identifier);
            });
        }

        [Test]
        [Category("Display")]
        public void SetTab_TilesShown_SameModsAsGrid()
        {
            WithTiles((manageMods, list, grid, tiles) =>
            {
                manageMods.SetView(true);
                manageMods.FocusMod("Kit", true);

                manageMods.SetTab(ModTab.Installed);

                Assert.AreEqual(1, tiles.ItemCount);
                Assert.AreEqual("Kit", tiles.CurrentMod!.Identifier);

                manageMods.SetTab(ModTab.All);

                Assert.AreEqual("Kit", tiles.CurrentMod!.Identifier);
                // Reading the identifiers moves the current tile
                CollectionAssert.AreEqual(Shown(grid),
                                          Enumerable.Range(0, tiles.ItemCount)
                                                    .Select(i => Identifier(tiles, i))
                                                    .ToArray());
            });
        }

        // Mono's grid moves to the first row when it appears for the first time
        [Test]
        [Category("Display")]
        public void SetView_TilesFirstThenTable_SelectionKept()
        {
            WithWindow((manageMods, list, registry) =>
            {
                var grid = Column(manageMods, "Installed").DataGridView!;
                using (var form = new Form() { ClientSize = new Size(700, 400) })
                {
                    manageMods.SetView(true);
                    manageMods.Dock = DockStyle.Fill;
                    form.Controls.Add(manageMods);
                    form.Show();
                    Application.DoEvents();
                    manageMods.FocusMod("Multi", true);

                    manageMods.SetView(false);
                    Application.DoEvents();

                    Assert.AreEqual("Multi", (grid.CurrentRow!.Tag as GUIMod)!.Identifier);
                    Assert.AreEqual("Multi", manageMods.SelectedModule!.Identifier);
                    form.Close();
                }
            });
        }

        [Test]
        [Category("Display")]
        public void SetView_PlayersChoice_Remembered()
        {
            WithWindow((manageMods, list, registry) =>
            {
                var config = new GUIConfiguration();
                #pragma warning disable CS0618
                var window = Main.Instance!;
                #pragma warning restore CS0618
                window.configuration = config;

                manageMods.SetView(true);
                Assert.IsTrue(config.ModListTiles);

                manageMods.SetView(false, save: false);
                Assert.IsTrue(config.ModListTiles);

                manageMods.SetView(true, save: false);
                manageMods.SetView(false);
                Assert.IsFalse(config.ModListTiles);
            });
        }

        [Test]
        [Category("Display")]
        public void Enter_OnTile_RaisesOpenDetails()
        {
            WithTiles((manageMods, list, grid, tiles) =>
            {
                var opened = Opened(manageMods);
                manageMods.SetView(true);
                manageMods.FocusMod("Multi", true);
                manageMods.FocusList();
                Application.DoEvents();
                Assert.IsTrue(tiles.Focused);

                var args = new object[] { new Message(), Keys.Enter };
                typeof(ManageMods).GetMethod("ProcessCmdKey", BindingFlags.NonPublic | BindingFlags.Instance)!
                                  .Invoke(manageMods, args);

                CollectionAssert.AreEqual(new string[] { "Multi" }, opened);
            });
        }

        // CWAN fork: a changed list opens at its top, unless the current mod is still in it
        [TestCase("M0", false, false),
         TestCase("M",  true,  false),
         TestCase("M",  false, true)]
        [Category("Display")]
        public void UpdateFilters_Tiles_TopWhenTheCurrentModIsGone(string search, bool stays,
                                                                   bool noneSelected)
        {
            WithWindow((manageMods, list, registry) =>
            {
                list.ModFiltersUpdated +=
                    (Action)Delegate.CreateDelegate(typeof(Action), manageMods, "UpdateFilters");
                using (var form = new Form() { ClientSize = new Size(300, 250) })
                {
                    manageMods.Dock = DockStyle.Fill;
                    form.Controls.Add(manageMods);
                    form.Show();
                    Application.DoEvents();
                    var tiles = Field<ModTileView>(manageMods, "TileView");
                    var grid  = Column(manageMods, "Installed").DataGridView!;
                    manageMods.SetView(true);
                    var row = grid.Rows.Cast<DataGridViewRow>()
                                       .Single(r => ((GUIMod)r.Tag!).Identifier == "M15");
                    grid.CurrentCell = row.Cells[((DataGridViewColumn)Field<DataGridViewColumn>(manageMods, "ModName")).Index];
                    tiles.EnsureVisible(tiles.ItemCount - 1);
                    Assert.Greater(tiles.ScrollValue, 0);
                    if (noneSelected)
                    {
                        grid.CurrentCell = null;
                    }

                    manageMods.Filter(new SavedSearch() { Values = new List<string>() { search } }, false);
                    Application.DoEvents();

                    if (stays)
                    {
                        Assert.AreEqual("M15", tiles.CurrentMod?.Identifier);
                        var tile = tiles.PartBounds(tiles.Current, TilePart.Tile);
                        Assert.IsTrue(tile.Bottom > 0 && tile.Top < tiles.ClientSize.Height, tile.ToString());
                    }
                    else
                    {
                        // The grid may make its first row current; the list still opens at its top
                        Assert.AreEqual(0, tiles.ScrollValue);
                    }
                    form.Close();
                }
            },
            moreMods: Enumerable.Range(1, 20)
                                .Select(i => $@"{{ ""identifier"": ""M{i:00}"", ""version"": ""1.0"" }}")
                                .ToArray());
        }

        // CWAN fork: the hidden grid shows no tool tips over the tiles
        [Test]
        [Category("Display")]
        public void SetView_GridToolTipsOnlyInTheTable()
        {
            WithTiles((manageMods, list, grid, tiles) =>
            {
                manageMods.SetView(true);
                Assert.IsFalse(grid.ShowCellToolTips);
                manageMods.SetView(false);
                Assert.IsTrue(grid.ShowCellToolTips);
            });
        }

        // CWAN fork: the wheel goes to the tiles only while they're shown
        [Test]
        [Category("Display")]
        public void WheelOverTiles_TableShown_False()
        {
            WithTiles((manageMods, list, grid, tiles) =>
            {
                Assert.IsFalse(manageMods.WheelOverTiles(IntPtr.Zero, -120));
            });
        }

        [Test]
        [Category("Display")]
        public void SetViewTiles_SeveralRowsSelected_OnlyTheCurrentStays()
        {
            WithTiles((manageMods, list, grid, tiles) =>
            {
                grid.CurrentCell = grid.Rows[0].Cells[grid.CurrentCell?.ColumnIndex ?? 1];
                grid.Rows[0].Selected = true;
                grid.Rows[1].Selected = true;
                Assert.AreEqual(2, grid.SelectedRows.Count);

                manageMods.SetView(true);

                Assert.AreEqual(1, grid.SelectedRows.Count);
                Assert.AreSame(tiles.CurrentMod, grid.SelectedRows[0].Tag);
            });
        }

        [Test]
        [Category("Display")]
        public void TileInfoFor_QueuedUpdate_UndoAndActionText()
        {
            WithWindow((manageMods, list, registry) =>
            {
                var kit = list.Modules.Single(m => m.Identifier == "Kit");

                var before = manageMods.TileInfoFor(kit);

                Assert.AreEqual(TileButton.Update, before.Left);
                Assert.AreEqual(TileButton.Remove, before.Right);
                Assert.AreEqual(TileBand.Update, before.Band);

                UpdateCell(manageMods, list, "Kit").Value = true;
                manageMods.SetQueue(QueueModel.Build(manageMods.PendingChangeSet, null,
                                                     Array.Empty<ModuleLabel>(), null,
                                                     manageMods.InstalledVersionOf, m => false));

                var after = manageMods.TileInfoFor(kit);

                Assert.AreEqual(TileBand.Queued, after.Band);
                Assert.AreEqual(TileButton.Undo, after.Left);
                Assert.IsNotNull(after.Undo);
                StringAssert.Contains("2.0", after.Status);
            });
        }

        [Test]
        [Category("Display")]
        public void TileInstall_TicksTheBox()
        {
            WithTiles((manageMods, list, grid, tiles) =>
            {
                manageMods.SetView(true);

                ClickTile(tiles, "Multi", TilePart.Left);

                Assert.AreEqual(true, InstalledCell(manageMods, list, "Multi").Value);
                Assert.IsTrue(manageMods.PendingChangeSet.Any(ch => ch.Mod.identifier == "Multi"
                                                                    && ch.ChangeType == GUIModChangeType.Install));
            });
        }

        [Test]
        [Category("Display")]
        public void TileUpdate_PressesTheUpdateButton()
        {
            WithTiles((manageMods, list, grid, tiles) =>
            {
                manageMods.SetView(true);

                ClickTile(tiles, "Kit", TilePart.Left);

                Assert.AreEqual(UpdateButtonCell.Look.Queued, UpdateCell(manageMods, list, "Kit").CurrentLook);
                CollectionAssert.AreEquivalent(new string[] { "Update Kit 2.0" },
                                               manageMods.PendingChangeSet.Select(Describe));
            });
        }

        [Test]
        [Category("Display")]
        public void TileRemove_UnticksTheBox()
        {
            WithTiles((manageMods, list, grid, tiles) =>
            {
                manageMods.SetView(true);

                ClickTile(tiles, "Kit", TilePart.Right);

                Assert.AreEqual(false, InstalledCell(manageMods, list, "Kit").Value);
                CollectionAssert.AreEquivalent(new string[] { "Remove Kit 1.0" },
                                               manageMods.PendingChangeSet.Select(Describe));
            });
        }

        [Test]
        [Category("Display")]
        public void TileUndo_RaisesTheQueuedChange()
        {
            WithTiles((manageMods, list, grid, tiles) =>
            {
                manageMods.SetView(true);
                var undone = new List<ModChange>();
                manageMods.UndoRequested += undone.Add;
                // Far apart, else the second is a double click's
                var now = 0L;
                tiles.Clock = () => now += 10000;
                ClickTile(tiles, "Kit", TilePart.Left);
                var model = QueueModel.Build(manageMods.PendingChangeSet, null,
                                             Array.Empty<ModuleLabel>(), null,
                                             manageMods.InstalledVersionOf, m => false);
                manageMods.SetQueue(model);

                ClickTile(tiles, "Kit", TilePart.Left);

                Assert.AreSame(model.Own.Single().UndoChange, undone.Single());
            });
        }

        [Test]
        [Category("Display")]
        public void TileAction_RowFilteredOut_StillQueues()
        {
            WithTiles((manageMods, list, grid, tiles) =>
            {
                manageMods.SetView(true);
                var multi = Mod(list, "Multi");
                manageMods.SetTab(ModTab.Installed);
                Assert.IsNull(list.full_list_of_mod_rows["Multi"].DataGridView);

                typeof(ManageMods).GetMethod("TileButtonClicked",
                                             BindingFlags.NonPublic | BindingFlags.Instance)!
                                  .Invoke(manageMods, new object[] { multi, TileButton.Install });

                Assert.IsTrue(manageMods.PendingChangeSet.Any(ch => ch.Mod.identifier == "Multi"));
            });
        }

        [Test]
        [Category("Display")]
        public void TileMenuKey_OpensTheListMenu()
        {
            WithTiles((manageMods, list, grid, tiles) =>
            {
                manageMods.SetView(true);
                manageMods.FocusMod("Multi", true);
                var menu = Field<ContextMenuStrip>(manageMods, "ModListContextMenuStrip");

                Press(tiles, Keys.Apps);

                Assert.IsTrue(menu.Visible);
                menu.Close();
            });
        }

        private static void ClickTile(ModTileView tiles, string identifier, TilePart part)
        {
            var bounds = tiles.PartBounds(tiles.IndexOf(identifier), part);
            var args   = new MouseEventArgs(MouseButtons.Left, 1, bounds.X + (bounds.Width / 2),
                                            bounds.Y + (bounds.Height / 2), 0);
            foreach (var method in new string[] { "OnMouseDown", "OnMouseUp" })
            {
                typeof(Control).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!
                               .Invoke(tiles, new object[] { args });
            }
        }

        private static string Identifier(ModTileView tiles, int index)
        {
            tiles.Current = index;
            return tiles.CurrentMod!.Identifier;
        }

        private static void Press(Control control, Keys key)
            => typeof(Control).GetMethod("OnKeyDown", BindingFlags.NonPublic | BindingFlags.Instance)!
                              .Invoke(control, new object[] { new KeyEventArgs(key) });

        /// <summary>The list in a shown window, with its tiles</summary>
        private static void WithTiles(Action<ManageMods, ModList, DataGridView, ModTileView> test)
        {
            WithTabs((manageMods, list, grid) =>
            {
                using (var form = new Form() { ClientSize = new Size(700, 500) })
                {
                    manageMods.Dock = DockStyle.Fill;
                    form.Controls.Add(manageMods);
                    form.Show();
                    Application.DoEvents();
                    test(manageMods, list, grid,
                         Field<ModTileView>(manageMods, "TileView"));
                    form.Close();
                }
            });
        }

        // CWAN fork: what a search finds by its name comes first, whatever the column says
        [Test]
        public void Search_NameMatchesFirstInTheRows()
        {
            WithWindow((manageMods, list, registry) =>
            {
                var grid = (DataGridView)Column(manageMods, "Installed").DataGridView!;
                list.ModFiltersUpdated +=
                    (Action)Delegate.CreateDelegate(typeof(Action), manageMods, "UpdateFilters");

                #pragma warning disable CS0618
                var game = Main.Instance!.Manager.CurrentInstance!;
                #pragma warning restore CS0618
                list.SetSearches(new List<ModSearch>
                {
                    ModSearch.Parse(ModuleLabelList.GetDefaultLabels(), game, "tornado")!,
                });

                CollectionAssert.AreEqual(new string[] { "Tornado", "Aardvark" }, Shown(grid));
            },
            moreMods: new string[]
            {
                @"{ ""identifier"": ""Aardvark"", ""name"": ""Aardvark"", ""version"": ""1.0"", ""abstract"": ""Better tornado"" }",
                @"{ ""identifier"": ""Tornado"", ""name"": ""Tornado"", ""version"": ""1.0"" }",
            });
        }

        // CWAN fork: with a typed search the empty list says where the commands are
        [Test]
        [Category("Display")]
        public void EmptyTiles_SearchSaysWhereCommandsAre()
        {
            WithWindow((manageMods, list, registry) =>
            {
                const string none  = "No mods to show here";
                const string noHit = "No mods match. For commands, open Help, then Console and commands.";
                var view = Field<ModTileView>(manageMods, "TileView");
                string Shown()
                {
                    typeof(ManageMods).GetMethod("SyncTiles", BindingFlags.NonPublic | BindingFlags.Instance)!
                                      .Invoke(manageMods, null);
                    // A screen reader hears it where no tile is shown
                    view.SetItems(Array.Empty<GUIMod>());
                    Assert.AreEqual(view.EmptyText, view.AccessibilityObject.Description);
                    return view.EmptyText;
                }
                using var game = new DisposableKSP();
                var search = ModSearch.Parse(ModuleLabelList.GetDefaultLabels(), game.KSP, "zzzz")!;

                Assert.AreEqual(none, Shown());
                // A tab's own filter isn't a search
                list.SetTab(search);
                Assert.AreEqual(none, Shown());
                list.SetSearches(new List<ModSearch>() { search });
                Assert.AreEqual(noHit, Shown());
                list.SetSearches(new List<ModSearch>());
                Assert.AreEqual(none, Shown());
            });
        }

        internal static void WithWindow(Action<ManageMods, ModList, CKAN.Registry> test,
                                       string? held = null, string? installedToo = null,
                                       params string[] moreMods)
        {
            var user = new NullUser();
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repo     = new TemporaryRepository(
                                      RelationshipResolverTests.MergeWithDefaults(
                                          @"{ ""identifier"": ""Kit"", ""version"": ""1.0"" }",
                                          @"{ ""identifier"": ""Kit"", ""version"": ""2.0"" }",
                                          @"{ ""identifier"": ""Multi"", ""version"": ""1.0"",
                                              ""depends"": [ { ""name"": ""Kit"" } ] }",
                                          @"{ ""identifier"": ""Broken"", ""version"": ""1.0"" }",
                                          @"{ ""identifier"": ""Broken"", ""version"": ""2.0"",
                                              ""depends"": [ { ""name"": ""Nowhere"" } ] }",
                                          @"{ ""identifier"": ""Multi"", ""version"": ""2.0"",
                                              ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""2.0"" } ] }")
                                      .Concat(RelationshipResolverTests.MergeWithDefaults(moreMods))
                                      .ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            using (var gameDirs = new GameInstanceManager(user, config))
            using (var graphics = Graphics.FromImage(EmbeddedImages.apply))
            {
                gameDirs.SetCurrentInstance(inst.KSP);
                var registry = regMgr.registry;
                registry.RegisterModule(registry.AvailableByIdentifier("Kit")
                                                .Single(m => m.version.ToString() == "1.0"),
                                        Array.Empty<string>(), inst.KSP, false);
                if (installedToo != null)
                {
                    registry.RegisterModule(registry.AvailableByIdentifier(installedToo)
                                                    .Single(m => m.version.ToString() == "1.0"),
                                            Array.Empty<string>(), inst.KSP, false);
                }
                var labels    = ModuleLabelList.GetDefaultLabels();
                if (held != null)
                {
                    labels.LabelsFor(inst.KSP.Name).First(l => l.HoldVersion).Add(inst.KSP.Game, held);
                }
                var guiConfig = new GUIConfiguration();
                var list      = new ModList(ModList.GetGUIMods(registry, repoData.Manager, inst.KSP,
                                                               labels, cache, guiConfig)
                                                   .ToArray(),
                                            inst.KSP, labels, new ModuleTagList(),
                                            guiConfig, graphics);
                WithMainWindowFor(gameDirs, () =>
                {
                    using (var manageMods = new ManageMods())
                    {
                        typeof(ManageMods).GetProperty(nameof(ManageMods.MainModList))!
                                          .SetValue(manageMods, list);
                        var grid = (DataGridView)Column(manageMods, "Installed").DataGridView!;
                        grid.Rows.AddRange(list.full_list_of_mod_rows.Values.ToArray());
                        // As the window does when it fills the list
                        var changed = (PropertyChangedEventHandler)Delegate.CreateDelegate(
                                          typeof(PropertyChangedEventHandler), manageMods,
                                          "guiModule_PropertyChanged");
                        foreach (var gmod in list.Modules)
                        {
                            gmod.PropertyChanged += changed;
                        }
                        test(manageMods, list, registry);
                    }
                });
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
            typeof(Main).GetField(nameof(Main.currentUser))!.SetValue(window, new NullUser());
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
