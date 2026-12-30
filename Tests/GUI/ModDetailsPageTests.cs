#if NETFRAMEWORK || WINDOWS

using System;
using System.Drawing;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN;
using CKAN.GUI;
using CKAN.Versioning;
using Tests.Core.Configuration;
using Tests.Data;

// The WinForms designer namespaces have a CategoryAttribute too
using CategoryAttribute = NUnit.Framework.CategoryAttribute;

namespace Tests.GUI
{
    /// <summary>
    /// CWAN fork: the details page, alone in a form, as the main window can't be built here
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    [Category("Display")]
    public class ModDetailsPageTests
    {
        [Test]
        public void Page_SetModule_TitleAndInfoFollow()
        {
            WithPage((page, mod) =>
            {
                page.SelectedModule = mod;

                Assert.AreEqual(mod.Name, Field<Label>(page, "TitleLabel").Text);
                Assert.AreSame(mod, page.Info.SelectedModule);
                // The header has the name, so the details don't repeat it
                Assert.IsFalse(Descendants(page.Info).First(c => c.Name == "MetadataModuleNameTextBox")
                                                     .Visible);

                page.SelectedModule = null;

                Assert.AreEqual("", Field<Label>(page, "TitleLabel").Text);
                Assert.IsNull(page.Info.SelectedModule);
            });
        }

        [Test]
        public void Page_ByLine_ShownWithAuthorsOnly()
        {
            WithPage((page, mod) =>
            {
                var by = Field<Label>(page, "ByLabel");

                page.SelectedModule = mod;
                Application.DoEvents();
                Assert.IsNotEmpty(mod.Authors);
                Assert.AreEqual(AuthorTexts.ByLine(mod.Authors), by.Text);
                Assert.AreEqual(DarkTheme.Tiles.Dim, by.ForeColor);
                Assert.IsTrue(by.Visible);
                Assert.AreEqual(Field<Label>(page, "TitleLabel").Left, by.Padding.Left);
                Assert.Less(by.Top, page.Info.Top);

                page.SelectedModule = null;
                Assert.AreEqual("", by.Text);
                Assert.IsFalse(by.Visible);
            });
        }

        [Test]
        public void Page_Manual_ShownForWebAddressesOnly()
        {
            WithPage((page, mod) =>
            {
                var button = Field<Button>(page, "ManualButton");
                var opened = new List<string>();
                page.OpenUrl = opened.Add;
                page.SetActions(DetailsActions.For(false, true, false, "1.0", null));

                page.SelectedModule = mod;
                Application.DoEvents();
                Assert.IsFalse(button.Visible);

                mod.Module.resources!.manual = new Uri("ftp://example.com/manual");
                page.SelectedModule = mod;
                Assert.IsFalse(button.Visible);

                mod.Module.resources!.manual = new Uri("https://example.com/manual");
                page.SelectedModule = mod;
                Application.DoEvents();
                Assert.IsTrue(button.Visible);
                Assert.IsFalse(button.Focused);

                button.PerformClick();
                CollectionAssert.AreEqual(new string[] { "https://example.com/manual" }, opened);

                page.SelectedModule = null;
                Assert.IsFalse(button.Visible);
            });
        }

        [TestCase(Keys.Escape,             "Back"),
         TestCase(Keys.Alt | Keys.Left,    "Back")]
        public void Page_Keys_Raise(Keys keys, string expected)
        {
            WithPage((page, mod) =>
            {
                var raised = "";
                page.Back += () => raised += "Back";

                var handled = (bool)typeof(ModDetailsPage)
                                    .GetMethod("ProcessCmdKey", BindingFlags.NonPublic | BindingFlags.Instance)!
                                    .Invoke(page, new object[] { new Message(), keys })!;

                Assert.IsTrue(handled);
                Assert.AreEqual(expected, raised);
            });
        }

        [Test]
        public void Page_AltRight_NotHandled()
        {
            WithPage((page, mod) =>
            {
                var raised = 0;
                page.Back += () => ++raised;

                var handled = (bool)typeof(ModDetailsPage)
                                    .GetMethod("ProcessCmdKey", BindingFlags.NonPublic | BindingFlags.Instance)!
                                    .Invoke(page, new object[] { new Message(), Keys.Alt | Keys.Right })!;

                Assert.IsFalse(handled);
                Assert.AreEqual(0, raised);
            });
        }

        [Test]
        public void Page_NoForwardOrHistoryButtons()
        {
            WithPage((page, mod) =>
            {
                foreach (var name in new string[] { "NavBackButton", "NavForwardButton" })
                {
                    Assert.IsNull(typeof(ModDetailsPage).GetField(name, BindingFlags.NonPublic
                                                                        | BindingFlags.Instance));
                }
                var title = Field<Label>(page, "TitleLabel");
                Assert.AreEqual(1, title.Parent!.Controls.OfType<BarButton>()
                                                .Count(b => b.TabIndex < title.TabIndex));
            });
        }

        [Test]
        public void Page_Back_FocusableAndInsideHeader()
        {
            WithPage((page, mod) =>
            {
                page.SelectedModule = mod;
                page.FocusBack();
                var back = Field<BarButton>(page, "BackButton");

                Assert.IsTrue(back.Focused);
                Assert.AreEqual("", back.Text);
                Assert.IsNotNull(back.Image);
                Assert.AreEqual(CKAN.GUI.Properties.Resources.ModDetailsBack, back.AccessibleName);
                var header = back.Parent!;
                foreach (Control child in header.Controls)
                {
                    Assert.IsTrue(header.ClientRectangle.Contains(child.Bounds),
                                  $"{child.GetType().Name} '{child.Text}' {child.Bounds} in {header.ClientRectangle}");
                }
                Assert.LessOrEqual(header.Bottom, page.Info.Top);
            });
        }

        [Test]
        public void Page_ShortWindow_ScrollsAndTabsKeepRoom()
        {
            WithPage((page, mod) =>
            {
                Resize(page, new Size(700, 260));
                page.SelectedModule = mod;
                Application.DoEvents();
                var font = Descendants(page.Info).First(c => c.Name == "MetadataModuleDescriptionLabel").Font;

                Assert.Greater(page.Info.AutoScrollMinSize.Height, page.Info.ClientSize.Height);
                Assert.GreaterOrEqual(Descendants(page.Info).First(c => c.Name == "ModInfoTabControl").Height,
                                      14 * font.Height);
            });
        }

        [Test]
        public void Page_ShortWindow_MetadataShowsEveryRow()
        {
            WithPage((page, mod) =>
            {
                Resize(page, new Size(700, 260));
                page.SelectedModule = mod;
                page.Info.SwitchTab("MetadataTabPage");
                Application.DoEvents();
                var metadata = (Metadata)Descendants(page.Info).First(c => c is Metadata);
                var table    = (TableLayoutPanel)Descendants(metadata).First(c => c.Name == "MetadataTable");

                Assert.GreaterOrEqual(metadata.ClientSize.Height,
                                      table.GetRowHeights().Sum() + table.Padding.Vertical);
            });
        }

        [Test]
        public void Page_ShortWindow_VersionsKeepsItsList()
        {
            WithPage((page, mod) =>
            {
                Resize(page, new Size(700, 260));
                page.SelectedModule = mod;
                page.Info.SwitchTab("VersionsTabPage");
                Application.DoEvents();
                var list = Descendants(page.Info).First(c => c.Name == "VersionsListView");

                Assert.GreaterOrEqual(list.Height, 5 * list.Font.Height);
            });
        }

        [Test]
        public void Page_TallWindow_NoScroll()
        {
            WithPage((page, mod) =>
            {
                Resize(page, new Size(700, 900));
                page.SelectedModule = mod;
                Application.DoEvents();

                Assert.AreEqual(Size.Empty, page.Info.AutoScrollMinSize);
            });
        }

        [Test]
        public void SidePanel_ShortWindow_NeverScrolls()
        {
            using (var form = new Form() { ClientSize = new Size(400, 260) })
            using (var info = new ModInfo() { Dock = DockStyle.Fill })
            {
                form.Controls.Add(info);
                form.Show();
                Application.DoEvents();

                Assert.IsFalse(info.AutoScroll);
                Assert.AreEqual(Size.Empty, info.AutoScrollMinSize);
                form.Close();
            }
        }

        [TestCase(DetailsActionKind.None,            ""),
         TestCase(DetailsActionKind.Install,         "InstallButton"),
         TestCase(DetailsActionKind.Remove,          "RemoveButton"),
         TestCase(DetailsActionKind.UpdateAndRemove, "UpdateButton RemoveButton"),
         TestCase(DetailsActionKind.Queued,          "StatusLabel UndoButton"),
         TestCase(DetailsActionKind.ComesAlong,      "StatusLabel")]
        public void SetActions_EachKind_ShowsItsButtons(DetailsActionKind kind, string expected)
        {
            WithPage((page, mod) =>
            {
                page.SetActions(Actions(kind));

                var shown = actionNames.Where(n => Field<Control>(page, n).Visible).ToArray();

                Assert.AreEqual(expected, string.Join(" ", shown));
                var header = (WrapBar)Field<BarButton>(page, "BackButton").Parent!;
                Assert.AreSame(shown.Length > 0 ? Field<Control>(page, shown[0]) : null,
                               header.RightFrom);
            });
        }

        [Test]
        public void SetActions_WhileHidden_OnlyWantedShow()
        {
            WithPage((page, mod) =>
            {
                page.Visible = false;

                page.SetActions(Actions(DetailsActionKind.Install));
                page.Visible = true;

                Assert.AreEqual("InstallButton",
                                string.Join(" ", actionNames.Where(n => Field<Control>(page, n).Visible)));
            });
        }

        [Test]
        public void SetActions_Install_BlueWithWhiteText_UpdateYellowWithBlack()
        {
            WithPage((page, mod) =>
            {
                page.SetActions(Actions(DetailsActionKind.Install));
                var install = Field<BarButton>(page, "InstallButton");
                var update  = Field<BarButton>(page, "UpdateButton");

                Assert.AreEqual(Color.FromArgb(0x1D, 0x5C, 0xB8), install.BackColor);
                Assert.AreEqual(Color.White,                      install.ForeColor);
                Assert.AreEqual(install.BackColor,                install.FlatAppearance.BorderColor);
                Assert.AreEqual(UpdateButtonCell.updateBack,      update.BackColor);
                Assert.AreEqual(Color.Black,                      update.ForeColor);
                Assert.AreEqual(UpdateButtonCell.updateBorder,    update.FlatAppearance.BorderColor);
                Assert.AreEqual(SystemColors.Control, Field<BarButton>(page, "RemoveButton").BackColor);
                Assert.AreEqual(SystemColors.Control, Field<BarButton>(page, "UndoButton").BackColor);
            });
        }

        [Test]
        public void SetActions_Conflict_StatusIsConflictColour()
        {
            WithPage((page, mod) =>
            {
                page.SetActions(DetailsActions.For(false, true, false, "1.2",
                                                   new QueueRow("Mod", "Mod", "Install 1.2", null,
                                                                "Conflicts with Other", true, null)));

                Assert.AreEqual(QueuePanel.ConflictColor, Field<Label>(page, "StatusLabel").ForeColor);
            });
        }

        [Test]
        public void Press_Install_RaisesOnce_SecondClickWithinDoubleClickTimeIgnored()
        {
            WithPage((page, mod) =>
            {
                long now    = 100000;
                var  raised = 0;
                page.Clock           = () => now;
                page.InstallClicked += () => ++raised;
                page.SetActions(Actions(DetailsActionKind.Install));
                var install = Field<BarButton>(page, "InstallButton");

                install.PerformClick();
                install.PerformClick();
                Assert.AreEqual(1, raised);

                now += SystemInformation.DoubleClickTime;
                install.PerformClick();
                Assert.AreEqual(2, raised);
            });
        }

        [Test]
        public void SetActions_FocusedButtonGoesAway_FocusStaysInHeader()
        {
            WithPage((page, mod) =>
            {
                page.SetActions(Actions(DetailsActionKind.Install));
                Field<BarButton>(page, "InstallButton").Focus();

                page.SetActions(Actions(DetailsActionKind.Queued));
                Assert.IsTrue(Field<BarButton>(page, "UndoButton").Focused);

                page.SetActions(Actions(DetailsActionKind.None));
                Assert.IsTrue(Field<BarButton>(page, "BackButton").Focused);
            });
        }

        [TestCase(900, false),
         TestCase(300, true)]
        public void Header_Width_ActionsShareTheTitleRowOrGoUnder(int width, bool under)
        {
            WithPage((page, mod) =>
            {
                Resize(page, new Size(width, 500));
                page.SelectedModule = mod;
                // Update and Remove are too wide to share a narrow row with the title
                page.SetActions(Actions(under ? DetailsActionKind.UpdateAndRemove
                                              : DetailsActionKind.Install));
                Application.DoEvents();
                var title  = Field<Label>(page, "TitleLabel");
                var action = Field<BarButton>(page, under ? "UpdateButton" : "InstallButton");

                if (under)
                {
                    Assert.GreaterOrEqual(action.Top, title.Bottom);
                }
                else
                {
                    Assert.Less(action.Top, title.Bottom);
                    Assert.GreaterOrEqual(action.Left, title.Right);
                }
            });
        }

        [Test]
        public void Page_TabIndexes_ActionsBetweenArrowsAndInfo()
        {
            WithPage((page, mod) =>
            {
                var names = new string[] { "BackButton", "TitleLabel" }.Concat(actionNames);

                CollectionAssert.AreEqual(Enumerable.Range(0, 7),
                                          names.Select(n => Field<Control>(page, n).TabIndex));
                Assert.Less(Field<BarButton>(page, "BackButton").Parent!.TabIndex, page.Info.TabIndex);
            });
        }

        [TestCase(1),
         TestCase(3)]
        public void ThumbSizeFor_SidePanel_Always160x90(int s)
        {
            Assert.AreEqual(new Size(160, 90), ModInfo.ThumbSizeFor(false, s, 2000));
        }

        [TestCase(1,  245, 160,  90),
         TestCase(1,  345, 240, 135),
         TestCase(1,  745, 320, 180),
         TestCase(3, 1035, 720, 405),
         TestCase(3, 1700, 960, 540)]
        public void ThumbSizeFor_Wide_ThreeSteps(int s, int visible, int width, int height)
        {
            Assert.AreEqual(new Size(width, height), ModInfo.ThumbSizeFor(true, s, visible));
        }

        [Test]
        public void Page_Wide1400_TextStopsAt900_TabsFullWidth()
        {
            WithPage((page, mod) =>
            {
                // The page, not the form: Windows caps a form at the screen's size
                page.Dock = DockStyle.None;
                page.Size = new Size(1400, 700);
                Application.DoEvents();
                page.SelectedModule = mod;
                Application.DoEvents();
                var most = (int)Math.Round(900 * CKAN.GUI.Util.ScaleOf(page.Info) * CKAN.GUI.Util.TextScaleFactor);

                Assert.LessOrEqual(Named(page.Info, "MetadataModuleAbstractLabel").Width, most);
                Assert.LessOrEqual(Named(page.Info, "MetadataModuleDescriptionLabel").Width, most);
                Assert.Greater(Named(page.Info, "ModInfoTabControl").Width, 1300);
            });
        }

        [Test]
        public void Page_Narrow_TextFullWidth()
        {
            WithPage((page, mod) =>
            {
                Resize(page, new Size(700, 500));
                page.SelectedModule = mod;
                Application.DoEvents();

                foreach (var name in new string[] { "MetadataModuleAbstractLabel",
                                                    "MetadataModuleDescriptionLabel" })
                {
                    var margin = Named(page.Info, name).Margin;
                    Assert.AreEqual(margin.Left, margin.Right, name);
                }
            });
        }

        [Test]
        public void SidePanel_Margins_Unchanged()
        {
            using (var form = new Form() { ClientSize = new Size(1400, 700) })
            using (var info = new ModInfo() { Dock = DockStyle.Fill })
            {
                var names  = new string[] { "MetadataModuleAbstractLabel", "MetadataModuleDescriptionLabel" };
                var before = names.Select(n => Named(info, n).Margin).ToArray();
                form.Controls.Add(info);
                form.Show();
                Application.DoEvents();

                CollectionAssert.AreEqual(before, names.Select(n => Named(info, n).Margin));
                form.Close();
            }
        }

        [Test]
        public void WhatsNew_Text_RowHasHeightAndPicturesMoveDown()
        {
            WithPage((page, mod) =>
            {
                page.SelectedModule = mod;
                Application.DoEvents();
                var label = Named(page.Info, "WhatsNewLabel");
                var tabs  = Named(page.Info, "ModInfoTabControl");
                var top   = tabs.Top;

                page.Info.SetWhatsNewText("a\nb\nc");
                Application.DoEvents();

                Assert.GreaterOrEqual(label.Height, 3 * label.Font.Height);
                Assert.That(tabs.Top - top, Is.EqualTo(label.Height + label.Margin.Vertical)
                                              .Within(label.Font.Height));
            });
        }

        [Test]
        public void WhatsNew_Empty_RowHeightZero_PageAsBefore()
        {
            WithPage((page, mod) =>
            {
                page.SelectedModule = mod;
                Application.DoEvents();
                var label = Named(page.Info, "WhatsNewLabel");
                var tabs  = Named(page.Info, "ModInfoTabControl");
                var top   = tabs.Top;
                var min   = page.Info.AutoScrollMinSize;

                page.Info.SetWhatsNewText("a\nb\nc");
                Application.DoEvents();
                page.Info.SetWhatsNewText("");
                Application.DoEvents();

                var table = (TableLayoutPanel)label.Parent!;
                Assert.AreEqual(0, table.GetRowHeights()[table.GetRow(label)]);
                Assert.AreEqual(top, tabs.Top);
                Assert.AreEqual(min, page.Info.AutoScrollMinSize);
            });
        }

        [Test]
        public void WhatsNew_LongTextInShortWindow_PageScrolls()
        {
            WithPage((page, mod) =>
            {
                page.SelectedModule = mod;
                Application.DoEvents();

                page.Info.SetWhatsNewText(string.Join("\n", Enumerable.Repeat("line", 60)));
                Application.DoEvents();
                var label = Named(page.Info, "WhatsNewLabel");

                Assert.Greater(page.Info.AutoScrollMinSize.Height, page.Info.ClientSize.Height);
                Assert.GreaterOrEqual(page.Info.AutoScrollMinSize.Height,
                                      label.Height
                                      + Named(page.Info, "ModInfoTabControl").Height);
            });
        }

        [Test]
        public void WhatsNew_Wide1400_StopsAtReadingWidth()
        {
            WithPage((page, mod) =>
            {
                Resize(page, new Size(1400, 700));
                page.SelectedModule = mod;
                page.Info.SetWhatsNewText(string.Join(" ", Enumerable.Repeat("word", 400)));
                Application.DoEvents();
                var most = (int)Math.Round(900 * CKAN.GUI.Util.ScaleOf(page.Info) * CKAN.GUI.Util.TextScaleFactor);

                Assert.LessOrEqual(Named(page.Info, "WhatsNewLabel").Width, most);
            });
        }

        [Test]
        public void SidePanel_WhatsNew_NeverShows()
        {
            using (var form = new Form() { ClientSize = new Size(400, 500) })
            using (var info = new ModInfo() { Dock = DockStyle.Fill })
            {
                form.Controls.Add(info);
                form.Show();
                Application.DoEvents();

                info.SetWhatsNewText("x");
                Application.DoEvents();
                var label = Named(info, "WhatsNewLabel");
                var table = (TableLayoutPanel)label.Parent!;

                Assert.AreEqual("", label.Text);
                Assert.AreEqual(0, table.GetRowHeights()[table.GetRow(label)]);
                form.Close();
            }
        }

        [Test]
        public void WhatsNew_Label_NoTabStop()
        {
            using (var info = new ModInfo())
            {
                Assert.IsFalse(Named(info, "WhatsNewLabel").TabStop);
            }
        }

        [Test]
        public void WhatsNewMore_ShortNote_Hidden()
        {
            WithNews((page, mod, other, media) =>
            {
                page.SelectedModule = other;
                Application.DoEvents();

                Assert.That(Named(page.Info, "WhatsNewLabel").Text, Does.Contain("short note"));
                Assert.IsFalse(Named(page.Info, "WhatsNewMore").Visible);
            });
        }

        [Test]
        public void WhatsNewMore_Click_ShowsAllUntilAnotherMod()
        {
            WithNews((page, mod, other, media) =>
            {
                page.SelectedModule = mod;
                Application.DoEvents();
                var label = Named(page.Info, "WhatsNewLabel");
                var more  = (Button)Named(page.Info, "WhatsNewMore");

                Assert.IsTrue(more.Visible);
                Assert.That(label.Text, Does.Not.Contain("line 9"));
                Assert.AreEqual(0, label.Margin.Bottom);
                Assert.GreaterOrEqual(Named(page.Info, "ModInfoTabControl").Top, more.Bottom);

                more.PerformClick();
                Application.DoEvents();

                Assert.IsFalse(more.Visible);
                Assert.That(label.Text, Does.Contain("line 9"));
                var s = CKAN.GUI.Util.ScaleOf(page.Info) * CKAN.GUI.Util.TextScaleFactor;
                Assert.AreEqual((int)Math.Round(8 * s), label.Margin.Bottom);

                page.Info.MediaChanged();
                Application.DoEvents();
                Assert.That(label.Text, Does.Contain("line 9"));
                Assert.IsFalse(more.Visible);

                page.SelectedModule = other;
                page.SelectedModule = mod;
                Application.DoEvents();
                Assert.IsTrue(more.Visible);
                Assert.That(label.Text, Does.Not.Contain("line 9"));
            });
        }

        [Test]
        public void WhatsNewMore_FocusedAndPressed_FocusStaysAbove()
        {
            WithNews((page, mod, other, media) =>
            {
                page.SelectedModule = mod;
                Application.DoEvents();
                var more = (Button)Named(page.Info, "WhatsNewMore");
                var tabs = Named(page.Info, "ModInfoTabControl");
                tabs.Enabled = true;
                Assert.IsTrue(more.Focus());

                more.PerformClick();
                Application.DoEvents();

                // Not to a picture or the tabs, which could scroll the page to them
                Assert.IsFalse(tabs.ContainsFocus);
                Assert.IsFalse(Named(page.Info, "ScreenshotStrip").ContainsFocus);
                Assert.IsTrue(Named(page.Info, "MetadataModuleDescriptionLabel").Focused);
            });
        }

        [Test]
        public void SidePanel_LongNote_NoButton()
        {
            WithNews((page, mod, other, media) =>
            {
                using (var form = new Form() { ClientSize = new Size(400, 500) })
                using (var info = new ModInfo() { Dock = DockStyle.Fill })
                {
                    form.Controls.Add(info);
                    form.Show();
                    info.Media          = media;
                    info.SelectedModule = mod;
                    Application.DoEvents();

                    Assert.AreEqual("", Named(info, "WhatsNewLabel").Text);
                    Assert.IsFalse(Named(info, "WhatsNewMore").Visible);
                    form.Close();
                }
            });
        }

        // An installed mod with a long note waiting, and one with a short note
        private static void WithNews(Action<ModDetailsPage, GUIMod, GUIMod, ModMedia> test)
        {
            var longText  = string.Join("\\n", Enumerable.Range(1, 9).Select(n => $"line {n}"));
            var shortJson = TestData.DogeCoinFlag_101().Replace("\"DogeCoinFlag\"", "\"OtherMod\"");
            CkanModule Newer(string json)
                => CkanModule.FromJson(json.Replace("\"1.01\"", "\"2.0\""));
            using (var inst     = new DisposableKSP())
            using (var repo     = new TemporaryRepository(TestData.DogeCoinFlag_101()))
            using (var repoData = new TemporaryRepositoryData(new NullUser(), repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            using (var mediaDir = new TemporaryDirectory())
            using (var form     = new Form() { ClientSize = new Size(700, 500) })
            using (var page     = new ModDetailsPage() { Dock = DockStyle.Fill })
            {
                var media = new ModMedia(
                    new Uri("https://media.example/index.json"), mediaDir.Directory.FullName,
                    (url, path) => File.WriteAllText(path,
                        "{\"mods\": {\"DogeCoinFlag\": {\"changes\": [{\"version\": \"2.0\", \"text\": \""
                        + longText + "\"}]}, \"OtherMod\": {\"changes\": "
                        + "[{\"version\": \"2.0\", \"text\": \"short note\"}]}}}"));
                media.Refresh();
                GUIMod Installed(string json)
                {
                    var module = CkanModule.FromJson(json);
                    regMgr.registry.RegisterModule(module, Array.Empty<string>(), inst.KSP, false);
                    var mod = new GUIMod(regMgr.registry.InstalledModule(module.identifier)!,
                                         repoData.Manager, regMgr.registry,
                                         inst.KSP.StabilityToleranceConfig, inst.KSP,
                                         cache, null, false, false);
                    mod.SetUpdate(Newer(json), null, Array.Empty<CkanModule>());
                    return mod;
                }
                page.Media = media;
                form.Controls.Add(page);
                form.Show();
                Application.DoEvents();
                test(page, Installed(TestData.DogeCoinFlag_101()), Installed(shortJson), media);
                form.Close();
            }
        }

        private static Control Named(Control parent, string name)
            => Descendants(parent).First(c => c.Name == name);

        private static readonly string[] actionNames = new string[]
        {
            "StatusLabel", "InstallButton", "UpdateButton", "RemoveButton", "UndoButton",
        };

        private static DetailsActions Actions(DetailsActionKind kind)
        {
            var queued = kind switch
            {
                DetailsActionKind.Queued     => Queued(true),
                DetailsActionKind.ComesAlong => Queued(false),
                _                            => null,
            };
            return DetailsActions.For(kind != DetailsActionKind.Install,
                                      kind != DetailsActionKind.None,
                                      kind == DetailsActionKind.UpdateAndRemove,
                                      "1.2", queued);
        }

        private static QueueRow Queued(bool own)
        {
            using (var inst   = new DisposableKSP())
            using (var config = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            {
                return new QueueRow("Mod", "Mod", "Install 1.2", null, null, own,
                                    new ModChange(CkanModule.FromJson(TestData.DogeCoinFlag_101()),
                                                  GUIModChangeType.Install, config));
            }
        }

        [Test]
        public void Metadata_LabelColumn_FitsLongLabel()
        {
            WithMetadata((metadata, mod) =>
            {
                var label = Descendants(metadata).First(c => c.Name == "VersionLabel");
                label.Text = "Modpack-Version:";
                label.Font = new Font(label.Font.FontFamily, label.Font.Size * 3);
                metadata.UpdateModInfo(mod);
                Application.DoEvents();
                var width = Column0(metadata);

                Assert.GreaterOrEqual(width, TextRenderer.MeasureText(label.Text, label.Font).Width);
                Assert.LessOrEqual(width, 0.4 * metadata.Width);
            });
        }

        [Test]
        public void Metadata_LabelColumn_EnglishUnchanged()
        {
            WithMetadata((metadata, mod) =>
            {
                using (var g = metadata.CreateGraphics())
                {
                    Assume.That(g.DpiX, Is.EqualTo(96f));
                }
                metadata.UpdateModInfo(mod);
                Application.DoEvents();
                var table  = (TableLayoutPanel)Descendants(metadata).First(c => c.Name == "MetadataTable");
                var labels = Enumerable.Range(0, table.RowCount)
                                       .Select(r => table.GetControlFromPosition(0, r))
                                       .OfType<Label>().ToArray();
                var widest = labels.Max(l => TextRenderer.MeasureText(l.Text, l.Font).Width
                                             + l.Margin.Horizontal);

                // 100 unless a label needs more (Mono's "Max game ver.:" does), and no label cut
                Assert.AreEqual(Math.Max(100, widest), Column0(metadata));
                Assert.IsTrue(labels.All(l => l.Right <= Column0(metadata)));
            });
        }

        private static int Column0(Metadata metadata)
            => ((TableLayoutPanel)Descendants(metadata).First(c => c.Name == "MetadataTable"))
                                                       .GetColumnWidths()[0];

        private static void Resize(ModDetailsPage page, Size size)
        {
            page.FindForm()!.ClientSize = size;
            Application.DoEvents();
        }

        private static void WithMetadata(Action<Metadata, GUIMod> test)
        {
            WithPage((page, mod) =>
            {
                using (var form     = new Form() { ClientSize = new Size(800, 600) })
                using (var metadata = new Metadata() { Dock = DockStyle.Fill })
                {
                    form.Controls.Add(metadata);
                    form.Show();
                    Application.DoEvents();
                    test(metadata, mod);
                    form.Close();
                }
            });
        }

        private static System.Collections.Generic.IEnumerable<Control> Descendants(Control parent)
            => parent.Controls.Cast<Control>()
                              .SelectMany(c => Enumerable.Repeat(c, 1).Concat(Descendants(c)));

        private static T Field<T>(ModDetailsPage page, string name)
            => (T)typeof(ModDetailsPage).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!
                                        .GetValue(page)!;

        [TestCase("MapOverlay",        "Map Overlay (Steam)"),
         TestCase("MapOverlay-IL2CPP", "Map Overlay (PC Game Pass)"),
         TestCase("Either",            "Either")]
        public void Page_Title_SaysTheEdition(string identifier, string expected)
        {
            EditionMods.With("WobblyLife-Mono", (registry, inst, repoData) =>
            {
                using (var cacheDir = new TemporaryDirectory())
                using (var cache    = new NetModuleCache(cacheDir))
                using (var page     = new ModDetailsPage())
                {
                    var mod = new GUIMod(EditionMods.Module(identifier), repoData, registry,
                                         inst.StabilityToleranceConfig, inst, cache,
                                         null, false, false);
                    page.SelectedModule = mod;

                    Assert.AreEqual(expected, Field<Label>(page, "TitleLabel").Text);
                    page.SelectedModule = null;
                }
            });
        }

        private static void WithPage(Action<ModDetailsPage, GUIMod> test)
        {
            // Links enough that the Metadata tab needs more than 15 lines
            var json = TestData.DogeCoinFlag_101().Replace(@"""resources"": {",
                @"""resources"": { ""repository"": ""https://example.com/repo"", ""bugtracker"": ""https://example.com/bugs"",");
            using (var inst     = new DisposableKSP())
            using (var repo     = new TemporaryRepository(json))
            using (var repoData = new TemporaryRepositoryData(new NullUser(), repo.repo))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager,
                                                           new Repository[] { repo.repo }))
            using (var cacheDir = new TemporaryDirectory())
            using (var cache    = new NetModuleCache(cacheDir))
            using (var form     = new Form() { ClientSize = new Size(700, 500) })
            using (var page     = new ModDetailsPage() { Dock = DockStyle.Fill })
            {
                var mod = new GUIMod(CkanModule.FromJson(json), repoData.Manager,
                                     regMgr.registry, inst.KSP.StabilityToleranceConfig, inst.KSP,
                                     cache, null, false, false);
                form.Controls.Add(page);
                form.Show();
                Application.DoEvents();
                test(page, mod);
                form.Close();
            }
        }
    }
}

#endif
