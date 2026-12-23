using System;
using System.IO;
using System.Linq;

using Newtonsoft.Json.Linq;

using CKAN.Extensions;
using CKAN.Games;

namespace CKAN.Instances
{
    public static partial class InPlaceHealth
    {
        private const string LastStartFile        = "last-start.json";
        private const string LastStartFingerprint = "lastStartedFingerprint";

        private static string LastStartPath(string gameDir)
            => Path.Combine(gameDir, GameInstance.CkanDirName, LastStartFile);

        /// <summary>
        /// The look right before a game modded in place is started, after whoever asked
        /// for the start has had theirs. See <see cref="Games.ICopyBasedGame.BeforeLaunch"/>.
        /// </summary>
        /// <returns>false to cancel the launch; the reason has been shown</returns>
        internal static bool MayLaunch(GameInstanceManager   manager,
                                       GameInstance          inst,
                                       RepositoryDataManager repoData,
                                       IUser                 user,
                                       InPlaceMirror?        mirror = null)
        {
            if (!Applies(inst, mirror))
            {
                return true;
            }
            var check = BeforePlay(manager, inst, repoData, user, mirror);
            if (!check.CanPlay)
            {
                check.Show(user, true);
                return false;
            }
            // News only; the question has been put by whoever looked first
            foreach (var message in check.Messages)
            {
                user.RaiseMessage("{0}", message);
            }
            if (LaunchRefusal(manager, inst, repoData) is string why)
            {
                user.RaiseError("{0}", why);
                return false;
            }
            return true;
        }

        /// <returns>Why the Xbox app's game may not be started now, null if it may</returns>
        private static string? LaunchRefusal(GameInstanceManager   manager,
                                             GameInstance          inst,
                                             RepositoryDataManager repoData)
        {
            var dir = inst.GameDir;
            if (!CopyMetadata.IsInPlaceGame(dir))
            {
                return null;
            }
            var state = LoaderSwitch.State(inst);
            if (state == LoaderState.CannotSwitchOff)
            {
                return new Problem(ProblemCode.T30).Text;
            }
            if (state is not (LoaderState.On or LoaderState.NoMods))
            {
                return new Problem(ProblemCode.T23,
                                   reason: RegistryManager.ReadOnlyRegistry(inst, repoData) is Registry reg
                                               ? Reason(inst, reg)
                                               : new Problem(ProblemCode.R9)).Text;
            }
            // Without mods there is no loader to miss
            if (state == LoaderState.On
                && inst.Game is ICopyBasedGame game
                && game.PlayProblem(dir) is string problem)
            {
                return problem;
            }
            if (LoaderGuard.GameRunning(inst.Game, dir))
            {
                return new Problem(ProblemCode.T7).Text;
            }
            return Install(manager, dir) is not XboxInstall install ? new Problem(ProblemCode.T12).Text
                   : !install.RegisteredForThisUser                 ? new Problem(ProblemCode.T3).Text
                   : null;
        }

        /// <summary>Whether the game is modded in place and has no mods in it</summary>
        public static bool IsNormalGame(GameInstance inst)
            => CopyMetadata.IsInPlaceGame(inst.GameDir)
               && LoaderSwitch.State(inst) == LoaderState.NoMods;

        /// <summary>
        /// What to say before a start that takes long: BepInEx has its files still to make,
        /// for the first time or after the Xbox app updated the game
        /// </summary>
        /// <returns>null for a start that is as quick as any</returns>
        public static string? SlowStartNotice(GameInstance inst)
        {
            var dir = inst.GameDir;
            return CopyMetadata.LoadActive(dir) is { InPlace: true } meta
                   && LoaderSwitch.State(inst) == LoaderState.On
                   && (!File.Exists(Path.Combine(dir, "BepInEx", "interop", "Game.dll"))
                       || LastStarted(dir) is not string last
                       || meta.GameFingerprint != last)
                       ? Properties.Resources.XboxSlowFirstStart
                       : null;
        }

        private static string? LastStarted(string gameDir)
            => Utilities.DefaultIfThrows(() =>
                   (string?)JObject.Parse(File.ReadAllText(LastStartPath(gameDir)))[LastStartFingerprint]);

        /// <summary>
        /// The game was started: its next start is a quick one until the Xbox app updates it
        /// </summary>
        internal static void NoteStart(string gameDir)
        {
            if (!CopyMetadata.IsInPlaceGame(gameDir))
            {
                return;
            }
            Try("note the start", () =>
                new JObject() { { LastStartFingerprint, InPlaceModding.Fingerprint(gameDir) } }
                    .ToString()
                    .WriteThroughTo(LastStartPath(gameDir)));
        }

        /// <returns>Whether BepInEx has made nothing yet</returns>
        internal static bool InteropEmpty(string gameDir)
        {
            var dir = Path.Combine(gameDir, "BepInEx", "interop");
            return !Directory.Exists(dir) || !Directory.EnumerateFileSystemEntries(dir).Any();
        }
    }
}
