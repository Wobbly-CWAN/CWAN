using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

using log4net;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

using CKAN.Games;
using CKAN.Games.WobblyLife;
using CKAN.IO;
using CKAN.Versioning;

namespace CKAN.Instances
{
    /// <summary>
    /// CWAN fork: why something is refused or the mods are off. The names are those of
    /// the texts: T are messages, R are the reasons shown inside T23.
    /// </summary>
    public enum ProblemCode
    {
        T2, T3, T4, T5, T7, T8, T12, T23, T24, T25, T28, T30, T34, T37,
        R1, R2, R3, R4, R5, R6, R7, R8, R9, R10,
    }

    /// <summary>CWAN fork: a problem with a game modded in place; its text is made when shown</summary>
    [JsonObject(MemberSerialization.OptIn)]
    public sealed class Problem
    {
        public Problem(ProblemCode code, string? arg = null, Problem? reason = null)
        {
            Code   = code;
            Arg    = arg;
            Reason = reason;
        }

        [JsonProperty("code")]
        [JsonConverter(typeof(StringEnumConverter))]
        public ProblemCode Code { get; }

        [JsonProperty("arg", NullValueHandling = NullValueHandling.Ignore)]
        public string? Arg { get; }

        /// <summary>The reason inside T23</summary>
        [JsonProperty("reason", NullValueHandling = NullValueHandling.Ignore)]
        public Problem? Reason { get; }

        /// <summary>Arg of a T12 after which the game is as it was before</summary>
        public const string NothingChanged = "nothing changed";

        public string Text
            => Code switch
            {
                ProblemCode.T2  => Properties.Resources.XboxStillInstalling,
                ProblemCode.T3  => Properties.Resources.XboxOtherUser,
                ProblemCode.T4  => Arg == Removed
                                       ? Properties.Resources.XboxFolderGoneRemoved
                                       : Properties.Resources.XboxFolderGone,
                ProblemCode.T5  => Properties.Resources.XboxNotAllowed,
                ProblemCode.T7  => Properties.Resources.XboxGameRunning,
                ProblemCode.T37 => Properties.Resources.XboxGameStarting,
                ProblemCode.T8  => Properties.Resources.XboxToolkitStays,
                ProblemCode.T12 => Arg == NothingChanged
                                       ? $"{Properties.Resources.XboxFileInUse} {Properties.Resources.XboxNothingChanged}"
                                       : Properties.Resources.XboxFileInUse,
                ProblemCode.T23 => string.Format(Properties.Resources.XboxModsOff, Reason?.Text ?? ""),
                ProblemCode.T24 => Arg == Unmodding
                                       ? Properties.Resources.XboxRowUnmodUnfinished
                                       : Properties.Resources.XboxRowNotFinished,
                ProblemCode.T25 => Properties.Resources.XboxAlreadyOpen,
                ProblemCode.T28 => Properties.Resources.XboxCopyOfGame,
                ProblemCode.T30 => Properties.Resources.XboxDontStart,
                ProblemCode.T34 => Properties.Resources.XboxTurnOnFirst,
                ProblemCode.R1  => Properties.Resources.XboxReasonOffline,
                ProblemCode.R2  => string.Format(Properties.Resources.XboxReasonNoSpace, Arg),
                ProblemCode.R3  => Properties.Resources.XboxReasonFileInUse,
                ProblemCode.R4  => Properties.Resources.XboxReasonNotAllowed,
                ProblemCode.R5  => string.Format(Properties.Resources.XboxReasonDownloadGone, Arg),
                ProblemCode.R6  => string.Format(Properties.Resources.XboxReasonDetails, Arg),
                ProblemCode.R7  => Properties.Resources.XboxReasonNoNewToolkit,
                ProblemCode.R8  => string.Format(Properties.Resources.XboxReasonDeletedAgain, Arg),
                ProblemCode.R9  => Arg == Interrupted
                                       ? $"{Properties.Resources.XboxReasonMissing} {Properties.Resources.XboxReasonInterrupted}"
                                       : Properties.Resources.XboxReasonMissing,
                ProblemCode.R10 => Properties.Resources.XboxReasonOldToolkit,
                _               => Code.ToString(),
            };

        /// <summary>Arg of a T4 for a game that this user knows had mods</summary>
        public const string Removed = "removed";

        /// <summary>Arg of a T24 for an Unmod that didn't finish</summary>
        public const string Unmodding = "unmod";

        /// <summary>Whether all that is wrong is that the toolkit's first install isn't done</summary>
        [JsonIgnore]
        public bool FirstInstall
            => Code == ProblemCode.T24 ? Arg != Unmodding
                                       : Code == ProblemCode.T23 && Reason is { FirstInstall: true };

        /// <summary>Arg of an R9 when there is a journal</summary>
        public const string Interrupted = "interrupted";

        public override string ToString() => $"{Code} {Arg}";
    }

    /// <summary>What <see cref="LoaderSwitch.Off"/> managed to do</summary>
    public enum OffResult
    {
        /// <summary>winhttp.dll isn't in place</summary>
        Parked,

        /// <summary>winhttp.dll is in place, but the loader DLL is .off</summary>
        Blocked,

        /// <summary>Neither could be moved</summary>
        Stuck,
    }

    public enum LoaderState
    {
        Unmodding,
        CannotSwitchOff,
        Interrupted,
        NotFinished,
        NoMods,
        On,
        Broken,
    }

    /// <summary>
    /// CWAN fork: the switch of a game modded in place. winhttp.dll is the only thing that
    /// starts the mod loader. The rule, at every moment and after a crash at any point: if
    /// &lt;game&gt;/winhttp.dll exists, the whole save protection is on disk.
    /// Only this class may create, move or delete that file.
    /// </summary>
    public static class LoaderSwitch
    {
        /// <summary>The proxy DLL that starts the loader</summary>
        public const string Proxy = "winhttp.dll";

        /// <summary>Where the proxy DLL waits while the mods are off</summary>
        public const string ParkedPath = GameInstance.CkanDirName + "/winhttp.dll.off";

        /// <summary>The DLL that doorstop_config.ini tells the proxy to load</summary>
        public const string LoaderDll = "BepInEx/core/BepInEx.Unity.IL2CPP.dll";

        private const string Off_ = ".off";

        /// <summary>Where the loader DLL is after <see cref="Off"/> couldn't move winhttp.dll</summary>
        internal static string RenamedLoaderDll(string gameDir)
            => InGame(gameDir, LoaderDll) + Off_;

        /// <summary>For tests: called after every change on disk, with what it was</summary>
        internal static Action<string>? Step;

        /// <summary>For tests: renaming this path fails</summary>
        internal static Func<string, bool>? RenameFails;

        /// <summary>Between the three tries to move winhttp.dll</summary>
        internal static TimeSpan RetryDelay = TimeSpan.FromSeconds(1);

        internal static void OnStep(string what)
            => Step?.Invoke(what);

        /// <summary>
        /// Where the installer reads and writes a file of the instance: the parked path for
        /// winhttp.dll of a game modded in place
        /// </summary>
        public static string PathFor(GameInstance inst, string relPath)
            => IsProxy(relPath)
               // An instance.json lost during a change mustn't send the file to its real name
               && (LoaderGuard.OpenOperation(inst.GameDir) != null
                   || CopyMetadata.IsInPlaceGame(inst.GameDir))
                   ? Parked(inst.GameDir)
                   : inst.ToAbsoluteGameDir(relPath);

        /// <summary>
        /// Switch the mods off by moving winhttp.dll away
        /// </summary>
        /// <param name="gameDir">The game's folder</param>
        /// <param name="fallback">
        /// Rename the loader DLL if winhttp.dll can't be moved. Only for damage found:
        /// a change never starts on the fallback.
        /// </param>
        public static OffResult Off(string gameDir, bool fallback)
        {
            var real   = InGame(gameDir, Proxy);
            var parked = Parked(gameDir);
            var moved  = false;
            for (var attempt = 0; attempt < 3 && !moved && File.Exists(real); ++attempt)
            {
                if (attempt > 0)
                {
                    Thread.Sleep(RetryDelay);
                }
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(parked)!);
                    // Only while the other one is in place, or two CWANs could lose the loader
                    if (File.Exists(real) && File.Exists(parked))
                    {
                        SafeFile.Delete(parked);
                        OnStep("old parked file deleted");
                    }
                    Rename(real, parked);
                    moved = true;
                }
                catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
                {
                    log.Warn($"Could not move {real}", exc);
                }
            }
            if (moved || !File.Exists(real))
            {
                RestoreLoaderDll(gameDir);
                stuck.Remove(Key(gameDir));
                return OffResult.Parked;
            }
            if (!fallback)
            {
                return OffResult.Stuck;
            }
            var dll = InGame(gameDir, LoaderDll);
            var off = dll + Off_;
            try
            {
                if (File.Exists(dll))
                {
                    if (File.Exists(off))
                    {
                        File.Delete(off);
                        OnStep("old loader DLL deleted");
                    }
                    Rename(dll, off);
                    return OffResult.Blocked;
                }
                if (File.Exists(off))
                {
                    return OffResult.Blocked;
                }
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                log.Warn($"Could not rename {dll}", exc);
            }
            log.ErrorFormat("Could not switch the mods off in {0}", gameDir);
            stuck.Add(Key(gameDir));
            return OffResult.Stuck;
        }

        /// <summary>Undoes an <see cref="Off"/> when nothing was changed after it</summary>
        public static void PutBack(string gameDir)
        {
            var real   = InGame(gameDir, Proxy);
            var parked = Parked(gameDir);
            if (!File.Exists(real) && File.Exists(parked))
            {
                Rename(parked, real);
            }
        }

        /// <summary>
        /// Whether a file the installer wants is there: winhttp.dll of a game modded in place
        /// counts while it is parked
        /// </summary>
        public static bool IsParked(GameInstance inst, string relPath)
            => IsProxy(relPath)
               && File.Exists(Parked(inst.GameDir))
               && CopyMetadata.IsInPlaceGame(inst.GameDir);

        /// <summary>Delete the parked proxy DLL, when the mods are removed for good</summary>
        public static void DeleteParked(string gameDir)
        {
            var parked = Parked(gameDir);
            if (File.Exists(parked))
            {
                SafeFile.Delete(parked);
                OnStep("parked file deleted");
            }
        }

        /// <summary>Whether winhttp.dll is where the game loads it</summary>
        public static bool IsInPlace(string gameDir)
            => File.Exists(InGame(gameDir, Proxy));

        /// <summary>
        /// <see cref="TryOn"/> steps 1 to 3, writes nothing
        /// </summary>
        public static Problem? Verify(GameInstance inst, Registry reg, bool afterCrash)
        {
            try
            {
                return Check(inst, reg, afterCrash, out _);
            }
            catch (Exception exc)
            {
                return FromError(exc);
            }
        }

        /// <summary>
        /// Switch the mods on, if the whole save protection is on disk.
        /// </summary>
        /// <param name="inst">A game modded in place</param>
        /// <param name="reg">Its registry</param>
        /// <param name="afterCrash">
        /// False only if this process has just written the files without an error;
        /// only then is what's on disk recorded as good
        /// </param>
        /// <returns>Why the mods stay off, or null</returns>
        public static Problem? TryOn(GameInstance inst, Registry reg, bool afterCrash)
        {
            var gameDir = inst.GameDir;
            // Step 1
            if (CopyMetadata.Read(gameDir).State != FolderState.InPlace
                || ChangeJournal.Read(gameDir) is { Operation: ChangeOperation.Unmod })
            {
                return new Problem(ProblemCode.R9);
            }
            Problem? problem;
            try
            {
                // Steps 2 and 3
                problem = Check(inst, reg, afterCrash, out var modules);
                if (problem == null)
                {
                    if (modules == null)
                    {
                        // No mods installed
                        ProtectionRecord.Delete(gameDir);
                        ChangeJournal.Delete(gameDir);
                        Forget(gameDir);
                        return null;
                    }
                    var hashed = afterCrash ? new List<string>()
                                            : UpdateRecord(inst, reg, modules);
                    // Step 5
                    foreach (var path in modules.SelectMany(ProtectedFiles)
                                                .Concat(hashed)
                                                .Distinct(Platform.PathComparer))
                    {
                        SafeFile.FlushToDisk(FullPath(gameDir, path));
                    }
                    // CKAN doesn't flush the registry it writes
                    SafeFile.FlushToDisk(Path.Combine(inst.CkanDir, "registry.json"));
                    // Step 6
                    if (!IsInPlace(gameDir))
                    {
                        Rename(Parked(gameDir), InGame(gameDir, Proxy));
                    }
                    ChangeJournal.Delete(gameDir);
                    Forget(gameDir);
                    return null;
                }
            }
            catch (Exception exc)
            {
                log.Warn($"Could not switch the mods on in {gameDir}", exc);
                problem = FromError(exc);
            }
            // The loader stays off. It's on already after a crash before Off, so switch it off.
            if (IsInPlace(gameDir))
            {
                Off(gameDir, true);
            }
            Remember(gameDir, problem);
            return problem;
        }

        /// <summary>
        /// Whether the protection is on disk, going by the record: no registry and no hashing
        /// </summary>
        public static bool LooksWhole(string gameDir)
            => RecordedFilesThere(gameDir)
               && !ToolkitDllTooOld(gameDir);

        /// <summary>
        /// Only the toolkit's version is what keeps the game from looking whole,
        /// which happens when a CWAN update raises the minimum
        /// </summary>
        public static bool ToolkitTooOld(string gameDir)
            => RecordedFilesThere(gameDir)
               && ToolkitDllTooOld(gameDir);

        /// <summary>Whether the module owning a file was installed less than a day ago</summary>
        public static bool WrittenLately(Registry reg, string relPath)
            => reg.FileOwner(relPath) is InstalledModule module
               && DateTime.UtcNow - module.InstallTime.ToUniversalTime() is var age
               && age >= TimeSpan.Zero
               && age < TimeSpan.FromHours(24);

        /// <summary>The state of a game modded in place, without its registry</summary>
        public static LoaderState State(GameInstance inst)
        {
            var gameDir = inst.GameDir;
            var journal = ChangeJournal.Read(gameDir);
            var on      = IsInPlace(gameDir);
            return journal is { Operation: ChangeOperation.Unmod }
                       ? LoaderState.Unmodding
                 : stuck.Contains(Key(gameDir)) && on && File.Exists(InGame(gameDir, LoaderDll))
                       ? LoaderState.CannotSwitchOff
                 : journal != null
                       ? LoaderState.Interrupted
                 : CopyMetadata.LoadActive(gameDir) is { PendingToolkitInstall: true }
                       ? LoaderState.NotFinished
                 : !File.Exists(ProtectionRecord.PathIn(gameDir)) && !on && !File.Exists(Parked(gameDir))
                       ? LoaderState.NoMods
                 : on && LooksWhole(gameDir)
                       ? LoaderState.On
                       : LoaderState.Broken;
        }

        /// <summary>The problem kept in memory, for when the journal couldn't be written</summary>
        internal static Problem? Remembered(string gameDir)
            => problems.TryGetValue(Key(gameDir), out Problem? p) ? p : null;

        /// <summary>Forget the problem found before, e.g. because a recovery starts</summary>
        internal static void Forget(string gameDir)
            => problems.Remove(Key(gameDir));

        internal static void Remember(string gameDir, Problem problem)
        {
            if (!problems.ContainsKey(Key(gameDir)))
            {
                problems.Add(Key(gameDir), problem);
            }
            try
            {
                // Without a journal there's no interrupted change, so don't make one
                if (ChangeJournal.Read(gameDir) is { LastProblem: null } journal)
                {
                    journal.LastProblem = problem;
                    journal.Save(gameDir);
                }
            }
            catch (Exception exc)
            {
                log.Warn("Could not write down why the mods are off", exc);
            }
        }

        private static Problem FromError(Exception exc)
            => exc is UnauthorizedAccessException ? new Problem(ProblemCode.R4)
             : exc is IOException                 ? new Problem(ProblemCode.R3)
             : new Problem(ProblemCode.R6, exc.Message);

        /// <summary>
        /// The toolkit, what owns winhttp.dll, and what they depend on, as far as they are
        /// installed
        /// </summary>
        internal static InstalledModule[] ProtectionModules(GameInstance inst, Registry reg)
            => WithDependencies(reg, new InstalledModule?[]
                                     {
                                         reg.InstalledModule(((ICopyBasedGame)inst.Game).RequiredMod(inst.GameDir)
                                                                                        .Identifier),
                                         reg.FileOwner(Proxy),
                                     }
                                     .OfType<InstalledModule>()
                                     .ToArray());

        /// <summary>Whether a file of a module is there; winhttp.dll may be parked</summary>
        internal static bool FileThere(string gameDir, string relPath)
            => FullPath(gameDir, relPath) is var full
               && (File.Exists(full) || Directory.Exists(full));

        /// <summary>Points 1 to 4 of the protection, then point 5 against the record</summary>
        /// <param name="inst">A game modded in place</param>
        /// <param name="reg">Its registry</param>
        /// <param name="afterCrash">Whether the files have to match the record</param>
        /// <param name="modules">The toolkit and loader modules, null if no mods are installed</param>
        private static Problem? Check(GameInstance          inst,
                                      Registry              reg,
                                      bool                  afterCrash,
                                      out InstalledModule[]? modules)
        {
            modules = null;
            var gameDir = inst.GameDir;
            if (CopyMetadata.Read(gameDir).State != FolderState.InPlace)
            {
                return new Problem(ProblemCode.R9);
            }
            var (identifier, minVersion) = ((ICopyBasedGame)inst.Game).RequiredMod(gameDir);
            var toolkit = reg.InstalledModule(identifier);
            var owner   = reg.FileOwner(Proxy);
            if (toolkit == null && owner == null)
            {
                // Nothing to protect, but nothing to switch on either
                return IsInPlace(gameDir) ? new Problem(ProblemCode.R9) : null;
            }
            if (toolkit == null || owner == null)
            {
                return new Problem(ProblemCode.R9);
            }
            if (toolkit.Module.version.CompareTo(minVersion) < 0)
            {
                return new Problem(ProblemCode.R10);
            }
            modules = WithDependencies(reg, toolkit, owner);
            foreach (var path in modules.SelectMany(ProtectedFiles))
            {
                var full = FullPath(gameDir, path);
                if (!File.Exists(full) && !Directory.Exists(full))
                {
                    return new Problem(WrittenLately(reg, path) ? ProblemCode.R8 : ProblemCode.R9,
                                       WrittenLately(reg, path) ? path : null);
                }
            }
            if (WobblyLife.ToolkitDllVersion(gameDir) is not ModuleVersion dll
                || dll.CompareTo(minVersion) < 0)
            {
                return new Problem(ProblemCode.R10);
            }
            var record = ProtectionRecord.Read(gameDir);
            foreach (var module in modules)
            {
                // One that isn't in the record is fine only if this process just wrote it.
                // One that is has to match, also after a change to another mod.
                if (record?.Find(module.identifier) is RecordedModule entry
                    && entry.Matches(module)
                        ? !HashesMatch(gameDir, module, entry)
                        : afterCrash)
                {
                    return new Problem(ProblemCode.R9);
                }
            }
            return null;
        }

        /// <summary>The modules and everything installed that they depend on</summary>
        private static InstalledModule[] WithDependencies(Registry reg, params InstalledModule[] roots)
        {
            var found = new List<InstalledModule>();
            var queue = new Queue<InstalledModule>(roots);
            while (queue.Count > 0)
            {
                var module = queue.Dequeue();
                if (found.Contains(module))
                {
                    continue;
                }
                found.Add(module);
                foreach (var depends in module.Module.depends ?? Enumerable.Empty<RelationshipDescriptor>())
                {
                    // The DLC entry that names the edition has no files, and no record
                    if (reg.InstalledModules.FirstOrDefault(
                            m => !m.Module.IsDLC
                                 && depends.MatchesAny(new CkanModule[] { m.Module }, null, null))
                        is InstalledModule dependency)
                    {
                        queue.Enqueue(dependency);
                    }
                }
            }
            return found.ToArray();
        }

        /// <summary>A module's files without settings, which BepInEx rewrites, and folders</summary>
        private static IEnumerable<string> RecordedPaths(string gameDir, InstalledModule module)
            => ProtectedFiles(module).Where(p => !Directory.Exists(FullPath(gameDir, p)));

        private static IEnumerable<string> ProtectedFiles(InstalledModule module)
            => module.Files.Where(p => !p.StartsWith("BepInEx/config/", Platform.PathComparison));

        private static bool HashesMatch(string gameDir, InstalledModule module, RecordedModule entry)
        {
            var recorded = entry.Files.ToDictionary(f => f.Path, f => f, Platform.PathComparer);
            return entry.Files.All(f => File.Exists(FullPath(gameDir, f.Path)))
                   && RecordedPaths(gameDir, module)
                       .All(p => recorded.TryGetValue(p, out RecordedFile? f)
                                 && File.Exists(FullPath(gameDir, p))
                                 && new FileInfo(FullPath(gameDir, p)).Length == f.Size
                                 && SafeFile.Sha256(FullPath(gameDir, p)) == f.Sha256);
        }

        /// <summary>Step 4: bring the record up to date, in one write, if anything differs</summary>
        /// <returns>The files hashed</returns>
        private static List<string> UpdateRecord(GameInstance      inst,
                                                 Registry          reg,
                                                 InstalledModule[] protection)
        {
            var gameDir = inst.GameDir;
            var old     = ProtectionRecord.Read(gameDir);
            var record  = new ProtectionRecord() { GameDir = gameDir };
            var hashed  = new List<string>();
            var changed = old == null
                          || !old.GameDir.Equals(gameDir, Platform.PathComparison);
            foreach (var module in reg.InstalledModules
                                      .Where(m => !m.Module.IsDLC)
                                      .OrderBy(m => m.identifier, StringComparer.Ordinal))
            {
                var isProtection = protection.Contains(module);
                var section      = isProtection ? record.Protection : record.Mods;
                // Damage from outside is never recorded as good: keep what still matches
                var entry = old?.Find(module.identifier) is RecordedModule known
                            && known.Matches(module)
                                ? known
                                : null;
                if (entry == null)
                {
                    var paths = RecordedPaths(gameDir, module).ToArray();
                    if (!isProtection && !paths.All(p => File.Exists(FullPath(gameDir, p))))
                    {
                        continue;
                    }
                    entry = new RecordedModule()
                    {
                        Identifier  = module.identifier,
                        Version     = module.Module.version.ToString(),
                        InstallTime = module.InstallTime.ToUniversalTime(),
                        Files       = paths.Select(p => new RecordedFile()
                                            {
                                                Path   = p,
                                                Size   = new FileInfo(FullPath(gameDir, p)).Length,
                                                Sha256 = SafeFile.Sha256(FullPath(gameDir, p)),
                                            })
                                           .ToList(),
                    };
                    hashed.AddRange(paths);
                    changed = true;
                }
                // The same entry may belong in the other section now
                changed |= old != null
                           && !(isProtection ? old.Protection : old.Mods)
                                  .Any(m => m.Identifier == module.identifier);
                section.Add(entry);
            }
            changed |= old != null
                       && old.Protection.Count + old.Mods.Count != record.Protection.Count + record.Mods.Count;
            if (changed)
            {
                record.Save(gameDir);
            }
            return hashed;
        }

        private static bool RecordedFilesThere(string gameDir)
            => CopyMetadata.Read(gameDir).State == FolderState.InPlace
               && ProtectionRecord.Read(gameDir) is { Protection: { Count: > 0 } modules }
               && modules.SelectMany(m => m.Files)
                         .All(f => new FileInfo(FullPath(gameDir, f.Path)) is { Exists: true } info
                                   && info.Length == f.Size);

        private static bool ToolkitDllTooOld(string gameDir)
            => WobblyLife.ToolkitDllVersion(gameDir) is not ModuleVersion v
               || v.CompareTo(XboxConstants.ToolkitMinVersion) < 0;

        /// <summary>Where a file is now: the proxy DLL may be parked</summary>
        private static string FullPath(string gameDir, string relPath)
            => IsProxy(relPath) && !IsInPlace(gameDir)
                   ? Parked(gameDir)
                   : InGame(gameDir, relPath);

        private static void RestoreLoaderDll(string gameDir)
        {
            var dll = InGame(gameDir, LoaderDll);
            var off = dll + Off_;
            try
            {
                if (!File.Exists(off))
                {
                    return;
                }
                if (File.Exists(dll))
                {
                    File.Delete(off);
                    OnStep("old loader DLL deleted");
                }
                else
                {
                    Rename(off, dll);
                }
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                // It counts as missing then, and gets reinstalled
                log.Warn($"Could not rename {off}", exc);
            }
        }

        private static void Rename(string from, string to)
        {
            if (RenameFails?.Invoke(from) ?? false)
            {
                throw new IOException($"Could not rename {from}");
            }
            File.Move(from, to);
            OnStep($"renamed to {Path.GetFileName(to)}");
        }

        private static bool IsProxy(string relPath)
            // Windows drops spaces and dots at the end of a name
            => relPath.TrimEnd(' ', '.').Equals(Proxy, Platform.PathComparison);

        private static string InGame(string gameDir, string relPath)
            => Path.Combine(gameDir, relPath);

        private static string Parked(string gameDir)
            => Path.Combine(gameDir, ParkedPath);

        private static string Key(string gameDir)
            => CKANPathUtils.NormalizePath(Path.GetFullPath(gameDir));

        private static readonly HashSet<string> stuck = new HashSet<string>(Platform.PathComparer);
        private static readonly Dictionary<string, Problem> problems
            = new Dictionary<string, Problem>(Platform.PathComparer);
        private static readonly ILog log = LogManager.GetLogger(typeof(LoaderSwitch));
    }
}
