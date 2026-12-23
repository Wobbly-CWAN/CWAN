using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;

using log4net;

using CKAN.Games;
using CKAN.IO;

namespace CKAN.Instances
{
    /// <summary>
    /// CWAN fork (D35): desktop and menu shortcuts that start a modded copy through
    /// "cwan play", so players don't depend on Steam's Play button, which starts the
    /// unmodded game. CWAN records them in the copy's instance.json, re-points them when
    /// CWAN itself has moved, and removes them when the copy is forgotten.
    /// </summary>
    public static class CopyShortcuts
    {
        /// <summary>The command line argument that marks a start from a shortcut</summary>
        public const string FromShortcutOption = "--from-shortcut";

        /// <summary>
        /// The name a new shortcut for this copy gets: "Wobbly Life (modded)", or if another
        /// copy already has that one, the copy's own name when it names the game
        /// ("Wobbly Life 1.1.0.0 (modded)"), else "Wobbly Life (copy name)"
        /// </summary>
        /// <param name="inst">The copy</param>
        /// <param name="folders">Desktop and menu folders the shortcut goes in</param>
        public static string NameFor(GameInstance inst, IEnumerable<string> folders)
        {
            var game  = (ICopyBasedGame)inst.Game;
            var plain = string.Format(Properties.Resources.CopyShortcutName, game.DisplayName);
            var taken = folders.Any(folder => ShortcutFiles.PathFor(folder, plain, IsMenu(folder))
                                              is string path
                                              && File.Exists(path)
                                              && !StartsCopy(path, inst.GameDir));
            if (!taken)
            {
                return plain;
            }
            return inst.Name.IndexOf(game.DisplayName, StringComparison.OrdinalIgnoreCase) >= 0
                   && !string.Equals(inst.Name, plain, StringComparison.OrdinalIgnoreCase)
                       ? inst.Name
                       : string.Format(Properties.Resources.CopyShortcutNamedName,
                                       game.DisplayName, inst.Name);
        }

        /// <summary>What a shortcut for this copy holds</summary>
        public static ShortcutFiles.Spec SpecFor(GameInstance inst, string name)
        {
            var game = (ICopyBasedGame)inst.Game;
            var (exe, prefix) = ShortcutFiles.SelfCommand();
            var dir = Platform.FormatPath(inst.GameDir);
            return new ShortcutFiles.Spec()
            {
                Name       = name,
                Comment    = string.Format(Properties.Resources.CopyShortcutComment,
                                           game.DisplayName, inst.Name),
                Exe        = exe,
                Arguments  = prefix.Concat(new string[] { "play", FromShortcutOption, dir })
                                   .ToArray(),
                WorkingDir = dir,
                Icon       = game.ShortcutIcon(inst.GameDir),
            };
        }

        /// <summary>
        /// Adds shortcuts for a copy to the desktop and the menu, and records them
        /// </summary>
        /// <param name="inst">The copy</param>
        /// <param name="folders">Where to put them; the desktop and the menu if null</param>
        /// <returns>The shortcut files written</returns>
        public static IReadOnlyList<string> Create(GameInstance inst, IReadOnlyList<string>? folders = null)
        {
            if (inst.Game is not ICopyBasedGame
                || CopyMetadata.LoadActive(inst.GameDir) is not CopyMetadata meta)
            {
                return Array.Empty<string>();
            }
            folders ??= new string?[] { ShortcutFiles.DesktopFolder(), ShortcutFiles.MenuFolder() }
                            .OfType<string>()
                            .ToArray();
            var spec    = SpecFor(inst, NameFor(inst, folders));
            var written = new List<string>();
            foreach (var folder in folders)
            {
                try
                {
                    written.Add(ShortcutFiles.Write(folder, spec, IsMenu(folder)));
                }
                catch (Exception exc)
                {
                    log.WarnFormat("Could not add a shortcut in {0}: {1}", folder, exc.Message);
                }
            }
            meta.Shortcuts = (meta.Shortcuts ?? new List<string>())
                                 .Concat(written)
                                 .Distinct(Platform.PathComparer)
                                 .ToList();
            meta.Save(inst.GameDir);
            return written;
        }

        /// <summary>
        /// Create, for after a copy is made: a shortcut that can't be written
        /// doesn't undo the copy
        /// </summary>
        /// <returns>The shortcut files written</returns>
        public static IReadOnlyList<string> TryCreate(GameInstance inst)
        {
            try
            {
                return Create(inst);
            }
            catch (Exception exc)
            {
                log.Warn($"Could not add shortcuts for {inst.Name}", exc);
                return Array.Empty<string>();
            }
        }

        /// <summary>
        /// Removes the shortcuts CWAN made for a copy, if they still start it
        /// </summary>
        public static void Remove(string gameDir)
        {
            // Load, not LoadActive: shortcuts go even once the mods are removed
            if (CopyMetadata.Load(gameDir) is not CopyMetadata { Shortcuts: List<string> paths } meta)
            {
                return;
            }
            foreach (var path in paths.Where(p => StartsCopy(p, gameDir)))
            {
                try
                {
                    File.Delete(path);
                    log.InfoFormat("Removed shortcut {0}", path);
                }
                catch (Exception exc)
                {
                    log.WarnFormat("Could not remove shortcut {0}: {1}", path, exc.Message);
                }
            }
            meta.Shortcuts = null;
            meta.Save(gameDir);
        }

        /// <summary>
        /// Points a copy's shortcuts at the running CWAN if it has moved since they were made
        /// </summary>
        public static void Refresh(GameInstance inst)
        {
            if (inst.Game is not ICopyBasedGame
                || CopyMetadata.LoadActive(inst.GameDir) is not CopyMetadata { Shortcuts: List<string> paths })
            {
                return;
            }
            foreach (var path in paths.Where(p => StartsCopy(p, inst.GameDir)))
            {
                var name = ShortcutName(path);
                var spec = SpecFor(inst, name);
                if (ShortcutFiles.ReadCommand(path) is string current
                    && !current.Equals(ShortcutFiles.Command(spec), Platform.PathComparison))
                {
                    try
                    {
                        ShortcutFiles.Write(Path.GetDirectoryName(path)!, spec, IsMenu(Path.GetDirectoryName(path)!));
                    }
                    catch (Exception exc)
                    {
                        log.WarnFormat("Could not update shortcut {0}: {1}", path, exc.Message);
                    }
                }
            }
        }

        /// <summary>Whether a shortcut file starts this copy</summary>
        public static bool StartsCopy(string shortcutPath, string gameDir)
            => ShortcutFiles.ReadCommand(shortcutPath) is string cmd
               // SpecFor puts the copy's folder last, right after the option
               && cmd.TrimEnd().EndsWith(" " + FromShortcutOption
                                         + " " + ShortcutFiles.QuoteArg(Platform.FormatPath(gameDir)),
                                         Platform.PathComparison);

        private static bool IsMenu(string folder)
            => ShortcutFiles.MenuFolder() is string menu
               && CKANPathUtils.NormalizePath(Path.GetFullPath(folder))
                               .Equals(CKANPathUtils.NormalizePath(Path.GetFullPath(menu)),
                                       Platform.PathComparison);

        private static string ShortcutName(string path)
        {
            if (Platform.IsWindows)
            {
                return Path.GetFileNameWithoutExtension(path);
            }
            var line = Utilities.DefaultIfThrows(() => File.ReadAllLines(path))
                                ?.FirstOrDefault(l => l.StartsWith("Name=", StringComparison.Ordinal));
            return line?.Substring("Name=".Length) ?? Path.GetFileNameWithoutExtension(path);
        }

        private static readonly ILog log = LogManager.GetLogger(typeof(CopyShortcuts));
    }
}
