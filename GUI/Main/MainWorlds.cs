using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using CKAN.Instances;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: says if the normal Steam worlds got older or went missing while a modded
    /// instance was played. The looking is done behind the window, and Play never waits for it.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class Main
    {
        /// <summary>Tests replace these three</summary>
        internal WatchTiming          WorldsTiming = new WatchTiming();
        internal Func<bool>?          WorldsMustWait;
        internal Action<WorldsNews>?  ShowWorldsDialog;

        /// <summary>The Wait screen is at work, or another window is asking something</summary>
        internal bool MustWaitForWorlds()
            => WorldsMustWait?.Invoke()
               ?? (Wait.Busy || Application.OpenForms.Cast<Form>().Any(f => f.Modal));

        // Plays from this window whose game hasn't quit
        private int           playsUnderWay;
        // The instance that has had its look on opening
        private GameInstance? worldsOpened;

        internal void PlayStarted() => Interlocked.Increment(ref playsUnderWay);

        internal void PlayEnded()   => Interlocked.Decrement(ref playsUnderWay);

        /// <summary>After the game has quit</summary>
        internal void LookAtWorldsAfterExit(GameInstance inst)
            => LookAtWorlds(inst, () => SteamWorldsWatch.AfterExit(inst, CancellationToken.None,
                                                                   WorldsTiming));

        /// <summary>Once for each instance that is opened, for what came after CWAN stopped looking</summary>
        internal void LookAtWorldsAtOpen(GameInstance inst)
        {
            if (!ReferenceEquals(inst, worldsOpened))
            {
                worldsOpened = inst;
                LookAtWorlds(inst, () => SteamWorldsWatch.AtOpen(inst, WorldsTiming));
            }
        }

        private void LookAtWorlds(GameInstance inst, Func<WorldsNews?> look)
            => Task.Run(look).ContinueWith(t =>
            {
                if (t.Status != TaskStatus.RanToCompletion)
                {
                    log.Warn("Could not look at the Steam worlds", t.Exception);
                }
                else if (t.Result is { Change: not WorldsChange.Same } news)
                {
                    TellWorldsNewsLater(inst, news);
                }
            });

        private void TellWorldsNewsLater(GameInstance inst, WorldsNews news)
        {
            try
            {
                // A window that is gone says nothing; the watch stays for the next start
                if (!IsDisposed && IsHandleCreated)
                {
                    BeginInvoke(new Action(() => TellWorldsNews(inst, news)));
                }
            }
            catch (InvalidOperationException exc)
            {
                log.Debug("The window closed before the news about the worlds", exc);
            }
        }

        internal void TellWorldsNews(GameInstance inst, WorldsNews news)
        {
            if (IsDisposed)
            {
                return;
            }
            var newer = news.Change == WorldsChange.Newer;
            // With no backup from before that game, there's nothing good to say about newer ones
            if (newer && news.Missed)
            {
                return;
            }
            // Never over a game. Without a claim, the look after that game tells it.
            if (!newer && (playsUnderWay > 0 || WorldsTiming.IsRunning(inst)))
            {
                return;
            }
            if (MustWaitForWorlds())
            {
                var again = new System.Windows.Forms.Timer() { Interval = 1000 };
                again.Tick += (sender, e) =>
                {
                    again.Dispose();
                    TellWorldsNews(inst, news);
                };
                again.Start();
                return;
            }
            if (newer)
            {
                ManageMods_SetStatusBar(CKAN.Properties.Resources.WorldsNewer);
            }
            else if (SteamWorldsWatch.Claim(news))
            {
                (ShowWorldsDialog ?? ShowWorldsChanged)(news);
            }
        }

        private void ShowWorldsChanged(WorldsNews news)
        {
            using (var dialog = new WorldsChangedDialog(SteamWorldsText.What(news), news.Backup,
                                                        news.Missed))
            {
                // From the tray there's no window to centre on or to come to the front with
                if (!Visible || WindowState == FormWindowState.Minimized)
                {
                    dialog.StartPosition = FormStartPosition.CenterScreen;
                    dialog.TopMost       = true;
                    dialog.Shown        += (sender, e) => dialog.Activate();
                }
                dialog.ShowDialog(this);
            }
        }
    }
}
