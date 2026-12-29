using System;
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

        /// <summary>Lines shown before "Show all changes"</summary>
        public const int ShortLines = 6;

        /// <summary>For counting how many lines a long line wraps to</summary>
        public const int CharsPerLine = 110;

        /// <summary>"" when there is nothing to show</summary>
        public static string Text(IReadOnlyList<ModChangeNote>? notes,
                                  ModuleVersion?                installed,
                                  ModuleVersion?                target)
            => Text(notes, installed, target, 0, out _);

        /// <summary>
        /// At most about maxLines lines, 0 for no limit. The first line of the text is always whole.
        /// cut says whether something was left out.
        /// </summary>
        public static string Text(IReadOnlyList<ModChangeNote>? notes,
                                  ModuleVersion?                installed,
                                  ModuleVersion?                target,
                                  int                           maxLines,
                                  out bool                      cut)
        {
            cut = false;
            if (notes == null || installed == null || target == null)
            {
                return "";
            }
            var picks = notes.Where(n => n.Version.CompareTo(installed) > 0
                                         && n.Version.CompareTo(target) <= 0)
                             .OrderByDescending(n => n.Version)
                             .Take(MaxShown)
                             .ToArray();
            if (picks.Length == 0)
            {
                return "";
            }
            var several = picks.Length > 1;
            var lines   = new List<string>()
            {
                several ? Properties.Resources.ModInfoWhatsNew
                        : string.Format(Properties.Resources.ModInfoWhatsNewIn, picks[0].Version),
            };
            // The top heading is one line
            var left = maxLines > 0 ? maxLines - 1 : int.MaxValue;
            for (int n = 0; n < picks.Length && !cut; ++n)
            {
                var text = picks[n].Text;
                var body = (maxLines > 0 ? text.TrimEnd('\n') : text).Split('\n');
                if (several)
                {
                    var heading = n > 0 ? 2 : 1;
                    // No "Version x" without any of its text
                    if (n > 0 && left - heading < Math.Max(1, LineCost(body[0])))
                    {
                        cut = true;
                        break;
                    }
                    left -= heading;
                    if (n > 0)
                    {
                        lines.Add("");
                    }
                    lines.Add(string.Format(Properties.Resources.ModInfoWhatsNewVersion, picks[n].Version));
                }
                for (int i = 0; i < body.Length; ++i)
                {
                    var cost = LineCost(body[i]);
                    if (cost > left && (n > 0 || i > 0))
                    {
                        cut = true;
                        break;
                    }
                    left -= cost;
                    lines.Add(body[i]);
                }
            }
            var result = string.Join("\n", lines);
            return maxLines > 0 ? result.TrimEnd('\n') : result;
        }

        private static int LineCost(string line)
            => Math.Max(1, (line.Length + CharsPerLine - 1) / CharsPerLine);

        /// <summary>The notes between the installed version and the one "Update to" names</summary>
        public static string For(GUIMod? mod, ModMedia? media)
            => For(mod, media, 0, out _);

        public static string For(GUIMod? mod, ModMedia? media, int maxLines, out bool cut)
        {
            cut = false;
            return mod is { IsInstalled: true } && (mod.HasUpdate || mod.HeldUpdate != null)
                   && mod.InstalledMod?.Module.version is ModuleVersion installed
                   && (mod.HeldUpdate ?? mod.UpdateTarget ?? mod.LatestCompatibleMod)?.version is ModuleVersion target
                       ? Text(media?.For(mod.Identifier)?.Changes, installed, target, maxLines, out cut)
                       : "";
        }
    }
}
