using System;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Linq;
using System.ComponentModel;
using System.Runtime.CompilerServices;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using Autofac;

using CKAN.Configuration;
using CKAN.Games.WobblyLife;
using CKAN.Versioning;

namespace CKAN.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public sealed class GUIMod : INotifyPropertyChanged
    {
        private CkanModule       Mod                 { get; set; }
        public  CkanModule?      LatestCompatibleMod { get; private set; }
        public  CkanModule?      LatestAvailableMod  { get; private set; }
        public  InstalledModule? InstalledMod => registry.InstalledModule(Identifier);
        private readonly IRegistryQuerier registry;

        /// <summary>
        /// The module of the checkbox that is checked in the MainAllModVersions list if any,
        /// null otherwise.
        /// Used for generating this mod's part of the change set.
        /// </summary>
        public CkanModule? SelectedMod
        {
            get => selectedMod;
            set
            {
                // CWAN fork: an unticked mod is picked again next time
                PickedByHand &= value != null;
                if (!(selectedMod?.Equals(value) ?? value?.Equals(selectedMod) ?? true))
                {
                    selectedMod = value;
                    OnPropertyChanged();
                }
            }
        }
        private CkanModule? selectedMod = null;

        /// <summary>
        /// Notify listeners when certain properties change.
        /// Currently used to tell MainAllModVersions to update its checkboxes.
        /// </summary>
        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        public string Name { get; private set; }
        public bool IsInstalled { get; private set; }
        /// <summary>CWAN fork (D112): set if the mod was taken out of the catalog</summary>
        public DelistedMod? Delisted { get; internal set; }
        public bool IsAutoInstalled => InstalledMod?.AutoInstalled ?? false;
        public bool HasUpdate { get; set; }

        /// <summary>
        /// CWAN fork: the version an update goes to, other updates that it needs included.
        /// LatestCompatibleMod only looks at what's installed now.
        /// </summary>
        public CkanModule? UpdateTarget { get; private set; }

        /// <summary>CWAN fork: a newer version that needs an update of a mod the player holds</summary>
        public CkanModule? HeldUpdate { get; private set; }

        /// <summary>CWAN fork: the updates of held mods that HeldUpdate needs</summary>
        public IReadOnlyCollection<CkanModule> HeldNeeded { get; private set; } = Array.Empty<CkanModule>();

        /// <summary>CWAN fork: the player agreed to update the held mods with this one</summary>
        public bool UpdateHeldToo { get; set; }

        /// <summary>
        /// CWAN fork: the player chose an older version of this mod over updating the held one,
        /// so ticking it again doesn't ask again
        /// </summary>
        public bool OlderInsteadOfHeld { get; set; }

        /// <summary>CWAN fork: what a tick in the Update column asks for</summary>
        public CkanModule? ChosenUpdate => UpdateHeldToo ? HeldUpdate
                                                         : UpdateTarget ?? LatestCompatibleMod;

        /// <summary>
        /// CWAN fork: set what this installed mod can be updated to
        /// </summary>
        /// <returns>true if anything changed</returns>
        internal bool SetUpdate(CkanModule?                     target,
                                CkanModule?                     heldUpdate,
                                IReadOnlyCollection<CkanModule> heldNeeded)
        {
            var changed = HasUpdate != (target != null)
                          || !Equals(UpdateTarget, target)
                          || !Equals(HeldUpdate, heldUpdate);
            HasUpdate    = target != null;
            UpdateTarget = target;
            HeldUpdate   = heldUpdate;
            HeldNeeded   = heldNeeded;
            UpdateHeldToo &= heldUpdate != null;
            if ((heldUpdate ?? target ?? LatestCompatibleMod)?.version is ModuleVersion latest)
            {
                LatestVersion = latest.ToString(hideEpochs, hideV);
            }
            return changed;
        }

        /// <summary>
        /// CWAN fork: true for a mod that isn't installed and could be picked for installing
        /// </summary>
        public bool CanBePicked => mayPick && !IsInstalled;
        private readonly bool mayPick;

        /// <summary>CWAN fork: SelectedMod is the player's own choice of version</summary>
        public bool PickedByHand { get; set; }

        /// <summary>CWAN fork: installing this mod needs an update of a mod the player holds</summary>
        public bool HeldInstall => HeldInstallTarget != null;

        /// <summary>CWAN fork: the version that needs the update of a held mod</summary>
        public CkanModule? HeldInstallTarget { get; private set; }

        /// <summary>CWAN fork: what a tick in the Installed column asks for</summary>
        public CkanModule? InstallChoice => UpdateHeldToo && HeldInstallTarget != null
                                                ? HeldInstallTarget
                                                : LatestCompatibleMod;

        /// <summary>CWAN fork: why the newest version isn't offered, null if it is</summary>
        public string? NotNewest { get; private set; }

        /// <summary>CWAN fork: the newer version that isn't offered</summary>
        public string? NewerVersion { get; private set; }

        /// <summary>CWAN fork: the updates of installed mods that installing this one brings</summary>
        public (CkanModule module, CkanModule[] neededBy)[] ComesAlong { get; private set; }
            = Array.Empty<(CkanModule, CkanModule[])>();

        /// <summary>CWAN fork: LatestVersion, and the newest one if that's another</summary>
        public string LatestVersionText
            => NewerVersion == null
                   ? LatestVersion
                   : string.Format(Properties.Resources.GUIModNewestIs, LatestVersion, NewerVersion);

        /// <summary>
        /// CWAN fork: set what can be installed of a mod that isn't installed
        /// </summary>
        internal void SetInstall(InstallPick pick)
        {
            LatestCompatibleMod = pick.Module ?? pick.IfHeldUpdated;
            HeldInstallTarget   = pick.IfHeldUpdated;
            IsIncompatible      = LatestCompatibleMod == null;
            HeldNeeded          = pick.HeldNeeded;
            UpdateHeldToo      &= HeldInstall;
            if (LatestCompatibleMod != null)
            {
                LatestAvailableMod ??= LatestCompatibleMod;
                LatestVersion        = LatestCompatibleMod.version.ToString(hideEpochs, hideV);
            }
            NotNewest    = pick.WhyNotNewer;
            NewerVersion = pick.Module == null ? null
                                               : pick.Newer?.version.ToString(hideEpochs, hideV);
            ComesAlong   = pick.Updates;
        }

        internal string InstalledVersionOf(string identifier)
            => registry.InstalledModule(identifier)?.Module.version.ToString(hideEpochs, hideV) ?? "-";

        private readonly bool hideEpochs;
        private readonly bool hideV;

        public bool HasReplacement { get; private set; }
        public bool IsIncompatible { get; private set; }
        public bool IsAutodetected { get; private set; }
        public List<string> Authors => Mod.author ?? new List<string>();
        public string? InstalledVersion { get; private set; }
        public DateTime? InstallDate { get; private set; }
        public string LatestVersion { get; private set; }
        public string DownloadSize { get; private set; }
        public string InstallSize { get; private set; }
        public int? DownloadCount { get; private set; }

        private bool isCached;
        public bool IsCached
        {
            get => isCached;
            private set
            {
                if (value != isCached)
                {
                    isCached = value;
                    OnPropertyChanged();
                }
            }
        }

        // These indicate the maximum game version that the maximum available
        // version of this mod can handle. The "Long" version also indicates
        // to the user if a mod upgrade would be required. (#1270)
        public GameVersion? GameCompatibilityVersion { get; private set; }
        public string? GameCompatibility
            => GameCompatibilityVersion == null ? Properties.Resources.GUIModUnknown
               : GameCompatibilityVersion.IsAny ? GameVersion.AnyString
               : GameCompatibilityVersion.ToString();

        public string Abstract { get; private set; }
        public string Description { get; private set; }
        public string Identifier { get; private set; }
        public bool IsNew { get; set; }
        public string Abbrevation { get; private set; }

        public string SearchableName { get; private set; }
        /// <summary>CWAN fork</summary>
        public string[] SearchableKeywords { get; private set; }
        /// <summary>CWAN fork: the edition of the game the entry is for, if it says</summary>
        public ModEdition? Edition { get; private set; }
        /// <summary>CWAN fork: the instance has the other edition</summary>
        public bool OtherEdition { get; private set; }
        public string SearchableEdition { get; private set; }
        public string SearchableIdentifier { get; private set; }
        public string SearchableAbstract { get; private set; }
        public string SearchableDescription { get; private set; }
        public List<string> SearchableAuthors { get; private set; }

        /// <summary>
        /// Return whether this mod is installable.
        /// Used for determining whether to show a checkbox in the leftmost column.
        /// </summary>
        /// <returns>
        /// False if the mod is auto detected,
        /// otherwise true if it's compatible or already installed,
        /// otherwise false.
        /// </returns>
        public bool IsInstallable()
            // Compatible mods are installable, but so are mods that are already installed
            => !IsIncompatible || IsInstalled;

        public string Version
            => InstalledVersion ?? LatestVersion;

        /// <summary>
        /// Initialize a GUIMod based on an InstalledModule
        /// </summary>
        /// <param name="instMod">The installed module to represent</param>
        /// <param name="repoDataMgr">Repo data to get info about available modules</param>
        /// <param name="registry">CKAN registry object for current game instance</param>
        /// <param name="stabilityTolerance">User's prerelease config</param>
        /// <param name="instance">Current game instance</param>
        /// <param name="cache">Cache for determining whether cached</param>
        /// <param name="incompatible">If true, mark this module as incompatible</param>
        /// <param name="hideEpochs">If true, remove the epoch from the versions</param>
        /// <param name="hideV">If true, remove 'v' prefix from the versions</param>
        public GUIMod(InstalledModule          instMod,
                      RepositoryDataManager    repoDataMgr,
                      IRegistryQuerier         registry,
                      StabilityToleranceConfig stabilityTolerance,
                      GameInstance             instance,
                      NetModuleCache           cache,
                      bool? incompatible,
                      bool  hideEpochs,
                      bool  hideV)
            : this(instMod.Module, repoDataMgr, registry,
                   stabilityTolerance, instance, cache,
                   incompatible, hideEpochs, hideV)
        {
            IsInstalled      = true;
            this.registry    = registry;
            selectedMod      = registry.GetModuleByVersion(instMod.identifier, instMod.Module.version)
                               ?? instMod.Module;
            InstallDate      = instMod.InstallTime;

            InstalledVersion = instMod.Module.version.ToString(hideEpochs, hideV);
            if (LatestVersion == null || LatestVersion.Equals("-"))
            {
                LatestVersion = InstalledVersion;
            }
            // For mods not known to the registry LatestCompatibleMod is null, however the installed module might be compatible
            IsIncompatible   = incompatible ?? (LatestCompatibleMod == null
                                                && !instMod.Module.IsCompatible(instance.VersionCriteria()));
        }

        /// <summary>
        /// Initialize a GUIMod based on a CkanModule
        /// </summary>
        /// <param name="mod">The module to represent</param>
        /// <param name="repoDataMgr">Repo data to get info about available modules</param>
        /// <param name="registry">CKAN registry object for current game instance</param>
        /// <param name="stabilityTolerance">User's prerelease config</param>
        /// <param name="instance">Current game instance</param>
        /// <param name="cache">Cache for determining whether cached</param>
        /// <param name="incompatible">If true, mark this module as incompatible</param>
        /// <param name="hideEpochs">If true, remove the epoch from the versions</param>
        /// <param name="hideV">If true, remove 'v' prefix from the versions</param>
        public GUIMod(CkanModule               mod,
                      RepositoryDataManager    repoDataMgr,
                      IRegistryQuerier         registry,
                      StabilityToleranceConfig stabilityTolerance,
                      GameInstance             instance,
                      NetModuleCache           cache,
                      bool? incompatible,
                      bool  hideEpochs,
                      bool  hideV)
        {
            this.registry  = registry;
            this.hideEpochs = hideEpochs;
            this.hideV      = hideV;
            Identifier     = mod.identifier;
            // CWAN fork (D112)
            Delisted       = DelistedMods.ForGame(instance.Game)?.Find(Identifier, repoDataMgr,
                                                                       registry.Repositories.Values);
            IsAutodetected = registry.IsAutodetected(Identifier);
            DownloadCount  = repoDataMgr.GetDownloadCount(registry.Repositories.Values, Identifier);
            if (IsAutodetected)
            {
                IsInstalled = true;
            }

            ModuleVersion? latest_version = null;
            if (incompatible != true)
            {
                try
                {
                    LatestCompatibleMod = registry.LatestAvailable(Identifier,
                                                                   stabilityTolerance,
                                                                   instance.VersionCriteria(),
                                                                   null,
                                                                   registry.InstalledModules
                                                                           .Select(im => im.Module)
                                                                           .ToArray());
                    latest_version = LatestCompatibleMod?.version;
                }
                catch (ModuleNotFoundKraken)
                {
                    if (!incompatible.HasValue)
                    {
                        incompatible = true;
                    }
                }
            }

            IsIncompatible = incompatible ?? (LatestCompatibleMod == null);
            // CWAN fork: WithInstalls picks the version
            mayPick        = incompatible == null && !IsAutodetected;

            // Let's try to find the compatibility for this mod. If it's not in the registry at
            // all (because it's a DarkKAN mod) then this might fail.

            try
            {
                LatestAvailableMod = registry.LatestAvailable(Identifier, stabilityTolerance, null, null,
                                                              registry.InstalledModules
                                                                      .Select(im => im.Module)
                                                                      .ToArray());
            }
            catch
            { }

            // If there's known information for this mod in any form, calculate the highest compatible
            // game version.
            if (LatestAvailableMod != null)
            {
                GameCompatibilityVersion = registry.LatestCompatibleGameVersion(
                    instance.Game.KnownVersions,
                    Identifier);
            }

            if (latest_version != null)
            {
                LatestVersion = latest_version.ToString(hideEpochs, hideV);
            }
            else if (LatestAvailableMod != null)
            {
                LatestVersion = LatestAvailableMod.version.ToString(hideEpochs, hideV);
            }
            else
            {
                LatestVersion = "-";
            }

            SearchableIdentifier = CkanModule.nonAlphaNums.Replace(Identifier, "");

            Mod           = mod;

            // CWAN fork: which edition of the game the entry is for, if it says
            if (instance.Game is CKAN.Games.WobblyLife.WobblyLife)
            {
                Edition      = ModEditions.Of(mod, id => Utilities.DefaultIfThrows(
                                                             () => registry.LatestAvailable(id, stabilityTolerance, null)));
                OtherEdition = Edition is ModEdition e
                               && ModEditions.OfInstance(registry.InstalledDlc.Keys) is ModEdition mine
                               && e != mine;
            }
            SearchableEdition = CkanModule.nonAlphaNumsAnyLanguage.Replace(EditionTexts.Label(Edition), "");

            Name          = mod.name.Trim();
            Abstract      = mod.@abstract.Trim();
            Description   = mod.description?.Trim() ?? "";
            Abbrevation   = new string(Name.Split(' ')
                                           .Select(s => //s is [char first, ..]
                                                        s.Length > 0
                                                        && s[0] is char first
                                                            ? (char?)first
                                                            : null)
                                           .OfType<char>()
                                           .ToArray());

            HasReplacement = registry.GetReplacement(mod, stabilityTolerance, instance.VersionCriteria()) != null;
            if (mod.IsMetapackage)
            {
                // Nothing to download or install
                DownloadSize = Properties.Resources.GUIModNSlashA;
                InstallSize  = Properties.Resources.GUIModNSlashA;
            }
            else
            {
                DownloadSize = mod.download_size == 0 ? "" : CkanModule.FmtSize(mod.download_size);
                InstallSize  = mod.install_size  == 0 ? "" : CkanModule.FmtSize(mod.install_size);
            }

            // Get the Searchables.
            SearchableName        = mod.SearchableName;
            SearchableAbstract    = mod.SearchableAbstract;
            SearchableKeywords    = mod.keywords?.Select(k => CkanModule.nonAlphaNumsAnyLanguage.Replace(k, ""))
                                                .ToArray()
                                    ?? Array.Empty<string>();
            SearchableDescription = mod.SearchableDescription;
            SearchableAuthors     = mod.SearchableAuthors;

            // If not set in GUIMod(identifier, ...) (because the mod is not known to the registry),
            // set based on the the data we have from the CkanModule.
            if (GameCompatibilityVersion == null)
            {
                GameCompatibilityVersion = mod.LatestCompatibleGameVersion();
                if (GameCompatibilityVersion.IsAny)
                {
                    GameCompatibilityVersion = mod.LatestCompatibleRealGameVersion(
                        instance.Game.KnownVersions);
                }
            }
            UpdateIsCached(cache);
        }

        /// <summary>
        /// Refresh the IsCached property based on current contents of the cache
        /// </summary>
        public void UpdateIsCached(NetModuleCache cache)
        {
            IsCached = Mod.download is { Count: > 0 }
                       && cache.IsMaybeCachedZip(Mod);
        }

        /// <summary>
        /// Get the CkanModule associated with this GUIMod.
        /// </summary>
        /// <returns>The CkanModule associated with this GUIMod or null if there is none</returns>
        public CkanModule Module => Mod;

        public IEnumerable<ModChange> GetModChanges(bool upgradeChecked,
                                                    bool replaceChecked,
                                                    bool metadataChanged,
                                                    bool installMetadataChanged,
                                                    GameInstance instance,
                                                    HashSet<string> filters)
        {
            var installed = InstalledMod?.Module;
            if (replaceChecked)
            {
                yield return new ModChange(Mod, GUIModChangeType.Replace,
                                           ServiceLocator.Container.Resolve<IConfiguration>());
            }
            else if (!(SelectedMod?.Equals(installed)
                       ?? installed?.Equals(SelectedMod)
                       // Both null
                       ?? true))
            {
                if (installed != null
                    && SelectedMod != null
                    && (SelectedMod == LatestAvailableMod
                        // CWAN fork: LatestAvailableMod only looks at what's installed now
                        || SelectedMod == ChosenUpdate)
                    && SelectedMod.version > installed.version)
                {
                    yield return new ModUpgrade(Mod,
                                                SelectedMod,
                                                ServiceLocator.Container.Resolve<IConfiguration>());
                }
                else
                {
                    if (installed != null)
                    {
                        yield return new ModChange(installed, GUIModChangeType.Remove,
                                                   ServiceLocator.Container.Resolve<IConfiguration>());
                    }
                    if (SelectedMod != null)
                    {
                        yield return new ModChange(SelectedMod, GUIModChangeType.Install,
                                                   ServiceLocator.Container.Resolve<IConfiguration>());
                    }
                }
            }
            else if (upgradeChecked && SelectedMod != null)
            {
                // Reinstall
                // CWAN fork: always with the catalog's entry. SelectedMod can be the installed one
                // (after an undo), and registering that again leaves the update on offer.
                yield return new ModReinstall(registry.GetModuleByVersion(SelectedMod.identifier, SelectedMod.version)
                                                  ?? SelectedMod,
                                              false, metadataChanged,
                                              installMetadataChanged || (!InstalledMod?.AllFilesExist(instance, filters) ?? false),
                                              ServiceLocator.Container.Resolve<IConfiguration>());
            }
        }

        public void SetAutoInstallChecked(DataGridViewRow row, DataGridViewColumn col, bool? set_value_to = null)
        {
            if (row.Cells[col.Index] is DataGridViewCheckBoxCell auto_cell
                && InstalledMod != null)
            {
                var old_value = auto_cell.Value is true;

                bool value = set_value_to ?? old_value;
                InstalledMod.AutoInstalled = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("IsAutoInstalled"));

                if (old_value != value)
                {
                    auto_cell.Value = value;
                }
            }
        }

        private bool Equals(GUIMod? other) => Equals(Identifier, other?.Identifier);

        public override bool Equals(object? obj)
            => obj is not null
               && (ReferenceEquals(this, obj)
                   || (obj is GUIMod gmod && Equals(gmod)));

        public override int GetHashCode() => Identifier?.GetHashCode() ?? 0;

        public override string ToString() => Mod.ToString();
    }
}
