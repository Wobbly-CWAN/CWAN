using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

using NUnit.Framework;

using CKAN;
using CKAN.CmdLine;
using CKAN.Instances;
using CKAN.IO;

using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: while another CWAN has a game modded in place, everything says so and
    /// nothing is changed
    /// </summary>
    [TestFixture]
    public class InPlaceLockedTests
    {
        [SetUp]
        public void SetUp()
        {
            f    = new InPlaceFixture();
            inst = f.Modded();
            RegistryManager.DisposeAll();
            // Another CWAN: the lock of a process that runs
            File.WriteAllText(f.InGame("CWAN/registry.locked"),
                              Process.GetCurrentProcess().Id.ToString());
            before = f.GameFiles();
        }

        [TearDown]
        public void TearDown()
        {
            CollectionAssert.AreEqual(before, f.GameFiles());
            f.Dispose();
        }

        private static readonly string T25 = new Problem(ProblemCode.T25).Text;

        [Test]
        public void Registry_SaysItInTheWindowsQuestion()
        {
            var kraken = Assert.Throws<RegistryInUseKraken>(() => f.Registry(inst));

            Assert.AreEqual(T25, kraken!.Message);
            Assert.AreEqual(CKANPathUtils.NormalizePath(f.InGame("CWAN/registry.locked")),
                            CKANPathUtils.NormalizePath(kraken.lockfilePath));
        }

        [TestCase("enable"), TestCase("unmod")]
        public void EnableAndUnmod_Refused(string what)
        {
            var kraken = Assert.Throws<InPlaceRefusedKraken>(() =>
            {
                if (what == "unmod")
                {
                    f.Modding.Unmod(inst);
                }
                else
                {
                    // A registry of a test catalog can't be read back
                    foreach (var file in new[] { "CWAN/instance.json", "CWAN/registry.json" })
                    {
                        File.Delete(f.InGame(file));
                        before.Remove(file);
                    }
                    f.Modding.Enable(f.Source);
                }
            });

            Assert.AreEqual(ProblemCode.T25, kraken!.Problem.Code);
        }

        [TestCase("remove", "TestMod-IL2CPP"),
         TestCase("install", "LooseMod-IL2CPP"),
         TestCase("upgrade", "--all"),
         TestCase("mark", "auto", "TestMod-IL2CPP")]
        public void Command_PrintsItAndFails(params string[] args)
        {
            var all = new List<string>(args) { "--instance", inst.Name };

            Assert.AreEqual(Exit.ERROR,
                            MainClass.Execute(f.Manager, new CommonOptions(), all.ToArray(), f.User));

            CollectionAssert.Contains(f.User.Errors, T25);
        }

        private InPlaceFixture                   f      = null!;
        private CKAN.GameInstance                inst   = null!;
        private SortedDictionary<string, string> before = null!;
    }
}
