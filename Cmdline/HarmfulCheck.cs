using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net.NetworkInformation;
#if NETFRAMEWORK || WINDOWS
using System.Windows.Forms;
#endif

using Autofac;
using log4net;

namespace CKAN.CmdLine
{
    /// <summary>
    /// CWAN fork (D112): "cwan play" asks before starting a copy with a harmful mod.
    /// Whatever goes wrong in here, the game starts.
    /// </summary>
    internal static class HarmfulCheck
    {
        /// <returns>false if the player chose not to start the game</returns>
        [ExcludeFromCodeCoverage]
        public static bool ReadyToPlay(CKAN.GameInstance inst, IUser user, bool fromShortcut, bool headless)
        {
            try
            {
                var delisted = DelistedMods.ForGame(inst.Game);
                return ReadyToPlay(
                    () => RegistryManager.ReadOnlyRegistry(
                              inst, ServiceLocator.Container.Resolve<RepositoryDataManager>()),
                    delisted,
                    () =>
                    {
                        // Without a network there's nothing to wait for
                        if (NetworkInterface.GetIsNetworkAvailable())
                        {
                            delisted?.RefreshIfOld(null, TimeSpan.Zero, TimeSpan.FromSeconds(3));
                        }
                    },
                    mods => PlayAnyway(inst, user, fromShortcut, headless, mods));
            }
            catch (Exception exc)
            {
                log.Warn("Can't check for harmful mods", exc);
                return true;
            }
        }

        /// <summary>The part without windows, network or console, for tests</summary>
        /// <param name="getRegistry">The copy's installed mods, or null if they can't be read</param>
        /// <param name="delisted">The delisted mods, or null if the game has no list</param>
        /// <param name="refresh">Gets a newer list; may throw</param>
        /// <param name="playAnyway">Asks; true to start the game</param>
        internal static bool ReadyToPlay(Func<Registry?> getRegistry,
                                         DelistedMods?   delisted,
                                         Action          refresh,
                                         Func<IReadOnlyList<(InstalledModule mod, DelistedMod why)>, bool> playAnyway)
        {
            try
            {
                if (delisted == null)
                {
                    return true;
                }
                try
                {
                    refresh();
                }
                catch (Exception exc)
                {
                    log.Warn("Can't refresh the list of delisted mods", exc);
                }
                if (getRegistry() is not { } registry)
                {
                    log.Warn("Can't read the installed mods, not checking for harmful ones");
                    return true;
                }
                var mods = delisted.InstalledHarmful(registry);
                return mods.Count == 0 || playAnyway(mods);
            }
            catch (Exception exc)
            {
                log.Warn("Can't check for harmful mods", exc);
                return true;
            }
        }

        [ExcludeFromCodeCoverage]
        private static bool PlayAnyway(CKAN.GameInstance inst, IUser user, bool fromShortcut, bool headless,
                                       IReadOnlyList<(InstalledModule mod, DelistedMod why)> mods)
        {
            #if NETFRAMEWORK || WINDOWS
            #if NET5_0_OR_GREATER
            if (fromShortcut && OperatingSystem.IsWindowsVersionAtLeast(6, 1))
            #else
            // Mono's WinForms shows these on Linux too
            if (fromShortcut)
            #endif
            {
                Application.EnableVisualStyles();
                using (var dialog = new GUI.YesNoDialog())
                {
                    // Only the second button starts the game, closing the window doesn't
                    return dialog.ShowAlone(
                               string.Format(Properties.Resources.PlayHarmful,
                                             string.Join(Environment.NewLine,
                                                         mods.Select(d => d.mod.Module.name))),
                               Properties.Resources.PlayHarmfulDontPlay,
                               Properties.Resources.PlayHarmfulAnyway)
                           == DialogResult.No;
                }
            }
            #endif
            user.RaiseError("{0}", string.Format(Properties.Resources.PlayHarmfulCmd,
                                                 string.Join(", ", mods.Select(d => d.mod.Module.name)),
                                                 string.Join(" ", mods.Select(d => d.mod.identifier)),
                                                 inst.GameDir));
            if (fromShortcut || headless || Console.IsInputRedirected || Console.IsOutputRedirected)
            {
                user.RaiseMessage("{0}", Properties.Resources.PlayHarmfulStarting);
                return true;
            }
            return SaysPlay(user);
        }

        /// <summary>Ask in the terminal. Only a real "no" to going back starts the game.</summary>
        internal static bool SaysPlay(IUser user, string? question = null)
            // Enter means yes, so yes is the safe answer
            => !user.RaiseYesNoDialog(question ?? Properties.Resources.PlayHarmfulGoBack)
               && user is not ConsoleUser { InputEnded: true };

        private static readonly ILog log = LogManager.GetLogger(typeof(HarmfulCheck));
    }
}
