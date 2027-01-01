using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics.CodeAnalysis;

using CommandLine;
using CommandLine.Text;
using log4net;

using System.IO;
using System.Threading;

using Autofac;

using CKAN.Versioning;
using CKAN.Games;
using CKAN.Instances;
using CKAN.IO;
using CKAN.Games.KerbalSpaceProgram.DLC;

namespace CKAN.CmdLine
{
    [ExcludeFromCodeCoverage]
    internal class InstanceSubOptions : VerbCommandOptions
    {
        [VerbOption("list",    HelpText = "List game instances")]
        public ListInstancesOptions? ListOptions { get; set; }

        [VerbOption("add",     HelpText = "Add a game instance")]
        public AddOptions?     AddOptions     { get; set; }

        [VerbOption("clone",   HelpText = "Clone an existing game instance")]
        public CloneOptions?   CloneOptions   { get; set; }

        [VerbOption("rename",  HelpText = "Rename a game instance")]
        public RenameOptions?  RenameOptions  { get; set; }

        [VerbOption("forget",  HelpText = "Forget a game instance")]
        public ForgetOptions?  ForgetOptions  { get; set; }

        [VerbOption("default", HelpText = "Set the default game instance")]
        public DefaultOptions? DefaultOptions { get; set; }

        [VerbOption("fake",    HelpText = "Fake a game instance")]
        public FakeOptions?    FakeOptions    { get; set; }

        [VerbOption("sources", HelpText = "List the base games that modded instances are made from")]
        public SourcesOptions? SourcesOptions { get; set; }

        [VerbOption("copy",    HelpText = "Create a modded instance, a copy of a base game")]
        public CopyOptions?    CopyOptions    { get; set; }

        [VerbOption("upgrade", HelpText = "Upgrade a modded instance to its base game's version")]
        public CopyUpgradeOptions? CopyUpgradeOptions { get; set; }

        [VerbOption("rollback", HelpText = "Roll a modded instance back to its previous game version")]
        public RollbackOptions? RollbackOptions { get; set; }

        [VerbOption("shortcuts", HelpText = "Add desktop and menu shortcuts that start a modded instance")]
        public ShortcutsOptions? ShortcutsOptions { get; set; }

        [VerbOption("mod-in-place", HelpText = "Turn mods on in the Xbox app's game itself")]
        public ModInPlaceOptions? ModInPlaceOptions { get; set; }

        [VerbOption("unmod",   HelpText = "Remove all mods from a game modded in its own folder")]
        public UnmodOptions? UnmodOptions { get; set; }

        [VerbOption("repair",  HelpText = "Put right the mods of a game modded in its own folder")]
        public RepairOptions? RepairOptions { get; set; }

        [HelpVerbOption]
        public string GetUsage(string verb)
        {
            var ht = HelpText.AutoBuild(this, verb);
            foreach (var h in GetHelp(verb))
            {
                ht.AddPreOptionsLine(h);
            }
            return ht;
        }

        [ExcludeFromCodeCoverage]
        public static IEnumerable<string> GetHelp(string verb)
        {
            // Add a usage prefix line
            yield return " ";
            if (string.IsNullOrEmpty(verb))
            {
                yield return $"cwan instance - {Properties.Resources.InstanceHelpSummary}";
                yield return $"{Properties.Resources.Usage}: cwan instance <{Properties.Resources.Command}> [{Properties.Resources.Options}]";
            }
            else
            {
                yield return "instance " + verb + " - " + GetDescription(typeof(InstanceSubOptions), verb);
                switch (verb)
                {
                    // First the commands with three string arguments
                    case "fake":
                        yield return $"{Properties.Resources.Usage}: cwan instance {verb} [{Properties.Resources.Options}] name path version [--game KSP|KSP2|WobblyLife] [--MakingHistory <version>] [--BreakingGround <version>]";
                        break;

                    case "clone":
                        yield return $"{Properties.Resources.Usage}: cwan instance {verb} [{Properties.Resources.Options}] instanceNameOrPath newname newpath";
                        break;

                    case "copy":
                        yield return $"{Properties.Resources.Usage}: cwan instance {verb} [--from <source path> | --version <game version>] [--no-toolkit] [--no-shortcuts] name [path]";
                        break;
                    case "mod-in-place":
                        yield return $"{Properties.Resources.Usage}: cwan instance {verb} [--from <game folder>] [name]";
                        break;
                    case "unmod":
                        yield return $"{Properties.Resources.Usage}: cwan instance {verb} name";
                        break;
                    case "repair":
                        yield return $"{Properties.Resources.Usage}: cwan instance {verb} [name]";
                        break;
                    case "shortcuts":
                        yield return $"{Properties.Resources.Usage}: cwan instance {verb} name";
                        break;
                    case "upgrade":
                        yield return $"{Properties.Resources.Usage}: cwan instance {verb} [--finish|--undo] name";
                        break;
                    case "rollback":
                        yield return $"{Properties.Resources.Usage}: cwan instance {verb} [--saves pre-upgrade|current] name";
                        break;

                    // Second the commands with two string arguments
                    case "add":
                        yield return $"{Properties.Resources.Usage}: cwan instance {verb} [{Properties.Resources.Options}] name url";
                        break;
                    case "rename":
                        yield return $"{Properties.Resources.Usage}: cwan instance {verb} [{Properties.Resources.Options}] oldname newname";
                        break;

                    // Now the commands with one string argument
                    case "remove":
                    case "forget":
                    case "use":
                    case "default":
                        yield return $"{Properties.Resources.Usage}: cwan instance {verb} [{Properties.Resources.Options}] name";
                        break;

                    // Now the commands with only --flag type options
                    case "list":
                    default:
                        yield return $"{Properties.Resources.Usage}: cwan instance {verb} [{Properties.Resources.Options}]";
                        break;

                }
            }
        }
    }

    internal class ListInstancesOptions : CommonOptions { }

    internal class SourcesOptions : CommonOptions { }

    internal class CopyUpgradeOptions : CommonOptions
    {
        [Option("finish", DefaultValue = false, HelpText = "Finish an interrupted upgrade or rollback")]
        public bool finish { get; set; }

        [Option("undo", DefaultValue = false, HelpText = "Undo an interrupted upgrade or rollback")]
        public bool undo { get; set; }

        [Option("allow-unsupported", DefaultValue = false, HelpText = "Go on even if Modding Toolkit doesn't support the new game version yet")]
        public bool allowUnsupported { get; set; }

        [GameInstances]
        [ValueOption(0)] public string? name { get; set; }
    }

    internal class ModInPlaceOptions : CommonOptions
    {
        [Option("from", HelpText = "Folder of the Xbox game (default: the only one)")]
        public string? from { get; set; }

        [ValueOption(0)] public string? name { get; set; }
    }

    internal class UnmodOptions : CommonOptions
    {
        [GameInstances]
        [ValueOption(0)] public string? name { get; set; }
    }

    internal class RepairOptions : CommonOptions
    {
        [ValueOption(0)] public string? name { get; set; }
    }

    internal class ShortcutsOptions : CommonOptions
    {
        [GameInstances]
        [ValueOption(0)] public string? name { get; set; }
    }

    internal class RollbackOptions : CommonOptions
    {
        [Option("saves", DefaultValue = "pre-upgrade", HelpText = "Saves to use: pre-upgrade (the default) or current")]
        public string? saves { get; set; }

        [Option("allow-unsupported", DefaultValue = false, HelpText = "Go on even if Modding Toolkit doesn't support the new game version yet")]
        public bool allowUnsupported { get; set; }

        [GameInstances]
        [ValueOption(0)] public string? name { get; set; }
    }

    internal class CopyOptions : CommonOptions
    {
        [Option("from", HelpText = "Folder of the base game to copy (default: the only one, or Steam's)")]
        public string? from { get; set; }

        [Option("no-toolkit", DefaultValue = false, HelpText = "Don't refresh the catalog and install ModdingToolkit into the copy")]
        public bool noToolkit { get; set; }

        [Option("version", HelpText = "Download this older game version from Steam instead (QR code login)")]
        public string? version { get; set; }

        [Option("no-shortcuts", DefaultValue = false, HelpText = "Don't add desktop and menu shortcuts that start the copy")]
        public bool noShortcuts { get; set; }

        [ValueOption(0)] public string? name { get; set; }
        [ValueOption(1)] public string? path { get; set; }
    }

    internal class AddOptions : CommonOptions
    {
        [ValueOption(0)] public string? name { get; set; }
        [ValueOption(1)] public string? path { get; set; }
    }

    internal class CloneOptions : CommonOptions
    {
        [Option("share-stock", DefaultValue = false, HelpText = "Use junction points (Windows) or symbolic links (Unix) for stock dirs instead of copying")]
        public bool shareStock { get; set; }

        [ValueOption(0)] public string? nameOrPath { get; set; }
        [ValueOption(1)] public string? new_name { get; set; }
        [ValueOption(2)] public string? new_path { get; set; }
    }

    internal class RenameOptions : CommonOptions
    {
        [GameInstances]
        [ValueOption(0)] public string? old_name { get; set; }
        [ValueOption(1)] public string? new_name { get; set; }
    }

    internal class ForgetOptions : CommonOptions
    {
        [GameInstances]
        [ValueOption(0)] public string? name { get; set; }
    }

    internal class DefaultOptions : CommonOptions
    {
        [GameInstances]
        [ValueOption(0)] public string? name { get; set; }
    }

    internal class FakeOptions : CommonOptions
    {
        [ValueOption(0)] public string? name { get; set; }
        [ValueOption(1)] public string? path { get; set; }
        [ValueOption(2)] public string? version { get; set; }

        [Option("game", DefaultValue = "KSP", HelpText = "The game of the instance to be faked: KSP, KSP2, or WobblyLife")]
        public string? gameId { get; set; }

        [Option("MakingHistory", DefaultValue = "none", HelpText = "The version of the Making History DLC to be faked.")]
        public string? makingHistoryVersion { get; set; }
        [Option("BreakingGround", DefaultValue = "none", HelpText = "The version of the Breaking Ground DLC to be faked.")]
        public string? breakingGroundVersion { get; set; }

        [Option("set-default", DefaultValue = false, HelpText = "Set the new instance as the default one.")]
        public bool setDefault { get; set; }
    }

    public class GameInstance : ISubCommand
    {
        public GameInstance(GameInstanceManager manager,
                            IUser               user)
        {
            Manager = manager;
            this.user = user;
        }

        // This is required by ISubCommand
        public int RunSubCommand(CommonOptions?    opts,
                                 SubCommandOptions unparsed)
        {
            string[] args = unparsed.options.ToArray();

            #region Aliases

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "use":
                        args[i] = "default";
                        break;

                    default:
                        break;
                }
            }

            #endregion

            int exitCode = Exit.OK;
            // Parse and process our sub-verbs
            Parser.Default.ParseArgumentsStrict(args, new InstanceSubOptions(), (option, suboptions) =>
            {
                // ParseArgumentsStrict calls us unconditionally, even with bad arguments
                if (!string.IsNullOrEmpty(option) && suboptions != null)
                {
                    CommonOptions options = (CommonOptions)suboptions;
                    options.Merge(opts);
                    exitCode = options.Handle(Manager, user);
                    if (exitCode == Exit.OK)
                    {
                        exitCode = suboptions switch
                        {
                            ListInstancesOptions => ListInstances(),
                            AddOptions     opts  => AddInstance(opts),
                            CloneOptions   opts  => CloneInstance(opts),
                            RenameOptions  opts  => RenameInstance(opts),
                            ForgetOptions  opts  => ForgetInstance(opts),
                            DefaultOptions opts  => SetDefaultInstance(opts),
                            FakeOptions    opts  => FakeNewGameInstance(opts),
                            SourcesOptions       => ListSources(),
                            CopyOptions    opts  => CopyFromSource(opts),
                            CopyUpgradeOptions opts => UpgradeCopy(opts),
                            RollbackOptions opts => RollbackCopy(opts),
                            ShortcutsOptions opts => AddShortcuts(opts),
                            ModInPlaceOptions opts => ModInPlace(opts),
                            UnmodOptions   opts  => Unmod(opts),
                            RepairOptions  opts  => Repair(opts),
                            // The parser makes this case impossible,
                            // but the compiler doesn't know that
                            _                    => UnknownCommand(option),
                        };
                    }
                }
            }, () => { exitCode = MainClass.AfterHelp(user); });
            return exitCode;
        }

        private readonly IUser               user;
        private readonly GameInstanceManager Manager;

        #region option functions

        private int ListSources()
        {
            var sources = Manager.FindSources();
            if (sources.Count == 0)
            {
                user.RaiseMessage("{0}", Properties.Resources.InstanceSourcesNone);
                return Exit.OK;
            }
            var copies = Manager.Instances.Values
                                .Select(i => (inst: i, meta: CopyMetadata.LoadActive(i.GameDir)))
                                .Where(t => t.meta != null)
                                .ToList();
            foreach (var src in sources)
            {
                user.RaiseMessage(Properties.Resources.InstanceSourcesLine,
                                  src.Kind, src.VersionDescription,
                                  Platform.FormatPath(src.GameDir));
                if (src.SteamManifest != null)
                {
                    user.RaiseMessage(Properties.Resources.InstanceSourcesManifest,
                                      src.Game.SteamDepotId, src.SteamManifest);
                }
                foreach (var (inst, _) in copies.Where(t => t.meta!.InPlace && src.IsAt(t.inst.GameDir)))
                {
                    user.RaiseMessage(Properties.Resources.InstanceSourcesInPlaceLine, inst.Name);
                }
                foreach (var (inst, meta) in copies.Where(t => t.meta!.SourcePath != null
                                                               && src.IsAt(t.meta.SourcePath)))
                {
                    user.RaiseMessage(Properties.Resources.InstanceSourcesCopyLine,
                                      inst.Name,
                                      GameSource.DescribeVersion(meta!.Version, meta.BuildHash),
                                      Platform.FormatPath(inst.GameDir));
                }
            }
            return Exit.OK;
        }

        /// <summary>
        /// CWAN fork: turn mods on in the game itself. The toolkit is left pending: it may
        /// only be installed once the installer keeps the mods off while it writes.
        /// </summary>
        private int ModInPlace(ModInPlaceOptions options)
        {
            var sources = Manager.FindSources()
                                 .Where(InPlaceModding.CanModInPlace)
                                 .Where(s => options.from == null || s.IsAt(options.from))
                                 .ToArray();
            if (sources.Length != 1)
            {
                user.RaiseError("{0}", sources.Length == 0
                                           ? Properties.Resources.InstanceModInPlaceNoGame
                                           : Properties.Resources.InstanceModInPlacePickGame);
                return Exit.BADOPT;
            }
            var source   = sources[0];
            if (CopyMetadata.LoadActive(source.GameDir) == null
                && !user.RaiseYesNoDialog(Properties.Resources.InstanceModInPlaceConfirm))
            {
                return Exit.ERROR;
            }
            var repoData = ServiceLocator.Container.Resolve<RepositoryDataManager>();
            var modding  = new InPlaceModding(Manager, repoData);
            try
            {
                if (modding.Prepare(source, user, options.NetUserAgent) is Kraken failed)
                {
                    user.RaiseError("{0}", failed.Message);
                }
                var inst = modding.Enable(source, options.name);
                return InstallInPlaceToolkit(inst, repoData);
            }
            catch (CancelledActionKraken)
            {
                return Exit.ERROR;
            }
            catch (Kraken k)
            {
                user.RaiseError("{0}", k.Message);
                return Exit.ERROR;
            }
            catch (IOException exc)
            {
                user.RaiseError("{0}", exc.Message);
                return Exit.ERROR;
            }
            catch (UnauthorizedAccessException exc)
            {
                user.RaiseError("{0}", exc.Message);
                return Exit.ERROR;
            }
        }

        private int Unmod(UnmodOptions options)
        {
            if (options.name == null || !Manager.Instances.TryGetValue(options.name, out CKAN.GameInstance? inst))
            {
                user.RaiseError(Properties.Resources.InstanceNotFound, options.name ?? "");
                PrintUsage("unmod");
                return Exit.BADOPT;
            }
            var repoData = ServiceLocator.Container.Resolve<RepositoryDataManager>();
            try
            {
                var result = new InPlaceModding(Manager, repoData).Unmod(inst);
                user.RaiseMessage("{0}", Properties.Resources.InstanceUnmodDone);
                if (result.PackFolders.Count > 0)
                {
                    user.RaiseMessage(CKAN.Properties.Resources.XboxUnmodPacks,
                                      string.Join(", ", result.PackFolders));
                }
                if (result.Extras.Count > 0)
                {
                    user.RaiseMessage(Properties.Resources.InstanceUnmodExtras, result.Extras.Count);
                    foreach (var file in result.Extras)
                    {
                        user.RaiseMessage(" * {0}", file);
                    }
                }
                return Exit.OK;
            }
            catch (CancelledActionKraken)
            {
                return Exit.ERROR;
            }
            catch (Kraken k)
            {
                user.RaiseError("{0}", k.Message);
                return Exit.ERROR;
            }
        }

        private int Repair(RepairOptions options)
        {
            CKAN.GameInstance? inst;
            if (options.name != null)
            {
                if (!Manager.Instances.TryGetValue(options.name, out inst))
                {
                    user.RaiseError(Properties.Resources.InstanceNotFound, options.name);
                    PrintUsage("repair");
                    return Exit.BADOPT;
                }
            }
            else
            {
                var modded = Manager.Instances.Values
                                    .Where(i => CopyMetadata.IsInPlaceGame(i.GameDir))
                                    .ToArray();
                if (modded.Length != 1)
                {
                    user.RaiseError("{0}", Properties.Resources.InstanceRepairPickGame);
                    return Exit.BADOPT;
                }
                inst = modded[0];
            }
            return RepairInPlace(inst, ServiceLocator.Container.Resolve<RepositoryDataManager>(),
                                 options.NetUserAgent);
        }

        internal int RepairInPlace(CKAN.GameInstance     inst,
                                   RepositoryDataManager repoData,
                                   string?               userAgent = null)
        {
            if (Manager.Cache == null)
            {
                return Exit.ERROR;
            }
            try
            {
                // Before the registry is opened, which writes into the folder
                if (!CopyMetadata.IsInPlaceGame(inst.GameDir))
                {
                    throw new InPlaceRefusedKraken(new Problem(Directory.Exists(inst.GameDir)
                                                                   ? ProblemCode.T34
                                                                   : ProblemCode.T4));
                }
                var regMgr = RegistryManager.Instance(inst, repoData, headless: user.Headless);
                var result = new InPlaceRecovery(inst, regMgr, Manager.Cache, Manager.Configuration,
                                                 user, repoData, userAgent: userAgent)
                                 .Run();
                if (result.Ok)
                {
                    user.RaiseMessage("{0}", result.Text);
                }
                else
                {
                    user.RaiseError("{0}", result.Text);
                }
                if (result.KeptDir != null)
                {
                    user.RaiseMessage(Properties.Resources.InstanceRepairKept,
                                      Platform.FormatPath(result.KeptDir));
                }
                if (result.Outcome is RepairOutcome.Off or RepairOutcome.NotFinished)
                {
                    user.RaiseError("{0}", Properties.Resources.InstanceRepairHint);
                }
                return result.Ok ? Exit.OK : Exit.ERROR;
            }
            catch (RegistryInUseKraken)
            {
                user.RaiseError("{0}", new Problem(ProblemCode.T25).Text);
                return Exit.ERROR;
            }
            catch (InPlaceRefusedKraken kraken)
            {
                return InPlaceRefusal.Report(user, kraken);
            }
            catch (Exception exc) when (exc is Kraken or IOException or UnauthorizedAccessException)
            {
                user.RaiseError("{0}", exc.Message);
                return Exit.ERROR;
            }
        }

        private int CopyFromSource(CopyOptions options)
        {
            if (options.name == null)
            {
                user.RaiseError(Properties.Resources.ArgumentMissing);
                PrintUsage("copy");
                return Exit.BADOPT;
            }
            var sources = Manager.FindSources();
            GameSource? source;
            if (options.from != null)
            {
                source = sources.FirstOrDefault(s => s.IsAt(options.from))
                         ?? Utilities.DefaultIfThrows(() => Manager.AddSource(options.from));
                if (source == null)
                {
                    user.RaiseError(Properties.Resources.InstanceCopyNoSourceAt,
                                    Platform.FormatPath(options.from));
                    return Exit.BADOPT;
                }
            }
            else
            {
                source = sources.FirstOrDefault(s => s.Kind == GameSourceKind.Steam)
                         ?? (sources.Count == 1 ? sources[0] : null);
                if (source == null)
                {
                    user.RaiseError("{0}", Properties.Resources.InstanceCopyPickSource);
                    return Exit.BADOPT;
                }
            }
            var path = options.path ?? GameInstanceManager.DefaultCopyPath(GameInstanceManager.DefaultCopyFolder(source),
                                                                           options.name);
            if (options.version != null)
            {
                return CopyFromSteamDepot(options, source, path);
            }
            user.RaiseMessage(Properties.Resources.InstanceCopyNotice,
                              source.VersionDescription,
                              Platform.FormatPath(source.GameDir),
                              Platform.FormatPath(path),
                              CkanModule.FmtSize(GameInstanceManager.CopySize(source)));
            int lastPercent = -1;
            CKAN.GameInstance inst;
            try
            {
                inst = Manager.CopyFromSource(source, options.name, path,
                                              new ProgressImmediate<CopyProgress>(p =>
                                              {
                                                  if (p.Percent != lastPercent)
                                                  {
                                                      lastPercent = p.Percent;
                                                      user.RaiseProgress(Properties.Resources.InstanceCopyProgress,
                                                                         p.Percent);
                                                  }
                                              }),
                                              CancellationToken.None);
            }
            catch (Kraken k)
            {
                user.RaiseError("{0}", k.Message);
                return Exit.ERROR;
            }
            catch (IOException exc)
            {
                user.RaiseError("{0}", exc.Message);
                return Exit.ERROR;
            }
            user.RaiseMessage(Properties.Resources.InstanceCopyDone, inst.Name,
                              Platform.FormatPath(inst.GameDir));
            if (!options.noShortcuts)
            {
                AddShortcuts(inst);
            }
            if (!options.noToolkit)
            {
                return InstallToolkit(inst, options.NetUserAgent);
            }
            return Exit.OK;
        }

        /// <summary>
        /// CWAN fork (D32): a copy of an older build, downloaded from Steam by DepotDownloader
        /// </summary>
        private int CopyFromSteamDepot(CopyOptions options, GameSource source, string path)
        {
            if (source.Kind != GameSourceKind.Steam)
            {
                user.RaiseError("{0}", Properties.Resources.InstanceCopyDepotNeedsSteam);
                return Exit.BADOPT;
            }
            var offered = SteamDepots.Offered(SteamDepots.Load(source.Game, options.NetUserAgent), source.Game);
            if (offered.FirstOrDefault(b => b.Version == options.version) is not SteamDepotBuild build)
            {
                user.RaiseError(Properties.Resources.InstanceCopyNoSuchVersion, options.version ?? "",
                                offered.Count > 0 ? string.Join(", ", offered.Select(b => b.Version))
                                                  : "-");
                return Exit.BADOPT;
            }
            user.RaiseMessage(Properties.Resources.InstanceCopyDepotNotice,
                              build.Description,
                              Platform.FormatPath(path),
                              CkanModule.FmtSize(GameInstanceManager.CopySize(source)));
            CKAN.GameInstance inst;
            try
            {
                inst = Manager.CopyFromSteamDepot(source, build, options.name!, path, dir =>
                {
                    var exe = DepotDownloaderTool.Ensure(CKANPathUtils.AppDataPath, options.NetUserAgent, user);
                    var parser = new DepotDownloaderTool.OutputParser();
                    int lastPercent = -1;
                    parser.QrCode += modules =>
                    {
                        user.RaiseMessage("{0}", Properties.Resources.InstanceCopyScanQr);
                        for (int y = 0; y < modules.GetLength(0); ++y)
                        {
                            user.RaiseMessage("{0}", string.Concat(Enumerable.Range(0, modules.GetLength(1))
                                                                             .Select(x => modules[y, x] ? "██" : "  ")));
                        }
                    };
                    parser.LoggedIn += () => user.RaiseMessage("{0}", Properties.Resources.InstanceCopyLoggedIn);
                    parser.Progress += pct =>
                    {
                        if ((int)pct != lastPercent)
                        {
                            lastPercent = (int)pct;
                            user.RaiseProgress(Properties.Resources.InstanceCopyProgress, lastPercent);
                        }
                    };
                    DepotDownloaderTool.Run(exe,
                                            DepotDownloaderTool.DownloadArguments(source.Game.SteamAppId,
                                                                                  source.Game.SteamDepotId,
                                                                                  build.ManifestFor(source.Game.SteamDepotId.ToString())!,
                                                                                  dir),
                                            parser, CancellationToken.None);
                });
            }
            catch (Kraken k)
            {
                user.RaiseError("{0}", k.Message);
                return Exit.ERROR;
            }
            catch (IOException exc)
            {
                user.RaiseError("{0}", exc.Message);
                return Exit.ERROR;
            }
            user.RaiseMessage(Properties.Resources.InstanceCopyDone, inst.Name,
                              Platform.FormatPath(inst.GameDir));
            if (!options.noShortcuts)
            {
                AddShortcuts(inst);
            }
            return options.noToolkit ? Exit.OK : InstallToolkit(inst, options.NetUserAgent);
        }

        /// <summary>CWAN fork (D35): shortcuts for a copy made earlier, or without them</summary>
        private int AddShortcuts(ShortcutsOptions options)
        {
            if (options.name == null || !Manager.Instances.TryGetValue(options.name, out CKAN.GameInstance? inst))
            {
                user.RaiseError(Properties.Resources.InstanceNotFound, options.name ?? "");
                return Exit.BADOPT;
            }
            if (CopyMetadata.LoadActive(inst.GameDir) == null)
            {
                user.RaiseError(Properties.Resources.PlayNotACopy, inst.Name);
                return Exit.BADOPT;
            }
            return AddShortcuts(inst) ? Exit.OK : Exit.ERROR;
        }

        private bool AddShortcuts(CKAN.GameInstance inst)
        {
            var written = CopyShortcuts.Create(inst);
            if (written.Count == 0)
            {
                user.RaiseMessage(Properties.Resources.InstanceNoShortcuts);
                return false;
            }
            user.RaiseMessage(Properties.Resources.InstanceShortcutsAdded,
                              string.Join(", ", written.Select(Platform.FormatPath)));
            return true;
        }

        private int UpgradeCopy(CopyUpgradeOptions options)
        {
            if (options.name == null || !Manager.Instances.TryGetValue(options.name, out CKAN.GameInstance? inst))
            {
                user.RaiseError(Properties.Resources.InstanceNotFound, options.name ?? "");
                PrintUsage("upgrade");
                return Exit.BADOPT;
            }
            try
            {
                if (options.finish
                    && Utilities.DefaultIfThrows(() => UpgradeJournal.Load(inst.GameDir))
                       is { Phase: not UpgradePhase.Finishing } journal
                    && PlayGuard.FinishProblem(inst, ReadOnlyRegistry(inst), journal) is string problem
                    && !GoOn(problem, Properties.Resources.UpgradeFinishGoBack, options.allowUnsupported))
                {
                    user.RaiseMessage(Properties.Resources.UpgradeUndoHint, inst.Name);
                    return Exit.ERROR;
                }
                if (options.finish || options.undo)
                {
                    var done = options.finish ? InstanceUpgrader.Resume(Manager, inst)
                                              : InstanceUpgrader.Undo(Manager, inst);
                    user.RaiseMessage(Properties.Resources.InstanceUpgradeNowAt, done.Name,
                                      done.Version()?.ToString() ?? "");
                    return Exit.OK;
                }
                var meta = CopyMetadata.LoadActive(inst.GameDir);
                if (meta is { InPlace: true })
                {
                    user.RaiseError("{0}", CKAN.Properties.Resources.XboxVersionFixed);
                    return Exit.ERROR;
                }
                var src = meta?.SourcePath is string p
                              ? Manager.FindSources().FirstOrDefault(s => s.IsAt(p))
                              : null;
                if (src == null)
                {
                    user.RaiseError(Properties.Resources.InstanceUpgradeNoSource, inst.Name);
                    return Exit.ERROR;
                }
                if (meta!.Version == src.Version?.ToString() && meta.BuildHash == src.BuildHash)
                {
                    user.RaiseMessage(Properties.Resources.InstanceUpgradeUpToDate, inst.Name, src.VersionDescription);
                    return Exit.OK;
                }
                if (!GoOnWithVersion(inst, src.Version?.ToString(), options.allowUnsupported))
                {
                    return Exit.ERROR;
                }
                int lastPercent = -1;
                var upgraded = InstanceUpgrader.Upgrade(Manager, inst, src,
                                                        new ProgressImmediate<CopyProgress>(pr =>
                                                        {
                                                            if (pr.Percent != lastPercent)
                                                            {
                                                                lastPercent = pr.Percent;
                                                                user.RaiseProgress(Properties.Resources.InstanceCopyProgress,
                                                                                   pr.Percent);
                                                            }
                                                        }),
                                                        SteamDepots.Redownloadable(src.Game, options.NetUserAgent));
                user.RaiseMessage(Properties.Resources.InstanceUpgradeNowAt, upgraded.Name,
                                  upgraded.Version()?.ToString() ?? "");
                return Exit.OK;
            }
            catch (Kraken k)
            {
                user.RaiseError("{0}", k.Message);
                return Exit.ERROR;
            }
            catch (IOException exc)
            {
                user.RaiseError("{0}", exc.Message);
                return Exit.ERROR;
            }
        }

        /// <summary>
        /// Warn before a copy changes to a game version Modding Toolkit doesn't support (D130)
        /// </summary>
        /// <returns>false if the player, or nobody being there, stops it</returns>
        private bool GoOnWithVersion(CKAN.GameInstance inst, string? version, bool allowed)
            => !GameVersion.TryParse(version, out GameVersion? target)
               || PlayGuard.UpgradeProblem(inst, ReadOnlyRegistry(inst), target) is not string text
               || GoOn(text, Properties.Resources.UpgradeGoBack, allowed);

        private bool GoOn(string text, string goBackQuestion, bool allowed)
            => UnsupportedCheck.GoOn(user, text, goBackQuestion, allowed,
                                     !(user.Headless || Console.IsInputRedirected
                                                     || Console.IsOutputRedirected));

        private static Registry? ReadOnlyRegistry(CKAN.GameInstance inst)
            => RegistryManager.ReadOnlyRegistry(
                   inst, ServiceLocator.Container.Resolve<RepositoryDataManager>());

        private int RollbackCopy(RollbackOptions options)
        {
            if (options.name == null || !Manager.Instances.TryGetValue(options.name, out CKAN.GameInstance? inst))
            {
                user.RaiseError(Properties.Resources.InstanceNotFound, options.name ?? "");
                PrintUsage("rollback");
                return Exit.BADOPT;
            }
            if (options.saves is not ("pre-upgrade" or "current"))
            {
                PrintUsage("rollback");
                return Exit.BADOPT;
            }
            try
            {
                if (!GoOnWithVersion(inst, InstanceUpgrader.LatestRollback(inst.GameDir)?.Version,
                                     options.allowUnsupported))
                {
                    return Exit.ERROR;
                }
                var back = InstanceUpgrader.Rollback(Manager, inst, options.saves == "pre-upgrade");
                user.RaiseMessage(Properties.Resources.InstanceUpgradeNowAt, back.Name,
                                  back.Version()?.ToString() ?? "");
                return Exit.OK;
            }
            catch (Kraken k)
            {
                user.RaiseError("{0}", k.Message);
                return Exit.ERROR;
            }
            catch (IOException exc)
            {
                user.RaiseError("{0}", exc.Message);
                return Exit.ERROR;
            }
        }

        /// <summary>
        /// The second half of mod-in-place: the toolkit, without which the mods stay off.
        /// Running the command again finishes what failed here.
        /// </summary>
        internal int InstallInPlaceToolkit(CKAN.GameInstance     inst,
                                           RepositoryDataManager repoData,
                                           string?               userAgent = null)
        {
            if (Manager.Cache == null)
            {
                return Exit.ERROR;
            }
            try
            {
                var regMgr = RegistryManager.Instance(inst, repoData, headless: user.Headless);
                if (!CopyToolkit.Install(inst, regMgr, Manager.Cache, Manager.Configuration, user,
                                         null, userAgent))
                {
                    user.RaiseError("{0}", CKAN.Properties.Resources.XboxNoToolkitYet);
                }
                else if (LoaderSwitch.State(inst) != LoaderState.On)
                {
                    var problem = new Problem(ProblemCode.T23,
                                              reason: InPlaceHealth.Reason(inst, regMgr.registry));
                    user.RaiseError("{0}", problem.Text);
                    InPlaceRefusal.Hint(user, problem);
                }
                else
                {
                    user.RaiseMessage("{0}: {1}", inst.Name, Properties.Resources.InstanceModInPlaceDone);
                    return Exit.OK;
                }
            }
            catch (CancelledActionKraken)
            {
            }
            catch (Exception exc) when (exc is Kraken or IOException or UnauthorizedAccessException)
            {
                user.RaiseError("{0}", exc.Message);
            }
            user.RaiseError("{0}", Properties.Resources.InstanceModInPlaceRunAgain);
            return Exit.ERROR;
        }

        private int InstallToolkit(CKAN.GameInstance inst, string? userAgent)
        {
            if (Manager.Cache == null)
            {
                return Exit.ERROR;
            }
            var repoData = ServiceLocator.Container.Resolve<RepositoryDataManager>();
            var regMgr   = RegistryManager.Instance(inst, repoData, headless: user.Headless);
            try
            {
                repoData.Update(regMgr.registry.Repositories.Values.ToArray(),
                                inst.Game, false,
                                new NetAsyncDownloader(user, () => null, userAgent),
                                user, userAgent);
                if (!CopyToolkit.Install(inst, regMgr, Manager.Cache, Manager.Configuration, user,
                                         new InstalledFilesDeduplicator(inst, Manager.Instances.Values,
                                                                        repoData),
                                         userAgent))
                {
                    user.RaiseError("{0}", Properties.Resources.InstanceCopyNoToolkit);
                    return Exit.ERROR;
                }
            }
            catch (Kraken k)
            {
                user.RaiseError("{0}", k.Message);
                user.RaiseError("{0}", Properties.Resources.InstanceCopyNoToolkit);
                return Exit.ERROR;
            }
            return Exit.OK;
        }

        private int ListInstances()
        {
            var output = Manager.Instances.Values
                .OrderByDescending(i => i.Name == Manager.Configuration.AutoStartInstance)
                .ThenByDescending(i => i.Game.FirstReleaseDate)
                .ThenByDescending(i => i.Version() ?? GameVersion.Any)
                .ThenBy(i => i.Name)
                .Select(i => new Tuple<string, string, string, string, string>(
                                i.Name,
                                i.Game.ShortName,
                                i.Version()?.ToString() ?? Properties.Resources.InstanceListNoVersion,
                                i.Name == Manager.Configuration.AutoStartInstance
                                    ? Properties.Resources.InstanceListYes
                                    : Properties.Resources.InstanceListNo,
                                Platform.FormatPath(i.GameDir)))
                .ToList();

            if (output != null && user != null)
            {
                var nameHeader    = Properties.Resources.InstanceListNameHeader;
                var gameHeader    = Properties.Resources.InstanceListGameHeader;
                var versionHeader = Properties.Resources.InstanceListVersionHeader;
                var defaultHeader = Properties.Resources.InstanceListDefaultHeader;
                var pathHeader    = Properties.Resources.InstanceListPathHeader;

                var nameWidth    = output.Select(i => i.Item1).Append(nameHeader).Max(i => i.Length);
                var gameWidth    = output.Select(i => i.Item2).Append(gameHeader).Max(i => i.Length);
                var versionWidth = output.Select(i => i.Item3).Append(versionHeader).Max(i => i.Length);
                var defaultWidth = output.Select(i => i.Item4).Append(defaultHeader).Max(i => i.Length);
                var pathWidth    = output.Select(i => i.Item5).Append(pathHeader).Max(i => i.Length);

                var columnFormat = string.Join("  ", $"{{0,-{nameWidth}}}",
                                                     $"{{1,-{gameWidth}}}",
                                                     $"{{2,-{versionWidth}}}",
                                                     $"{{3,-{defaultWidth}}}",
                                                     $"{{4,-{pathWidth}}}");

                user.RaiseMessage(columnFormat,
                                  nameHeader, gameHeader, versionHeader, defaultHeader, pathHeader);

                user.RaiseMessage(columnFormat, new string('-', nameWidth),
                                                new string('-', gameWidth),
                                                new string('-', versionWidth),
                                                new string('-', defaultWidth),
                                                new string('-', pathWidth));

                foreach (var line in output)
                {
                    user.RaiseMessage(columnFormat, line.Item1, line.Item2, line.Item3, line.Item4, line.Item5);
                }

                // CWAN fork: entries whose folder is gone are kept, but aren't instances
                foreach (var (name, folder, _) in Manager.Unavailable)
                {
                    user.RaiseMessage(Properties.Resources.InstanceUnavailableLine,
                                      name, Platform.FormatPath(folder),
                                      InPlaceMirror.Default().ForFolder(folder) == null
                                          ? CKAN.Properties.Resources.XboxFolderGone
                                          : CKAN.Properties.Resources.XboxFolderGoneRemoved);
                }

                return Exit.OK;
            }
            return Exit.ERROR;
        }

        private int AddInstance(AddOptions options)
        {
            if (options.name == null || options.path == null)
            {
                user.RaiseError(Properties.Resources.ArgumentMissing);
                PrintUsage("add");
                return Exit.BADOPT;
            }

            if (Manager.HasInstance(options.name))
            {
                user.RaiseError(Properties.Resources.InstanceAddDuplicate, options.name);
                return Exit.BADOPT;
            }

            try
            {
                if (user != null)
                {
                    string path = options.path;
                    Manager.AddInstance(path, options.name, user);
                    user.RaiseMessage(Properties.Resources.InstanceAdded, options.name, options.path);
                }
                return Exit.OK;
            }
            catch (NotGameDirKraken ex)
            {
                user.RaiseError(Properties.Resources.InstanceNotInstance, ex.path);
                return Exit.BADOPT;
            }
        }

        private int CloneInstance(CloneOptions options)
        {
            if (options.nameOrPath == null || options.new_name == null || options.new_path == null)
            {
                user.RaiseError(Properties.Resources.ArgumentMissing);
                PrintUsage("clone");
                return Exit.BADOPT;
            }

            // Parse all options
            string instanceNameOrPath = options.nameOrPath;
            string newName = options.new_name;
            string newPath = options.new_path;

            log.Info("Cloning the game instance: " + options.nameOrPath);

            try
            {
                // Try instanceNameOrPath as name and search the registry for it.
                if (Manager.HasInstance(instanceNameOrPath))
                {
                    CKAN.GameInstance[] listOfInstances = Manager.Instances.Values.ToArray();
                    foreach (CKAN.GameInstance instance in listOfInstances)
                    {
                        if (instance.Name == instanceNameOrPath)
                        {
                            // Found it, now clone it.
                            Manager.CloneInstance(instance, newName, newPath, options.shareStock);
                            break;
                        }
                    }
                }
                // Try to use instanceNameOrPath as a path and create a new game instance.
                // If it's valid, go on.
                else if (Manager.InstanceAt(instanceNameOrPath) is CKAN.GameInstance instance && instance.Valid)
                {
                    Manager.CloneInstance(instance, newName, newPath, options.shareStock);
                }
                // There is no instance with this name or at this path.
                else
                {
                    user.RaiseError(Properties.Resources.InstanceCloneNotFound, instanceNameOrPath);
                    ListInstances();
                    return Exit.ERROR;
                }
            }
            catch (Kraken k)
            {
                user.RaiseError("{0}", k.Message);
                return Exit.ERROR;
            }
            catch (Exception e)
            {
                // Something went wrong copying the files. Contains a message.
                log.Error(e);
                return Exit.ERROR;
            }

            // Test if the instance was added to the registry.
            // No need to test if valid, because this is done in AddInstance(),
            // so if something went wrong, HasInstance is false.
            if (Manager.HasInstance(newName))
            {
                return Exit.OK;
            }
            else
            {
                user.RaiseError(Properties.Resources.InstanceCloneFailed);
                return Exit.ERROR;
            }
        }

        private int RenameInstance(RenameOptions options)
        {
            if (options.old_name == null || options.new_name == null)
            {
                user.RaiseError(Properties.Resources.ArgumentMissing);
                PrintUsage("rename");
                return Exit.BADOPT;
            }

            if (!Manager.HasInstance(options.old_name))
            {
                user.RaiseError(Properties.Resources.InstanceNotFound, options.old_name);
                return Exit.BADOPT;
            }

            if (Manager.HasInstance(options.new_name))
            {
                user.RaiseError(Properties.Resources.InstanceAddDuplicate, options.old_name);
                return Exit.BADOPT;
            }

            Manager.RenameInstance(options.old_name, options.new_name);

            user.RaiseMessage(Properties.Resources.InstanceRenamed, options.old_name, options.new_name);
            return Exit.OK;
        }

        private int ForgetInstance(ForgetOptions options)
        {
            if (options.name == null)
            {
                user.RaiseError(Properties.Resources.ArgumentMissing);
                PrintUsage("forget");
                return Exit.BADOPT;
            }

            if (!Manager.HasInstance(options.name))
            {
                user.RaiseError(Properties.Resources.InstanceNotFound, options.name);
                return Exit.BADOPT;
            }

            // CWAN fork (D35): a forgotten copy's shortcuts would start a copy CWAN no longer shows
            if (Manager.Instances.TryGetValue(options.name, out CKAN.GameInstance? forgotten))
            {
                CopyShortcuts.Remove(forgotten.GameDir);
            }
            Manager.RemoveInstance(options.name);

            user.RaiseMessage(Properties.Resources.InstanceForgot, options.name);
            return Exit.OK;
        }

        private int SetDefaultInstance(DefaultOptions options)
        {
            var name = options.name;
            // Oh right, this is that one that didn't work AT ALL at one point
            if (name == null)
            {
                // No input argument from the user. Present a list of the possible instances.

                try
                {
                    // If there is a default instance, its index is passed first
                    var defaultInstance = Manager.Configuration.AutoStartInstance;
                    int result = user.RaiseSelectionDialog(
                                     $"default <name> - {Properties.Resources.InstanceDefaultArgumentMissing}",
                                     (defaultInstance == null || string.IsNullOrWhiteSpace(defaultInstance)
                                         ? Enumerable.Empty<object>()
                                         : Enumerable.Repeat((object)Manager.Instances.IndexOfKey(defaultInstance), 1))
                                         .Concat(Manager.Instances.Select(kvp => string.Format("\"{0}\" - {1}",
                                                                                               kvp.Key, kvp.Value.GameDir)))
                                         .ToArray());
                    if (result < 0)
                    {
                        return Exit.BADOPT;
                    }
                    name = Manager.Instances.ElementAt(result).Key;
                }
                catch (Kraken)
                {
                    return Exit.BADOPT;
                }
            }

            if (name != null)
            {
                if (!Manager.Instances.ContainsKey(name))
                {
                    user.RaiseError(Properties.Resources.InstanceNotFound, name);
                    return Exit.BADOPT;
                }

                try
                {
                    Manager.SetAutoStart(name);
                }
                catch (NotGameDirKraken k)
                {
                    user.RaiseError(Properties.Resources.InstanceNotInstance, k.path);
                    return Exit.BADOPT;
                }

                user.RaiseMessage(Properties.Resources.InstanceDefaultSet, name);
                return Exit.OK;
            }
            return Exit.BADOPT;
        }

        /// <summary>
        /// Creates a new fake game instance after the conditions CKAN tests for valid game directories.
        /// Used for developing and testing purposes.
        /// </summary>
        private int FakeNewGameInstance(FakeOptions options)
        {
            int error()
            {
                log.Debug("Instance faking failed, see console output for details.");
                return Exit.ERROR;
            }

            int badArgument()
            {
                log.Debug("Instance faking failed: bad argument(s). See console output for details.");
                user.RaiseError(Properties.Resources.InstanceFakeBadArguments);
                return Exit.BADOPT;
            }


            if (options.name == null || options.path == null || options.version == null)
            {
                user.RaiseError(Properties.Resources.ArgumentMissing);
                PrintUsage("fake");
                return Exit.BADOPT;
            }

            log.Debug("Parsing arguments...");
            // Parse all options
            string instanceName = options.name;
            string path = options.path;
            GameVersion? version;
            bool setDefault = options.setDefault;
            var game = KnownGames.GameByShortName(options.gameId ?? "");
            if (game == null)
            {
                user.RaiseError(Properties.Resources.InstanceFakeBadGame, options.gameId ?? "");
                return badArgument();
            }

            // options.<DLC>Version is "none" if the DLC should not be simulated.
            var dlcs = new Dictionary<DLC.IDlcDetector, GameVersion>();
            if (options.makingHistoryVersion != null && options.makingHistoryVersion.ToLower() != "none")
            {
                if (GameVersion.TryParse(options.makingHistoryVersion, out GameVersion? ver))
                {
                    dlcs.Add(new MakingHistoryDlcDetector(), ver);
                }
                else
                {
                    user.RaiseError(Properties.Resources.InstanceFakeMakingHistory);
                    return badArgument();
                }
            }
            if (options.breakingGroundVersion != null && options.breakingGroundVersion.ToLower() != "none")
            {
                if (GameVersion.TryParse(options.breakingGroundVersion, out GameVersion? ver))
                {
                    dlcs.Add(new BreakingGroundDlcDetector(), ver);
                }
                else
                {
                    user.RaiseError(Properties.Resources.InstanceFakeBreakingGround);
                    return badArgument();
                }
            }

            // Parse the choosen game version
            try
            {
                version = GameVersion.Parse(options.version);
            }
            catch (FormatException)
            {
                // Thrown if there is anything besides numbers and points in the version string or a different syntactic error.
                user.RaiseError(Properties.Resources.InstanceFakeVersion);
                return badArgument();
            }

            // Get the full version including build number.
            try
            {
                version = version.RaiseVersionSelectionDialog(game, user);
            }
            catch (BadGameVersionKraken)
            {
                user.RaiseError(Properties.Resources.InstanceFakeBadGameVersion);
                return badArgument();
            }
            catch (CancelledActionKraken)
            {
                user.RaiseError(Properties.Resources.InstanceFakeCancelled);
                return error();
            }

            if (version == null)
            {
                return error();
            }

            user.RaiseMessage(Properties.Resources.InstanceFakeCreating,
                              instanceName, path, version.ToString() ?? "");
            log.Debug("Faking instance...");

            try
            {
                // Pass all arguments to CKAN.GameInstanceManager.FakeInstance() and create a new one.
                Manager.FakeInstance(game, instanceName, path, version, dlcs);
                if (setDefault)
                {
                    user.RaiseMessage(Properties.Resources.InstanceFakeDefault);
                    Manager.SetAutoStart(instanceName);
                }
            }
            catch (InstanceNameTakenKraken kraken)
            {
                user.RaiseError(Properties.Resources.InstanceDuplicate, kraken.instName);
                return badArgument();
            }
            catch (BadInstallLocationKraken kraken)
            {
                // The folder exists and is not empty.
                user.RaiseError("{0}", kraken.Message);
                return badArgument();
            }
            catch (WrongGameVersionKraken kraken)
            {
                // Thrown because the specified game instance is too old for one of the selected DLCs.
                user.RaiseError("{0}", kraken.Message);
                return badArgument();
            }
            catch (NotGameDirKraken kraken)
            {
                user.RaiseError(Properties.Resources.InstanceNotInstance, kraken.path);
                return error();
            }
            catch (InvalidGameInstanceKraken)
            {
                // Thrown by Manager.SetAutoStart() if Manager.HasInstance returns false.
                // Will be checked again down below with a proper error message
            }

            // Test if the instance was added to the registry.
            // No need to test if valid, because this is done in AddInstance().
            if (Manager.HasInstance(instanceName))
            {
                user.RaiseMessage(Properties.Resources.InstanceFakeDone);
                return Exit.OK;
            }
            else
            {
                user.RaiseError(Properties.Resources.InstanceFakeFailed);
                return error();
            }
        }

        [ExcludeFromCodeCoverage]
        private int UnknownCommand(string option)
        {
            user.RaiseError("{0}: instance {1}",
                            Properties.Resources.UnknownCommand, option);
            return Exit.BADOPT;
        }

        #endregion

        [ExcludeFromCodeCoverage]
        private void PrintUsage(string verb)
        {
            foreach (var h in InstanceSubOptions.GetHelp(verb))
            {
                user.RaiseError("{0}", h);
            }
        }

        protected static readonly ILog log = LogManager.GetLogger(typeof(GameInstance));
    }
}
