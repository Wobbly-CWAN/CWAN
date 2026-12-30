#if NETFRAMEWORK || WINDOWS

using System;
using System.IO;
using System.Linq;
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

        private MakeCopyDialog Dialog(long free = Plenty)
        {
            var dialog = new MakeCopyDialog(steam.Manager, steam.Manager.FindSources().Single(),
                                            dir => free);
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
                Assert.AreEqual(System.Drawing.SystemColors.Highlight, create.BackColor);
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
                // All of the check box's text shows
                var box = Find<CheckBox>(dialog, "Shortcuts");
                Assert.GreaterOrEqual(box.Height,
                                      TextRenderer.MeasureText(box.Text, box.Font,
                                                               new System.Drawing.Size(box.Width - box.Font.Height - 8,
                                                                                       int.MaxValue),
                                                               TextFormatFlags.WordBreak).Height);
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

                wait.ChoiceMade("Loading registry...");

                Assert.AreEqual("Please wait", bar.Text);
                Assert.AreEqual(ProgressBarStyle.Marquee, bar.Style);
                StringAssert.Contains("Loading registry...", Controls<TextBox>(wait).Single().Text);
                form.Close();
            }
        }

        private SteamFixture steam = null!;
    }
}

#endif
