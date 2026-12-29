using System.Collections.Generic;
using System.Linq;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using CKAN.Versioning;

namespace CKAN.GUI
{
    /// <summary>CWAN fork: the "What's new" text of the details page</summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public static class WhatsNew
    {
        public const int MaxShown = 5;

        /// <summary>"" when there is nothing to show</summary>
        public static string Text(IReadOnlyList<ModChangeNote>? notes,
                                  ModuleVersion?                installed,
                                  ModuleVersion?                target)
        {
            if (notes == null || installed == null || target == null)
            {
                return "";
            }
            var picks = notes.Where(n => n.Version.CompareTo(installed) > 0
                                         && n.Version.CompareTo(target) <= 0)
                             .OrderByDescending(n => n.Version)
                             .Take(MaxShown)
                             .ToArray();
            return picks.Length switch
            {
                0 => "",
                1 => string.Format(Properties.Resources.ModInfoWhatsNewIn, picks[0].Version)
                     + "\n" + picks[0].Text,
                _ => Properties.Resources.ModInfoWhatsNew + "\n"
                     + string.Join("\n\n", picks.Select(n =>
                           string.Format(Properties.Resources.ModInfoWhatsNewVersion, n.Version)
                           + "\n" + n.Text)),
            };
        }

        /// <summary>The notes between the installed version and the one "Update to" names</summary>
        public static string For(GUIMod? mod, ModMedia? media)
            => mod is { IsInstalled: true, HasUpdate: true }
               && mod.InstalledMod?.Module.version is ModuleVersion installed
               && (mod.HeldUpdate ?? mod.UpdateTarget ?? mod.LatestCompatibleMod)?.version is ModuleVersion target
                   ? Text(media?.For(mod.Identifier)?.Changes, installed, target)
                   : "";
    }
}
