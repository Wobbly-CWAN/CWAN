using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

using NUnit.Framework;

using CKAN;
using CKAN.IO;
using Tests.Data;

namespace Tests.Core.IO
{
    /// <summary>
    /// CWAN fork (D35): the shortcut file formats, without touching the real desktop
    /// </summary>
    [TestFixture]
    public class ShortcutFilesTests
    {
        [TestCase("play",                 ExpectedResult = "play")]
        [TestCase("--from-shortcut",      ExpectedResult = "--from-shortcut")]
        [TestCase("/home/u/Games/CWAN/Wobbly Life (modded)",
                  ExpectedResult = "\"/home/u/Games/CWAN/Wobbly Life (modded)\"")]
        [TestCase("100%",                 ExpectedResult = "100%%")]
        // In the file a literal backslash in a quoted argument takes four backslashes
        [TestCase(@"a\b",                 ExpectedResult = @"""a\\\\b""")]
        [TestCase("a\"b",                 ExpectedResult = @"""a\\""b""")]
        [TestCase("$HOME",                ExpectedResult = @"""\\$HOME""")]
        [TestCase("",                     ExpectedResult = "\"\"")]
        public string QuoteExecArg_ReservedCharacters_QuotedPerTheSpec(string arg)
            => ShortcutFiles.QuoteExecArg(arg);

        [Test]
        public void DesktopEntry_Spec_LaunchableEntry()
        {
            var text = ShortcutFiles.DesktopEntry(new ShortcutFiles.Spec()
            {
                Name       = "Wobbly Life (modded)",
                Comment    = "Wobbly Life with mods",
                Exe        = "/usr/bin/mono",
                Arguments  = new string[] { "/opt/cwan/cwan.exe", "play", "--from-shortcut",
                                            "/home/u/Games/CWAN/Wobbly Life (modded)" },
                WorkingDir = "/home/u/Games/CWAN/Wobbly Life (modded)",
                Icon       = "steam_icon_1211020",
            });

            StringAssert.StartsWith("[Desktop Entry]\n", text);
            StringAssert.Contains("\nType=Application\n", text);
            StringAssert.Contains("\nName=Wobbly Life (modded)\n", text);
            StringAssert.Contains("\nExec=/usr/bin/mono /opt/cwan/cwan.exe play --from-shortcut \"/home/u/Games/CWAN/Wobbly Life (modded)\"\n",
                                  text);
            StringAssert.Contains("\nPath=/home/u/Games/CWAN/Wobbly Life (modded)\n", text);
            StringAssert.Contains("\nIcon=steam_icon_1211020\n", text);
            StringAssert.Contains("\nTerminal=false\n", text);
        }

        [Test]
        public void DesktopEntry_NameWithNewline_Escaped()
        {
            var text = ShortcutFiles.DesktopEntry(new ShortcutFiles.Spec()
            {
                Name = "two\nlines",
                Exe  = "/bin/true",
            });

            StringAssert.Contains("\nName=two\\nlines\n", text);
        }

        // Arguments separated by |
        [TestCase(@"play|--from-shortcut|C:\Games\CWAN\Wobbly Life (modded)",
                  ExpectedResult = @"play --from-shortcut ""C:\Games\CWAN\Wobbly Life (modded)""")]
        // Backslashes before the closing quote are doubled, so it isn't escaped
        [TestCase(@"C:\a b\", ExpectedResult = @"""C:\a b\\""")]
        [TestCase("a\"b",     ExpectedResult = @"""a\""b""")]
        [TestCase("",          ExpectedResult = "\"\"")]
        public string WindowsArguments_Arguments_QuotedForCommandLineToArgv(string args)
            => ShortcutFiles.WindowsArguments(args.Split('|'));

        [Test]
        public void XdgUserDir_HomeRelativeAbsoluteAndRelative_Resolved()
        {
            using (var dir = new TemporaryDirectory())
            {
                var file = Path.Combine(dir, "user-dirs.dirs");
                File.WriteAllLines(file, new string[]
                {
                    "# This file is written by xdg-user-dirs-update",
                    "XDG_DESKTOP_DIR=\"$HOME/Bureau\"",
                    "XDG_MUSIC_DIR=\"/data/Music\"",
                    "XDG_VIDEOS_DIR=\"Videos\"",
                });

                Assert.AreEqual("/home/u/Bureau", ShortcutFiles.XdgUserDir(file, "XDG_DESKTOP_DIR", "/home/u"));
                Assert.AreEqual("/data/Music",    ShortcutFiles.XdgUserDir(file, "XDG_MUSIC_DIR", "/home/u"));
                Assert.IsNull(ShortcutFiles.XdgUserDir(file, "XDG_VIDEOS_DIR", "/home/u"));
                Assert.IsNull(ShortcutFiles.XdgUserDir(file, "XDG_PICTURES_DIR", "/home/u"));
                Assert.IsNull(ShortcutFiles.XdgUserDir(Path.Combine(dir, "missing"), "XDG_DESKTOP_DIR", "/home/u"));
            }
        }

        [Test]
        public void PathFor_DesktopAndMenu_PlatformFileNames()
        {
            var desktop = ShortcutFiles.PathFor("folder", "Wobbly Life (modded)", false);
            var menu    = ShortcutFiles.PathFor("folder", "Wobbly Life (modded)", true);
            if (Platform.IsWindows)
            {
                Assert.AreEqual(Path.Combine("folder", "Wobbly Life (modded).lnk"), desktop);
                Assert.AreEqual(Path.Combine("folder", "Wobbly Life (modded).lnk"), menu);
            }
            else
            {
                Assert.AreEqual(Path.Combine("folder", "Wobbly Life (modded).desktop"), desktop);
                // Menus find entries by file name, so keep it plain
                Assert.AreEqual(Path.Combine("folder", "cwan-wobbly-life-modded.desktop"), menu);
            }
        }

        /// <summary>
        /// The real test of the Exec quoting: GLib's launcher, which desktops use,
        /// must hand the program exactly the arguments the spec has
        /// </summary>
        [Test]
        [Platform(Exclude = "Win")]
        public void Write_LaunchedByGio_ArgumentsArriveUnchanged()
        {
            Assume.That(File.Exists("/usr/bin/gio") && File.Exists("/bin/sh"), "needs gio");
            using (var dir = new TemporaryDirectory())
            {
                var outFile = Path.Combine(dir, "args.txt");
                var script  = Path.Combine(dir, "print args.sh");
                File.WriteAllText(script, "out=\"$1\"; shift; for a in \"$@\"; do printf '%s\\n' \"$a\"; done > \"$out.tmp\" && mv \"$out.tmp\" \"$out\"\n");
                var args = new string[] { "play", "--from-shortcut", "/games/CWAN/Wobbly Life 1.2.0.0 (modded)",
                                          @"C:\x", "$HOME", "100%", "it's", "q\"uote", "back`tick" };
                var path = ShortcutFiles.Write(dir, new ShortcutFiles.Spec()
                {
                    Name      = "Args test",
                    Exe       = "/bin/sh",
                    Arguments = args.Prepend(outFile).Prepend(script).ToArray(),
                }, false);

                using (var gio = Process.Start(new ProcessStartInfo("/usr/bin/gio",
                                                                    "launch \"" + path + "\"")
                                               {
                                                   UseShellExecute = false,
                                               })!)
                {
                    gio.WaitForExit(10000);
                    if (!gio.HasExited || gio.ExitCode != 0)
                    {
                        Assert.Inconclusive("gio couldn't launch anything here");
                    }
                }
                for (var i = 0; i < 50 && !File.Exists(outFile); ++i)
                {
                    Thread.Sleep(100);
                }

                CollectionAssert.AreEqual(args, File.ReadAllLines(outFile));
            }
        }

        [Test]
        public void WriteAndReadCommand_Spec_RoundTrips()
        {
            using (var dir = new TemporaryDirectory())
            {
                var spec = new ShortcutFiles.Spec()
                {
                    Name      = "Wobbly Life (modded)",
                    Exe       = Path.Combine(dir, "cwan.exe"),
                    Arguments = new string[] { "play", "--from-shortcut", Path.Combine(dir.Directory.FullName, "My Copy") },
                };

                var path = ShortcutFiles.Write(dir, spec, false);

                FileAssert.Exists(path);
                Assert.AreEqual(ShortcutFiles.Command(spec), ShortcutFiles.ReadCommand(path));
            }
        }
    }
}
