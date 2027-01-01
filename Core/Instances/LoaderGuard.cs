using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Transactions;

using log4net;

using CKAN.Games;
using CKAN.IO;

namespace CKAN.Instances
{
    public enum GuardOperation
    {
        /// <summary>Install, update or remove mods</summary>
        Change,

        /// <summary>Repair after something went wrong</summary>
        Recover,

        /// <summary>Remove all mods from the game for good</summary>
        Unmod,
    }

    /// <summary>CWAN fork: the game modded in place can't be changed right now</summary>
    public class InPlaceRefusedKraken : Kraken
    {
        public InPlaceRefusedKraken(Problem problem)
            : base(problem.Text)
        {
            Problem = problem;
        }

        public Problem Problem { get; }
    }

    /// <summary>
    /// CWAN fork: every change to a game modded in place runs inside one of these.
    /// <see cref="Begin"/> switches the mods off before anything is touched, and
    /// <see cref="Dispose"/> switches them on again if the save protection is whole.
    /// Nested guards for the same folder do nothing; only the outermost one works.
    /// Does nothing for games that aren't modded in place.
    /// </summary>
    public sealed class LoaderGuard : IDisposable
    {
        /// <summary>For tests: whether the game runs</summary>
        internal static Func<string, bool>? RunningCheck;

        /// <summary>By folder: making a GameInstance would write into it</summary>
        internal static bool GameRunning(IGame game, string gameDir)
            => RunningCheck?.Invoke(gameDir)
               ?? (game is ICopyBasedGame copyGame && copyGame.IsRunningFrom(gameDir));

        /// <summary>
        /// Why the game's files must be left alone: it runs (T7), or a CWAN asked for its
        /// start and its process isn't there yet (T37). Null if it does neither.
        /// </summary>
        internal static Problem? InUse(IGame game, string gameDir)
            => GameRunning(game, gameDir)        ? new Problem(ProblemCode.T7)
               : InPlaceHealth.Starting(gameDir) ? new Problem(ProblemCode.T37)
               : null;

        /// <summary>
        /// Start a change
        /// </summary>
        /// <param name="inst">The game</param>
        /// <param name="regMgr">
        /// Its registry, which holds the lock. Only <see cref="GuardOperation.Unmod"/>
        /// works without one, when the registry can't be read.
        /// </param>
        /// <param name="operation">What the change is</param>
        /// <param name="mirror">Where to keep a copy of the registry and the record</param>
        /// <param name="user">Told what the first start needs if it couldn't be downloaded</param>
        /// <exception cref="InPlaceRefusedKraken">The change can't start; nothing to dispose</exception>
        public static LoaderGuard Begin(GameInstance     inst,
                                        RegistryManager? regMgr,
                                        GuardOperation   operation,
                                        InPlaceMirror?   mirror = null,
                                        IUser?           user   = null)
        {
            if (regMgr == null && operation != GuardOperation.Unmod)
            {
                throw new ArgumentNullException(nameof(regMgr));
            }
            var gameDir = inst.GameDir;
            var key     = Key(gameDir);
            // A guard inside another one does nothing, so it has to be the same thread's
            using var turn = open.ContainsKey(key) || CopyMetadata.IsInPlaceGame(gameDir)
                                 ? TakeTurn(gameDir)
                                 : null;
            // Before anything below can refuse: files may have gone while CWAN was open, and
            // a refusal must not leave the mods on without the protection
            if (!open.ContainsKey(key)
                && InPlaceHealth.SwitchOffIfBroken(inst, mirror) == OffResult.Stuck)
            {
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.T30));
            }
            if (!open.ContainsKey(key) && operation != GuardOperation.Unmod)
            {
                InPlaceRules.CheckFolder(inst, operation);
            }
            if (open.ContainsKey(key) || !CopyMetadata.IsInPlaceGame(gameDir))
            {
                return new LoaderGuard(inst, regMgr, operation, mirror, null);
            }
            var loader = regMgr == null ? null : LoaderSettings.Loader(regMgr.registry);
            switch (operation)
            {
                case GuardOperation.Change:
                    BeginChange(inst, regMgr!);
                    break;
                case GuardOperation.Recover:
                    BeginRecover(inst, regMgr!, mirror);
                    break;
                case GuardOperation.Unmod:
                    BeginUnmod(inst, regMgr);
                    break;
            }
            open[key] = operation;
            return new LoaderGuard(inst, regMgr, operation, mirror, key)
                   {
                       loaderBefore = loader,
                       user         = user,
                       turn         = TakeTurn(gameDir),
                   };
        }

        /// <summary>
        /// The registry's lock keeps other processes out. This keeps out the other threads
        /// of this one: a repair started by Play and a change started in the window would
        /// otherwise share one guard, and the first to end would switch the mods on under
        /// the other. The same thread may take it again.
        /// </summary>
        /// <exception cref="InPlaceRefusedKraken">Another thread is at work, T25</exception>
        internal static IDisposable TakeTurn(string gameDir)
        {
            var gate = gates.GetOrAdd(Key(gameDir), _ => new object());
            return Monitor.TryEnter(gate) ? new Turn(gate)
                                          : throw new InPlaceRefusedKraken(new Problem(ProblemCode.T25));
        }

        private sealed class Turn : IDisposable
        {
            public Turn(object gate)
            {
                this.gate = gate;
            }

            public void Dispose()
            {
                if (gate != null)
                {
                    Monitor.Exit(gate);
                    gate = null;
                }
            }

            private object? gate;
        }

        /// <summary>What the guard that is open for a folder is for, null if none is</summary>
        public static GuardOperation? OpenOperation(string gameDir)
            => open.TryGetValue(Key(gameDir), out GuardOperation op) ? op : null;

        /// <summary>
        /// The installer can't switch the mods on again by itself inside somebody else's
        /// transaction, which may still roll back afterwards. Whoever opens one for a game
        /// modded in place has to open the guard around it.
        /// </summary>
        public static void RefuseForgottenGuard(GameInstance inst)
        {
            if (Transaction.Current != null
                && OpenOperation(inst.GameDir) == null
                && CopyMetadata.IsInPlaceGame(inst.GameDir))
            {
                throw new InvalidOperationException(
                    $"A transaction around the installer needs a LoaderGuard: {inst.GameDir}");
            }
        }

        /// <summary>What is on disk is what this process meant to write</summary>
        public void Complete()
        {
            completed = true;
        }

        /// <summary>
        /// While true, closing leaves the mods off and the journal in place, so the next
        /// repair starts again: parts of an interrupted change may still be in the game
        /// </summary>
        internal bool StayOff { get; set; }

        public void Dispose()
        {
            if (key == null || disposed)
            {
                return;
            }
            disposed = true;
            using (turn)
            {
                open.TryRemove(key, out _);
                Close();
            }
        }

        private void Close()
        {
            if (operation == GuardOperation.Unmod)
            {
                return;
            }
            try
            {
                LoaderSettings.PutRight(inst.GameDir, regMgr!.registry, loaderBefore,
                                        () => NewKeptDir(inst, mirror));
            }
            catch (Exception exc)
            {
                // The player's copy stays for the next change
                log.Error($"Could not put the loader's settings right in {inst.GameDir}", exc);
            }
            try
            {
                LoaderSwitch.OnStep("change done");
                // The first install is over before the mods are switched on
                if (completed && CopyToolkit.Installed(inst, regMgr!.registry))
                {
                    CopyToolkit.MarkDone(inst);
                }
                if (completed)
                {
                    KeepToolkit(inst, regMgr!);
                }
                if (StayOff || (!completed && LeftBehind()))
                {
                    log.WarnFormat("The mods stay off in {0}: the change isn't undone", inst.GameDir);
                    return;
                }
                var problem = LoaderSwitch.TryOn(inst, regMgr!.registry, !completed);
                if (problem != null)
                {
                    log.WarnFormat("The mods stay off in {0}: {1}", inst.GameDir, problem);
                }
                // Never a copy of what was there while the mods are off for a problem
                if (LoaderSwitch.State(inst) is LoaderState.On or LoaderState.NoMods)
                {
                    (mirror ?? InPlaceMirror.Default()).Write(inst);
                }
                if (completed)
                {
                    GetUnityLibs();
                }
            }
            catch (Exception exc)
            {
                // Don't hide the error that ended the change
                log.Error($"Could not finish the change to {inst.GameDir}", exc);
            }
        }

        /// <summary>
        /// What BepInEx would download at the first start. Last, with the mods on and the
        /// change over: a cut from here on leaves a game that is whole.
        /// </summary>
        private void GetUnityLibs()
        {
            if (UnityLibs.Ensure(inst.GameDir, user ?? new NullUser()) == UnityLibsResult.Failed
                // Not after every change until the first start, which says it too
                && (operation == GuardOperation.Recover
                    || LoaderSettings.Loader(regMgr!.registry) != loaderBefore))
            {
                user?.RaiseError("{0}", Properties.Resources.XboxFirstStartOnline);
            }
        }

        /// <summary>
        /// Whether a change that failed left files in the mod folders, because undoing it
        /// failed too. Nothing would find them once the journal is gone.
        /// </summary>
        private bool LeftBehind()
            => operation == GuardOperation.Change
               && ChangeJournal.Read(inst.GameDir) is ChangeJournal journal
               && (journal.HandAdded is List<string> before
                   && HandAdded(inst.GameDir, regMgr!.registry)
                          .Except(before, Platform.PathComparer)
                          .Any()
                   || journal.HandAddedPacks is List<string> packsBefore
                   && InPlaceModding.LoosePackFiles(inst.GameDir, regMgr!.registry)
                                    .Except(packsBefore, Platform.PathComparer)
                                    .Any());

        /// <summary>
        /// A toolkit that came along with a mod would be removed together with it, or
        /// block that, while other mods still need it
        /// </summary>
        private static void KeepToolkit(GameInstance inst, RegistryManager regMgr)
        {
            if (inst.Game is ICopyBasedGame game
                && regMgr.registry.InstalledModule(game.RequiredMod(inst.GameDir).Identifier)
                   is InstalledModule { AutoInstalled: true } toolkit)
            {
                toolkit.AutoInstalled = false;
                regMgr.Save();
            }
        }

        private static string NewKeptDir(GameInstance inst, InPlaceMirror? mirror)
            => (mirror ?? InPlaceMirror.Default()).NewKeptDir(CopyMetadata.LoadActive(inst.GameDir)!.Id);

        private static void BeginChange(GameInstance inst, RegistryManager regMgr)
        {
            var gameDir = inst.GameDir;
            RefuseRunning(inst);
            if (LoaderSwitch.State(inst) is not (LoaderState.On
                                                 or LoaderState.NoMods
                                                 or LoaderState.NotFinished))
            {
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.T23,
                                                           reason: InPlaceHealth.Reason(inst, regMgr.registry)));
            }
            var wasOn = LoaderSwitch.IsInPlace(gameDir);
            // The journal first, so a crash right after Off is seen as an interrupted change
            try
            {
                new ChangeJournal()
                {
                    Operation         = ChangeOperation.Change,
                    HandAdded         = HandAdded(gameDir, regMgr.registry),
                    HandAddedPacks    = InPlaceModding.LoosePackFiles(gameDir, regMgr.registry),
                    SettingsUnchanged = LoaderSettings.Unchanged(gameDir, regMgr.registry),
                }.Save(gameDir);
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn("Could not write the journal, so the change can't start", exc);
                throw new InPlaceRefusedKraken(
                    exc is UnauthorizedAccessException ? new Problem(ProblemCode.T5)
                    : DiskFull(exc)                    ? new Problem(ProblemCode.R2, "1 MiB")
                    : new Problem(ProblemCode.T12, Problem.NothingChanged));
            }
            if (LoaderSwitch.Off(gameDir, false) != OffResult.Parked)
            {
                ChangeJournal.Delete(gameDir);
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.T12, Problem.NothingChanged));
            }
            if (InUse(inst.Game, gameDir) is Problem inUse)
            {
                // It was started in between
                if (wasOn && LoaderSwitch.LooksWhole(gameDir))
                {
                    LoaderSwitch.PutBack(gameDir);
                }
                ChangeJournal.Delete(gameDir);
                throw new InPlaceRefusedKraken(inUse);
            }
            try
            {
                LoaderSettings.SetAside(gameDir, regMgr.registry);
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                // Without the copy an update would reset the player's settings
                log.Warn("Could not set the loader's settings aside", exc);
                if (wasOn && LoaderSwitch.LooksWhole(gameDir))
                {
                    LoaderSwitch.PutBack(gameDir);
                }
                ChangeJournal.Delete(gameDir);
                throw new InPlaceRefusedKraken(
                    exc is UnauthorizedAccessException ? new Problem(ProblemCode.T5)
                    : DiskFull(exc)                    ? new Problem(ProblemCode.R2, "1 MiB")
                    : new Problem(ProblemCode.T12, Problem.NothingChanged));
            }
        }

        /// <summary>ERROR_DISK_FULL or ERROR_HANDLE_DISK_FULL</summary>
        private static bool DiskFull(Exception exc)
            => (exc.HResult & 0xffff) is 0x70 or 0x27;

        private static void BeginRecover(GameInstance inst, RegistryManager regMgr,
                                         InPlaceMirror? mirror)
        {
            var gameDir = inst.GameDir;
            RefuseRunning(inst, new Problem(ProblemCode.R3));
            // Off first, a full disk must not stop it
            var off = LoaderSwitch.Off(gameDir, true);
            LoaderSwitch.Forget(gameDir);
            var settingsUnchanged = ChangeJournal.Read(gameDir)?.SettingsUnchanged ?? false;
            try
            {
                var journal = ChangeJournal.Read(gameDir)
                              ?? new ChangeJournal()
                              {
                                  Operation = ChangeOperation.Change,
                                  HandAdded = HandAdded(gameDir, regMgr.registry),
                                  HandAddedPacks = InPlaceModding.LoosePackFiles(gameDir, regMgr.registry),
                              };
                journal.Attempts++;
                journal.LastProblem = null;
                journal.Save(gameDir);
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn("Could not write the journal", exc);
            }
            if (off != OffResult.Parked)
            {
                throw new InPlaceRefusedKraken(new Problem(off == OffResult.Stuck ? ProblemCode.T30
                                                                                  : ProblemCode.R3));
            }
            RefuseRunning(inst, new Problem(ProblemCode.R3));
            try
            {
                if (settingsUnchanged)
                {
                    LoaderSettings.KeepCopy(gameDir, () => NewKeptDir(inst, mirror));
                }
                else
                {
                    LoaderSettings.SetAside(gameDir, regMgr.registry);
                }
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn("Could not set the loader's settings aside", exc);
                throw new InPlaceRefusedKraken(
                    exc is UnauthorizedAccessException ? new Problem(ProblemCode.R4)
                    : DiskFull(exc)                    ? new Problem(ProblemCode.R2, "1 MiB")
                    : new Problem(ProblemCode.R3));
            }
        }

        private static void BeginUnmod(GameInstance inst, RegistryManager? regMgr)
        {
            var gameDir = inst.GameDir;
            RefuseRunning(inst);
            // Off first, a full disk must not stop it
            if (LoaderSwitch.Off(gameDir, false) != OffResult.Parked)
            {
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.T12, Problem.NothingChanged));
            }
            var journal = new ChangeJournal() { Operation = ChangeOperation.Unmod };
            try
            {
                journal.Save(gameDir);
            }
            catch (IOException exc)
            {
                log.Warn("Could not write the journal, making room", exc);
                try
                {
                    var dotnet = Path.Combine(gameDir, "dotnet");
                    if (Directory.Exists(dotnet))
                    {
                        Directory.Delete(dotnet, true);
                    }
                    journal.Save(gameDir);
                }
                catch (IOException again)
                {
                    log.Error("Could not write the journal", again);
                    throw new InPlaceRefusedKraken(new Problem(ProblemCode.R2, "1 MiB"));
                }
            }
            // Unmod finishes at the next open then
            RefuseRunning(inst);
            try
            {
                if (regMgr != null)
                {
                    LoaderSettings.SetAside(gameDir, regMgr.registry);
                }
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                // Unmod moves the file itself aside anyway
                log.Warn("Could not set the loader's settings aside", exc);
            }
        }

        /// <param name="inst">The game</param>
        /// <param name="problem">What to say instead of T7 or T37</param>
        private static void RefuseRunning(GameInstance inst, Problem? problem = null)
        {
            if (InUse(inst.Game, inst.GameDir) is Problem inUse)
            {
                throw new InPlaceRefusedKraken(problem ?? inUse);
            }
        }

        /// <summary>The mods the player put in the game's mod folders by hand</summary>
        private static List<string> HandAdded(string gameDir, Registry reg)
            => new string[] { "BepInEx/plugins", "BepInEx/patchers" }
                   .Select(dir => Path.Combine(gameDir, dir))
                   .Where(Directory.Exists)
                   .SelectMany(dir => Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                   .Select(path => CKANPathUtils.ToRelative(CKANPathUtils.NormalizePath(path),
                                                            gameDir))
                   .Where(rel => reg.FileOwner(rel) == null)
                   .ToList();

        private LoaderGuard(GameInstance     inst,
                            RegistryManager? regMgr,
                            GuardOperation   operation,
                            InPlaceMirror?   mirror,
                            string?          key)
        {
            this.inst      = inst;
            this.regMgr    = regMgr;
            this.operation = operation;
            this.mirror    = mirror;
            this.key       = key;
        }

        private readonly GameInstance     inst;
        private readonly RegistryManager? regMgr;
        private readonly GuardOperation   operation;
        private readonly InPlaceMirror?   mirror;

        /// <summary>The folder, for the outermost guard; null for one that does nothing</summary>
        private readonly string?          key;
        private string? loaderBefore;
        private IUser? user;
        private IDisposable? turn;
        private bool completed;
        private bool disposed;

        private static string Key(string gameDir)
            => CKANPathUtils.NormalizePath(Path.GetFullPath(gameDir));

        private static readonly ConcurrentDictionary<string, GuardOperation> open
            = new ConcurrentDictionary<string, GuardOperation>(Platform.PathComparer);
        private static readonly ConcurrentDictionary<string, object> gates
            = new ConcurrentDictionary<string, object>(Platform.PathComparer);
        private static readonly ILog log = LogManager.GetLogger(typeof(LoaderGuard));
    }
}
