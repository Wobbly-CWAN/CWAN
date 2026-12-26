using System;
using System.IO;
using System.Linq;

using Newtonsoft.Json.Linq;

using CKAN.Extensions;
using CKAN.Games;
using CKAN.Games.WobblyLife;
using CKAN.IO;

namespace CKAN.Instances
{
    public static partial class InPlaceHealth
    {
        private const string StartingFile         = "starting";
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
                if (CopyMetadata.LoadActive(inst.GameDir) == null && WobblyLife.HasXboxConfig(inst.GameDir))
                {
                    // The Xbox app's folder as a plain game: from here only Steam could start it
                    user.RaiseError("{0}", new Problem(ProblemCode.T34).Text);
                    return false;
                }
                return true;
            }
            // The download has had its chance when whoever asked first looked
            var check = BeforePlay(manager, inst, repoData, user, mirror, fetch: false);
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
            if (WhyNotStart(manager, inst, repoData, mirror) is string why)
            {
                user.RaiseError("{0}", why);
                return false;
            }
            return true;
        }

        /// <summary>
        /// Whoever asks for a start asks this before any question about the start, and
        /// <see cref="MayLaunch"/> asks it again right before it
        /// </summary>
        /// <returns>Why the Xbox app's game may not be started now, null if it may</returns>
        public static string? WhyNotStart(GameInstanceManager   manager,
                                          GameInstance          inst,
                                          RepositoryDataManager repoData,
                                          InPlaceMirror?        mirror = null)
        {
            var dir = inst.GameDir;
            if (!CopyMetadata.IsInPlaceGame(dir))
            {
                // instance.json is gone and couldn't be put back. Any start from here would
                // be a plain game's, which is Steam.
                return Applies(inst, mirror) ? new Problem(ProblemCode.T12).Text : null;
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
                       ? UnityLibs.State(dir) == UnityLibsState.Ready
                             ? Properties.Resources.XboxSlowFirstStartReady
                             : Properties.Resources.XboxSlowFirstStart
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

        private static string StartingPath(string gameDir)
            => Path.Combine(gameDir, GameInstance.CkanDirName, StartingFile);

        /// <summary>
        /// Note in the game's folder that its start has been asked for, so that every CWAN
        /// on this computer leaves its files alone until the process is there. The note's
        /// own time says how long it counts, so one that is left behind locks nobody out.
        /// </summary>
        /// <returns>What <see cref="StartingOver"/> needs</returns>
        internal static string NoteStarting(string gameDir)
        {
            var token = Guid.NewGuid().ToString();
            if (CopyMetadata.IsInPlaceGame(gameDir))
            {
                Try("note that the game is starting", () => File.WriteAllText(StartingPath(gameDir), token));
            }
            return token;
        }

        /// <summary>The game was found or given up on. Leaves the note of a later start.</summary>
        internal static void StartingOver(string gameDir, string token)
            => Try("remove the note that the game is starting", () =>
            {
                var path = StartingPath(gameDir);
                if (File.Exists(path) && File.ReadAllText(path) == token)
                {
                    File.Delete(path);
                }
            });

        /// <summary>
        /// Whether a CWAN has asked for the game's start and may still be waiting for it
        /// </summary>
        internal static bool Starting(string gameDir)
        {
            var path = StartingPath(gameDir);
            if (!File.Exists(path))
            {
                return false;
            }
            var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(path);
            // A little below zero for coarse file times; more means the clock was set back
            return age > TimeSpan.FromSeconds(-5) && age < XboxLauncher.StartTimeout;
        }

        /// <returns>
        /// Whether BepInEx has made nothing yet, or cleared it away for a game update and
        /// then failed: that leaves its hash file
        /// </returns>
        internal static bool InteropEmpty(string gameDir)
        {
            var dir = Path.Combine(gameDir, "BepInEx", "interop");
            return !Directory.Exists(dir) || !Directory.EnumerateFiles(dir, "*.dll").Any();
        }
    }
}
