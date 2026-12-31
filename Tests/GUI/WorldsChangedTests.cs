#if NETFRAMEWORK || WINDOWS

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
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

using Tests.Data;

namespace Tests.GUI
{
    /// <summary>
    /// CWAN fork: the dialog about changed normal worlds, and when the window shows it
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture, Apartment(ApartmentState.STA)]
    public class WorldsChangedTests
    {
        private const string What = "After you closed the game, some of your normal worlds are missing.";

        private const string LongPath = @"C:\Users\Maximiliane-Alexandra Featherstonehaugh\AppData\LocalLow\RubberBandGames\Wobbly Life\CWAN\0f8fad5b-d9cb-469f-a165-70867728950e\steam-worlds-before-1.2.0.0-e212af2372d-20261230-214501";

        private static T Find<T>(Control parent, string name) where T : Control
            => (T)parent.Controls.Find(name, true).Single();

        #region The dialog

        [Test]
        public void Dialog_TextsButtonsAndKeys()
        {
            using (var dlg = new WorldsChangedDialog(What, "/made/up/backup"))
            {
                dlg.Show();

                Assert.AreEqual("Your normal worlds have changed", Find<Label>(dlg, "Heading").Text);
                Assert.IsTrue(Find<Label>(dlg, "Heading").Font.Bold);
                Assert.AreEqual(What, Find<Label>(dlg, "Body").Text);
                Assert.AreEqual("CWAN made a backup before you played. CWAN won't delete it. It's here:",
                                Find<Label>(dlg, "BackupIs").Text);
                var path = Find<TextBox>(dlg, "BackupPath");
                Assert.AreEqual(Platform.FormatPath("/made/up/backup"), path.Text);
                Assert.IsTrue(path.ReadOnly);
                Assert.IsTrue(path.WordWrap);
                Assert.AreEqual("To get these worlds back, read the steps first. Until then, don't start Wobbly Life from Steam.",
                                Find<Label>(dlg, "Advice").Text);
                Assert.IsFalse(Find<Label>(dlg, "NoFolder").Visible);
                Assert.AreEqual("Open the backup folder", Find<Button>(dlg, "OpenBackup").Text);
                Assert.AreEqual("How to get them back", Find<Button>(dlg, "HowTo").Text);
                var close = Find<Button>(dlg, "Close");
                Assert.AreEqual("Close", close.Text);
                Assert.AreSame(close, dlg.AcceptButton);
                Assert.AreSame(close, dlg.CancelButton);
                Assert.AreSame(close, dlg.ActiveControl);
                dlg.Close();
            }
        }

        [Test]
        public void Dialog_AfterAFailedBackup_SaysItIsOlder()
        {
            using (var dlg = new WorldsChangedDialog(What, "/made/up/backup", true))
            {
                dlg.Show();

                Assert.AreEqual("CWAN couldn't back up your worlds the last time you played. This is an older backup, so your latest changes may be missing. CWAN won't delete it. It's here:",
                                Find<Label>(dlg, "BackupIs").Text);
                Assert.AreEqual(Platform.FormatPath("/made/up/backup"),
                                Find<TextBox>(dlg, "BackupPath").Text);
                dlg.Close();
            }
        }

        [Test]
        public void AfterExit_NewerAfterAFailedBackup_Nothing()
        {
            WithMain((main, fix, shown) =>
            {
                fix.Play();
                fix.Missed();
                fix.Newer();

                main.LookAtWorldsAfterExit(fix.Inst);
                Pump(() => false, 800);

                Assert.IsFalse(StatusLine(main).StartsWith("Your normal worlds"));
                Assert.IsEmpty(shown);
            });
        }

        [Test]
        public void Dialog_PathWithBothSlashes_ShownWithTheSystemsOwn_OpenedAsItIs()
        {
            var backup = Platform.IsWindows ? @"C:\LocalLow\RubberBandGames/Wobbly Life\CWAN\x"
                                            : "/LocalLow/RubberBandGames/Wobbly Life/CWAN/x";
            var folders = new List<string>();
            using (var dlg = new WorldsChangedDialog(What, backup)
                             {
                                 OpenFolder = path => { folders.Add(path); return true; },
                             })
            {
                dlg.Show();

                Find<Button>(dlg, "OpenBackup").PerformClick();

                Assert.AreEqual(Platform.IsWindows
                                    ? @"C:\LocalLow\RubberBandGames\Wobbly Life\CWAN\x"
                                    : "/LocalLow/RubberBandGames/Wobbly Life/CWAN/x",
                                Find<TextBox>(dlg, "BackupPath").Text);
                CollectionAssert.AreEqual(new string[] { backup }, folders);
                dlg.Close();
            }
        }

        [Test]
        public void Dialog_FirstTwoButtonsStayOpen_CloseCloses()
        {
            var folders = new List<string>();
            var pages   = new List<string>();
            using (var dlg = new WorldsChangedDialog(What, "/made/up/backup")
                             {
                                 OpenFolder = path => { folders.Add(path); return true; },
                                 OpenPage   = pages.Add,
                             })
            {
                dlg.Show();

                Find<Button>(dlg, "OpenBackup").PerformClick();
                Find<Button>(dlg, "HowTo").PerformClick();

                Assert.IsTrue(dlg.Visible);
                CollectionAssert.AreEqual(new string[] { "/made/up/backup" }, folders);
                CollectionAssert.AreEqual(new string[] { "https://wobbly-cwan.github.io/steam-cloud/" }, pages);
                Assert.IsFalse(Find<Label>(dlg, "NoFolder").Visible);

                Find<Button>(dlg, "Close").PerformClick();

                Assert.IsFalse(dlg.Visible);
            }
        }

        [Test]
        public void Dialog_FolderDidntOpen_SaysSo()
        {
            using (var dlg = new WorldsChangedDialog(What, "/made/up/backup")
                             {
                                 OpenFolder = path => false,
                             })
            {
                dlg.Show();

                Find<Button>(dlg, "OpenBackup").PerformClick();

                var line = Find<Label>(dlg, "NoFolder");
                Assert.IsTrue(line.Visible);
                Assert.AreEqual("The folder didn't open. You can copy its address from this window.",
                                line.Text);
                dlg.Close();
            }
        }

        /// <summary>A long path is shown whole, also scaled as for large text</summary>
        [TestCase(1f), TestCase(1.5f), TestCase(2f)]
        public void Dialog_LongPath_AllOfItInside(float scale)
        {
            using (var dlg = new WorldsChangedDialog(What, LongPath))
            {
                dlg.Scale(new SizeF(scale, scale));
                dlg.Show();
                Application.DoEvents();

                var path = Find<TextBox>(dlg, "BackupPath");
                var last = path.GetPositionFromCharIndex(path.TextLength - 1);
                Assert.Greater(last.Y, path.Font.Height - 1, "wraps");
                Assert.LessOrEqual(last.Y + path.Font.Height, path.ClientSize.Height + 1, "last line");
                Assert.Less(last.X, path.ClientSize.Width);
                foreach (var name in new[] { "Heading", "Body", "BackupIs", "BackupPath", "Advice",
                                             "OpenBackup", "HowTo", "Close" })
                {
                    var c = Find<Control>(dlg, name);
                    var r = dlg.RectangleToClient(c.Parent!.RectangleToScreen(c.Bounds));
                    Assert.IsTrue(dlg.ClientRectangle.Contains(r), $"{name} {r} in {dlg.ClientRectangle}");
                }
                var buttons = new[] { "OpenBackup", "HowTo", "Close" }
                                  .Select(n => Find<Button>(dlg, n)).ToArray();
                Assert.AreEqual(1, buttons.Select(b => b.Height).Distinct().Count());
                dlg.Close();
            }
        }

        #endregion

        #region When the window shows it

        /// <summary>A main window that is never shown, with a copy that was played</summary>
        private static void WithMain(Action<Main, WorldsWatchFixture, List<WorldsNews>> test)
        {
            #pragma warning disable CS0618
            var instance = typeof(Main).GetProperty(nameof(Main.Instance))!;
            #pragma warning restore CS0618
            var before = instance.GetValue(null);
            try
            {
                using (var steam = new SteamFixture())
                using (var fix = new WorldsWatchFixture())
                using (var main = new Main(Array.Empty<string>(), steam.Manager, null))
                {
                    _ = main.Handle;
                    var shown = new List<WorldsNews>();
                    main.WorldsTiming     = fix.Timing;
                    main.ShowWorldsDialog = shown.Add;
                    test(main, fix, shown);
                }
            }
            finally
            {
                instance.GetSetMethod(true)!.Invoke(null, new object?[] { before });
            }
        }

        private static string StatusLine(Main main)
            => ((ToolStripStatusLabel)typeof(Main).GetField("StatusLabel",
                                                            BindingFlags.Instance | BindingFlags.NonPublic
                                                            | BindingFlags.Public)!
                                                  .GetValue(main)!).Text ?? "";

        private static bool Pump(Func<bool> until, int milliseconds = 10_000)
        {
            var clock = Stopwatch.StartNew();
            while (!until() && clock.ElapsedMilliseconds < milliseconds)
            {
                Application.DoEvents();
                Thread.Sleep(20);
            }
            return until();
        }

        [Test]
        public void AfterExit_Older_ShownOnce()
        {
            WithMain((main, fix, shown) =>
            {
                fix.Play();
                fix.Older();

                main.LookAtWorldsAfterExit(fix.Inst);
                main.LookAtWorldsAfterExit(fix.Inst);

                Assert.IsTrue(Pump(() => shown.Count > 0));
                Pump(() => false, 500);
                Assert.AreEqual(1, shown.Count);
                Assert.IsTrue(fix.Told);
            });
        }

        [Test]
        public void AfterExit_Newer_OnlyTheStatusLine()
        {
            WithMain((main, fix, shown) =>
            {
                fix.Play();
                fix.Newer();

                main.LookAtWorldsAfterExit(fix.Inst);

                Assert.IsTrue(Pump(() => StatusLine(main)
                    == "Your normal worlds were updated. CWAN has a backup."));
                Assert.IsEmpty(shown);
                Assert.IsFalse(fix.Told);
            });
        }

        [Test]
        public void AfterExit_Mixed_Shown()
        {
            WithMain((main, fix, shown) =>
            {
                fix.Mixed(() => fix.Play());

                main.LookAtWorldsAfterExit(fix.Inst);

                Assert.IsTrue(Pump(() => shown.Count == 1));
                Assert.AreEqual(WorldsChange.Mixed, shown[0].Change);
            });
        }

        [Test]
        public void Busy_WaitsThenShows()
        {
            WithMain((main, fix, shown) =>
            {
                fix.Play();
                fix.Older();
                var busy = true;
                main.WorldsMustWait = () => busy;

                main.LookAtWorldsAfterExit(fix.Inst);
                Pump(() => false, 1500);
                Assert.IsEmpty(shown);
                Assert.IsFalse(fix.Told, "not claimed before it's shown");

                busy = false;

                Assert.IsTrue(Pump(() => shown.Count == 1));
            });
        }

        [Test]
        public void TheWaitScreenAtWork_IsBusy()
        {
            WithMain((main, fix, shown) =>
            {
                using (var go = new ManualResetEventSlim())
                {
                    Assert.IsFalse(main.MustWaitForWorlds());
                    main.Wait.StartWaiting((s, e) => go.Wait(10_000), (s, e) => { }, false, null);
                    Assert.IsTrue(main.MustWaitForWorlds(), "busy");
                    go.Set();
                    Pump(() => !main.MustWaitForWorlds(), 1000);
                }
            });
        }

        [Test]
        public void GameRuns_OrIsStarting_NotShown([Values] bool starting)
        {
            WithMain((main, fix, shown) =>
            {
                fix.Play();
                fix.Older();
                var news = SteamWorldsWatch.AtOpen(fix.Inst, fix.Timing)!;
                if (starting)
                {
                    main.PlayStarted();
                }
                else
                {
                    fix.Running = true;
                }

                main.TellWorldsNews(fix.Inst, news);
                Pump(() => false, 300);

                Assert.IsEmpty(shown);
                Assert.IsTrue(fix.Watched, "told after this game");

                fix.Running = false;
                if (starting)
                {
                    main.PlayEnded();
                }
                main.TellWorldsNews(fix.Inst, news);
                Assert.AreEqual(1, shown.Count);
            });
        }

        [Test]
        public void AtOpen_OncePerOpenedInstance()
        {
            WithMain((main, fix, shown) =>
            {
                fix.Play();
                fix.Older();

                main.LookAtWorldsAtOpen(fix.Inst);
                Assert.IsTrue(Pump(() => shown.Count == 1));
                Assert.IsTrue(shown[0].AtOpen);

                fix.Play();
                fix.Gone();
                main.LookAtWorldsAtOpen(fix.Inst);
                Pump(() => false, 500);

                Assert.AreEqual(1, shown.Count);
            });
        }

        #endregion
    }
}

#endif
