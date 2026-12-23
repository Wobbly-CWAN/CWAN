using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

using NUnit.Framework;

using CKAN;
using CKAN.CmdLine;
using Tests.Data;
using Tests.Core.Configuration;

namespace Tests.CmdLine
{
    /// <summary>
    /// CWAN fork (D112): the question "cwan play" asks about harmful mods
    /// </summary>
    [TestFixture]
    public class HarmfulCheckTests
    {
        [TestCase(true)]
        [TestCase(false)]
        public void ReadyToPlay_HarmfulInstalled_AsksOnceAndPassesTheAnswerOn(bool answer)
        {
            WithList(Entry("BadMod", "harmful"), (delisted, registry) =>
            {
                var asked = new List<string>();

                var ready = HarmfulCheck.ReadyToPlay(() => registry, delisted, () => { },
                                                     mods =>
                                                     {
                                                         asked.AddRange(mods.Select(d => d.mod.identifier));
                                                         return answer;
                                                     });

                Assert.AreEqual(answer, ready);
                CollectionAssert.AreEqual(new[] { "BadMod" }, asked);
            });
        }

        [TestCase("BadMod",      "author")]
        [TestCase("BadMod",      "legal")]
        [TestCase("NotInstalled", "harmful")]
        public void ReadyToPlay_NothingHarmfulInstalled_DoesNotAsk(string identifier, string reason)
        {
            WithList(Entry(identifier, reason), (delisted, registry) =>
            {
                Assert.IsTrue(HarmfulCheck.ReadyToPlay(() => registry, delisted, () => { },
                                                       MustNotAsk));
            });
        }

        [Test]
        public void ReadyToPlay_RefreshThrows_StillAsksFromTheSavedList()
        {
            WithList(Entry("BadMod", "harmful"), (delisted, registry) =>
            {
                Assert.IsFalse(HarmfulCheck.ReadyToPlay(() => registry, delisted,
                                                        () => throw new InvalidOperationException(),
                                                        mods => false));
            });
        }

        [Test]
        public void ReadyToPlay_AnythingElseFails_Starts()
        {
            WithList(Entry("BadMod", "harmful"), (delisted, registry) =>
            {
                Assert.IsTrue(HarmfulCheck.ReadyToPlay(() => registry, null, () => { }, MustNotAsk));
                Assert.IsTrue(HarmfulCheck.ReadyToPlay(() => null, delisted, () => { }, MustNotAsk));
                Assert.IsTrue(HarmfulCheck.ReadyToPlay(() => throw new IOException(), delisted,
                                                       () => { }, MustNotAsk));
                Assert.IsTrue(HarmfulCheck.ReadyToPlay(() => registry, delisted, () => { },
                                                       mods => throw new InvalidOperationException()));
            });
        }

        [Test]
        public void ReadyToPlay_ServerNeverAnswers_UsesTheSavedListSoon()
        {
            using (var never = new ManualResetEventSlim())
            {
                WithList(Entry("BadMod", "harmful"), (delisted, registry) =>
                {
                    var timer = Stopwatch.StartNew();

                    var ready = HarmfulCheck.ReadyToPlay(
                        () => registry, delisted,
                        () => delisted.RefreshIfOld(null, TimeSpan.Zero, TimeSpan.FromSeconds(3)),
                        mods => false);

                    Assert.IsFalse(ready);
                    Assert.Less(timer.Elapsed, TimeSpan.FromSeconds(5));
                },
                (url, userAgent) =>
                {
                    never.Wait(TimeSpan.FromSeconds(30));
                    return null;
                });
                never.Set();
            }
        }

        [Test]
        public void ReadyToPlay_RegistryLockedByAnotherCwan_StillReadsIt()
        {
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repoData = new TemporaryRepositoryData(new NullUser()))
            {
                using (var regMgr = RegistryManager.Instance(inst.KSP, repoData.Manager))
                {
                    regMgr.registry.RegisterModule(Module("BadMod"), Array.Empty<string>(),
                                                   inst.KSP, false);
                    regMgr.Save();
                }
                // Another CWAN is open
                File.WriteAllText(Path.Combine(inst.KSP.CkanDir, "registry.locked"),
                                  Process.GetCurrentProcess().Id.ToString());
                using (var tmp = new TemporaryDirectory())
                {
                    var delisted = List(tmp, Entry("BadMod", "harmful"), null);

                    Assert.IsFalse(HarmfulCheck.ReadyToPlay(
                        () => RegistryManager.ReadOnlyRegistry(inst.KSP, repoData.Manager),
                        delisted, () => { }, mods => false));
                }
                File.Delete(Path.Combine(inst.KSP.CkanDir, "registry.locked"));
            }
        }

        [TestCase("",       false, Description = "Ctrl-D")]
        [TestCase("\n",     false)]
        [TestCase("y\n",    false)]
        [TestCase("what\n", false, Description = "Ctrl-D after a typo")]
        [TestCase("n\n",    true)]
        [TestCase("no\n",   true)]
        public void SaysPlay_InTerminal_OnlyNoStartsTheGame(string typed, bool play)
        {
            var (oldIn, oldOut) = (Console.In, Console.Out);
            try
            {
                Console.SetIn(new StringReader(typed));
                Console.SetOut(TextWriter.Null);

                Assert.AreEqual(play, HarmfulCheck.SaysPlay(new ConsoleUser(false)));
            }
            finally
            {
                Console.SetIn(oldIn);
                Console.SetOut(oldOut);
            }
        }

        private static bool MustNotAsk(IReadOnlyList<(InstalledModule mod, DelistedMod why)> mods)
        {
            Assert.Fail("Asked about " + string.Join(", ", mods.Select(d => d.mod.identifier)));
            return false;
        }

        private static string Entry(string identifier, string reason)
            => $"\"{identifier}\": {{\"status\": \"delisted\", \"reason\": \"{reason}\"}}";

        private static CkanModule Module(string identifier)
            => CkanModule.FromJson($@"{{
                ""spec_version"": 1,
                ""identifier"":   ""{identifier}"",
                ""version"":      ""1.0"",
                ""download"":     ""https://example.com/mod.zip""
            }}");

        /// <summary>A list with one saved download and the given way to get another</summary>
        private static DelistedMods List(string dir, string entry,
                                         Func<Uri, string?, string?>? download)
        {
            var cache = Path.Combine(dir, "delisted.json");
            File.WriteAllText(cache, $"{{\"spec\": 1, \"mods\": {{{entry}}}}}");
            return new DelistedMods(new Uri("https://catalog.example/delisted.json"),
                                    cache, download ?? ((u, a) => null));
        }

        private static void WithList(string                          entry,
                                     Action<DelistedMods, Registry>  test,
                                     Func<Uri, string?, string?>?    download = null)
        {
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repoData = new TemporaryRepositoryData(new NullUser()))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager))
            using (var tmp      = new TemporaryDirectory())
            {
                regMgr.registry.RegisterModule(Module("BadMod"), Array.Empty<string>(),
                                               inst.KSP, false);
                test(List(tmp, entry, download), regMgr.registry);
            }
        }
    }
}
