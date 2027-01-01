#if NETFRAMEWORK || WINDOWS

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif
using System.Threading;
using System.Windows.Forms;

using Mono.Cecil;
using Mono.Cecil.Cil;
using NUnit.Framework;

using CKAN;
using CKAN.GUI;
using CKAN.Instances;
using CKAN.IO;

using Tests.Core;
using Tests.Data;

namespace Tests.GUI
{
    /// <summary>
    /// CWAN fork: the games window and "Add mods", built over a fake Xbox install.
    /// No box is ever shown: the answers are set here.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    internal static class LinkAssert
    {
        public static IEnumerable<LinkLabel> In(Control parent)
            => parent.Controls.OfType<Control>()
                              .SelectMany(c => c is LinkLabel link ? new[] { link } : In(c));

        /// <summary>The WCAG contrast for text</summary>
        public static void Readable(LinkLabel link)
        {
            var a = link.LinkColor.GetLuminance();
            var b = link.BackColor.GetLuminance();
            Assert.GreaterOrEqual((Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05), 4.5,
                                  $"{link.Name}: {link.LinkColor} on {link.BackColor}");
        }
    }

    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture, Apartment(ApartmentState.STA)]
    public class GamesWindowTests : MonoCecilAnalysisBase
    {
        [SetUp]
        public void SetUp()
        {
            // What comes after an await runs on this thread when Pump runs it, as the app's
            // message loop would. Mono's WinForms context can't do that here: it belongs to
            // whichever thread of the whole suite used it first.
            before = SynchronizationContext.Current;
            posted = new Queued();
            // Or the next control made puts its own back
            autoInstall = WindowsFormsSynchronizationContext.AutoInstall;
            WindowsFormsSynchronizationContext.AutoInstall = false;
            SynchronizationContext.SetSynchronizationContext(posted);
            f = new InPlaceFixture();
            answer = true;
            asked.Clear();
            told.Clear();
            opened.Clear();
            offered.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            LoaderSwitch.Step = null;
            foreach (var form in forms)
            {
                form.Dispose();
            }
            forms.Clear();
            RegistryManager.DisposeAll();
            foreach (var disposable in Enumerable.Reverse(toDispose))
            {
                disposable.Dispose();
            }
            toDispose.Clear();
            f.Dispose();
            SynchronizationContext.SetSynchronizationContext(before);
            WindowsFormsSynchronizationContext.AutoInstall = autoInstall;
        }

        #region Rows and the big button

        [TestCase("ready",          "Add mods",           true),
         TestCase("installing",     "Look again",         true),
         TestCase("someone else's", "Look again",         true),
         TestCase("hand copy",      "Use this instance",  false),
         TestCase("on",             "Use this instance",  true),
         TestCase("first install",  "Finish",             true),
         TestCase("folder gone",    "Look again",         true),
         TestCase("unavailable",    "Look again",         true)]
        public void Button_SaysWhatTheRowDoes(string state, string text, bool enabled)
        {
            var manager = f.Manager;
            switch (state)
            {
                case "installing":
                    File.Delete(f.InGame("UnityPlayer.dll"));
                    f.Manager.ForgetXboxInstalls();
                    break;
                case "someone else's":
                    f.Xbox.FullName = null;
                    f.Manager.XboxSystem = f.Xbox;
                    break;
                case "on":
                    f.Modded();
                    break;
                case "first install":
                    f.Enable();
                    break;
                case "folder gone":
                    f.Modded();
                    RegistryManager.DisposeAll();
                    Directory.Move(f.Drive, f.Drive + "-unplugged");
                    f.Manager.ForgetXboxInstalls();
                    break;
                case "unavailable":
                    f.Modded();
                    RegistryManager.DisposeAll();
                    Directory.Move(f.Drive, f.Drive + "-unplugged");
                    manager = Another();
                    break;
                case "hand copy":
                    var copy = Path.Combine(f.Root, "copy");
                    WobblyLifeDirs.MakeGamePass(copy);
                    f.Manager.AddInstance(new CKAN.GameInstance(f.Source.Game, copy, "copy"));
                    break;
            }
            var dialog = Open(manager);
            var item   = Items(dialog).Last(i => i.Tag is GameRow);

            item.Selected = true;
            Application.DoEvents();

            var button = Control<Button>(dialog, "SelectButton");
            Assert.AreEqual(text,    button.Text);
            Assert.AreEqual(enabled, button.Enabled);
            var row    = (GameRow)item.Tag!;
            var status = Control<Label>(dialog, "SelectedStatusLabel");
            Assert.AreEqual(row.Status, status.Text);
            Assert.GreaterOrEqual(status.Height,
                                  TextRenderer.MeasureText(row.Status, status.Font,
                                                           new System.Drawing.Size(status.Width, int.MaxValue),
                                                           TextFormatFlags.WordBreak).Height);
            Assert.LessOrEqual(status.Bottom, button.Top);
        }

        [Test]
        public void DoubleClickOnAGreyedRow_DoesNothing()
        {
            var copy = Path.Combine(f.Root, "copy");
            WobblyLifeDirs.MakeGamePass(copy);
            f.Manager.AddInstance(new CKAN.GameInstance(f.Source.Game, copy, "copy"));
            var dialog = Open(f.Manager);
            Items(dialog).Single(i => i.Tag is GameRow { Kind: GameRowKind.Copy }).Selected = true;
            Application.DoEvents();

            DoubleClick(dialog);

            Assert.IsTrue(dialog.Visible);
            Assert.IsNull(f.Manager.CurrentInstance);
        }

        [Test]
        public void Header_SpeaksOfCopiesOnlyWithoutAnXboxGame()
        {
            var header = Control<Label>(Open(f.Manager), "HeaderLabel");

            Assert.AreEqual("Pick your game, then press the button below. The Xbox version can't be copied: its mods go into the game itself.", header.Text);

            using (var steam = new SteamFixture())
            {
                var other = Control<Label>(Open(steam.Manager), "HeaderLabel");

                StringAssert.StartsWith("Your mods go into a modded instance", other.Text);
            }
        }

        [Test]
        public void Header_GameWithModsOnAGoneDrive_NotOneOfCopies()
        {
            f.Modded();
            RegistryManager.DisposeAll();
            Directory.Move(f.Drive, f.Drive + "-unplugged");

            var header = Control<Label>(Open(Another()), "HeaderLabel");

            Assert.AreEqual("Pick your game, then press the button below. The Xbox version can't be copied: its mods go into the game itself.", header.Text);
        }

        [Test]
        public void OneRowWithSomethingToDo_SelectedThoughCwanHasGames()
        {
            // An instance that isn't the current one, with nothing to do
            var copy = Path.Combine(f.Root, "copy");
            WobblyLifeDirs.MakeGamePass(copy);
            f.Manager.AddInstance(new CKAN.GameInstance(f.Source.Game, copy, "copy"));

            var dialog = Open(f.Manager);

            Assert.AreEqual(GameRowKind.Source, Selected(dialog)?.Kind);
        }

        [Test]
        public void TwoRowsWithSomethingToDo_TheCurrentGameSelected()
        {
            var inst = f.Modded();
            var other = Path.Combine(f.Root, "drive", "XboxGames", "Wobbly Life 2", "Content");
            RegistryManager.DisposeAll();
            using (var steam = new SteamFixture())
            {
                f.Manager.AddSource(steam.GameDir);
                f.Manager.SetCurrentInstance(inst.Name);

                var dialog = Open(f.Manager);

                Assert.AreEqual(GameRowKind.InPlace, Selected(dialog)?.Kind);
            }
        }

        [TestCase("on",        true,  false),
         TestCase("unmodding", false, false),
         TestCase("source",    false, true)]
        public void RemoveAllAndClone_PerRow(string state, bool removeAll, bool clone)
        {
            if (state != "source")
            {
                f.Modded();
            }
            if (state == "unmodding")
            {
                File.WriteAllText(f.InGame("CWAN/change.json"),
                                  "{\"operation\":\"unmod\",\"started\":\"2026-12-23T10:00:00Z\",\"attempts\":0}");
            }
            var dialog = Open(f.Manager);
            Items(dialog).Single(i => i.Tag is GameRow).Selected = true;
            Application.DoEvents();

            var strip = (ContextMenuStrip)Field(dialog, "InstanceListContextMenuStrip");
            var menu  = strip.Items.Find("RemoveAllMenuItem", false).Single();
            Assert.AreEqual(removeAll, menu.Available);
            Assert.AreEqual(removeAll, Control<LinkLabel>(dialog, "RemoveAllLinkLabel").Visible);
            Assert.IsFalse(((ToolStripItem)Field(dialog, "CloneGameInstanceMenuItem")).Available, "clone");
        }

        // Scaled as GamesWindowLayoutTests does, with the longest set of controls under the list
        [TestCase(1.5f),
         TestCase(2f)]
        public void InPlaceRow_LargeText_NothingCoversAnother(float factor)
        {
            f.Modded();
            RegistryManager.DisposeAll();
            var dialog = Open(f.Manager, factor);
            Items(dialog).Single(i => i.Tag is GameRow).Selected = true;
            Application.DoEvents();

            var link = Control<LinkLabel>(dialog, "RemoveAllLinkLabel");
            Assert.IsTrue(link.Visible, "the link shows");
            Assert.GreaterOrEqual(link.Height, link.Font.Height, "remove all link's line");
            var controls = new string[] { "SelectedStatusLabel", "RemoveAllLinkLabel", "SelectButton",
                                          "AddNewButton", "RenameButton", "ForgetButton", "CreateButton" }
                               .Select(name => Control<Control>(dialog, name))
                               .ToArray();
            foreach (var one in controls)
            {
                foreach (var other in controls.Where(c => c != one))
                {
                    Assert.IsFalse(one.Bounds.IntersectsWith(other.Bounds), $"{one.Name} covers {other.Name}");
                }
            }
            var area = Screen.FromControl(dialog).WorkingArea;
            Assert.LessOrEqual(dialog.Width, area.Width, "window no wider than the screen");
        }

        [Test]
        public void ActionLinks_ReadableOnADarkBackColour()
        {
            var dialog = Open(f.Manager);
            var links  = new[] { "UpgradeLinkLabel", "RollbackLinkLabel", "RemoveAllLinkLabel" }
                             .Select(name => (LinkLabel)Field(dialog, name))
                             .ToArray();
            foreach (var link in links)
            {
                Assert.AreEqual(dialog.BackColor.LinkColorForBackColor(), link.LinkColor, link.Name);
            }

            dialog.BackColor = Color.FromArgb(32, 32, 32);

            foreach (var link in links)
            {
                LinkAssert.Readable(link);
            }
        }

        [Test]
        public void AboutDialog_LinksReadableOnADarkBackColour()
        {
            using (var dialog = new AboutDialog())
            {
                dialog.BackColor = Color.FromArgb(32, 32, 32);

                var links = LinkAssert.In(dialog).ToArray();
                Assert.AreEqual(6, links.Length);
                foreach (var link in links)
                {
                    LinkAssert.Readable(link);
                }
            }
        }

        [Test]
        public void SteamCopy_ClonedAndOpenedAsBefore()
        {
            using (var steam = new SteamFixture())
            {
                var copy = Path.Combine(f.Root, "steam copy");
                InPlaceFixture.Copy(steam.GameDir, copy);
                steam.Manager.AddInstance(new CKAN.GameInstance(steam.Manager.FindSources().Single().Game,
                                                                copy, "steam copy"));
                var dialog = Open(steam.Manager);
                Items(dialog).Single(i => i.Tag is GameRow { Instance: not null }).Selected = true;
                Application.DoEvents();

                Assert.IsTrue(((ToolStripItem)Field(dialog, "CloneGameInstanceMenuItem")).Available);
                Assert.AreEqual("Use this instance", Control<Button>(dialog, "SelectButton").Text);

                Control<Button>(dialog, "SelectButton").PerformClick();

                Assert.AreEqual(DialogResult.OK, dialog.DialogResult);
                Assert.AreEqual("steam copy", steam.Manager.CurrentInstance?.Name);
                Assert.IsFalse(dialog.CurrentInstanceGameReplaced);
            }
        }

        [TestCase("on",            true),
         TestCase("on",            false),
         TestCase("first install", true)]
        public void OpenAndFinish_TheOpenGameIsReadAgain(string state, bool current)
        {
            var inst = state == "on" ? f.Modded() : f.Enable();
            RegistryManager.DisposeAll();
            SetCurrent(current ? inst : null);
            var dialog = Open(f.Manager);
            Items(dialog).Single(i => i.Tag is GameRow).Selected = true;
            Application.DoEvents();

            Control<Button>(dialog, "SelectButton").PerformClick();

            Assert.AreEqual(DialogResult.OK, dialog.DialogResult);
            Assert.AreEqual(inst, f.Manager.CurrentInstance);
            Assert.AreEqual(current, dialog.CurrentInstanceGameReplaced);
        }

        #endregion

        #region Looking for the game

        [Test]
        public void FirstLook_OffTheUiThreadWithTheButtonsOff()
        {
            var xbox    = new SlowXbox(f.Drive);
            var manager = Another(xbox);
            var dialog  = Show(manager);

            Pump(() => xbox.Thread != null);

            Assert.AreNotEqual(Thread.CurrentThread.ManagedThreadId, xbox.Thread!.Value);
            Assert.IsTrue(Control<Panel>(dialog, "ScanPanel").Visible);
            Assert.AreEqual("Looking for Wobbly Life...", Control<Label>(dialog, "LookingLabel").Text);
            Assert.IsFalse(Control<ListView>(dialog, "GameInstancesListView").Visible);
            Assert.IsFalse(Control<Button>(dialog, "SelectButton").Enabled);
            Assert.IsFalse(Control<Button>(dialog, "AddNewButton").Enabled);
            Assert.IsFalse(Control<Button>(dialog, "CreateButton").Enabled);
            // Made wider while looking
            dialog.Width += 300;

            xbox.Go.Set();
            Pump(() => !Control<Panel>(dialog, "ScanPanel").Visible);

            Assert.AreEqual(GameRowKind.Source, Selected(dialog)?.Kind);
            Assert.IsTrue(Control<Button>(dialog, "SelectButton").Enabled);
            Assert.IsTrue(Control<Button>(dialog, "AddNewButton").Enabled);
            // The Xbox game can't be copied
            Assert.IsFalse(Control<Button>(dialog, "CreateButton").Enabled);
            var list = Control<ListView>(dialog, "GameInstancesListView");
            Assert.AreEqual(dialog.ClientSize.Width - (2 * list.Left), list.Width);
        }

        [Test]
        public void ClosedWhileLooking_NothingFilledIn()
        {
            var xbox    = new SlowXbox(f.Drive);
            var manager = Another(xbox);
            var dialog  = Show(manager);
            Pump(() => xbox.Thread != null);
            var list = Control<ListView>(dialog, "GameInstancesListView");

            dialog.Close();
            xbox.Go.Set();
            Pump(() => manager.XboxScanned);
            PumpFor(TimeSpan.FromMilliseconds(300));

            Assert.AreEqual(0, list.Items.Count);
        }

        [Test]
        public void LookingFails_TheListWithoutTheXboxGame()
        {
            var manager = Another();
            manager.ForgetXboxInstalls();
            var first   = true;
            manager.NewSteamLibrary = () =>
            {
                if (first)
                {
                    first = false;
                    throw new IOException("broken");
                }
                return new SteamLibrary(Path.Combine(f.Root, "no steam"));
            };
            var dialog = Show(manager);

            Pump(() => !Control<Panel>(dialog, "ScanPanel").Visible);

            Assert.IsEmpty(Items(dialog).Where(i => i.Tag is GameRow));
        }

        [Test]
        public void LookAgain_FindsAGameAddedMeanwhileAndKeepsTheRow()
        {
            File.Delete(f.InGame("UnityPlayer.dll"));
            f.Manager.ForgetXboxInstalls();
            var dialog = Open(f.Manager);
            var button = Control<Button>(dialog, "SelectButton");
            Assert.AreEqual("Look again", button.Text);
            File.WriteAllText(f.InGame("UnityPlayer.dll"), "back again");

            button.PerformClick();
            Pump(() => !Control<Panel>(dialog, "ScanPanel").Visible && button.Text != "Use this instance");

            Assert.AreEqual("Add mods", button.Text);
            Assert.AreEqual(f.Game, Selected(dialog)?.Folder);
        }

        [Test]
        public void LookAgain_TheSameGameSelectedAgain()
        {
            using (var steam = new SteamFixture())
            {
                File.Delete(f.InGame("UnityPlayer.dll"));
                f.Manager.ForgetXboxInstalls();
                f.Manager.AddSource(steam.GameDir);
                var dialog = Open(f.Manager);
                Items(dialog).First(i => i.Tag is GameRow { Primary: GameRowAction.LookAgain }).Selected = true;
                Application.DoEvents();

                Control<Button>(dialog, "SelectButton").PerformClick();
                Pump(() => !Control<Panel>(dialog, "ScanPanel").Visible);

                Assert.AreEqual(f.Game, Selected(dialog)?.Folder);
            }
        }

        [Test]
        public void LookAgain_DriveBack_TheGameCanBeOpened()
        {
            f.Modded();
            RegistryManager.DisposeAll();
            Directory.Move(f.Drive, f.Drive + "-unplugged");
            var dialog = Open(Another());
            var button = Control<Button>(dialog, "SelectButton");
            Assert.AreEqual(GameRowKind.Unavailable, Selected(dialog)?.Kind);
            Assert.IsFalse(Control<Button>(dialog, "ForgetButton").Enabled);
            Directory.Move(f.Drive + "-unplugged", f.Drive);

            button.PerformClick();
            Pump(() => !Control<Panel>(dialog, "ScanPanel").Visible);

            Assert.AreEqual(GameRowKind.InPlace, Selected(dialog)?.Kind);
            Assert.AreEqual("Use this instance", button.Text);
            Assert.IsTrue(button.Enabled);
        }

        [TestCase(true), TestCase(false)]
        public void MissingCopy_ForgottenOnlyAfterAQuestion(bool yes)
        {
            var copy = Path.Combine(f.Root, "copy");
            WobblyLifeDirs.Make(copy);
            f.Manager.AddInstance(new CKAN.GameInstance(f.Source.Game, copy, "copy"));
            Directory.Delete(copy, true);
            var manager = Another();
            var dialog  = Open(manager);
            Items(dialog).Single(i => i.Tag is GameRow { Kind: GameRowKind.Unavailable }).Selected = true;
            Application.DoEvents();
            answer = yes;

            Control<Button>(dialog, "ForgetButton").PerformClick();

            var box = asked.Single();
            StringAssert.StartsWith("Remove copy from the list?", box.text);
            StringAssert.Contains("press Add and choose Add an instance you already have...", box.text);
            Assert.AreEqual("Remove from list", box.yes);
            Assert.IsTrue(box.defaultNo);
            Assert.AreEqual(yes ? 0 : 1, manager.Unavailable.Count);
            Assert.AreEqual(yes ? 0 : 1, f.Config.GetInstances().Count());
            DirectoryAssert.DoesNotExist(copy);
        }

        [Test]
        public void Buttons_LongTexts_NoneCoversAnother()
        {
            var dialog = Open(f.Manager);
            var row    = new[] { "SetAsDefaultCheckbox", "ForgetButton", "RenameButton", "SelectButton" }
                             .Select(name => Control<Control>(dialog, name))
                             .ToArray();
            foreach (var button in row.Skip(1))
            {
                button.Text = "A text that needs room";
            }

            dialog.Width += 400;
            Application.DoEvents();

            for (var i = 1; i < row.Length; ++i)
            {
                Assert.GreaterOrEqual(row[i].Left, row[i - 1].Right, row[i].Name);
            }
            Assert.LessOrEqual(row.Last().Right, dialog.ClientSize.Width);
        }

        [Test]
        public void Create_PerRow()
        {
            using (var steam = new SteamFixture())
            {
                var first = steam.Manager.FindSources().Single();
                var one   = Open(steam.Manager);
                Assert.IsTrue(CreateOn(one, null), "one game, nothing picked");
                Assert.IsTrue(CreateOn(one, r => r.Kind == GameRowKind.Source), "base game");

                steam.Manager.CopyFromSource(first, "first copy", Path.Combine(f.Root, "first copy"), null,
                                             CancellationToken.None);
                var withCopy = Open(steam.Manager);
                Assert.IsTrue(CreateOn(withCopy, r => r.Instance != null), "instance");

                var otherGame = Path.Combine(f.Root, "other game");
                WobblyLifeDirs.Make(otherGame);
                steam.Manager.AddSource(otherGame);
                var second = steam.Manager.FindSources().Single(src => src.Kind == GameSourceKind.Added);
                steam.Manager.CopyFromSource(second, "second copy", Path.Combine(f.Root, "second copy"), null,
                                             CancellationToken.None);
                var two = Open(steam.Manager);

                Assert.IsFalse(CreateOn(two, null), "two games, nothing picked");
                Assert.AreEqual("Pick the base game you want to copy.",
                                Control<Label>(two, "SelectedStatusLabel").Text);

                Assert.IsTrue(CreateOn(two, r => r.Instance?.Name == "second copy"), "second's instance");
                Assert.AreEqual(second.GameDir, two.CreateSource(Selected(two))?.GameDir);
                RegistryManager.DisposeAll();
            }

            var xbox = Open(f.Manager);
            Assert.IsFalse(CreateOn(xbox, null), "Xbox only");
            Assert.IsTrue(Control<Button>(xbox, "CreateButton").Visible);
        }

        /// <summary>Pick the first row that matches, or nothing, and say whether Create is on</summary>
        private static bool CreateOn(ManageGameInstancesDialog dialog, Func<GameRow, bool>? pick)
        {
            Control<ListView>(dialog, "GameInstancesListView").SelectedItems.Clear();
            Application.DoEvents();
            if (pick != null)
            {
                Items(dialog).First(i => i.Tag is GameRow row && pick(row)).Selected = true;
                Application.DoEvents();
            }
            return Control<Button>(dialog, "CreateButton").Enabled;
        }

        [Test]
        public void Create_AfterAddingABaseGame_On()
        {
            var empty = Path.Combine(f.Root, "empty drive");
            Directory.CreateDirectory(empty);
            var manager = Another(new FakeXboxSystem(empty));
            var dialog  = Open(manager);
            var create  = Control<Button>(dialog, "CreateButton");
            Assert.IsFalse(create.Enabled);
            using (var steam = new SteamFixture())
            {
                manager.AddSource(steam.GameDir);

                dialog.UpdateInstancesList();

                Assert.IsTrue(create.Enabled);
            }
        }

        [Test]
        public void BaseGameRow_EnterCreates()
        {
            using (var steam = new SteamFixture())
            {
                steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                             Path.Combine(f.Root, "modded"), null, CancellationToken.None);
                var dialog = Open(steam.Manager);

                Items(dialog).Single(i => i.Tag is GameRow { Kind: GameRowKind.Source }).Selected = true;
                Application.DoEvents();
                Assert.AreSame(Control<Button>(dialog, "CreateButton"), dialog.AcceptButton);
                Assert.IsFalse(Control<Button>(dialog, "SelectButton").Enabled);

                Items(dialog).Single(i => i.Tag is GameRow { Instance: not null }).Selected = true;
                Application.DoEvents();
                Assert.AreSame(Control<Button>(dialog, "SelectButton"), dialog.AcceptButton);
                RegistryManager.DisposeAll();
            }
        }

        [Test]
        public void Columns_WideEnoughForEveryText()
        {
            using (var steam = new SteamFixture())
            {
                steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                             Path.Combine(f.Root, "modded"), null, CancellationToken.None);
                var dialog = Open(steam.Manager);
                var list   = Control<ListView>(dialog, "GameInstancesListView");
                var status = (ColumnHeader)Field(dialog, "GameInstallStatus");

                foreach (var item in Items(dialog))
                {
                    foreach (var column in list.Columns.Cast<ColumnHeader>()
                                               .Where(c => c != status
                                                           && c.Index < item.SubItems.Count))
                    {
                        var text = item.SubItems[column.Index].Text;
                        Assert.GreaterOrEqual(column.Width,
                                              TextRenderer.MeasureText(text, item.Font).Width,
                                              $"{column.Text}: {text}");
                    }
                }
                Assert.LessOrEqual(status.Width, 260 * CKAN.GUI.Util.ScaleOf(dialog) + 1);
                RegistryManager.DisposeAll();
            }
        }

        [TestCase(false), TestCase(true)]
        public void ColumnsAndCells_SameOrder(bool extraColumns)
        {
            using (var steam = new SteamFixture())
            using (var ksp = new DisposableKSP())
            {
                steam.Manager.CopyFromSource(steam.Manager.FindSources().Single(), "Modded",
                                             Path.Combine(f.Root, "modded"), null, CancellationToken.None);
                if (extraColumns)
                {
                    steam.Manager.AddInstance(ksp.KSP);
                    steam.Manager.Instances["Modded"].playTime = new TimeLog() { Time = TimeSpan.FromHours(3) };
                }
                var dialog  = Open(steam.Manager);
                var list    = Control<ListView>(dialog, "GameInstancesListView");
                var headers = list.Columns.Cast<ColumnHeader>().Select(c => c.Text).ToList();

                CollectionAssert.AreEqual(extraColumns
                                              ? new[] { "Name", "Type", "Game", "Version", "Status", "Hours Played", "Path" }
                                              : new[] { "Name", "Type", "Version", "Status", "Path" },
                                          headers);
                foreach (var item in Items(dialog).Where(i => i.Tag is GameRow))
                {
                    var row = (GameRow)item.Tag!;
                    Assert.AreEqual(headers.Count, item.SubItems.Count);
                    Assert.AreEqual(row.Type,    item.SubItems[headers.IndexOf("Type")].Text);
                    Assert.AreEqual(row.Status,  item.SubItems[headers.IndexOf("Status")].Text);
                }
                RegistryManager.DisposeAll();
            }
        }

        [Test]
        public void DropdownButton_KeyboardOpensTheMenu()
        {
            var opened = 0;
            var menu   = new ContextMenuStrip();
            menu.Items.Add("An entry");
            menu.Opened += (s, e) => ++opened;
            var button = new DropdownMenuButton() { Menu = menu };
            var form   = new Form();
            form.Controls.Add(button);
            forms.Add(form);
            form.Show();
            Application.DoEvents();

            void Call(string method, EventArgs args)
                => typeof(DropdownMenuButton).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
                                             .Invoke(button, new object[] { args });
            var mouse = new MouseEventArgs(MouseButtons.Left, 1, 2, 2, 0);

            button.PerformClick();
            Application.DoEvents();
            Assert.AreEqual(1, opened, "Space or Enter");
            menu.Close();

            Call("OnMouseDown", mouse);
            menu.Close();
            // As Mono does for a mouse click: plain EventArgs
            Call("OnClick", EventArgs.Empty);
            Call("OnMouseUp", mouse);
            Application.DoEvents();
            Assert.AreEqual(2, opened, "a mouse click opens it once");
            menu.Close();

            button.PerformClick();
            Application.DoEvents();
            Assert.AreEqual(3, opened, "the keyboard again");
            menu.Close();
            menu.Dispose();
        }

        [Test]
        public void YesNoDialog_LongButton_BesideTheOther()
        {
            using (var dialog = new YesNoDialog())
            {
                dialog.Shown += (s, e) => dialog.BeginInvoke(new Action(dialog.Close));

                dialog.ShowAlone("Your worlds stay where they are.", "Move them and continue", "Cancel");

                var yes = Control<Button>(dialog, "YesButton");
                var no  = Control<Button>(dialog, "NoButton");
                Assert.AreEqual(no.Top, yes.Top);
                Assert.LessOrEqual(yes.Right, no.Left);
            }
        }

        [Test]
        public void ProgressBar_Marquee_ABlockMovesThroughTheBar()
        {
            var bar = new System.Drawing.Rectangle(2, 3, 400, 18);

            System.Drawing.Rectangle at(int time)
                => LabeledProgressBar.Filled(bar, ProgressBarStyle.Marquee, 0, time);

            Assert.AreEqual(100, at(1000).Width);
            Assert.Greater(at(1200).X, at(1000).X);
            Assert.IsTrue(Enumerable.Range(0, 200).All(i => bar.Contains(at(i * 37)) || at(i * 37).Width == 0));
            Assert.AreEqual(new System.Drawing.Rectangle(2, 3, 100, 18),
                            LabeledProgressBar.Filled(bar, ProgressBarStyle.Continuous, 0.25, 1000));
        }

        [Test]
        public void NotFound_LookAgainComesFirstAndFindsTheGame()
        {
            var empty   = Path.Combine(f.Root, "empty drive");
            Directory.CreateDirectory(empty);
            var manager = Another(new FakeXboxSystem(empty));
            var dialog  = Open(manager);
            var panel   = dialog.Controls.OfType<GameNotFoundPanel>().Single();
            var buttons = panel.Controls.OfType<Button>().ToArray();

            CollectionAssert.AreEqual(new[] { "Look again", "Find it myself..." },
                                      buttons.Select(b => b.Text));
            CollectionAssert.AreEqual(
                new[]
                {
                    "CWAN couldn't find Wobbly Life on this computer.",
                    "Install it from Steam or the Xbox app, start it once, then press Look again.",
                },
                panel.Controls.OfType<Label>().Take(2).Select(l => l.Text));

            FakeXboxSystem.Install(empty);
            buttons[0].PerformClick();
            Pump(() => !Control<Panel>(dialog, "ScanPanel").Visible && Items(dialog).Any());

            Assert.IsFalse(panel.Visible);
            Assert.AreEqual(GameRowKind.Source, Items(dialog).Select(i => i.Tag).OfType<GameRow>().Single().Kind);
        }

        #endregion

        #region Remove all mods

        [Test]
        public void RemoveAll_NotConfirmed_NothingChanged()
        {
            var (dialog, _) = WithMods(current: true);
            var before = f.GameFiles();
            answer = false;

            RemoveAll(dialog);

            var box = asked.Single();
            Assert.AreEqual(CKAN.Properties.Resources.XboxUnmodConfirm, box.text);
            Assert.AreEqual("Remove all mods", box.yes);
            Assert.AreEqual("Cancel", box.no);
            Assert.IsTrue(box.defaultNo, "Enter must not remove anything");
            CollectionAssert.AreEqual(before, f.GameFiles());
            Assert.IsFalse(dialog.CurrentInstanceRemoved);
        }

        [TestCase(true), TestCase(false)]
        public void RemoveAll_GameBackAndWindowOpen(bool current)
        {
            var (dialog, _) = WithMods(current);

            RemoveAll(dialog);
            Pump(() => told.Count > 0);

            Assert.AreEqual(CKAN.Properties.Resources.XboxUnmodDone, told.Single());
            Assert.AreEqual(current, dialog.CurrentInstanceRemoved);
            Assert.IsTrue(dialog.Visible);
            Assert.AreEqual(GameRowKind.Source, Selected(dialog)?.Kind);
            Assert.AreEqual("No mods, version 1.2.0.0", Selected(dialog)?.Status);
            FileAssert.DoesNotExist(f.InGame("winhttp.dll"));
        }

        [Test]
        public void RemoveAll_WithPacks_SaysWhereTheyAre()
        {
            var (dialog, _) = WithMods(current: true);
            Tests.Core.Instances.InPlaceModdingTests.AddPacks(f);

            RemoveAll(dialog);
            Pump(() => told.Count > 0);

            var folders = new[] { "CWAN/scripts", "CWAN/scripts-dev" }
                              .Select(d => Platform.FormatPath(Path.Combine(f.Game, d)));
            Assert.AreEqual($"{CKAN.Properties.Resources.XboxUnmodDone} {string.Format(CKAN.Properties.Resources.XboxUnmodPacks, string.Join(", ", folders))}",
                            told.Single());
        }

        [Test]
        public void RemoveAll_Extras_ShowFilesOpensTheGameFolder()
        {
            var (dialog, inst) = WithMods(current: false);
            InPlaceFixture.Write(f.InGame("notes.txt"), "mine");

            RemoveAll(dialog);
            Pump(() => asked.Count > 1);
            Pump(() => opened.Count > 0);

            var box = asked.Last();
            StringAssert.Contains("CWAN left alone what it didn't put there (files: 1)", box.text);
            Assert.AreEqual("Show files", box.yes);
            Assert.AreEqual(inst.GameDir, opened.Single());
        }

        [Test]
        public void RemoveAll_Refused_SaysWhy()
        {
            var (dialog, _) = WithMods(current: true);
            f.Running = true;

            RemoveAll(dialog);
            Pump(() => f.User.Errors.Count > 0);

            Assert.AreEqual(CKAN.Properties.Resources.XboxGameRunning, f.User.Errors.Single());
            Assert.IsFalse(dialog.CurrentInstanceRemoved);
            Assert.IsTrue(Control<ListView>(dialog, "GameInstancesListView").Enabled);
        }

        [Test]
        public void RemoveAll_WhileItRuns_ListOffAndNoClosing()
        {
            var (dialog, _) = WithMods(current: true);
            var reached = new ManualResetEventSlim();
            var go      = new ManualResetEventSlim();
            LoaderSwitch.Step = what =>
            {
                if (what == "uninstalled")
                {
                    reached.Set();
                    go.Wait(TimeSpan.FromSeconds(30));
                }
            };

            RemoveAll(dialog);
            Pump(() => reached.IsSet);
            dialog.Close();

            Assert.IsTrue(dialog.Visible);
            Assert.IsFalse(Control<ListView>(dialog, "GameInstancesListView").Enabled);
            Assert.IsFalse(Control<Button>(dialog, "SelectButton").Enabled);
            Assert.IsTrue(Control<ProgressBar>(dialog, "RemovingBar").Visible);

            go.Set();
            Pump(() => told.Count > 0);
            Assert.IsFalse(Control<ProgressBar>(dialog, "RemovingBar").Visible);
        }

        #endregion

        #region Add mods

        [Test]
        public void AddMods_SaysWhatItMeans()
        {
            var add = NewAddMods();
            add.Show();

            var labels = Control<FlowLayoutPanel>(add, "Texts").Controls.OfType<Label>().ToArray();

            Assert.AreEqual("Add mods", add.Text);
            CollectionAssert.AreEqual(
                new[]
                {
                    "Add mods to Wobbly Life (Xbox)?",
                    "Mods go into the game you already have. You can start it from CWAN or from the Xbox app.",
                    "Your Xbox worlds are safe.",
                    "The game with mods keeps its own separate worlds, so your Xbox worlds won't show up while mods are on. With mods on, you start with an empty list and make new worlds. Your Xbox worlds come back when you remove the mods.",
                    "Game updates can break mods.",
                    "If that happens, CWAN helps you fix or remove them.",
                    "Everyone who plays Wobbly Life on this computer gets the mods. Each person has their own worlds.",
                },
                labels.Select(l => l.Text));
            CollectionAssert.AreEqual(new[] { true, false, true, false, true, false, false },
                                      labels.Select(l => l.Font.Bold));
            Assert.AreSame(Control<Button>(add, "Add"),    add.AcceptButton);
            Assert.AreSame(Control<Button>(add, "Cancel"), add.CancelButton);
        }

        [Test]
        public void AddMods_FirstGame_DefaultCurrentAndClosed()
        {
            var dialog = Open(f.Manager);
            Answering(dialog);
            Items(dialog).Single(i => i.Tag is GameRow).Selected = true;
            Application.DoEvents();

            DoubleClick(dialog);

            Assert.AreEqual(DialogResult.OK, dialog.DialogResult);
            var inst = f.Manager.CurrentInstance!;
            Assert.AreEqual(inst.Name, f.Config.AutoStartInstance);
            Assert.IsTrue(CopyMetadata.Load(f.Game)!.PendingToolkitInstall);
        }

        [Test]
        public void AddMods_NoToolkit_SaidInTheWindowAndNothingWritten()
        {
            File.WriteAllText(f.InGame("MicrosoftGame.config"), WobblyLifeDirs.GameConfig("1.3.0.0"));
            var before = f.GameFiles();
            var add = NewAddMods();
            add.Show();

            Control<Button>(add, "Add").PerformClick();
            Pump(() => Control<Button>(add, "Cancel").Text == "Close");

            Assert.AreEqual(CKAN.Properties.Resources.XboxNoToolkitYet, Control<Label>(add, "Status").Text);
            Assert.IsFalse(Control<ProgressBar>(add, "Progress").Visible);
            CollectionAssert.AreEqual(before, f.GameFiles());
            Control<Button>(add, "Cancel").PerformClick();
            Assert.IsFalse(add.Visible);
            Assert.IsNull(add.Instance);
        }

        [TestCase(true), TestCase(false)]
        public void AddMods_HandLoader_AskedOnTopWithNamedButtons(bool yes)
        {
            f.AddHandLoader();
            var before = f.GameFiles();
            var add = NewAddMods();
            var boxes = new List<(string text, string yes, string no)>();
            add.ask = (text, y, n) =>
            {
                boxes.Add((text, y, n));
                return yes;
            };
            add.Show();

            Control<Button>(add, "Add").PerformClick();
            Pump(() => !add.Visible);

            Assert.AreEqual((CKAN.Properties.Resources.XboxHandModsQuestion,
                             "Move them and continue", "Cancel"),
                            boxes.Single());
            Assert.IsEmpty(f.User.Questions);
            Assert.AreEqual(yes, add.Instance != null);
            if (!yes)
            {
                CollectionAssert.AreEqual(before, f.GameFiles());
                Assert.AreEqual(DialogResult.Cancel, add.DialogResult);
            }
        }

        /// <summary>While the catalog is looked at, and in the moment after</summary>
        [TestCase(false), TestCase(true)]
        public void AddMods_CancelledBeforeEnable_NothingWritten(bool afterPrepare)
        {
            var reached = new ManualResetEventSlim();
            var go      = new ManualResetEventSlim();
            var made    = new ManualResetEventSlim();
            var before  = f.GameFiles();
            Action block = () =>
            {
                reached.Set();
                go.Wait(TimeSpan.FromSeconds(30));
                made.Set();
            };
            var add = NewAddMods(user =>
            {
                if (!afterPrepare)
                {
                    block();
                }
                return Modding(user);
            });
            if (afterPrepare)
            {
                add.prepared = block;
            }
            var status = "";
            // Modal, as in the window: closing doesn't dispose it, so only Cancel stops the work
            using (var player = new System.Windows.Forms.Timer() { Interval = 20 })
            {
                var clock   = Stopwatch.StartNew();
                var pressed = false;
                player.Tick += (s, e) =>
                {
                    if (!pressed)
                    {
                        pressed = true;
                        Control<Button>(add, "Add").PerformClick();
                    }
                    else if (reached.IsSet || clock.Elapsed > TimeSpan.FromSeconds(30))
                    {
                        player.Stop();
                        status = Control<Label>(add, "Status").Text;
                        Control<Button>(add, "Cancel").PerformClick();
                    }
                };
                player.Start();
                add.ShowDialog();
            }
            Assert.AreEqual("Checking your game", status);
            Assert.IsFalse(add.Visible);
            go.Set();
            Pump(() => made.IsSet);
            PumpFor(TimeSpan.FromSeconds(1));

            Assert.IsNull(add.Instance);
            CollectionAssert.AreEqual(before, f.GameFiles());
        }

        [Test]
        public void AddMods_OnceEnableHasBegun_NoCancelling()
        {
            var reached = new ManualResetEventSlim();
            var go      = new ManualResetEventSlim();
            LoaderSwitch.Step = what =>
            {
                if (what == "game files listed")
                {
                    reached.Set();
                    go.Wait(TimeSpan.FromSeconds(30));
                }
            };
            var add = NewAddMods();
            add.Show();
            Control<Button>(add, "Add").PerformClick();
            Pump(() => reached.IsSet);
            PumpFor(TimeSpan.FromMilliseconds(100));

            Assert.IsFalse(Control<Button>(add, "Cancel").Enabled);
            add.Close();
            Assert.IsTrue(add.Visible);

            go.Set();
            Pump(() => !add.Visible);
            Assert.IsNotNull(add.Instance);
        }

        #endregion

        [Test]
        public void MainWindow_LetsGoOfARemovedGame()
        {
            var main = ModuleDefinition.ReadModule(typeof(Main).Assembly.Location)
                                       .GetType("CKAN.GUI.Main");
            foreach (var name in new[] { "ManageGameInstancesToolStripMenuItem_Click", "InstancePromptAtStart" })
            {
                var calls = main.Methods
                                .Concat(main.NestedTypes.SelectMany(t => t.Methods))
                                .Where(m => m.HasBody && m.Name.Contains(name))
                                .SelectMany(m => m.Body.Instructions)
                                .Where(i => i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt)
                                .Select(i => ((MethodReference)i.Operand).Name)
                                .ToList();
                CollectionAssert.Contains(calls, "get_CurrentInstanceRemoved", name);
                CollectionAssert.Contains(calls, "LeaveGame", name);
            }
        }

        #region Helpers

        private sealed class SlowXbox : IXboxSystem
        {
            public SlowXbox(string drive)
            {
                real = new FakeXboxSystem(drive);
            }

            public int?                          Thread;
            public readonly ManualResetEventSlim Go = new ManualResetEventSlim();

            public IEnumerable<string> DriveRoots()
            {
                Thread = System.Threading.Thread.CurrentThread.ManagedThreadId;
                Go.Wait(TimeSpan.FromSeconds(30));
                return real.DriveRoots();
            }

            public byte[]? ReadGamingRoot(string driveRoot) => real.ReadGamingRoot(driveRoot);

            public bool PackageRegisteredForUser(string packageName, out string? familyName)
                => real.PackageRegisteredForUser(packageName, out familyName);

            private readonly FakeXboxSystem real;
        }

        private GameInstanceManager Another(IXboxSystem? xbox = null)
        {
            var manager = f.NewManager(f.Root, f.Config);
            toDispose.Add(manager);
            if (xbox != null)
            {
                manager.XboxSystem = xbox;
            }
            return manager;
        }

        private InPlaceModding Modding(IUser? user)
            => new InPlaceModding(f.Manager, f.RepoData, f.Mirror, f.Repos, user);

        private ManageGameInstancesDialog Show(GameInstanceManager manager, float scale = 1)
        {
            var dialog = new ManageGameInstancesDialog(manager, false, f.User, null, f.RepoData)
            {
                newModding = Modding,
                ask = (text, yes, no, defaultNo) =>
                {
                    asked.Add((text, yes, no, defaultNo));
                    return answer;
                },
                tell       = told.Add,
                openFolder = opened.Add,
                offerCopy  = src => offered.Add(src),
            };
            forms.Add(dialog);
            if (scale > 1)
            {
                // Windows' text size scales the layout once and the font twice
                dialog.Scale(new SizeF(scale, scale));
                dialog.Font = new Font(dialog.Font.FontFamily, dialog.Font.Size * scale * scale);
            }
            dialog.Show();
            return dialog;
        }

        /// <summary>Shown and filled, which takes a look off the UI thread for a new manager</summary>
        private ManageGameInstancesDialog Open(GameInstanceManager manager, float scale = 1)
        {
            var dialog = Show(manager, scale);
            Pump(() => !Control<Panel>(dialog, "ScanPanel").Visible);
            Application.DoEvents();
            return dialog;
        }

        private (ManageGameInstancesDialog, CKAN.GameInstance) WithMods(bool current)
        {
            var inst = f.Modded();
            RegistryManager.DisposeAll();
            SetCurrent(current ? inst : null);
            var dialog = Open(f.Manager);
            Items(dialog).Single(i => i.Tag is GameRow).Selected = true;
            Application.DoEvents();
            return (dialog, inst);
        }

        private void SetCurrent(CKAN.GameInstance? inst)
            => f.Manager.SetCurrentInstance(inst);

        private static void RemoveAll(ManageGameInstancesDialog dialog)
        {
            var strip = (ContextMenuStrip)Field(dialog, "InstanceListContextMenuStrip");
            strip.Items.Find("RemoveAllMenuItem", false).Single().PerformClick();
        }

        private ModInPlaceDialog NewAddMods(Func<IUser?, InPlaceModding>? modding = null)
        {
            var add = new ModInPlaceDialog(f.Manager, f.Source, modding ?? Modding, null)
            {
                ask  = (text, yes, no) => answer,
                tell = told.Add,
            };
            forms.Add(add);
            return add;
        }

        /// <summary>"Add mods" from the list presses Add mods by itself</summary>
        private void Answering(ManageGameInstancesDialog dialog)
            => dialog.showModInPlace = add =>
            {
                add.tell = told.Add;
                add.Show();
                Control<Button>(add, "Add").PerformClick();
                Pump(() => !add.Visible);
                return add.DialogResult;
            };

        private static void DoubleClick(ManageGameInstancesDialog dialog)
            => typeof(ManageGameInstancesDialog)
                   .GetMethod("GameInstancesListView_DoubleClick",
                              BindingFlags.Instance | BindingFlags.NonPublic)!
                   .Invoke(dialog, new object?[] { null, EventArgs.Empty });

        private static object Field(object obj, string name)
            => obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
                  .GetValue(obj)!;

        private static T Control<T>(Control form, string name) where T : Control
            => (T)form.Controls.Find(name, true).Single();

        private static ListViewItem[] Items(ManageGameInstancesDialog dialog)
            => Control<ListView>(dialog, "GameInstancesListView").Items.Cast<ListViewItem>().ToArray();

        private static GameRow? Selected(ManageGameInstancesDialog dialog)
            => Control<ListView>(dialog, "GameInstancesListView").SelectedItems
                                                                 .Cast<ListViewItem>()
                                                                 .FirstOrDefault()?.Tag as GameRow;

        private void Pump(Func<bool> until)
        {
            var clock = Stopwatch.StartNew();
            while (!until())
            {
                Assert.Less(clock.Elapsed, TimeSpan.FromSeconds(30), "gave up waiting");
                Application.DoEvents();
                posted.Run();
                Thread.Sleep(10);
            }
        }

        private void PumpFor(TimeSpan time)
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < time)
            {
                Application.DoEvents();
                posted.Run();
                Thread.Sleep(10);
            }
        }

        #endregion

        private InPlaceFixture f = null!;
        private SynchronizationContext? before;
        private Queued posted = null!;
        private bool   autoInstall;

        private sealed class Queued : SynchronizationContext
        {
            public override void Post(SendOrPostCallback d, object? state)
                => queue.Enqueue(() => d(state));

            public void Run()
            {
                while (queue.TryDequeue(out var action))
                {
                    action();
                }
            }

            private readonly ConcurrentQueue<Action> queue = new ConcurrentQueue<Action>();
        }
        private bool           answer;
        private readonly List<(string text, string yes, string no, bool defaultNo)> asked
            = new List<(string, string, string, bool)>();
        private readonly List<string>      told      = new List<string>();
        private readonly List<string>      opened    = new List<string>();
        private readonly List<GameSource>  offered   = new List<GameSource>();
        private readonly List<Form>        forms     = new List<Form>();
        private readonly List<IDisposable> toDispose = new List<IDisposable>();
    }
}

#endif
