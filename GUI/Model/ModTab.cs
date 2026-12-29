#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the tabs over the mod list. Everything is every mod, also for other
    /// game versions, and has no tab button of its own.
    /// </summary>
    public enum ModTab { All, Available, Installed, Updates, Everything }

    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public static class ModTabs
    {
        /// <summary>
        /// What a tab shows, apart from what the player searches for, or null for everything
        /// </summary>
        public static ModSearch? SearchFor(ModTab tab, ModuleLabelList labels, GameInstance inst)
        {
            ModSearch Filtered(GUIModFilter filter)
                => new ModSearch(labels, inst, filter, null, null);

            return tab switch
            {
                ModTab.All       => Filtered(GUIModFilter.Compatible),
                ModTab.Available => Filtered(GUIModFilter.Compatible)
                                        .MergedWith(labels, Filtered(GUIModFilter.NotInstalled)),
                ModTab.Installed => Filtered(GUIModFilter.Installed),
                ModTab.Updates   => Filtered(GUIModFilter.InstalledUpdateAvailable),
                _                => null,
            };
        }
    }
}
