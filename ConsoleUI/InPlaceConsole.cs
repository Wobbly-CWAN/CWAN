using System;
using System.Collections.Generic;

using CKAN.ConsoleUI.Toolkit;
using CKAN.Instances;

namespace CKAN.ConsoleUI
{
    /// <summary>
    /// CWAN fork: how ConsoleUI opens and starts a game modded in place, on a screen that
    /// shows a repair's progress
    /// </summary>
    public static class InPlaceConsole
    {
        /// <summary>Look at a game before its registry is opened</summary>
        /// <returns>
        /// False if it must not be opened: why has been said, or its mods were removed
        /// </returns>
        /// <exception cref="RegistryInUseKraken">Another CWAN has the game</exception>
        public static bool Look(ConsoleTheme          theme,
                                GameInstanceManager   manager,
                                GameInstance          inst,
                                RepositoryDataManager repoData,
                                string?               userAgent)
        {
            if (!InPlaceHealth.Applies(inst))
            {
                return true;
            }
            InPlaceOpened? opened = null;
            var screen = NewScreen(theme);
            screen.Run(() => opened = InPlaceHealth.OpenInWindow(manager, inst, repoData, screen,
                                                                 new Asker(theme, screen),
                                                                 userAgent: userAgent));
            return opened?.RegMgr != null;
        }

        /// <summary>The look before a start, see <see cref="InPlaceHealth.PlayInWindow"/></summary>
        public static CheckResult Play(ConsoleTheme          theme,
                                       GameInstanceManager   manager,
                                       GameInstance          inst,
                                       RepositoryDataManager repoData,
                                       string?               userAgent)
        {
            CheckResult? check = null;
            var screen = NewScreen(theme);
            screen.Run(() => check = InPlaceHealth.PlayInWindow(manager, inst, repoData, screen,
                                                                new Asker(theme, screen),
                                                                userAgent: userAgent));
            return check!;
        }

        private static ProgressScreen NewScreen(ConsoleTheme theme)
            => new ProgressScreen(theme, Properties.Resources.InPlaceChecking);

        private sealed class Asker : IInPlaceAsker
        {
            public Asker(ConsoleTheme theme, ProgressScreen screen)
            {
                this.theme  = theme;
                this.screen = screen;
            }

            public void Tell(string message, string? keptDir)
                => screen.RaiseError("{0}",
                                     keptDir == null || message.Contains(keptDir)
                                         ? message
                                         : $"{message}{Environment.NewLine}{Environment.NewLine}{string.Format(CKAN.Properties.Resources.XboxKeptFiles, keptDir)}");

            public bool PutRight(CheckQuestion question, string text)
                => Choose(text,
                          Properties.Resources.InPlaceNotNow,
                          question == CheckQuestion.UpdateToolkit
                              ? Properties.Resources.InPlaceUpdateToolkit
                              : Properties.Resources.InPlacePutModsBack) == 1;

            public ModsOffChoice ModsOff(Problem problem, CheckQuestion question, bool atPlay)
                => Choose(InPlaceHealth.ModsOffText(problem, atPlay),
                          Properties.Resources.InPlaceNotNow,
                          !atPlay ? Properties.Resources.InPlaceTryAgain
                          : question == CheckQuestion.UpdateToolkit
                              ? Properties.Resources.InPlaceUpdateToolkit
                              : Properties.Resources.InPlacePutModsBack,
                          Properties.Resources.InPlaceRemoveAll) switch
                   {
                       1 => ModsOffChoice.TryAgain,
                       2 => ModsOffChoice.RemoveAll,
                       _ => ModsOffChoice.NotNow,
                   };

            public bool RemoveAll()
                => Choose(CKAN.Properties.Resources.XboxUnmodConfirm,
                          Properties.Resources.Cancel,
                          Properties.Resources.InPlaceRemoveAll) == 1;

            /// <summary>The first button is the safe one: it has the focus, and Escape presses it</summary>
            private int Choose(string text, params string[] buttons)
            {
                var dialog = new ConsoleMessageDialog(theme, text, new List<string>(buttons));
                dialog.AddBinding(Keys.Escape, sender =>
                {
                    dialog.PressButton(0);
                    return false;
                });
                var choice = dialog.Run();
                screen.Redraw();
                return choice;
            }

            private readonly ConsoleTheme   theme;
            private readonly ProgressScreen screen;
        }
    }
}
