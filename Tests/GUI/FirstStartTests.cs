#if NETFRAMEWORK || WINDOWS

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif
using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

using CKAN;
using CKAN.GUI;
using CKAN.Instances;
using CKAN.IO;

using Tests.Data;

namespace Tests.GUI
{
    /// <summary>
    /// CWAN fork: the window that makes the first modded instance, and what's behind it
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture, Apartment(ApartmentState.STA)]
    public class FirstStartTests
    {
        private const long Plenty = 1L << 40;

        [SetUp]
        public void SetUp() => steam = new SteamFixture();

        [TearDown]
        public void TearDown() => steam.Dispose();

        // Never the list from the network: it would come in at any moment
        private static IReadOnlyList<SteamDepotBuild> NoOlderVersions()
            => Array.Empty<SteamDepotBuild>();

        private MakeCopyDialog Dialog(long free = Plenty,
                                      Func<IReadOnlyList<SteamDepotBuild>>? olderVersions = null)
        {
            var dialog = new MakeCopyDialog(steam.Manager, steam.Manager.FindSources().Single(),
                                            dir => free, olderVersions ?? NoOlderVersions);
            dialog.Show();
            Application.DoEvents();
            return dialog;
        }

        private static T Find<T>(Control parent, string name) where T : Control
            => (T)parent.Controls.Find(name, true).Single();

        private static string[] Stops(Form form)
            => TabOrder.Stops(form).Select(c => c.Name).ToArray();

        [Test]
        public void OneButton_TheFieldsUnderOptions()
        {
            using (var dialog = Dialog())
            {
                Assert.AreEqual("Create modded instance", dialog.Text);
                Assert.AreEqual("CWAN makes a separate copy of the game for your mods, called a modded instance. Your normal game isn't changed.",
                                Find<Label>(dialog, "Lead").Text);
                Assert.IsTrue(Find<Label>(dialog, "Lead").Font.Bold);
                Assert.Greater(Find<Label>(dialog, "Lead").Font.Size, dialog.Font.Size);
                Assert.IsFalse(Find<Label>(dialog, "Notice").Visible);
                StringAssert.IsMatch("^The copy needs .+\\. You have .+ free\\.$",
                                     Find<Label>(dialog, "Space").Text);
                var create = Find<Button>(dialog, "Create");
                Assert.AreSame(create, dialog.AcceptButton);
                Assert.AreEqual("Create instance", create.Text);
                Assert.AreEqual(QueuePanel.ApplyBack, create.BackColor);
                Assert.IsFalse(dialog.OptionsOpen);
                CollectionAssert.AreEqual(new string[] { "Create", "Cancel", "Options" }, Stops(dialog));
                var height = dialog.Height;

                Find<Button>(dialog, "Options").PerformClick();
                Application.DoEvents();

                Assert.IsTrue(dialog.OptionsOpen);
                Assert.Greater(dialog.Height, height);
                var expected = new string[] { "Create", "Cancel", "Options", "InstanceName", "Folder", "", "Shortcuts" };
                if (!Find<CheckBox>(dialog, "Shortcuts").Visible)
                {
                    expected = expected.Take(6).ToArray();
                }
                CollectionAssert.AreEqual(expected, Stops(dialog));
                Assert.AreEqual("Name", Find<TextBox>(dialog, "InstanceName").AccessibleName);
                Assert.AreEqual("Folder", Find<TextBox>(dialog, "Folder").AccessibleName);
                // All of the check box's text shows: on one line beside its box, which takes
                // 16 px, or on as many lines as the box is high
                var box = Find<CheckBox>(dialog, "Shortcuts");
                var wrapped = TextRenderer.MeasureText(box.Text, box.Font,
                                                       new System.Drawing.Size(box.Width - box.Font.Height - 8,
                                                                               int.MaxValue),
                                                       TextFormatFlags.WordBreak).Height;
                Assert.IsTrue(box.Width >= TextRenderer.MeasureText(box.Text, box.Font).Width + 16
                              || box.Height >= wrapped,
                              $"{box.Size} cuts the text off");
                StringAssert.Contains("Steam Cloud doesn't sync the copy's worlds.",
                                      Find<Label>(dialog, "More").Text);
            }
        }

        [Test]
        public void Defaults_AsBefore_WithOptionsClosed()
        {
            var source = steam.Manager.FindSources().Single();
            var size   = GameInstanceManager.CopySize(source);
            var folder = CopyLocation.DefaultFolder(source, size);
            using (var dialog = Dialog())
            {
                var name = steam.Manager.SuggestCopyName(source, folder);
                Assert.AreEqual(name, Find<TextBox>(dialog, "InstanceName").Text);
                Assert.AreEqual(GameInstanceManager.DefaultCopyPath(folder, name),
                                Find<TextBox>(dialog, "Folder").Text);
                Assert.IsFalse(dialog.OptionsOpen);
                Assert.AreEqual(ShortcutFiles.DesktopFolder() != null || ShortcutFiles.MenuFolder() != null,
                                dialog.AddShortcuts);
            }
        }

        [Test]
        public void NotEnoughSpace_OptionsOpen()
        {
            using (var dialog = Dialog(free: 1))
            {
                Assert.IsTrue(dialog.OptionsOpen);
                StringAssert.StartsWith("Only ", Find<Label>(dialog, "Space").Text);
            }
        }

        [TestCase(true), TestCase(false)]
        public void CreateButton_WhiteOnTheApplyBlue(bool dark)
        {
            CKAN.GUI.Util.DarkColorsForTests = dark;
            try
            {
                using (var dialog = Dialog())
                {
                    var create = Find<Button>(dialog, "Create");
                    void Blue()
                    {
                        Assert.AreEqual(QueuePanel.ApplyBack, create.BackColor);
                        Assert.AreEqual(System.Drawing.Color.White, create.ForeColor);
                        Assert.GreaterOrEqual(1.05 / (create.BackColor.GetLuminance() + 0.05), 4.5);
                    }
                    Blue();
                    create.Enabled = false;
                    Assert.AreNotEqual(QueuePanel.ApplyBack, create.BackColor, "off, as Apply is");
                    create.Enabled = true;
                    Blue();
                }
            }
            finally
            {
                CKAN.GUI.Util.DarkColorsForTests = null;
            }
        }

        [TestCase(true), TestCase(false)]
        public void NotEnoughSpace_LineReadable(bool dark)
        {
            CKAN.GUI.Util.DarkColorsForTests = dark;
            try
            {
                using (var dialog = Dialog(free: 1))
                {
                    var colour = Find<Label>(dialog, "Space").ForeColor;
                    if (dark)
                    {
                        // Against the back colour of .NET's dark windows
                        var back = System.Drawing.Color.FromArgb(32, 32, 32).GetLuminance();
                        Assert.GreaterOrEqual((colour.GetLuminance() + 0.05) / (back + 0.05), 4.5);
                    }
                    else
                    {
                        // The darker red of light windows
                        Assert.AreEqual(System.Drawing.Color.FromArgb(0xB0, 0x00, 0x20), colour);
                    }
                }
            }
            finally
            {
                CKAN.GUI.Util.DarkColorsForTests = null;
            }
        }

        [TestCase(""), TestCase("taken")]
        public void UnusableName_OptionsOpen(string name)
        {
            var other = Path.Combine(steam.UserData, "other");
            steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "taken", other, null,
                                         CancellationToken.None);
            using (var dialog = Dialog())
            {
                Assert.IsFalse(dialog.OptionsOpen);

                Find<TextBox>(dialog, "InstanceName").Text = name;

                Assert.IsTrue(dialog.OptionsOpen);
            }
        }

        [Test]
        public void OlderVersionListed_ItsBoxComesBeforeTheName()
        {
            var older    = new SteamDepotBuild[] { new SteamDepotBuild() { Version = "1.0.0.0" } };
            var previous = SynchronizationContext.Current;
            var context  = new QueuedContext();
            // Or the next control made puts its own back
            var autoInstall = WindowsFormsSynchronizationContext.AutoInstall;
            WindowsFormsSynchronizationContext.AutoInstall = false;
            SynchronizationContext.SetSynchronizationContext(context);
            try
            {
                using (var dialog = Dialog(olderVersions: () => older))
                {
                    var box   = Controls<ComboBox>(dialog).Single();
                    var clock = Stopwatch.StartNew();
                    while (box.Items.Count < 2 && clock.Elapsed < TimeSpan.FromSeconds(10))
                    {
                        Application.DoEvents();
                        context.RunPosted();
                    }
                    Assert.AreEqual(2, box.Items.Count, "the list never came");

                    Find<Button>(dialog, "Options").PerformClick();
                    Application.DoEvents();

                    var expected = new string[] { "Create", "Cancel", "Options", "Version",
                                                  "InstanceName", "Folder", "", "Shortcuts" };
                    if (!Find<CheckBox>(dialog, "Shortcuts").Visible)
                    {
                        expected = expected.Take(7).ToArray();
                    }
                    CollectionAssert.AreEqual(expected, Stops(dialog));
                }
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previous);
                WindowsFormsSynchronizationContext.AutoInstall = autoInstall;
            }
        }

        // Mono's WinForms context posts to the thread that used WinForms first, which in a
        // whole test run is another one than this test's. This one hands back to us.
        private sealed class QueuedContext : SynchronizationContext
        {
            public override void Post(SendOrPostCallback d, object? state)
                => posted.Enqueue(() => d(state));

            public void RunPosted()
            {
                while (posted.TryDequeue(out var action))
                {
                    action();
                }
            }

            private readonly ConcurrentQueue<Action> posted = new ConcurrentQueue<Action>();
        }

        [Test]
        public void VersionToDownload_OptionsOpenAndSaysSo()
        {
            using (var dialog = Dialog())
            {
                var versions = TabOrder.Stops(dialog).Count();
                var box = Controls<ComboBox>(dialog).Single();

                box.Items.Add(MakeCopyDialog.Downloaded(steam.Manager.FindSources().Single(),
                                                        new SteamDepotBuild() { Version = "1.0.0.0" }));
                box.SelectedIndex = 1;

                Assert.IsTrue(dialog.OptionsOpen);
                Assert.IsTrue(Find<Label>(dialog, "Notice").Visible);
                StringAssert.Contains("QR code", Find<Label>(dialog, "Notice").Text);
            }
        }

        private static T[] Controls<T>(Control parent) where T : Control
            => parent.Controls.Cast<Control>()
                              .SelectMany(c => (c is T t ? new T[] { t } : Array.Empty<T>())
                                               .Concat(Controls<T>(c)))
                              .ToArray();

        [Test]
        public void Cancel_MakesNothing()
        {
            using (var dialog = Dialog())
            {
                Find<Button>(dialog, "Cancel").PerformClick();

                Assert.AreEqual(DialogResult.Cancel, dialog.DialogResult);
                Assert.IsNull(dialog.Copy);
                Assert.AreEqual(0, steam.Manager.Instances.Count);
            }
        }

        [TestCase(1, 1), TestCase(2, 0)]
        public void GamesWindow_OneGame_OpensTheCopyWindow(int games, int opened)
        {
            using (var fixture = new InPlaceFixture())
            {
                if (games > 1)
                {
                    var other = Path.Combine(fixture.Root, "other game");
                    WobblyLifeDirs.Make(other);
                    steam.Manager.AddSource(other);
                }
                steam.Manager.FindSources();
                var offered = 0;
                using (var dialog = new ManageGameInstancesDialog(steam.Manager, false, new NullUser(),
                                                                  null, fixture.RepoData)
                                    {
                                        offerCopy = src => ++offered,
                                    })
                {
                    dialog.Show();
                    Application.DoEvents();
                    Application.DoEvents();

                    Assert.AreEqual(opened, offered);
                    // Cancel there leaves the list as it was
                    Assert.IsTrue(dialog.Visible);
                    Assert.AreEqual(games, Controls<ListView>(dialog).Single().Items.Count);
                }
            }
        }

        [Test]
        public void WaitPage_WhileAWindowAsks_SaysOnlyThat()
        {
            using (var form = new Form())
            using (var wait = new Wait())
            {
                form.Controls.Add(wait);
                form.Show();
                wait.Reset(true);
                wait.AddLogMessage("Loading registry...");

                wait.AskForChoice("Choose a game to continue.");

                var bar = Controls<LabeledProgressBar>(wait).Single();
                Assert.AreEqual("Choose a game to continue.", bar.Text);
                Assert.AreNotEqual(ProgressBarStyle.Marquee, bar.Style);
                Assert.AreEqual("", Controls<TextBox>(wait).Single().Text);

                wait.ChoiceMade();

                Assert.AreEqual("Please wait", bar.Text);
                Assert.AreEqual(ProgressBarStyle.Marquee, bar.Style);
                form.Close();
            }
        }

        [Test]
        public void WaitPage_NotCancelable_NoCancelButtonAfterTheChoice()
        {
            using (var form = new Form())
            using (var wait = new Wait())
            {
                form.Controls.Add(wait);
                form.Show();
                wait.Reset(false);
                var cancel = Controls<Button>(wait).Single(b => b.Text == "Cancel");

                wait.AskForChoice("Choose a game to continue.");
                Assert.IsFalse(cancel.Visible);
                wait.ChoiceMade();

                Assert.IsFalse(cancel.Visible);
                form.Close();
            }
        }

        /// <summary>A main window that is never shown</summary>
        private void WithMain(Action<Main> test)
        {
            #pragma warning disable CS0618
            var instance = typeof(Main).GetProperty(nameof(Main.Instance))!;
            #pragma warning restore CS0618
            var before = instance.GetValue(null);
            try
            {
                using (var main = new Main(Array.Empty<string>(), steam.Manager, null))
                {
                    test(main);
                }
            }
            finally
            {
                instance.GetSetMethod(true)!.Invoke(null, new object?[] { before });
            }
        }

        private static T Part<T>(Main main, string name)
            => (T)typeof(Main).GetField(name, BindingFlags.Instance | BindingFlags.Public
                                              | BindingFlags.NonPublic)!
                              .GetValue(main)!;

        [Test]
        public void MainWindow_WhileAWindowAsks_NothingSaysLoading()
        {
            WithMain(main =>
            {
                var line     = Part<ToolStripStatusLabel>(main, "StatusLabel");
                var progress = Part<ToolStripProgressBar>(main, "StatusProgress");
                var page     = Part<TabPage>(main, "WaitTabPage");
                var bar      = Controls<LabeledProgressBar>(main.Wait).Single();
                main.currentUser.RaiseMessage("Loading registry...");

                main.WhileChoosing(() =>
                {
                    Assert.AreEqual("", line.Text);
                    Assert.AreEqual("", line.ToolTipText);
                    Assert.AreEqual("Choose a game", page.Text);
                    Assert.AreEqual("Choose a game to continue.", bar.Text);
                    Assert.IsFalse(progress.Available);
                    return 0;
                });

                Assert.AreEqual("Loading registry...", line.Text);
                Assert.AreEqual("Loading game instance", page.Text);
                Assert.IsTrue(progress.Available);
                StringAssert.Contains("Loading registry...", Controls<TextBox>(main.Wait).Single().Text);
            });
        }

        [Test]
        public void HelpMenu_ConsoleAndFriendsFollowTheGuide()
        {
            WithMain(main =>
            {
                var items   = Part<ToolStripMenuItem>(main, "helpToolStripMenuItem").DropDownItems;
                var guide   = Part<ToolStripMenuItem>(main, "userGuideToolStripMenuItem");
                var console = (ToolStripMenuItem)items[items.IndexOf(guide) + 1];
                var friends = (ToolStripMenuItem)items[items.IndexOf(guide) + 2];
                var opened  = new List<string>();
                main.OpenUrl = opened.Add;

                Assert.AreEqual("C&onsole and commands", console.Text);
                Assert.AreEqual("&Play with friends", friends.Text);
                console.PerformClick();
                friends.PerformClick();

                CollectionAssert.AreEqual(new string[] { "https://wobbly-cwan.github.io/console/",
                                                         "https://wobbly-cwan.github.io/friends/" },
                                          opened);
            });
        }

        [Test]
        public void BottomLine_NamesWithBracesAndAmpersands()
        {
            WithMain(main =>
            {
                var line = Part<ToolStripStatusLabel>(main, "StatusLabel");

                Main.SayDone(main.currentUser, "Foo {beta} was removed.");
                Assert.AreEqual("Foo {beta} was removed.", line.Text);

                Main.SayDone(main.currentUser, "Cats & Dogs was removed.");
                Assert.AreEqual("Cats && Dogs was removed.", line.Text);
                Assert.AreEqual("Cats & Dogs was removed.", line.ToolTipText);

                typeof(Main).GetMethod("ManageMods_SetStatusBar", BindingFlags.Instance | BindingFlags.NonPublic)!
                            .Invoke(main, new object[] { "Tom & Jerry" });
                Assert.AreEqual("Tom && Jerry", line.Text);
                Assert.AreEqual("Tom & Jerry", line.ToolTipText);
            });
        }

        [Test]
        public void ChangesPage_ButtonAsTheTextsNameIt()
        {
            var button = new ComponentResourceManager(typeof(Changeset)).GetString("ConfirmChangesButton.Text")!;

            Assert.AreEqual(CKAN.GUI.Properties.Resources.QueueApply, button);
            StringAssert.Contains(button, CKAN.Properties.Resources.PlayGuardApply);
            StringAssert.Contains(button, CKAN.GUI.Properties.Resources.DelistedDialogHarmful);
            StringAssert.Contains($"press {button}.",
                                  new ComponentResourceManager(typeof(Main))
                                      .GetString("InstallFromckanToolStripMenuItem.ToolTipText")!);
        }

        [Test]
        public void ShortcutLine_UnderTheSpaceLine()
        {
            const string Steam = "Steam's own Play button still starts the game without mods.";
            using (var dialog = Dialog())
            {
                var line = Find<Label>(dialog, "Shortcut");
                var box  = Find<CheckBox>(dialog, "Shortcuts");
                Assert.IsTrue(line.Visible);
                Assert.GreaterOrEqual(line.Top, Find<Label>(dialog, "Space").Bottom);
                Assert.AreEqual(dialog.AddShortcuts ? "CWAN adds a shortcut to your desktop. " + Steam
                                                    : Steam,
                                line.Text);

                box.Checked = false;

                Assert.AreEqual(Steam, line.Text);
            }
        }

        [Test]
        public void ShortcutLine_AGameAddedByHand_NothingAboutSteam()
        {
            var other = Path.Combine(Path.GetTempPath(), "cwan-added-" + Guid.NewGuid().ToString("N"));
            try
            {
                WobblyLifeDirs.Make(other);
                steam.Manager.AddSource(other);
                var source = steam.Manager.FindSources().Single(s => s.Kind == GameSourceKind.Added);
                using (var dialog = new MakeCopyDialog(steam.Manager, source, dir => Plenty,
                                                       NoOlderVersions))
                {
                    dialog.Show();
                    Application.DoEvents();
                    var line = Find<Label>(dialog, "Shortcut");
                    var box  = Find<CheckBox>(dialog, "Shortcuts");
                    var note = dialog.AddShortcuts ? "CWAN adds a shortcut to your desktop." : "";
                    Assert.AreEqual(note, line.Text);

                    box.Checked = false;

                    Assert.AreEqual("", line.Text);
                    Assert.IsFalse(line.Visible);

                    box.Checked = true;

                    Assert.AreEqual(note, line.Text);
                }
            }
            finally
            {
                Directory.Delete(other, true);
            }
        }

        [Test]
        public void GamesWindow_AfterCancel_TheGameIsStillSelected()
        {
            using (var fixture = new InPlaceFixture())
            {
                steam.Manager.FindSources();
                using (var dialog = new ManageGameInstancesDialog(steam.Manager, false, new NullUser(),
                                                                  null, fixture.RepoData))
                {
                    // As the window that makes the copy does, whatever its answer
                    dialog.offerCopy = src => dialog.UpdateInstancesList();
                    dialog.Show();
                    Application.DoEvents();
                    Application.DoEvents();

                    Assert.AreEqual(1, Controls<ListView>(dialog).Single().SelectedItems.Count);
                }
            }
        }

        private SteamFixture steam = null!;
    }
}

#endif
