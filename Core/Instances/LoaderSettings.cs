using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using log4net;

namespace CKAN.Instances
{
    /// <summary>
    /// CWAN fork: BepInEx.cfg of a game modded in place. The loader package owns it, so an
    /// update or removal of the loader would reset the player's changes. A changed one is
    /// copied to CWAN/BepInEx.cfg.player before a change, and put back after it.
    /// </summary>
    internal static class LoaderSettings
    {
        /// <summary>The settings file, relative to the game</summary>
        public const string Cfg = "BepInEx/config/BepInEx.cfg";

        /// <summary>The file as the installed loader shipped it</summary>
        public static string ShippedPath(string gameDir)
            => Path.Combine(gameDir, GameInstance.CkanDirName, "BepInEx.cfg.shipped");

        /// <summary>The player's own file, until it is back in its place</summary>
        public static string PlayerPath(string gameDir)
            => Path.Combine(gameDir, GameInstance.CkanDirName, "BepInEx.cfg.player");

        /// <summary>Which installation of the loader is there, or null if none is</summary>
        public static string? Loader(Registry reg)
            => reg.FileOwner(Cfg) is InstalledModule module
                   ? $"{module.identifier} {module.Module.version} {module.InstallTime.ToUniversalTime():o}"
                   : null;

        /// <summary>
        /// Before a change: copy the file if the player changed it. A copy that is there
        /// already is of an unfinished change, and stays.
        /// </summary>
        public static void SetAside(string gameDir, Registry reg)
        {
            var cfg    = InGame(gameDir);
            var player = PlayerPath(gameDir);
            if (Loader(reg) != null && !File.Exists(player) && File.Exists(cfg)
                && Changed(gameDir, cfg))
            {
                SafeFile.Write(player, File.ReadAllBytes(cfg));
                LoaderSwitch.OnStep("settings set aside");
            }
        }

        /// <summary>
        /// Whether there is nothing of the player's in the settings, before a change
        /// </summary>
        public static bool Unchanged(string gameDir, Registry reg)
            => Loader(reg) != null
               && !File.Exists(PlayerPath(gameDir))
               && (!File.Exists(InGame(gameDir)) || !Changed(gameDir, InGame(gameDir)));

        /// <summary>
        /// Before the repair of a change that began with unchanged settings: a different file
        /// is what the other loader version shipped, so it must not come back as the player's.
        /// The player may have changed it since the crash all the same, so keep a copy.
        /// </summary>
        public static void KeepCopy(string gameDir, Func<string> newKeptDir)
        {
            var cfg = InGame(gameDir);
            if (!File.Exists(PlayerPath(gameDir)) && File.Exists(cfg) && Changed(gameDir, cfg))
            {
                SafeFile.Write(Path.Combine(newKeptDir(), Cfg), File.ReadAllBytes(cfg));
                LoaderSwitch.OnStep("settings copy kept");
            }
        }

        /// <summary>
        /// The registry was lost, so a new loader comes: if the settings are surely the
        /// player's, set them aside for it
        /// </summary>
        public static void SetAsideUnowned(string gameDir)
        {
            var cfg = InGame(gameDir);
            if (!File.Exists(PlayerPath(gameDir)) && File.Exists(ShippedPath(gameDir))
                && File.Exists(cfg) && Changed(gameDir, cfg))
            {
                SafeFile.Write(PlayerPath(gameDir), File.ReadAllBytes(cfg));
                LoaderSwitch.OnStep("settings set aside");
            }
        }

        /// <summary>
        /// After a change: remember what a newly installed loader shipped, then put the
        /// player's file back
        /// </summary>
        /// <param name="gameDir">The game's folder</param>
        /// <param name="reg">Its registry</param>
        /// <param name="before">The loader installed when the change started</param>
        /// <param name="newKeptDir">A folder for a file that would be overwritten</param>
        public static void PutRight(string       gameDir,
                                    Registry     reg,
                                    string?      before,
                                    Func<string> newKeptDir)
        {
            if (Loader(reg) is not string now)
            {
                // The player's copy waits for the next loader
                return;
            }
            var cfg = InGame(gameDir);
            // Never take any other file for the shipped one: it may be the player's.
            // The stamp finds a loader installed by a change that was cut short.
            if (File.Exists(cfg) && (now != before || Stamp(gameDir) is string stamp && stamp != now))
            {
                SafeFile.Write(ShippedPath(gameDir),
                               $"{File.ReadAllText(cfg)}\n{StampPrefix}{now}\n");
                LoaderSwitch.OnStep("shipped settings stored");
            }
            var player = PlayerPath(gameDir);
            if (!File.Exists(player))
            {
                return;
            }
            var contents = File.ReadAllBytes(player);
            if (File.Exists(cfg) && !File.ReadAllBytes(cfg).SequenceEqual(contents))
            {
                // Somebody changed it since the copy was made
                if (Changed(gameDir, cfg))
                {
                    var kept = Path.Combine(newKeptDir(), Cfg);
                    SafeFile.Write(kept, File.ReadAllBytes(cfg));
                    LoaderSwitch.OnStep("newer settings kept");
                }
            }
            SafeFile.Write(cfg, contents);
            LoaderSwitch.OnStep("settings put back");
            SafeFile.Delete(player);
            LoaderSwitch.OnStep("settings copy deleted");
        }

        /// <summary>
        /// Whether the settings differ from the shipped ones. BepInEx adds comments and
        /// entries of its own, so an entry that isn't shipped counts only if it isn't at its
        /// default. Without a shipped file nobody can tell, so it counts as changed.
        /// </summary>
        public static bool Changed(string gameDir, string path)
        {
            var shipped = ShippedPath(gameDir);
            if (!File.Exists(shipped))
            {
                return true;
            }
            var old = Entries(File.ReadAllText(shipped));
            var now = Entries(File.ReadAllText(path));
            return old.Any(kvp => !now.TryGetValue(kvp.Key, out var entry)
                                  || entry.Value != kvp.Value.Value)
                   || now.Any(kvp => !old.ContainsKey(kvp.Key)
                                     && kvp.Value.Value != kvp.Value.Default);
        }

        /// <summary>The entries by section and key, with their defaults if a comment says it</summary>
        private static Dictionary<(string, string), (string Value, string? Default)> Entries(string text)
        {
            var     entries = new Dictionary<(string, string), (string, string?)>();
            var     section = "";
            string? byDefault = null;
            foreach (var line in text.Split('\n').Select(l => l.Trim()))
            {
                if (line.StartsWith(DefaultPrefix, StringComparison.Ordinal))
                {
                    byDefault = line.Substring(DefaultPrefix.Length).Trim();
                }
                else if (line.Length == 0)
                {
                    byDefault = null;
                }
                else if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    section = line;
                }
                else if (!line.StartsWith("#") && line.IndexOf('=') is var at and > 0)
                {
                    entries[(section, line.Substring(0, at).Trim())] = (line.Substring(at + 1).Trim(),
                                                                        byDefault);
                    byDefault = null;
                }
            }
            return entries;
        }

        /// <summary>Which installation the shipped file is of, or null</summary>
        private static string? Stamp(string gameDir)
        {
            var shipped = ShippedPath(gameDir);
            return File.Exists(shipped)
                       ? File.ReadLines(shipped)
                             .LastOrDefault(l => l.StartsWith(StampPrefix, StringComparison.Ordinal))
                             ?.Substring(StampPrefix.Length)
                       : null;
        }

        private static string InGame(string gameDir)
            => Path.Combine(gameDir, Cfg);

        private const string DefaultPrefix = "# Default value:";
        private const string StampPrefix   = "# CWAN installed: ";
    }
}
