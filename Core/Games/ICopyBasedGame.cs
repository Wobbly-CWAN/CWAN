using System;
using System.Diagnostics;
using System.IO;

using CKAN.Versioning;

namespace CKAN.Games
{
    /// <summary>
    /// CWAN fork: a game whose modded instances are copies of a vanilla install (a "source").
    /// The client never registers or writes into a source. It copies the game's files into
    /// a new folder, gives the copy its own saves, and launches the copy directly.
    /// Only games that implement this get the copy behaviour, so the other games keep upstream's.
    /// </summary>
    public interface ICopyBasedGame : IGame
    {
        /// <summary>Steam app id, to find Steam installs and the Proton prefix</summary>
        ulong SteamAppId { get; }

        /// <summary>Steam depot that holds the Windows game files</summary>
        ulong SteamDepotId { get; }

        /// <summary>
        /// Relative paths (forward slashes) a copy never takes from its source:
        /// the mod loader's files and the client's own folder.
        /// </summary>
        string[] NotCopiedFromSource { get; }

        /// <summary>The build hash of the game in a folder, e.g. "e212af2372d", or null</summary>
        string? DetectBuildHash(DirectoryInfo where);

        /// <summary>
        /// The game's per-user data folder below Windows' LocalLow,
        /// e.g. "RubberBandGames/Wobbly Life". Saves live in its "Save" subfolder.
        /// </summary>
        string UserDataRelativePath { get; }

        /// <summary>
        /// Where the list of game builds that can be downloaded from Steam lives (D32), or null
        /// </summary>
        Uri? SteamDepotsUrl { get; }

        /// <summary>The game's name as players know it, e.g. "Wobbly Life"</summary>
        string DisplayName { get; }

        /// <summary>
        /// Whether the game is running from this folder. Its files can't be replaced meanwhile.
        /// </summary>
        bool IsRunningFrom(string gameDir);

        /// <summary>
        /// The module every modded game must have installed, and its lowest version
        /// that keeps the saves apart. It depends on the edition of the game in the folder.
        /// </summary>
        (string Identifier, ModuleVersion MinVersion) RequiredMod(string gameDir);

        /// <summary>
        /// Whether a copy's mod loader and required mod are in place, judged from its files so
        /// it works while another CWAN holds the registry, e.g. for a desktop shortcut
        /// </summary>
        /// <param name="gameDir">The copy's folder</param>
        /// <returns>What's missing, for the player, or null if the copy is ready</returns>
        string? PlayProblem(string gameDir);

        /// <summary>
        /// Icon for a copy's desktop and menu shortcuts: on Windows a file holding it
        /// (e.g. the game's exe), elsewhere an icon theme name or an image file
        /// </summary>
        /// <param name="gameDir">The copy's folder</param>
        /// <returns>null for the desktop's default icon</returns>
        string? ShortcutIcon(string gameDir);

        /// <summary>
        /// Checks to run before starting a copy, off the UI thread.
        /// </summary>
        /// <returns>false to cancel the launch; the reason has been shown to the user</returns>
        bool BeforeLaunch(GameInstance inst, IUser user);

        /// <summary>
        /// How to start a command line of this instance, or null to start it the usual way
        /// </summary>
        /// <param name="inst">The instance being started</param>
        /// <param name="binary">First part of the command line, e.g. "Wobbly Life.exe"</param>
        /// <param name="arguments">The rest of the command line</param>
        ProcessStartInfo? LaunchStartInfo(GameInstance inst, string binary, string arguments);
    }
}
