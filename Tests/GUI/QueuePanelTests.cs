#if NETFRAMEWORK || WINDOWS

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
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
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class QueuePanelTests
    {
        private DisposableKSP?     inst;
        private FakeConfiguration? config;

        [OneTimeSetUp]
        public void SetUp()
        {
            inst   = new DisposableKSP();
            config = new FakeConfiguration(inst.KSP, inst.KSP.Name);
        }

        [OneTimeTearDown]
        public void TearDown()
        {
            config?.Dispose();
            inst?.Dispose();
        }

        // CWAN fork: Mono keeps light windows on a dark desktop, the accent must follow the window
        [Test]
        [Category("Display")]
        public void ConflictColor_ReadableOnWindow()
        {
            var a = Luminance(QueuePanel.ConflictColor);
            var b = Luminance(SystemColors.Window);

            Assert.GreaterOrEqual((Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05), 4.5);
        }

        [Test]
        [Category("Display")]
        public void DarkWindow_RedTextAndClearAll_Readable()
        {
            // The back colour of .NET's dark windows
            var back = Luminance(Color.FromArgb(32, 32, 32));
            CKAN.GUI.Util.DarkColorsForTests = true;
            try
            {
                Assert.GreaterOrEqual((Luminance(QueuePanel.ErrorColor) + 0.05) / (back + 0.05), 4.5);
                using (var parent = new Panel() { BackColor = Color.FromArgb(32, 32, 32) })
                using (var panel  = new QueuePanel())
                {
                    parent.Controls.Add(panel);
                    var link = panel.ClearAllLink;
                    foreach (var colour in new Color[] { link.LinkColor, link.VisitedLinkColor,
                                                         link.ActiveLinkColor })
                    {
                        Assert.GreaterOrEqual((Luminance(colour) + 0.05) / (back + 0.05), 4.5);
                    }
                }
            }
            finally
            {
                CKAN.GUI.Util.DarkColorsForTests = null;
            }
        }

        // CWAN fork: plain red is too faint on light grey windows
        [TestCase(0xDCDAD5, TestName = "LightWindow_RedText_Readable(Mono)"),
         TestCase(0xF0F0F0, TestName = "LightWindow_RedText_Readable(Windows)")]
        public void LightWindow_RedText_Readable(int window)
        {
            CKAN.GUI.Util.DarkColorsForTests = false;
            try
            {
                var back = Luminance(Color.FromArgb(unchecked((int)0xFF000000) | window));
                Assert.GreaterOrEqual((back + 0.05) / (Luminance(QueuePanel.ErrorColor) + 0.05), 4.5);
            }
            finally
            {
                CKAN.GUI.Util.DarkColorsForTests = null;
            }
        }

        [Test]
        [Category("Display")]
        public void BoldFont_Replaced_OldOneDisposed()
        {
            using (var panel = new QueuePanel())
            {
                var bold = typeof(QueuePanel).GetProperty("BoldFont", System.Reflection.BindingFlags.NonPublic
                                                                      | System.Reflection.BindingFlags.Instance)!;
                var old  = (Font)bold.GetValue(panel)!;

                using (var bigger = new Font(SystemFonts.DefaultFont.FontFamily, 20))
                {
                    panel.List.DefaultCellStyle.Font = bigger;
                    Assert.AreNotSame(old, bold.GetValue(panel));

                    Assert.Throws<ArgumentException>(() => old.GetHeight());
                }
            }
        }

        // WCAG relative luminance
        private static double Luminance(Color color)
        {
            double Channel(byte v)
            {
                var c = v / 255.0;
                return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }
            return (0.2126 * Channel(color.R)) + (0.7152 * Channel(color.G)) + (0.0722 * Channel(color.B));
        }

        [Test]
        [Category("Display")]
        public void Load_Rows_TextAndButtons()
        {
            InForm(1, (form, panel) =>
            {
                panel.Load(Model(Install("Mod"), Needed("Kit", "Mod")));

                Assert.AreEqual(string.Format(CKAN.GUI.Properties.Resources.QueueTitleCount, 1),
                                panel.TitleLabel.Text);
                Assert.AreEqual(3, panel.List.Rows.Count);
                Assert.AreEqual("Mod", ((QueueRow)panel.List.Rows[0].Tag!).Name);
                Assert.IsNull(panel.List.Rows[1].Tag);
                Assert.AreEqual(CKAN.GUI.Properties.Resources.QueueComeAlong,
                                panel.List.Rows[1].Cells[1].ToolTipText);
                Assert.AreEqual(string.Join(Environment.NewLine, "Kit", "Install 1.0", "Mod needs it"),
                                panel.List.Rows[2].Cells[1].ToolTipText);
                Assert.IsNotNull(((QueueRow)panel.List.Rows[0].Tag!).UndoChange);
                Assert.IsNull(((QueueRow)panel.List.Rows[2].Tag!).UndoChange);
                Assert.IsTrue(panel.List.Visible);
                Assert.IsFalse(panel.EmptyLabel.Visible);
                Assert.IsTrue(panel.ClearAllLink.Enabled);
                Assert.IsTrue(panel.ApplyButton.Enabled);
                Assert.IsFalse(panel.ConflictLabel.Visible);
            });
        }

        // CWAN fork: the queue's first focus is "Apply changes", never "Clear all"
        [Test]
        [Category("Display")]
        public void FocusFirst_ApplyElseList()
        {
            InForm(1, (form, panel) =>
            {
                panel.Load(Model(Install("Mod")));

                panel.FocusFirst();
                Assert.IsTrue(panel.ApplyButton.Focused);

                panel.Load(Model());
                panel.FocusFirst();
                Assert.IsFalse(panel.ApplyButton.Focused);
                Assert.IsFalse(panel.ClearAllLink.Focused);
            });
        }

        [Test]
        [Category("Display")]
        public void TabOrder_ApplyFirst()
        {
            InForm(1, (form, panel) =>
            {
                panel.Load(Model(Install("Mod")));
                form.ActiveControl = null;

                form.SelectNextControl(null, true, true, true, false);

                Assert.IsTrue(panel.ApplyButton.Focused);
            });
        }

        [Test]
        [Category("Display")]
        public void Load_Empty_ShowsHint()
        {
            InForm(1, (form, panel) =>
            {
                panel.Load(Model(Install("Mod")));

                panel.Load(Model());

                Assert.AreEqual(CKAN.GUI.Properties.Resources.QueueTitle, panel.TitleLabel.Text);
                Assert.IsTrue(panel.EmptyLabel.Visible);
                Assert.IsFalse(panel.List.Visible);
                Assert.IsFalse(panel.ClearAllLink.Enabled);
                Assert.IsFalse(panel.ApplyButton.Enabled);
            });
        }

        [Test]
        [Category("Display")]
        public void Load_Conflict_ApplyGrey()
        {
            InForm(1, (form, panel) =>
            {
                var mod = Module("Mod");
                panel.Load(QueueModel.Build(
                    new ModChange[] { new ModChange(mod, GUIModChangeType.Install, config!) },
                    new Dictionary<CkanModule, string>()
                    {
                        { mod,             "Mod conflicts with Other" },
                        { Module("Other"), "Other conflicts with Mod" },
                    },
                    Array.Empty<ModuleLabel>(), null, ident => null, m => false));

                Assert.IsFalse(panel.ApplyButton.Enabled);
                Assert.IsTrue(panel.ConflictLabel.Visible);
                Assert.AreEqual(string.Join(Environment.NewLine,
                                            CKAN.GUI.Properties.Resources.QueueConflict,
                                            "Other conflicts with Mod"),
                                panel.ConflictLabel.Text);

                panel.Load(Model(Install("Mod")));

                Assert.IsTrue(panel.ApplyButton.Enabled);
                Assert.AreEqual(Color.White.ToArgb(), panel.ApplyButton.ForeColor.ToArgb());
            });
        }

        [Test]
        [Category("Display")]
        public void ApplyScale_Factors_NothingCut([Values(1f, 1.25f, 1.5f, 2f, 3f)] float s)
        {
            InForm(s, (form, panel) =>
            {
                panel.Narrow = true;
                panel.ApplyScale(s);
                var longName = string.Join(" ", Enumerable.Repeat("Extraordinarily", 6));
                panel.Load(Model(Install(longName.Replace(" ", ""), longName),
                                 Needed("Kit", longName)));
                Application.DoEvents();

                foreach (var button in new Button[] { panel.HideButton, panel.ApplyButton })
                {
                    Assert.GreaterOrEqual(button.Width,
                                          TextRenderer.MeasureText(button.Text, button.Font).Width,
                                          button.Text);
                }
                var textWidth = panel.List.Columns[1].Width - (2 * (int)Math.Round(4 * s));
                foreach (DataGridViewRow row in panel.List.Rows)
                {
                    if (row.Tag is QueueRow queued)
                    {
                        Assert.GreaterOrEqual(row.Height, panel.RowHeightFor(queued, textWidth),
                                              queued.Identifier);
                    }
                }
                var apply = panel.RectangleToClient(
                                panel.ApplyButton.RectangleToScreen(panel.ApplyButton.ClientRectangle));
                Assert.LessOrEqual(apply.Bottom, panel.Height);
                Assert.LessOrEqual(apply.Right,  panel.Width);
                Assert.Greater(panel.List.Height, 0);
            });
        }

        [Test]
        [Category("Display")]
        public void ApplyScale_Twice_SameSizes()
        {
            InForm(2, (form, panel) =>
            {
                panel.Load(Model(Install("Mod")));
                panel.ApplyScale(2);
                Application.DoEvents();
                var sizes = Sizes(panel);

                panel.ApplyScale(2);
                Application.DoEvents();

                CollectionAssert.AreEqual(sizes, Sizes(panel));
            });
        }

        [Test]
        [Category("Display")]
        public void Load_WhileOtherControlFocused_FocusStays()
        {
            InForm(1, (form, panel) =>
            {
                var other = new TextBox();
                form.Controls.Add(other);
                form.Activate();
                other.Focus();
                Application.DoEvents();

                panel.Load(Model(Install("Aye")));
                panel.Load(Model(Install("Aye"), Install("Bee")));
                Application.DoEvents();

                Assert.AreSame(other, form.ActiveControl);
            });
        }

        [Test]
        [Category("Display")]
        public void DeleteKey_OnOwnRow_RaisesUndo()
        {
            InForm(1, (form, panel) =>
            {
                var change = Install("Mod");
                var undone = new List<ModChange>();
                panel.Undo += undone.Add;
                panel.Load(Model(change));
                form.Activate();
                panel.List.CurrentCell = panel.List.Rows[0].Cells[1];
                panel.FocusList();
                Application.DoEvents();

                Assert.IsTrue(panel.HandleKey(Keys.Delete));

                CollectionAssert.AreEqual(new ModChange[] { change }, undone);
            });
        }

        [Test]
        [Category("Display")]
        public void UndoClicked_SecondClickSoonAfter_Ignored()
        {
            InForm(1, (form, panel) =>
            {
                var undone = new List<ModChange>();
                panel.Undo += undone.Add;
                panel.Load(Model(Install("Aye"), Install("Bee"), Install("Cee")));
                var now = 1000L;
                panel.Clock = () => now;

                Assert.IsTrue(panel.UndoClicked(0));
                Application.DoEvents();
                now = 1240;
                Assert.IsFalse(panel.UndoClicked(0));
                Application.DoEvents();
                Assert.AreEqual(1, undone.Count);
                now = 1000 + SystemInformation.DoubleClickTime + 1;
                Assert.IsTrue(panel.UndoClicked(0));
                Application.DoEvents();
                Assert.AreEqual(2, undone.Count);
            });
        }

        [Test]
        [Category("Display")]
        public void DeleteKey_OnHeaderRow_Nothing()
        {
            InForm(1, (form, panel) =>
            {
                var undone = new List<ModChange>();
                panel.Undo += undone.Add;
                panel.Load(Model(Install("Mod"), Needed("Kit", "Mod")));
                form.Activate();
                panel.List.CurrentCell = panel.List.Rows[1].Cells[1];
                panel.FocusList();
                Application.DoEvents();

                panel.HandleKey(Keys.Delete);

                Assert.IsEmpty(undone);
            });
        }

        [Test]
        [Category("Display")]
        public void Load_AfterUndo_SelectionStaysAtIndex()
        {
            InForm(1, (form, panel) =>
            {
                panel.Load(Model(Install("Aye"), Install("Bee"), Install("Cee")));
                panel.List.CurrentCell = panel.List.Rows[1].Cells[1];

                panel.Load(Model(Install("Aye"), Install("Cee")));

                Assert.AreEqual(1, panel.List.CurrentCell!.RowIndex);

                panel.Load(Model(Install("Aye")));

                Assert.AreEqual(0, panel.List.CurrentCell!.RowIndex);
            });
        }

        [Test]
        [Category("Display")]
        public void Strip_Load_TextsAndApply()
        {
            using (var strip = new QueueStrip())
            {
                strip.Load(Model(Install("Mod"), Needed("Kit", "Mod")));

                Assert.AreEqual(CKAN.GUI.Properties.Resources.QueueStripOne, strip.CountLabel.Text);
                Assert.AreEqual(CKAN.GUI.Properties.Resources.QueueStripAlongOne, strip.DetailLabel.Text);
                Assert.IsTrue(strip.ApplyButton.Enabled);

                var mod = Module("Mod");
                strip.Load(QueueModel.Build(
                    new ModChange[] { new ModChange(mod, GUIModChangeType.Install, config!) },
                    new Dictionary<CkanModule, string>() { { mod, "conflict" } },
                    Array.Empty<ModuleLabel>(), null, ident => null, m => false));

                Assert.AreEqual(CKAN.GUI.Properties.Resources.QueueStripConflict, strip.DetailLabel.Text);
                Assert.IsFalse(strip.ApplyButton.Enabled);
            }
        }

        // CWAN fork: the button is called the same everywhere, and has room at the narrowest window
        [Test]
        [Category("Display")]
        public void Strip_ApplyChanges_FitsTheNarrowestWindow()
        {
            // The main window's smallest width, less its border
            using (var form  = new Form() { ClientSize = new Size(880 - 16, 200) })
            using (var strip = new QueueStrip() { Dock = DockStyle.Bottom })
            {
                form.Controls.Add(strip);
                form.Show();
                var mod = Module("Mod");
                strip.Load(QueueModel.Build(
                    new ModChange[] { new ModChange(mod, GUIModChangeType.Install, config!) },
                    new Dictionary<CkanModule, string>() { { mod, "conflict" } },
                    Array.Empty<ModuleLabel>(), null, ident => null, m => false));
                Application.DoEvents();

                Assert.AreEqual("Apply changes", strip.ApplyButton.Text);
                Assert.AreEqual("Apply changes", strip.ApplyButton.AccessibleName);
                Assert.AreEqual("Apply changes",
                                new ComponentResourceManager(typeof(ManageMods))
                                    .GetString("ApplyToolButton.Text"));
                Assert.LessOrEqual(strip.ApplyButton.Right, strip.ApplyButton.Parent!.ClientSize.Width);
                foreach (var label in new Label[] { strip.CountLabel, strip.DetailLabel })
                {
                    Assert.LessOrEqual(TextRenderer.MeasureText(label.Text, label.Font).Width,
                                       label.Width, label.Text);
                }
                form.Close();
            }
        }

        [Test]
        [Category("Display")]
        public void Constructor_NoWindowsYet()
        {
            // Mono leaves a child that is hidden when its parent's window is made outside of it for good
            using (var panel = new QueuePanel())
            using (var strip = new QueueStrip())
            {
                foreach (var control in Tree(panel).Concat(Tree(strip)))
                {
                    Assert.IsFalse(control.IsHandleCreated,
                                   $"{control.GetType().Name} '{control.Text}'");
                }
            }
        }

        [Test]
        [Category("Display")]
        public void Show_HiddenFirstThenRows_ControlsInsideThePanel()
        {
            using (var form = new Form() { StartPosition = FormStartPosition.Manual,
                                           Location      = new Point(0, 0),
                                           ClientSize    = new Size(600, 400) })
            using (var panel = new QueuePanel() { Dock = DockStyle.Right, Width = 280, Visible = false })
            {
                form.Controls.Add(panel);
                form.Show();
                panel.Load(Model());
                Application.DoEvents();

                panel.ApplyScale(1);
                panel.Visible = true;
                Application.DoEvents();
                panel.Load(Model(Install("Aye"), Install("Bee")));
                panel.Narrow = true;
                Application.DoEvents();

                foreach (var c in new Control[] { panel.List, panel.InfoLabel, panel.HideButton })
                {
                    Assert.AreEqual(c.Parent!.PointToScreen(c.Location), c.PointToScreen(Point.Empty),
                                    c.GetType().Name);
                }
                form.Close();
            }
        }

        [Test]
        [Category("Display")]
        public void Load_Rows_TextColumnFillsTheList()
        {
            InForm(1, (form, panel) =>
            {
                panel.Load(Model(Install("Aye"), Install("Bee")));
                Application.DoEvents();

                Assert.AreEqual(panel.List.ClientSize.Width, ColumnsWidth(panel));

                panel.Load(Model(Enumerable.Range(0, 40)
                                           .Select(i => Install($"Mod{i}"))
                                           .ToArray()));
                Application.DoEvents();

                Assert.AreEqual(panel.List.ClientSize.Width - SystemInformation.VerticalScrollBarWidth,
                                ColumnsWidth(panel));
                var textWidth = panel.List.Columns[1].Width - (2 * 4);
                foreach (DataGridViewRow row in panel.List.Rows)
                {
                    if (row.Tag is QueueRow queued)
                    {
                        Assert.GreaterOrEqual(row.Height, panel.RowHeightFor(queued, textWidth),
                                              queued.Identifier);
                    }
                }
            });
        }

        [Test]
        [Category("Display")]
        public void Resize_WithRows_NoException()
        {
            InForm(1, (form, panel) =>
            {
                panel.Load(Model(Install("Mod"), Needed("Kit", "Mod")));
                foreach (var width in new int[] { 200, 400, 280 })
                {
                    panel.Width = width;
                    Application.DoEvents();

                    Assert.AreEqual(panel.List.ClientSize.Width, ColumnsWidth(panel), $"{width}");
                }
            });
        }

        [Test]
        [Category("Display")]
        public void SplitContainer_DistanceSetWhileCollapsed_NoDrift()
        {
            // The sequence of Main.SetListWidth
            using (var form = new Form() { StartPosition = FormStartPosition.Manual,
                                           Location      = new Point(0, 0),
                                           ClientSize    = new Size(1200, 400) })
            using (var split = new SplitContainer() { Width = 1000, Height = 300, SplitterWidth = 10,
                                                      FixedPanel = FixedPanel.Panel2 })
            {
                form.Controls.Add(split);
                form.Show();
                Application.DoEvents();

                split.Panel2Collapsed  = true;
                split.Panel2Collapsed  = false;
                split.SplitterDistance = 600;
                split.Panel2Collapsed  = true;

                split.Panel2Collapsed = false;
                split.Width = 1100;
                split.Width = 1000;
                Application.DoEvents();

                Assert.AreEqual(600, split.SplitterDistance);
                form.Close();
            }
        }

        private static IEnumerable<Control> Tree(Control control)
            => new Control[] { control }.Concat(control.Controls.Cast<Control>().SelectMany(Tree));

        private static int ColumnsWidth(QueuePanel panel)
            => panel.List.Columns.Cast<DataGridViewColumn>()
                                 .Where(c => c.Visible)
                                 .Sum(c => c.Width);

        private static int[] Sizes(QueuePanel panel)
            => new int[]
               {
                   panel.Padding.Left, panel.Padding.Top,
                   panel.ApplyButton.Width, panel.ApplyButton.Height,
                   panel.InfoLabel.Height, panel.List.Height,
               }
               .Concat(panel.List.Columns.Cast<DataGridViewColumn>().Select(c => c.Width))
               .Concat(panel.List.Rows.Cast<DataGridViewRow>().Select(r => r.Height))
               .ToArray();

        private void InForm(float s, Action<Form, QueuePanel> test)
        {
            using (var form = new Form() { StartPosition = FormStartPosition.Manual,
                                           Location      = new Point(0, 0) })
            using (var panel = new QueuePanel() { Dock = DockStyle.Right })
            {
                form.ClientSize = new Size((int)(600 * s), (int)(400 * s));
                panel.Width     = (int)(280 * s);
                form.Controls.Add(panel);
                form.Show();
                Application.DoEvents();
                // The window manager may not give a window that tall
                panel.Dock   = DockStyle.None;
                panel.Height = (int)(400 * s);
                test(form, panel);
                form.Close();
            }
        }

        private static QueueModel Model(params ModChange[] changes)
            => QueueModel.Build(changes, null, Array.Empty<ModuleLabel>(), null,
                                ident => (ModuleVersion?)null, m => false);

        private ModChange Install(string identifier, string? name = null)
            => new ModChange(Module(identifier, name), GUIModChangeType.Install, config!);

        private ModChange Needed(string identifier, string parent)
            => new ModChange(Module(identifier), GUIModChangeType.Install,
                             new SelectionReason.Depends(Module(parent.Replace(" ", ""), parent)),
                             config!);

        private static CkanModule Module(string identifier, string? name = null)
            => CkanModule.FromJson($@"{{
                   ""spec_version"": 1,
                   ""identifier"":   ""{identifier}"",
                   ""name"":         ""{name ?? identifier}"",
                   ""abstract"":     ""x"",
                   ""author"":       ""x"",
                   ""version"":      ""1.0"",
                   ""license"":      ""MIT"",
                   ""download"":     ""https://example.com/{identifier}.zip""
               }}");
    }
}

#endif
