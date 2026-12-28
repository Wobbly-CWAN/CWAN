using System.Threading.Tasks;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using CKAN.IO;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: tell the player when a new CWAN is out
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class Main
    {
        internal VersionCheck VersionCheck => versionCheck ??= VersionCheck.Default(userAgent);

        private VersionCheck?     versionCheck;
        private VersionNoticeBar? versionBar;
        // Until CWAN is started again
        private bool              versionNoticeClosed;

        /// <summary>Look for a new release in the background</summary>
        private void StartVersionCheck()
        {
            if (configuration is not { CheckForUpdatesOnLaunch: true })
            {
                return;
            }
            var check = VersionCheck;
            Task.Run(() => check.Refresh());
        }

        /// <summary>Show what's known about a new release, when nothing else is going on</summary>
        private void ShowVersionNotice()
        {
            if (configuration is not { CheckForUpdatesOnLaunch: true }
                || versionNoticeClosed
                || versionBar is { Showing: true }
                || Wait.Busy
                || playAfterInstall != null
                // A refresh can finish while the question about delisted mods is open
                || tellingDelisted
                || VersionCheck.Notice is not { } notice)
            {
                return;
            }
            VersionBar().Show(string.Format(notice.Serious ? Properties.Resources.VersionNoticeSerious
                                                           : Properties.Resources.VersionNoticeNew,
                                            notice.Text)
                                    .Trim(),
                              Properties.Resources.VersionNoticeGet, OpenVersionPage,
                              notice.Serious ? Properties.Resources.VersionNoticeLater
                                             : Properties.Resources.VersionNoticeSkip,
                              () =>
                              {
                                  CloseVersionNotice();
                                  if (!notice.Serious)
                                  {
                                      VersionCheck.Skip(notice);
                                  }
                              },
                              notice.Serious);
        }

        /// <summary>Open the download page and say what to do with the file</summary>
        internal void OpenVersionPage()
        {
            var page = VersionCheck.Page.ToString();
            var text = Util.TryOpenWebPage(page)
                ? string.Format(Properties.Resources.VersionNoticeHowTo,
                                Platform.IsWindows ? "cwan-windows.exe" : "cwan-mono.exe",
                                RunningFile())
                : string.Format(Properties.Resources.VersionNoticeNoBrowser, page);
            // Closing doesn't skip: who keeps starting the old file is told again next time
            VersionBar().Show(text,
                              Properties.Resources.VersionNoticeAgain, OpenVersionPage,
                              Properties.Resources.VersionNoticeClose, CloseVersionNotice,
                              VersionCheck.Available is { Serious: true });
        }

        private void CloseVersionNotice()
        {
            versionNoticeClosed = true;
            // Otherwise the focus goes to the mod's title, which then looks selected
            if (ManageMods.ModGrid.CanFocus)
            {
                ManageMods.ModGrid.Select();
            }
            versionBar?.Dismiss();
        }

        private VersionNoticeBar VersionBar()
        {
            if (versionBar == null)
            {
                versionBar = new VersionNoticeBar();
                Controls.Add(versionBar);
                // Under the menu and above everything else
                Controls.SetChildIndex(versionBar, noticeBarIndex);
                if (Platform.IsMono)
                {
                    versionBar.ScaleFonts();
                }
            }
            return versionBar;
        }

        private static string RunningFile()
        {
            var (exe, args) = ShortcutFiles.SelfCommand();
            return Platform.FormatPath(args.Length > 0 ? args[0] : exe);
        }
    }
}
