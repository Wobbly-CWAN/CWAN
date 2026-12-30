using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

using NUnit.Framework;

using CKAN;

using Tests.Data;

namespace Tests.Core.Registry
{
    /// <summary>
    /// CWAN fork: the lock between processes, which is where it has to work. Each test starts
    /// LockHolder, built beside the tests, several times at once.
    /// </summary>
    [TestFixture]
    [Category("Stress")]
    public class RegistryLockStressTests
    {
        private const int Holders = 6;

        [Test]
        public void Acquire_ManyProcessesOnLeftover_OneHolder()
        {
            using (var dir = new TemporaryDirectory(Path.Combine(Path.GetTempPath(),
                                                                 Path.GetRandomFileName())))
            {
                var path = Path.Combine(dir, "registry.locked");
                for (var round = 1; round <= 20; ++round)
                {
                    File.WriteAllText(path, "999999999");

                    var (answers, codes) = Race(path, 0);

                    var all = $"round {round}: {string.Join(" | ", answers)}";
                    CollectionAssert.AreEqual(Enumerable.Repeat(0, Holders), codes, all);
                    Assert.AreEqual(1, answers.Count(a => a == "HELD"), all);
                    Assert.AreEqual(Holders - 1, answers.Count(a => a == "NO Live InUse"), all);
                    Assert.IsFalse(File.Exists(path), all);
                }
            }
        }

        [Test]
        public void Acquire_HoldersInTurn_NeverTwo()
        {
            using (var dir = new TemporaryDirectory(Path.Combine(Path.GetTempPath(),
                                                                 Path.GetRandomFileName())))
            {
                var path = Path.Combine(dir, "registry.locked");
                var log  = path + ".log";
                for (var round = 1; round <= 5; ++round)
                {
                    File.Delete(log);

                    var (answers, codes) = Race(path, 15, "turn");

                    var lines = File.Exists(log) ? File.ReadAllLines(log) : new string[0];
                    var all = $"round {round}: {string.Join(" | ", answers)};"
                              + $" log: {string.Join(", ", lines)}";
                    CollectionAssert.AreEqual(Enumerable.Repeat(0, Holders), codes, all);
                    CollectionAssert.AreEqual(Enumerable.Repeat("DONE", Holders), answers, all);
                    Assert.AreEqual(2 * Holders, lines.Length, all);
                    for (var i = 0; i < lines.Length; i += 2)
                    {
                        StringAssert.StartsWith("in ", lines[i], all);
                        Assert.AreEqual("out " + lines[i].Substring(3), lines[i + 1], all);
                    }
                }
            }
        }

        /// <summary>Start the helpers, let them go at one instant, and take what each says</summary>
        private static (string[] Answers, int[] Codes) Race(string path, int hold, string mode = "")
        {
            var helpers = new List<Process>();
            try
            {
                for (var i = 0; i < Holders; ++i)
                {
                    helpers.Add(Start($"\"{path}\" {hold} {mode}"));
                }
                foreach (var helper in helpers)
                {
                    var line = Line(helper);
                    Assert.AreEqual("READY", line, "helper didn't get ready");
                }
                var at = DateTime.UtcNow.Ticks + TimeSpan.FromMilliseconds(200).Ticks;
                foreach (var helper in helpers)
                {
                    helper.StandardInput.WriteLine(at);
                    helper.StandardInput.Flush();
                }
                var answers = helpers.Select(Line).ToArray();
                // Every answer is in: now the holder may let go
                foreach (var helper in helpers)
                {
                    try
                    {
                        helper.StandardInput.Close();
                    }
                    catch (IOException)
                    {
                        // It has ended already
                    }
                }
                var codes = helpers.Select(helper =>
                {
                    Assert.IsTrue(helper.WaitForExit(30000), "helper didn't end");
                    return helper.ExitCode;
                }).ToArray();
                return (answers, codes);
            }
            finally
            {
                foreach (var helper in helpers)
                {
                    if (!helper.HasExited)
                    {
                        helper.Kill();
                        helper.WaitForExit();
                    }
                    helper.Dispose();
                }
            }
        }

        private static string Line(Process helper)
        {
            var line = helper.StandardOutput.ReadLineAsync();
            Assert.IsTrue(line.Wait(30000), "helper said nothing for 30 s");
            return line.Result ?? "(helper ended without a word)";
        }

        internal static Process Start(string arguments)
        {
            var folder = TestContext.CurrentContext.TestDirectory;
#if NETFRAMEWORK
            var exe = Path.Combine(folder, "LockHolder.exe");
            if (Platform.IsMono)
            {
                using (var self = Process.GetCurrentProcess())
                {
                    return Start(self.MainModule!.FileName!, $"\"{exe}\" {arguments}");
                }
            }
            return Start(exe, arguments);
#else
            // With the tests' own runtime settings and file list. Beside the Windows window
            // tests, log4net's System.Configuration.ConfigurationManager comes with the desktop
            // runtime and isn't copied, and the helper's own settings ask for the base runtime only
            return Start(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
                         $"exec --runtimeconfig \"{Path.Combine(folder, "CKAN.Tests.runtimeconfig.json")}\""
                         + $" --depsfile \"{Path.Combine(folder, "CKAN.Tests.deps.json")}\""
                         + $" \"{Path.Combine(folder, "LockHolder.dll")}\" {arguments}");
#endif
        }

        /// <remarks>Ignored, not passed, where the program that runs the helper isn't there</remarks>
        private static Process Start(string program, string arguments)
        {
            try
            {
                return Process.Start(new ProcessStartInfo(program, arguments)
                                     {
                                         UseShellExecute        = false,
                                         CreateNoWindow         = true,
                                         RedirectStandardInput  = true,
                                         RedirectStandardOutput = true,
                                     })!;
            }
            catch (System.ComponentModel.Win32Exception exc)
            {
                Assert.Ignore($"Not run: the LockHolder helper can't be started with \"{program}\": {exc.Message}");
                throw;
            }
        }
    }
}
