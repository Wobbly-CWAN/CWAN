using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

using CKAN.Configuration;
using CKAN.Games;
using CKAN.Games.WobblyLife;
using CKAN.IO;

namespace CKAN.Instances
{
    /// <summary>CWAN fork: what <see cref="InPlaceHealth.Check"/> wants to ask the player</summary>
    public enum CheckQuestion
    {
        None,

        /// <summary>Repair: files of the mods are missing or damaged</summary>
        PutModsBack,

        /// <summary>Repair: the mods need a newer toolkit</summary>
        UpdateToolkit,
    }

    /// <summary>
    /// CWAN fork: what to show after a look at a game modded in place. Nothing has been
    /// asked or printed yet.
    /// </summary>
    public sealed class CheckResult
    {
        /// <summary>Things to tell the player, in order</summary>
        public List<string> Messages { get; } = new List<string>();

        /// <summary>Why something is refused or the mods are off, null if nothing is</summary>
        public Problem? Problem { get; internal set; }

        /// <summary>
        /// The one question to ask. Yes means <see cref="InPlaceRecovery.Run"/>.
        /// </summary>
        public CheckQuestion Question { get; internal set; }

        /// <summary>The text of <see cref="Question"/></summary>
        public string? QuestionText { get; internal set; }

        /// <summary>The missing files that <see cref="Question"/> is about</summary>
        internal string MissingFiles { get; set; } = "";

        /// <summary>Where a repair moved files to, null if it moved none</summary>
        public string? KeptDir { get; internal set; }

        /// <summary>All mods were removed, which had been cut short before</summary>
        public bool Unmodded { get; internal set; }

        /// <summary>
        /// A repair was started after the question, so a window has to read its list again
        /// </summary>
        public bool Repaired { get; internal set; }

        /// <summary>Whether starting the game is fine as far as this check goes</summary>
        public bool CanPlay { get; internal set; }

        /// <summary>Print the messages and the problem, the question too if it's wanted</summary>
        public void Show(IUser user, bool question)
        {
            foreach (var message in Messages)
            {
                user.RaiseMessage("{0}", message);
            }
            if (question && QuestionText != null)
            {
                user.RaiseMessage("{0}", QuestionText);
            }
            if (Problem != null)
            {
                user.RaiseError("{0}", Problem.Text);
            }
        }
    }

    public static partial class InPlaceHealth
    {
        /// <summary>For <see cref="WobblyLife.BeforeLaunch"/>, which has no manager</summary>
        internal static Func<GameInstance, IUser, bool>? AtLaunch;

        /// <summary>
        /// Whether a folder is one that <see cref="Check"/> looks at. Never the Steam game
        /// or a copy of it.
        /// </summary>
        public static bool Applies(GameInstance inst, InPlaceMirror? mirror = null)
        {
            mirror ??= InPlaceMirror.Default();
            var dir = inst.GameDir;
            return inst.Game is ICopyBasedGame
                   && CopyMetadata.Read(dir).State switch
                      {
                          FolderState.InPlace => true,
                          FolderState.Copy    => WobblyLife.MayBeXbox(dir),
                          FolderState.Damaged => WobblyLife.MayBeXbox(dir),
                          // The folder first: the Steam game never gets as far as the mirror
                          FolderState.Missing => (!Directory.Exists(dir) || WobblyLife.MayBeXbox(dir))
                                                 && mirror.ForFolder(dir) is { Unmodded: false },
                          _                   => false,
                      };
        }

        /// <summary>
        /// Look at a game modded in place when it is opened or started, put right what can
        /// be put right without asking, and say what the player has to know. The rows of
        /// the plan's table, in its order.
        ///
        /// This opens the registry itself, and leaves it open. A caller mustn't open it
        /// first: opening a lost registry makes an empty one, before it can be restored.
        /// </summary>
        /// <param name="manager">Knows the Xbox installs, and has the download cache</param>
        /// <param name="inst">The game</param>
        /// <param name="repoData">The catalogs</param>
        /// <param name="user">For the progress of a repair only</param>
        /// <param name="refreshMirror">Whether to bring this user's mirror up to date</param>
        /// <param name="mirror">What was kept outside the game</param>
        /// <param name="repositories">The catalogs of a game whose list was lost</param>
        /// <param name="userAgent">For downloads</param>
        /// <param name="cancelToken">Cancels a repair</param>
        /// <exception cref="RegistryInUseKraken">Another CWAN has the game</exception>
        public static CheckResult Check(GameInstanceManager              manager,
                                        GameInstance                     inst,
                                        RepositoryDataManager            repoData,
                                        IUser                            user,
                                        bool                             refreshMirror = false,
                                        InPlaceMirror?                   mirror        = null,
                                        IReadOnlyCollection<Repository>? repositories  = null,
                                        string?                          userAgent     = null,
                                        CancellationToken                cancelToken   = default)
        {
            mirror ??= InPlaceMirror.Default();
            var result = new CheckResult();
            if (!Applies(inst, mirror))
            {
                result.CanPlay = true;
                return result;
            }
            var dir = inst.GameDir;
            IDisposable turn;
            try
            {
                // An interrupted change may be one that this CWAN is still working on
                turn = LoaderGuard.TakeTurn(dir);
            }
            catch (InPlaceRefusedKraken kraken)
            {
                result.Problem = kraken.Problem;
                return result;
            }
            using (turn)
            {
                return LookThrough(manager, inst, repoData, user, refreshMirror, mirror, repositories,
                                   userAgent, cancelToken, result);
            }
        }

        private static CheckResult LookThrough(GameInstanceManager              manager,
                                               GameInstance                     inst,
                                               RepositoryDataManager            repoData,
                                               IUser                            user,
                                               bool                             refreshMirror,
                                               InPlaceMirror                    mirror,
                                               IReadOnlyCollection<Repository>? repositories,
                                               string?                          userAgent,
                                               CancellationToken                cancelToken,
                                               CheckResult                      result)
        {
            var dir = inst.GameDir;
            if (!Directory.Exists(dir))
            {
                result.Problem = new Problem(ProblemCode.T4,
                                             mirror.ForFolder(dir) != null ? Problem.Removed : null);
                return result;
            }
            if (!IsTheGame(manager, dir, result))
            {
                return result;
            }
            if ((LoaderSwitch.IsInPlace(dir) && !LoaderSwitch.LooksWhole(dir)
                 || File.Exists(LoaderSwitch.RenamedLoaderDll(dir)))
                && LoaderSwitch.Off(dir, true) == OffResult.Stuck)
            {
                result.Problem = new Problem(ProblemCode.T30);
                return result;
            }
            if (InteropIncomplete(dir))
            {
                // BepInEx compares only this hash, so it would never make a deleted DLL again
                Try("delete the interop hash", () => File.Delete(InteropHash(dir)));
            }
            // For a start from the Xbox app, which nobody looks at first
            UnityLibs.RemoveBroken(dir);
            // Lost while CWAN was open
            if (CopyMetadata.Read(dir).State != FolderState.InPlace || RegistryReadable(dir) != true)
            {
                // Restoring takes the same lock
                RegistryManager.DisposeInstance(inst);
                Look(manager, dir, mirror, true);
            }
            var (state, meta) = CopyMetadata.Read(dir);
            if (state == FolderState.Damaged)
            {
                result.Problem = Readable(CopyMetadata.PathIn(dir))
                                     ? new Problem(ProblemCode.T23, reason: new Problem(ProblemCode.R9))
                                     : new Problem(ProblemCode.T12);
                return result;
            }
            if (state != FolderState.InPlace)
            {
                // A plain game again, with nothing to restore it from
                result.CanPlay = !LoaderSwitch.IsInPlace(dir);
                return result;
            }
            if (ChangeJournal.Read(dir) is { Operation: ChangeOperation.Unmod })
            {
                FinishUnmod(manager, inst, repoData, mirror, repositories, result);
                return result;
            }
            if (!MayOpenRegistry(dir, meta!, mirror))
            {
                // Opening it now would make an empty one in its place
                result.Problem = new Problem(ProblemCode.T12);
                return result;
            }
            var regMgr = RegistryManager.Instance(inst, repoData, repositories);

            if (ChangeJournal.Read(dir) is { Operation: ChangeOperation.Change } journal)
            {
                if (journal.Attempts >= 2 && !LoaderSwitch.IsInPlace(dir))
                {
                    // Twice cut short or failed: don't start it by itself again
                    result.Problem = new Problem(ProblemCode.T23, reason: Reason(inst, regMgr.registry));
                }
                else
                {
                    Recover(manager, inst, regMgr, repoData, user, mirror, userAgent, cancelToken, result);
                }
            }
            if (CopyMetadata.LoadActive(dir) is { PendingToolkitInstall: true }
                && CopyToolkit.Installed(inst, regMgr.registry))
            {
                Try("mark the first install done", () => CopyToolkit.MarkDone(inst));
            }
            if (ChangeJournal.Read(dir) == null && !LoaderSwitch.IsInPlace(dir) && LoaderSwitch.LooksWhole(dir))
            {
                // Switched off for damage that is gone. A problem shows in the rows below.
                LoaderSwitch.TryOn(inst, regMgr.registry, true);
            }
            AskForRepair(manager, inst, regMgr.registry, result);
            NoteGameUpdate(inst, result);
            NoteNewPath(dir);
            AdoptSaves(manager, inst, repoData, mirror, result);

            var now = LoaderSwitch.State(inst);
            // As long as the mods are off, say so and why
            if (result.Problem == null && result.Question == CheckQuestion.None
                && ModsOff(inst, regMgr.registry) is Problem why
                // The repair may have said it already
                && !(why.Code == ProblemCode.T24
                     && result.Messages.Contains(Properties.Resources.XboxRowNotFinished)))
            {
                result.Problem = why;
            }
            result.CanPlay = now is LoaderState.On or LoaderState.NoMods;
            if (refreshMirror
                && now is LoaderState.On or LoaderState.NoMods
                && ChangeJournal.Read(dir) == null)
            {
                Try("write the mirror", () =>
                {
                    if (!mirror.UpToDate(inst))
                    {
                        mirror.Write(inst);
                    }
                });
            }
            return result;
        }

        /// <summary>
        /// Why the mods of a game modded in place are off right now, null if they are on or
        /// there are none
        /// </summary>
        public static Problem? ModsOff(GameInstance inst, Registry reg)
            => LoaderSwitch.IsInPlace(inst.GameDir) && LoaderSwitch.LooksWhole(inst.GameDir)
                   ? null
                   : LoaderSwitch.State(inst) switch
                     {
                         LoaderState.On or LoaderState.NoMods => null,
                         LoaderState.CannotSwitchOff          => new Problem(ProblemCode.T30),
                         LoaderState.NotFinished              => new Problem(ProblemCode.T24),
                         _                                    => new Problem(ProblemCode.T23,
                                                                             reason: Reason(inst, reg)),
                     };

        /// <summary>
        /// <see cref="Check"/> for Play: takes the registry's lock only if something is
        /// wrong, and refuses to start a game with mods while they are off
        /// </summary>
        /// <param name="manager">Knows the Xbox installs, and has the download cache</param>
        /// <param name="inst">The game</param>
        /// <param name="repoData">The catalogs</param>
        /// <param name="user">For the progress of a repair or a download only</param>
        /// <param name="mirror">What was kept outside the game</param>
        /// <param name="repositories">The catalogs of a game whose list was lost</param>
        /// <param name="userAgent">For downloads</param>
        /// <param name="cancelToken">Cancels a repair or a download</param>
        /// <param name="fetch">Whether to download what BepInEx needs for its first start</param>
        /// <returns>What to show; CanPlay says whether to go on</returns>
        public static CheckResult BeforePlay(GameInstanceManager              manager,
                                               GameInstance                     inst,
                                               RepositoryDataManager            repoData,
                                               IUser                            user,
                                               InPlaceMirror?                   mirror       = null,
                                               IReadOnlyCollection<Repository>? repositories = null,
                                               string?                          userAgent    = null,
                                               CancellationToken                cancelToken  = default,
                                               bool                             fetch        = true)
        {
            var result = LookBeforePlay(manager, inst, repoData, user, mirror, repositories,
                                        userAgent, cancelToken);
            if (result.CanPlay && fetch)
            {
                // Without it the game still starts, and SlowStartNotice says what that needs
                UnityLibs.Ensure(inst.GameDir, user, cancelToken);
            }
            return result;
        }

        private static CheckResult LookBeforePlay(GameInstanceManager              manager,
                                                  GameInstance                     inst,
                                                  RepositoryDataManager            repoData,
                                                  IUser                            user,
                                                  InPlaceMirror?                   mirror,
                                                  IReadOnlyCollection<Repository>? repositories,
                                                  string?                          userAgent,
                                                  CancellationToken                cancelToken)
        {
            mirror ??= InPlaceMirror.Default();
            if (!Applies(inst, mirror) || !SomethingWrong(manager, inst, repoData))
            {
                var fine = new CheckResult() { CanPlay = true };
                if (Applies(inst, mirror))
                {
                    // Every Windows user gets the worlds at their first open
                    AdoptSaves(manager, inst, repoData, mirror, fine);
                }
                return fine;
            }
            CheckResult result;
            try
            {
                result = Check(manager, inst, repoData, user, false, mirror, repositories,
                               userAgent, cancelToken);
            }
            catch (RegistryInUseKraken exc)
            {
                log.Info($"Another CWAN has {inst.GameDir}", exc);
                return new CheckResult() { Problem = new Problem(ProblemCode.T25) };
            }
            // Play shows why the mods are off instead of starting the normal game
            if (!result.CanPlay
                && !result.Unmodded
                && (result.Problem == null || result.Problem.Code == ProblemCode.T24)
                && RegistryManager.ReadOnlyRegistry(inst, repoData) is Registry reg)
            {
                result.Problem = new Problem(ProblemCode.T23, reason: Reason(inst, reg));
            }
            return result;
        }

        /// <summary>What <see cref="Check"/> would act on, seen without the lock</summary>
        private static bool SomethingWrong(GameInstanceManager   manager,
                                           GameInstance          inst,
                                           RepositoryDataManager repoData)
        {
            var dir = inst.GameDir;
            var (state, meta) = CopyMetadata.Read(dir);
            if (state != FolderState.InPlace || !Directory.Exists(dir))
            {
                return true;
            }
            manager.ForgetXboxInstalls();
            return Install(manager, dir) is not { Complete: true }
                   || LoaderSwitch.State(inst) is not (LoaderState.On or LoaderState.NoMods)
                   || File.Exists(LoaderSwitch.RenamedLoaderDll(dir))
                   || InteropIncomplete(dir)
                   || RegistryReadable(dir) != true
                   || Updated(inst, meta!) != null
                   || ProtectionRecord.Read(dir) is ProtectionRecord record
                      && !record.GameDir.Equals(dir, Platform.PathComparison)
                   || RegistryManager.ReadOnlyRegistry(inst, repoData) is not Registry reg
                   || OtherFilesMissing(inst, reg).Any();
        }

        /// <summary>The Xbox app's install in this folder, null if it isn't the game</summary>
        private static XboxInstall? Install(GameInstanceManager manager, string dir)
            => manager.InPlaceFolderAt(dir) == InPlaceFolder.TheGame
                   ? manager.XboxInstalls.FirstOrDefault(
                         i => i.ContentDir.Equals(CKANPathUtils.NormalizePath(Path.GetFullPath(dir)),
                                                  Platform.PathComparison))
                   : null;

        /// <summary>
        /// A copy, a hand copy, a folder nobody can tell about, or a game that is half
        /// there: nothing changes but the switch
        /// </summary>
        private static bool IsTheGame(GameInstanceManager manager, string dir, CheckResult result)
        {
            void offIfBroken()
            {
                if (LoaderSwitch.IsInPlace(dir) && !LoaderSwitch.LooksWhole(dir))
                {
                    LoaderSwitch.Off(dir, true);
                }
            }
            if (CopyMetadata.Read(dir).State == FolderState.Copy)
            {
                // Nothing switches a copy on again, so not for another store's IL2CPP build
                if (WobblyLife.HasXboxConfig(dir))
                {
                    offIfBroken();
                }
                result.Problem = new Problem(ProblemCode.T28);
                return false;
            }
            // It may have started updating since the last look
            manager.ForgetXboxInstalls();
            var at = manager.InPlaceFolderAt(dir);
            if (at != InPlaceFolder.TheGame)
            {
                offIfBroken();
                result.Problem = new Problem(at == InPlaceFolder.HandCopy ? ProblemCode.T28
                                                                          : ProblemCode.T12);
                return false;
            }
            if (Install(manager, dir) is not { Complete: true })
            {
                offIfBroken();
                result.Problem = new Problem(ProblemCode.T2);
                return false;
            }
            return true;
        }

        /// <summary>
        /// Without a registry to read, opening it writes an empty one. That is right only
        /// if there is none to restore.
        /// </summary>
        private static bool MayOpenRegistry(string dir, CopyMetadata meta, InPlaceMirror mirror)
            => RegistryReadable(dir) switch
            {
                true  => true,
                null  => false,
                false => meta.PendingToolkitInstall
                         || ChangeJournal.Read(dir) is { RegistryLost: true }
                         || !mirror.HasRegistry(meta.Id),
            };

        private static void FinishUnmod(GameInstanceManager              manager,
                                        GameInstance                     inst,
                                        RepositoryDataManager            repoData,
                                        InPlaceMirror                    mirror,
                                        IReadOnlyCollection<Repository>? repositories,
                                        CheckResult                      result)
        {
            try
            {
                var unmod = new InPlaceModding(manager, repoData, mirror, repositories).Unmod(inst, false);
                result.Unmodded = true;
                result.Messages.Add(Properties.Resources.XboxUnmodDone);
                if (unmod.Extras.Count > 0)
                {
                    result.Messages.Add(string.Format(Properties.Resources.XboxUnmodExtras,
                                                      unmod.Extras.Count));
                }
            }
            catch (InPlaceRefusedKraken kraken)
            {
                result.Problem = kraken.Problem;
            }
        }

        private static void Recover(GameInstanceManager   manager,
                                    GameInstance          inst,
                                    RegistryManager       regMgr,
                                    RepositoryDataManager repoData,
                                    IUser                 user,
                                    InPlaceMirror         mirror,
                                    string?               userAgent,
                                    CancellationToken     cancelToken,
                                    CheckResult           result)
        {
            var dir = inst.GameDir;
            if (manager.Cache is not NetModuleCache cache)
            {
                // A crash before the first Off or after the last rename needs no downloads
                if (LoaderSwitch.IsInPlace(dir))
                {
                    if (LoaderGuard.InUse(inst.Game, dir) is Problem inUse)
                    {
                        result.Problem = inUse;
                        return;
                    }
                    if (LoaderSwitch.TryOn(inst, regMgr.registry, true) == null)
                    {
                        result.Messages.Add(Properties.Resources.XboxRecovered);
                        return;
                    }
                }
                result.Problem = NoCache();
                return;
            }
            RepairResult repair;
            try
            {
                repair = new InPlaceRecovery(inst, regMgr, cache, manager.Configuration, user,
                                             repoData, mirror, userAgent, cancelToken)
                             .Run();
            }
            catch (InPlaceRefusedKraken kraken)
            {
                result.Problem = kraken.Problem;
                return;
            }
            result.KeptDir = repair.KeptDir;
            if (repair.Outcome == RepairOutcome.Off)
            {
                result.Problem = repair.Reason?.Code == ProblemCode.T30
                                     ? repair.Reason
                                     : new Problem(ProblemCode.T23, reason: repair.Reason);
            }
            else if (repair is { Outcome: RepairOutcome.Stopped, Reason: { Code: ProblemCode.T7 or ProblemCode.T37 } running })
            {
                // Nothing was done, and the mods may well be on
                result.Problem = running;
            }
            else
            {
                result.Messages.Add(repair.Text);
            }
        }

        private static Problem NoCache()
            => new Problem(ProblemCode.T23,
                           reason: new Problem(ProblemCode.R6,
                                               Properties.Resources.GameInstanceManagerNoCache));

        /// <summary>The last rows that offer a repair. At most one of them fits.</summary>
        private static void AskForRepair(GameInstanceManager manager,
                                         GameInstance        inst,
                                         Registry            reg,
                                         CheckResult         result)
        {
            var dir   = inst.GameDir;
            var state = LoaderSwitch.State(inst);
            var off   = state == LoaderState.Broken;
            if (!off && !(state == LoaderState.On && OtherFilesMissing(inst, reg).Any()))
            {
                return;
            }
            if (manager.Cache == null)
            {
                // It couldn't be done
                result.Problem = off ? NoCache() : NoCache().Reason;
                return;
            }
            if (off && LoaderSwitch.ToolkitTooOld(dir))
            {
                result.Question     = CheckQuestion.UpdateToolkit;
                result.QuestionText = Properties.Resources.XboxNeedsNewerToolkit;
                return;
            }
            var missing = LoaderSwitch.ProtectionModules(inst, reg)
                                      .SelectMany(m => m.Files)
                                      .Where(p => !p.StartsWith("BepInEx/config/", Platform.PathComparison)
                                                  && !LoaderSwitch.FileThere(dir, p))
                                      .Concat(OtherFilesMissing(inst, reg))
                                      .ToArray();
            result.MissingFiles = string.Join("|", missing);
            result.Question     = CheckQuestion.PutModsBack;
            result.QuestionText = string.Format(missing.Any(p => LoaderSwitch.WrittenLately(reg, p))
                                                    ? Properties.Resources.XboxFilesGoneAgain
                                                    : Properties.Resources.XboxFilesMissing,
                                                off ? Properties.Resources.XboxUntilFilesBack + " " : "");
        }

        /// <summary>
        /// Files of installed mods that are gone. A settings file the player deleted isn't
        /// damage.
        /// </summary>
        private static IEnumerable<string> OtherFilesMissing(GameInstance inst, Registry reg)
        {
            var protection = LoaderSwitch.ProtectionModules(inst, reg);
            var filters    = new HashSet<string>(inst.InstallFilters) { "BepInEx/config/" };
            return reg.InstalledModules
                      .Where(m => !m.Module.IsDLC && !protection.Contains(m)
                                  && !m.AllFilesExist(inst, filters))
                      .SelectMany(m => m.Files.Where(p => !filters.Any(filt => p.Contains(filt))
                                                          && !LoaderSwitch.FileThere(inst.GameDir, p)
                                                          && !LoaderSwitch.IsParked(inst, p)));
        }

        /// <returns>The game's fingerprint now, null if it's the one noted or can't be told</returns>
        private static string? Updated(GameInstance inst, CopyMetadata meta)
            => meta.GameFingerprint is string old
               && !LoaderGuard.GameRunning(inst.Game, inst.GameDir)
               && InPlaceModding.Fingerprint(inst.GameDir) is var now
               && now != old
                   ? now
                   : null;

        private static void NoteGameUpdate(GameInstance inst, CheckResult result)
        {
            var dir = inst.GameDir;
            if (inst.Game is not ICopyBasedGame game
                || CopyMetadata.LoadActive(dir) is not CopyMetadata meta
                || Updated(inst, meta) is not string fingerprint)
            {
                return;
            }
            Try("note the game update", () =>
            {
                var version = WobblyLife.VersionFromXboxConfig(dir)?.ToString();
                GameCopier.Plan(dir, game.NotCopiedFromSource).Save(dir);
                inst.GameFilesReplaced();
                meta.GameFingerprint = fingerprint;
                meta.Version         = version;
                // Last: until then the next open does it all again
                meta.Save(dir);
                LoaderSwitch.OnStep("instance.json written");
                result.Messages.Add(string.Format(Properties.Resources.XboxGameUpdated, version));
            });
        }

        private static void NoteNewPath(string dir)
        {
            if (ProtectionRecord.Read(dir) is ProtectionRecord record
                && !record.GameDir.Equals(dir, Platform.PathComparison))
            {
                record.GameDir = dir;
                Try("note the game's new folder", () => record.Save(dir));
            }
        }

        private static void AdoptSaves(GameInstanceManager   manager,
                                       GameInstance          inst,
                                       RepositoryDataManager repoData,
                                       InPlaceMirror         mirror,
                                       CheckResult           result)
        {
            if (CopyMetadata.LoadActive(inst.GameDir) is { InPlace: true }
                && manager.InPlaceFolderAt(inst.GameDir) == InPlaceFolder.TheGame)
            {
                Try("give the game the modded worlds", () =>
                {
                    if (new InPlaceModding(manager, repoData, mirror).AdoptSaves(inst, false)
                        == AdoptResult.TwoSets)
                    {
                        result.Messages.Add(Properties.Resources.XboxTwoWorldSets);
                    }
                });
            }
        }

        private static string InteropHash(string dir)
            => Path.Combine(dir, "BepInEx", "interop", "assembly-hash.txt");

        private static bool InteropIncomplete(string dir)
            => File.Exists(InteropHash(dir))
               && !File.Exists(Path.Combine(dir, "BepInEx", "interop", "Game.dll"));

        private static bool Readable(string path)
        {
            try
            {
                File.ReadAllText(path);
                return true;
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not read {path}", exc);
                return false;
            }
        }

        /// <summary>Something that can wait for the next open</summary>
        private static void Try(string what, Action action)
        {
            try
            {
                action();
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not {what}", exc);
            }
        }
    }
}
