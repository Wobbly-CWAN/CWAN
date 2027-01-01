using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Transactions;

using log4net;

using CKAN.Configuration;
using CKAN.Games;
using CKAN.IO;
using CKAN.Versioning;

namespace CKAN.Instances
{
    /// <summary>CWAN fork: how a repair of a game modded in place ended</summary>
    public enum RepairOutcome
    {
        /// <summary>An interrupted change was put right</summary>
        PutRight,

        /// <summary>The mods were put back or updated, or nothing was wrong</summary>
        Done,

        /// <summary>The list of mods was lost: the old ones are in the kept folder</summary>
        ListLost,

        /// <summary>The mods are on, but some couldn't be put back</summary>
        ModsFailed,

        /// <summary>The first install of the toolkit still has to happen</summary>
        NotFinished,

        /// <summary>The mods are off</summary>
        Off,

        /// <summary>The mods are on, but the repair stopped before it was through</summary>
        Stopped,
    }

    /// <summary>CWAN fork: what a repair did, and what to tell the player</summary>
    public sealed class RepairResult
    {
        internal RepairResult(RepairOutcome outcome)
        {
            Outcome = outcome;
        }

        public RepairOutcome Outcome { get; }

        /// <summary>Names of the mods that couldn't be put back</summary>
        public IReadOnlyList<string> Failed { get; internal set; } = Array.Empty<string>();

        /// <summary>Why, for <see cref="RepairOutcome.Off"/>, ModsFailed, NotFinished and Stopped</summary>
        public Problem? Reason { get; internal set; }

        /// <summary>Where files of the old mods were moved, null if none were</summary>
        public string? KeptDir { get; internal set; }

        /// <summary>The list was lost and the toolkit still has to be installed</summary>
        public bool ToolkitPending { get; internal set; }

        public bool Ok => Outcome is RepairOutcome.PutRight or RepairOutcome.Done or RepairOutcome.ListLost
                          && !ToolkitPending;

        public string Text
            => Outcome switch
            {
                RepairOutcome.PutRight    => Properties.Resources.XboxRecovered,
                RepairOutcome.Done        => Properties.Resources.XboxRepaired,
                RepairOutcome.ListLost    => ToolkitPending
                                                 ? $"{Properties.Resources.XboxListLost}{Environment.NewLine}{Properties.Resources.XboxRowNotFinished}"
                                                 : Properties.Resources.XboxListLost,
                RepairOutcome.ModsFailed  => string.Format(Properties.Resources.XboxModsNotPutBack,
                                                           string.Join(", ", Failed),
                                                           Reason?.Text ?? ""),
                RepairOutcome.NotFinished => Properties.Resources.XboxRowNotFinished,
                RepairOutcome.Stopped     => Reason?.Text ?? "",
                _                         => Reason?.Code == ProblemCode.T30
                                                 ? Reason.Text
                                                 : new Problem(ProblemCode.T23, reason: Reason).Text,
            };
    }

    /// <summary>
    /// CWAN fork: repair a game modded in place after a change that was cut short, or after
    /// something outside CWAN damaged it. The mods stay off until the end, unless the save
    /// protection is whole. Nothing is deleted: what is in the way goes to the kept folder.
    /// </summary>
    public sealed class InPlaceRecovery
    {
        public InPlaceRecovery(GameInstance          inst,
                               RegistryManager       regMgr,
                               NetModuleCache        cache,
                               IConfiguration        config,
                               IUser                 user,
                               RepositoryDataManager repoData,
                               InPlaceMirror?        mirror      = null,
                               string?               userAgent   = null,
                               CancellationToken     cancelToken = default)
        {
            this.inst        = inst;
            this.regMgr      = regMgr;
            this.cache       = cache;
            this.config      = config;
            this.user        = user;
            this.repoData    = repoData;
            this.mirror      = mirror ?? InPlaceMirror.Default();
            this.userAgent   = userAgent;
            this.cancelToken = cancelToken;
        }

        /// <summary>
        /// Recover from an interrupted change, or put back what is missing or broken
        /// </summary>
        /// <exception cref="InPlaceRefusedKraken">
        /// This folder isn't one that may be repaired; nothing was touched
        /// </exception>
        public RepairResult Run()
        {
            var gameDir = inst.GameDir;
            if (!Directory.Exists(gameDir))
            {
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.T4));
            }
            if (inst.Game is not ICopyBasedGame
                || CopyMetadata.Read(gameDir).State != FolderState.InPlace)
            {
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.T34));
            }
            var journal = ChangeJournal.Read(gameDir);
            if (journal is { Operation: ChangeOperation.Unmod })
            {
                // Never bring back mods that are being removed
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.T24, Problem.Unmodding));
            }
            InPlaceRules.CheckFolder(inst, GuardOperation.Recover);
            // Also around step 1, which has no guard
            using var turn = LoaderGuard.TakeTurn(gameDir);

            // Step 1: the crash may have come before Off, or after the switch went back on
            if (journal != null
                && LoaderSwitch.IsInPlace(gameDir)
                && LoaderGuard.InUse(inst.Game, gameDir) == null
                && LoaderSwitch.TryOn(inst, regMgr.registry, true) == null)
            {
                return new RepairResult(RepairOutcome.PutRight);
            }

            // Step 2
            LoaderGuard guard;
            try
            {
                guard = LoaderGuard.Begin(inst, regMgr, GuardOperation.Recover, mirror, user);
            }
            catch (InPlaceRefusedKraken kraken)
            {
                // Before the first Off the mods may still be on, so don't say they're off
                return kraken.Problem.Code == ProblemCode.R3
                       && LoaderSwitch.State(inst) is LoaderState.On or LoaderState.Interrupted
                       && LoaderSwitch.IsInPlace(gameDir)
                       && LoaderGuard.InUse(inst.Game, gameDir) is Problem inUse
                           ? new RepairResult(RepairOutcome.Stopped) { Reason = inUse }
                           : new RepairResult(RepairOutcome.Off)     { Reason = kraken.Problem };
            }

            var failed         = new List<(string name, Problem? reason)>();
            var registryLost   = false;
            var toolkitPending = false;
            Problem? stopped   = null;
            string?  keptDir   = null;
            using (guard)
            {
                try
                {
                    var current = ChangeJournal.Read(gameDir) ?? journal;
                    registryLost = current?.RegistryLost ?? false;
                    var id = CopyMetadata.LoadActive(gameDir)!.Id;
                    var kept = new Lazy<string>(() => mirror.NewKeptDir(id));
                    var putBack = new List<string>();
                    try
                    {
                        // Step 3. Until step 4 is through, half a mod may be in the game
                        guard.StayOff = true;
                        MoveLeftovers(current?.HandAdded, current?.HandAddedPacks,
                                      registryLost, kept, putBack);
                        // Step 4
                        var protectionBroken = LoaderSwitch.Verify(inst, regMgr.registry, true) != null;
                        var broken = BrokenMods(kept);
                        guard.StayOff = false;
                        // Step 5
                        if (protectionBroken)
                        {
                            RepairProtection();
                        }
                        // Step 6
                        RepairMods(broken, failed);
                        // Step 7
                        InstallPending();
                    }
                    finally
                    {
                        if (kept.IsValueCreated)
                        {
                            keptDir = kept.Value;
                            PutBack(kept.Value, putBack);
                        }
                    }
                    guard.Complete();
                }
                catch (Exception exc)
                {
                    log.Warn($"Could not repair {gameDir}", exc);
                    stopped = ReasonFor(exc) ?? new Problem(ProblemCode.R9);
                    LoaderSwitch.Remember(gameDir, stopped);
                }
            }

            // Step 8
            var state = LoaderSwitch.State(inst);
            if (stopped != null)
            {
                // Closing a game without mods forgets it, together with the journal
                LoaderSwitch.Remember(gameDir, stopped);
            }
            toolkitPending = state == LoaderState.NotFinished;
            var off = state is not (LoaderState.On or LoaderState.NoMods or LoaderState.NotFinished);
            var result = off
                             ? new RepairResult(RepairOutcome.Off)
                               {
                                   Reason = InPlaceHealth.Reason(inst, regMgr.registry),
                               }
                       : registryLost
                             ? new RepairResult(RepairOutcome.ListLost) { ToolkitPending = toolkitPending }
                       : toolkitPending
                             ? new RepairResult(RepairOutcome.NotFinished) { Reason = stopped }
                       : failed.Count > 0
                             ? new RepairResult(RepairOutcome.ModsFailed)
                               {
                                   Failed = failed.Select(f => f.name).ToArray(),
                                   Reason = failed[0].reason,
                               }
                       : stopped != null
                             ? new RepairResult(RepairOutcome.Stopped) { Reason = stopped }
                       : new RepairResult(journal != null ? RepairOutcome.PutRight : RepairOutcome.Done);
            result.KeptDir = keptDir;
            return result;
        }

        /// <summary>
        /// Files the registry doesn't own where CKAN would stop on them: leftovers of the
        /// interrupted change. The player's own mods stay.
        /// </summary>
        /// <param name="handAdded">What the player had added before the change, null if unknown</param>
        /// <param name="handAddedPacks">The same for the files in CWAN/scripts</param>
        /// <param name="registryLost">Nothing is owned then, so nothing stays or goes back</param>
        /// <param name="kept">Where the files go</param>
        /// <param name="putBack">Filled with the mods that may be the player's</param>
        private void MoveLeftovers(IReadOnlyCollection<string>? handAdded,
                                   IReadOnlyCollection<string>? handAddedPacks,
                                   bool                         registryLost,
                                   Lazy<string>                 kept,
                                   List<string>                 putBack)
        {
            var gameDir = inst.GameDir;
            var reg     = regMgr.registry;
            bool unowned(string rel) => reg.FileOwner(rel) == null;

            var files = new string[] { "doorstop_config.ini", ".doorstop_version" }
                            .Where(f => File.Exists(Path.Combine(gameDir, f)) && unowned(f))
                            .ToList();
            if (File.Exists(Path.Combine(gameDir, LoaderSwitch.ParkedPath))
                && unowned(LoaderSwitch.Proxy))
            {
                files.Add(LoaderSwitch.ParkedPath);
            }
            files.AddRange(new string[] { "BepInEx/core", "dotnet" }
                               .SelectMany(d => FilesBelow(gameDir, d))
                               .Where(unowned));
            var hand = new HashSet<string>(handAdded ?? Array.Empty<string>(), Platform.PathComparer);
            var plugins = new string[] { "BepInEx/plugins", "BepInEx/patchers" }
                              .SelectMany(d => FilesBelow(gameDir, d))
                              .Where(f => unowned(f) && (registryLost || !hand.Contains(f)))
                              .ToArray();
            if (handAdded == null && !registryLost)
            {
                putBack.AddRange(plugins);
            }
            files.AddRange(plugins);
            // If it isn't known what was the player's, CWAN/scripts isn't touched
            if (handAddedPacks != null && !registryLost)
            {
                var mine = new HashSet<string>(handAddedPacks, Platform.PathComparer);
                files.AddRange(InPlaceModding.LoosePackFiles(gameDir, reg)
                                             .Where(f => !mine.Contains(f)));
            }
            // The loader's settings file is left alone, unless no installed loader owns it
            // and one is still to be installed: the installer would stop on it
            if (CopyMetadata.LoadActive(gameDir) is { PendingToolkitInstall: true }
                && File.Exists(Path.Combine(gameDir, LoaderSettings.Cfg))
                && unowned(LoaderSettings.Cfg))
            {
                if (registryLost)
                {
                    LoaderSettings.SetAsideUnowned(gameDir);
                }
                files.Add(LoaderSettings.Cfg);
            }
            if (files.Count > 0)
            {
                InPlaceModding.KeepAside(gameDir, files, kept.Value);
            }
        }

        /// <summary>Move back what may be the player's and is in nobody's way</summary>
        private void PutBack(string keptDir, IEnumerable<string> files)
        {
            foreach (var rel in files)
            {
                var from = Path.Combine(keptDir, rel);
                var to   = Path.Combine(inst.GameDir, rel);
                if (File.Exists(from) && !File.Exists(to))
                {
                    InPlaceModding.KeepAside(keptDir, new string[] { rel }, inst.GameDir);
                }
            }
        }

        /// <summary>
        /// The mods other than the toolkit and loader that aren't as they were installed.
        /// What is left of one is moved aside, so half of it is never loaded, and it is
        /// found again until it is repaired or removed.
        /// </summary>
        private List<InstalledModule> BrokenMods(Lazy<string> kept)
        {
            var gameDir    = inst.GameDir;
            var reg        = regMgr.registry;
            var protection = LoaderSwitch.ProtectionModules(inst, reg);
            var record     = ProtectionRecord.Read(gameDir);
            var broken     = new List<InstalledModule>();
            foreach (var module in reg.InstalledModules
                                      .Where(m => !m.Module.IsDLC && !protection.Contains(m))
                                      .OrderBy(m => m.identifier, StringComparer.Ordinal))
            {
                var files = module.Files
                                  .Where(p => !p.StartsWith("BepInEx/config/", Platform.PathComparison)
                                              && !Directory.Exists(Path.Combine(gameDir, p)))
                                  .ToArray();
                if (record?.Find(module.identifier) is RecordedModule entry
                    && entry.Matches(module)
                    && AsRecorded(gameDir, files, entry))
                {
                    continue;
                }
                broken.Add(module);
                var left = files.Where(p => File.Exists(Path.Combine(gameDir, p))).ToArray();
                if (left.Length > 0)
                {
                    InPlaceModding.KeepAside(gameDir, left, kept.Value);
                }
            }
            return broken;
        }

        private static bool AsRecorded(string gameDir, string[] files, RecordedModule entry)
        {
            var recorded = entry.Files.ToDictionary(f => f.Path, f => f, Platform.PathComparer);
            return files.All(p => recorded.TryGetValue(p, out RecordedFile? f)
                                  && new FileInfo(Path.Combine(gameDir, p)) is { Exists: true } info
                                  && info.Length == f.Size
                                  && SafeFile.Sha256(info.FullName) == f.Sha256)
                   && entry.Files.All(f => File.Exists(Path.Combine(gameDir, f.Path)));
        }

        /// <summary>Install the toolkit and loader again, together</summary>
        private void RepairProtection()
        {
            var reg = regMgr.registry;
            var (identifier, minVersion) = ((ICopyBasedGame)inst.Game).RequiredMod(inst.GameDir);
            var protection = LoaderSwitch.ProtectionModules(inst, reg);
            CkanModule[] modules;
            if (reg.InstalledModule(identifier) is InstalledModule toolkit
                && toolkit.Module.version.CompareTo(minVersion) >= 0)
            {
                modules = protection.Select(m => m.Module).ToArray();
            }
            else if (protection.Length == 0 && CopyMetadata.LoadActive(inst.GameDir)!.PendingToolkitInstall)
            {
                // The first install does this
                return;
            }
            else
            {
                var wanted = Toolkit();
                modules = protection.Where(m => m.identifier != identifier
                                                && (wanted.depends?.Any(d => d.MatchesAny(new CkanModule[] { m.Module },
                                                                                          null, null))
                                                    ?? false))
                                    .Select(m => m.Module)
                                    .Prepend(wanted)
                                    .ToArray();
            }
            Upgrade(modules);
        }

        /// <summary>Each broken mod by itself, so one that fails doesn't stop the others</summary>
        private void RepairMods(List<InstalledModule>          broken,
                                List<(string name, Problem?)> failed)
        {
            var waiting   = broken.ToList();
            var cancelled = false;
            while (waiting.Count > 0)
            {
                // Dependencies first
                var next = waiting.FirstOrDefault(
                               m => !(m.Module.depends?.Any(d => waiting.Any(
                                          o => o != m && d.MatchesAny(new CkanModule[] { o.Module }, null, null)))
                                      ?? false))
                           ?? waiting[0];
                waiting.Remove(next);
                if (cancelled)
                {
                    failed.Add((next.Module.name, null));
                    continue;
                }
                try
                {
                    Upgrade(new CkanModule[] { next.Module });
                }
                catch (Exception exc)
                {
                    log.Warn($"Could not put {next.identifier} back", exc);
                    var reason = ReasonFor(exc);
                    cancelled = reason == null;
                    failed.Add((next.Module.name, reason));
                }
            }
        }

        private void InstallPending()
        {
            if (CopyMetadata.LoadActive(inst.GameDir) is not { PendingToolkitInstall: true })
            {
                return;
            }
            if (!CopyToolkit.Installed(inst, regMgr.registry))
            {
                // Throws if there is none
                Toolkit();
            }
            CopyToolkit.Install(inst, regMgr, cache, config, user, null, userAgent);
        }

        /// <summary>The toolkit release to install, after a look at the catalog if needed</summary>
        private CkanModule Toolkit()
        {
            if (CopyToolkit.Module(inst, regMgr.registry) is CkanModule found)
            {
                return found;
            }
            try
            {
                repoData.Update(regMgr.registry.Repositories.Values.ToArray(), inst.Game, false,
                                new NetAsyncDownloader(user, () => null, userAgent, cancelToken),
                                user, userAgent);
            }
            catch (Exception exc) when (exc is not CancelledActionKraken)
            {
                log.Warn("Could not refresh the catalog", exc);
                throw new InPlaceRefusedKraken(new Problem(ProblemCode.R1));
            }
            return CopyToolkit.Module(inst, regMgr.registry)
                   ?? throw new InPlaceRefusedKraken(new Problem(ProblemCode.R7));
        }

        private void Upgrade(CkanModule[] modules)
        {
            HashSet<string>? possibleConfigOnlyDirs = null;
            new ModuleInstaller(inst, cache, config, user, cancelToken)
                .Upgrade(modules,
                         new NetAsyncModulesDownloader(user, cache, userAgent, cancelToken),
                         ref possibleConfigOnlyDirs,
                         regMgr,
                         ConfirmPrompt: false);
        }

        /// <summary>Why a step of a repair failed, null if the player cancelled it</summary>
        internal static Problem? ReasonFor(Exception exc)
        {
            switch (exc)
            {
                case AggregateException { InnerException: Exception inner }:
                    return ReasonFor(inner);
                case TransactionException { InnerException: Exception inner }:
                    return ReasonFor(inner);
                case InPlaceRefusedKraken refused:
                    return refused.Problem;
                case CancelledActionKraken:
                    return null;
                case NotEnoughSpaceKraken space:
                    return new Problem(ProblemCode.R2, CkanModule.FmtSize(space.bytesToStore));
                case FailedToDeleteFilesKraken:
                    return new Problem(ProblemCode.R3);
                case ModuleDownloadErrorsKraken downloads when downloads.Exceptions.Count > 0:
                    var (module, error) = (downloads.Exceptions[0].Key, downloads.Exceptions[0].Value);
                    return Gone(error) ? new Problem(ProblemCode.R5, module.name)
                                       : new Problem(ProblemCode.R1);
                case InvalidModuleFileKraken invalid:
                    return new Problem(ProblemCode.R5, invalid.module.name);
                case DownloadErrorsKraken downloads:
                    return downloads.Exceptions.FirstOrDefault() is { Value: Exception first } pair
                           && Gone(first)
                               ? new Problem(ProblemCode.R5, pair.Key.urls.FirstOrDefault()?.ToString())
                               : new Problem(ProblemCode.R1);
                case RequestThrottledKraken:
                case WebException:
                    return new Problem(ProblemCode.R1);
                case UnauthorizedAccessException:
                    return new Problem(ProblemCode.R4);
                // ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION
                case IOException io when (io.HResult & 0xffff) is 0x20 or 0x21:
                    return new Problem(ProblemCode.R3);
                // ERROR_HANDLE_DISK_FULL, ERROR_DISK_FULL
                case IOException io when (io.HResult & 0xffff) is 0x27 or 0x70:
                    return new Problem(ProblemCode.R2, "1 MiB");
                default:
                    return new Problem(ProblemCode.R6, exc.Message);
            }
        }

        /// <summary>The server said there is no such file, or it sent the wrong one</summary>
        private static bool Gone(Exception exc)
            => exc is InvalidModuleFileKraken
               || exc is WebException { Response: HttpWebResponse
                                                  {
                                                      StatusCode: HttpStatusCode.NotFound
                                                                  or HttpStatusCode.Gone
                                                  } };

        /// <summary>The files below a folder, none behind a link or junction</summary>
        private static IEnumerable<string> FilesBelow(string gameDir, string rel)
        {
            var parts = rel.Split('/');
            if (Enumerable.Range(1, parts.Length)
                          .Select(n => new DirectoryInfo(Path.Combine(gameDir, string.Join("/", parts.Take(n)))))
                          .Any(d => !d.Exists || d.Attributes.HasFlag(FileAttributes.ReparsePoint)))
            {
                return Enumerable.Empty<string>();
            }
            var dir = new DirectoryInfo(Path.Combine(gameDir, rel));
            return dir.EnumerateFiles()
                      .Select(f => $"{rel}/{f.Name}")
                      .Concat(dir.EnumerateDirectories()
                                 .SelectMany(sub => FilesBelow(gameDir, $"{rel}/{sub.Name}")))
                      .ToArray();
        }

        private readonly GameInstance          inst;
        private readonly RegistryManager       regMgr;
        private readonly NetModuleCache        cache;
        private readonly IConfiguration        config;
        private readonly IUser                 user;
        private readonly RepositoryDataManager repoData;
        private readonly InPlaceMirror         mirror;
        private readonly string?               userAgent;
        private readonly CancellationToken     cancelToken;

        private static readonly ILog log = LogManager.GetLogger(typeof(InPlaceRecovery));
    }
}
