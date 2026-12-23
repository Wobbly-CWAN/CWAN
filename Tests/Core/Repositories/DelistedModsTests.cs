using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;

using ICSharpCode.SharpZipLib.GZip;
using ICSharpCode.SharpZipLib.Tar;
using NUnit.Framework;

using CKAN;
using CKAN.Games.WobblyLife;
using Tests.Data;
using Tests.Core.Configuration;

namespace Tests.Core.Repositories
{
    /// <summary>
    /// CWAN fork (D112): delisted.json and what the player has been told about it
    /// </summary>
    [TestFixture]
    public class DelistedModsTests
    {
        private static readonly Uri Url = new Uri("https://catalog.example/delisted.json");

        private static string ListJson(string mods)
            => $"{{\"spec\": 1, \"mods\": {{{mods}}}}}";

        private static string Entry(string identifier, string reason = "author", string since = "2026-12-23")
            => $"\"{identifier}\": {{\"status\": \"delisted\", \"reason\": \"{reason}\", \"since\": \"{since}\"}}";

        [Test]
        public void Parse_Valid_ReadsEveryField()
        {
            var mods = DelistedMods.Parse(ListJson($"{Entry("AlphaMod")}, {Entry("BetaMod", "harmful", "2027-01-02")}"))!;

            CollectionAssert.AreEquivalent(new string[] { "AlphaMod", "BetaMod" }, mods.Keys);
            Assert.AreEqual(DelistReason.Author, mods["AlphaMod"].Reason);
            Assert.AreEqual("2026-12-23", mods["AlphaMod"].Since);
            Assert.AreEqual("AlphaMod|Author|2026-12-23", mods["AlphaMod"].Key);
            Assert.AreEqual(DelistReason.Harmful, mods["BetaMod"].Reason);
        }

        [Test]
        public void Parse_Empty_NoMods()
        {
            CollectionAssert.IsEmpty(DelistedMods.Parse(ListJson(""))!);
        }

        [TestCase("")]
        [TestCase("null")]
        [TestCase("[1]")]
        [TestCase("<html>404</html>")]
        [TestCase("{\"mods\": {}}")]
        [TestCase("{\"spec\": 2, \"mods\": {}}")]
        [TestCase("{\"spec\": \"1\", \"mods\": {}}")]
        [TestCase("{\"spec\": 1}")]
        [TestCase("{\"spec\": 1, \"mods\": []}")]
        [TestCase("{\"spec\": 1, \"mods\": {")]
        public void Parse_NotAListWeUnderstand_Null(string json)
        {
            Assert.IsNull(DelistedMods.Parse(json));
        }

        [TestCase("\"reason\": \"legal\"")]
        [TestCase("\"reason\": 3")]
        [TestCase("\"other\": 1")]
        public void Parse_UnknownReason_Unknown(string field)
        {
            var mods = DelistedMods.Parse(ListJson($"\"AlphaMod\": {{\"status\": \"delisted\", {field}}}"))!;

            Assert.AreEqual(DelistReason.Unknown, mods["AlphaMod"].Reason);
            Assert.IsNull(mods["AlphaMod"].Since);
        }

        [TestCase("{\"status\": \"deprecated\"}")]
        [TestCase("{\"reason\": \"author\"}")]
        [TestCase("\"delisted\"")]
        public void Parse_UnknownStatus_Skipped(string mod)
        {
            var mods = DelistedMods.Parse(ListJson($"\"AlphaMod\": {mod}, {Entry("BetaMod")}"))!;

            CollectionAssert.AreEquivalent(new string[] { "BetaMod" }, mods.Keys);
        }

        [Test]
        public void Refresh_Success_UsedAndCachedForNextTime()
        {
            using (var tmp = new TemporaryDirectory())
            {
                var cache = Path.Combine(tmp, "sub", "delisted.json");
                new DelistedMods(Url, cache, (u, a) => ListJson(Entry("AlphaMod", "harmful"))).Refresh(null);

                Assert.AreEqual(DelistReason.Harmful, FindIn(new DelistedMods(Url, cache), "AlphaMod")?.Reason);
            }
        }

        [TestCase(null)]
        [TestCase("not json")]
        [TestCase("{\"spec\": 2, \"mods\": {}}")]
        public void Refresh_Failure_KeepsTheCache(string? answer)
        {
            using (var tmp = new TemporaryDirectory())
            {
                var cache = Path.Combine(tmp, "delisted.json");
                File.WriteAllText(cache, ListJson(Entry("AlphaMod", "harmful")));
                var list = new DelistedMods(Url, cache, (u, a) => answer);
                list.Refresh(null);
                new DelistedMods(Url, cache, (u, a) => throw new WebException("404")).Refresh(null);

                Assert.IsNotNull(FindIn(list, "AlphaMod"));
                Assert.IsNotNull(FindIn(new DelistedMods(Url, cache), "AlphaMod"));
            }
        }

        [Test]
        public void Refresh_EmptyList_ReplacesTheCache()
        {
            using (var tmp = new TemporaryDirectory())
            {
                var cache = Path.Combine(tmp, "delisted.json");
                File.WriteAllText(cache, ListJson(Entry("AlphaMod", "harmful")));
                var list = new DelistedMods(Url, cache, (u, a) => ListJson(""));
                Assert.IsNotNull(FindIn(list, "AlphaMod"));
                list.Refresh(null);

                Assert.IsNull(FindIn(list, "AlphaMod"));
                Assert.IsNull(FindIn(new DelistedMods(Url, cache), "AlphaMod"));
            }
        }

        [Test]
        public void Refresh_CacheCantBeWritten_StillUsed()
        {
            using (var tmp = new TemporaryDirectory())
            {
                // The cache path is a folder
                var list = new DelistedMods(Url, tmp, (u, a) => ListJson(Entry("AlphaMod", "harmful")));
                list.Refresh(null);

                Assert.IsNotNull(FindIn(list, "AlphaMod"));
            }
        }

        [Test]
        public void RefreshIfOld_TriedLately_NoDownload()
        {
            using (var tmp = new TemporaryDirectory())
            {
                int downloads = 0;
                var list = new DelistedMods(Url, Path.Combine(tmp, "delisted.json"),
                                            (u, a) => { ++downloads; throw new WebException("offline"); });
                list.RefreshIfOld(null, TimeSpan.FromMinutes(15), TimeSpan.FromSeconds(30));
                Assert.AreEqual(1, downloads);
                list.RefreshIfOld(null, TimeSpan.FromMinutes(15), TimeSpan.FromSeconds(30));
                Assert.AreEqual(1, downloads);
                list.RefreshIfOld(null, TimeSpan.Zero, TimeSpan.FromSeconds(30));
                Assert.AreEqual(2, downloads);
            }
        }

        [Test]
        public void RefreshIfOld_SlowDownload_DoesNotHoldUpTheCaller()
        {
            using (var tmp = new TemporaryDirectory())
            using (var go  = new ManualResetEventSlim())
            {
                var list = new DelistedMods(Url, Path.Combine(tmp, "delisted.json"),
                                            (u, a) =>
                                            {
                                                go.Wait();
                                                return ListJson(Entry("AlphaMod", "harmful"));
                                            });
                list.RefreshIfOld(null, TimeSpan.Zero, TimeSpan.FromMilliseconds(50));
                Assert.IsNull(FindIn(list, "AlphaMod"));

                // It still arrives
                go.Set();
                Assert.IsTrue(SpinWait.SpinUntil(() => FindIn(list, "AlphaMod") != null,
                                                 TimeSpan.FromSeconds(30)));
            }
        }

        [Test]
        public void Suffix_Harmful_DependsOnInstalled()
        {
            var harmful = new DelistedMod("AlphaMod", DelistReason.Harmful, null);

            Assert.AreEqual(" (harmful, please remove)", harmful.Suffix());
            Assert.AreEqual(" (harmful, don't install)", harmful.Suffix(false));
        }

        [Test]
        public void Find_BrokenCache_NothingDelisted()
        {
            using (var tmp = new TemporaryDirectory())
            {
                var cache = Path.Combine(tmp, "delisted.json");
                File.WriteAllText(cache, "{\"spec\": 1, \"mods\": {");

                Assert.IsNull(FindIn(new DelistedMods(Url, cache), "AlphaMod"));
            }
        }

        [TestCase("author",  false)]
        [TestCase("legal",   false)]
        [TestCase("harmful", true)]
        public void Find_RepositoryStillOffersIt_OnlyHarmfulCounts(string reason, bool delisted)
        {
            var repo = new Repository("test", "https://catalog.example/catalog.tar.gz");
            var user = new NullUser();
            using (var repoData = new TemporaryRepositoryData(user, new Dictionary<Repository, RepositoryData>
                   {
                       { repo, RepositoryData.FromStream(Catalog(), new WobblyLife(), new Progress<long>()) },
                   }))
            using (var tmp = new TemporaryDirectory())
            {
                repoData.Manager.Prepopulate(new[] { repo }, null);
                var list = new DelistedMods(Url, Path.Combine(tmp, "delisted.json"),
                                            (u, a) => ListJson($"{Entry("TestMod", reason)}, {Entry("GoneMod", reason)}"));
                list.Refresh(null);

                Assert.AreEqual(delisted, list.Find("TestMod", repoData.Manager, new[] { repo }) != null);
                Assert.IsNotNull(list.Find("GoneMod", repoData.Manager, new[] { repo }));
                Assert.IsNull(list.Find("OtherMod", repoData.Manager, new[] { repo }));
            }
        }

        [Test]
        public void ForGame_WobblyLife_Shared()
        {
            Assert.IsNotNull(DelistedMods.ForGame(new WobblyLife()));
            Assert.AreSame(DelistedMods.ForGame(new WobblyLife()), DelistedMods.ForGame(new WobblyLife()));
        }

        [Test]
        public void InstalledHarmful_OnlyHarmfulOnes_WhateverTheCatalogOffers()
        {
            var user = new NullUser();
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repoData = new TemporaryRepositoryData(user))
            using (var regMgr   = RegistryManager.Instance(inst.KSP, repoData.Manager))
            using (var tmp      = new TemporaryDirectory())
            {
                foreach (var ident in new[] { "AlphaMod", "BetaMod", "GammaMod" })
                {
                    regMgr.registry.RegisterModule(
                        CkanModule.FromJson($@"{{""spec_version"": 1, ""identifier"": ""{ident}"",
                                                 ""version"": ""1.0"",
                                                 ""download"": ""https://example.com/{ident}.zip""}}"),
                        Array.Empty<string>(), inst.KSP, false);
                }
                var list = new DelistedMods(Url, Path.Combine(tmp, "delisted.json"),
                                            (u, a) => ListJson($"{Entry("AlphaMod", "harmful")}, {Entry("BetaMod")}, {Entry("OtherMod", "harmful")}"));
                list.Refresh(null);

                CollectionAssert.AreEqual(new[] { "AlphaMod" },
                                          list.InstalledHarmful(regMgr.registry)
                                              .Select(d => d.mod.identifier));
            }
        }

        [Test]
        public void Seen_RoundTrip()
        {
            using (var tmp = new TemporaryDirectory())
            {
                var path = Path.Combine(tmp, "CWAN", DelistedSeen.FileName);
                var seen = DelistedSeen.Load(path);
                CollectionAssert.IsEmpty(seen.Told);
                seen.Told.Add("AlphaMod|Author|2026-12-23");
                seen.Play.Add("BetaMod|Harmful|2026-12-23");
                seen.Save();

                var again = DelistedSeen.Load(path);
                CollectionAssert.AreEquivalent(seen.Told, again.Told);
                CollectionAssert.AreEquivalent(seen.Play, again.Play);
            }
        }

        [TestCase("")]
        [TestCase("[1]")]
        [TestCase("{\"told\": 3}")]
        [TestCase("{\"told\": [")]
        public void Seen_BrokenFile_Empty(string contents)
        {
            using (var tmp = new TemporaryDirectory())
            {
                var path = Path.Combine(tmp, DelistedSeen.FileName);
                File.WriteAllText(path, contents);
                var seen = DelistedSeen.Load(path);

                CollectionAssert.IsEmpty(seen.Told);
                CollectionAssert.IsEmpty(seen.Play);
            }
        }

        [Test]
        public void Seen_ChangedReasonOrDate_AnnouncedAgain()
        {
            var told = new DelistedMod("AlphaMod", DelistReason.Author, "2026-12-23").Key;

            Assert.AreNotEqual(told, new DelistedMod("AlphaMod", DelistReason.Harmful, "2026-12-23").Key);
            Assert.AreNotEqual(told, new DelistedMod("AlphaMod", DelistReason.Author, "2027-01-02").Key);
        }

        [Test]
        public void RepositoryData_CatalogWithDelistedJson_StillLoads()
        {
            var data = RepositoryData.FromStream(Catalog(), new WobblyLife(), new Progress<long>());

            CollectionAssert.AreEquivalent(new string[] { "TestMod" }, data.AvailableModules!.Keys);
            Assert.AreEqual(2, data.KnownGameVersions!.Length);
            Assert.IsFalse(data.UnsupportedSpec);
        }

        private static DelistedMod? FindIn(DelistedMods list, string identifier)
        {
            var user = new NullUser();
            using (var repoData = new TemporaryRepositoryData(user))
            {
                return list.Find(identifier, repoData.Manager, Array.Empty<Repository>());
            }
        }

        private static MemoryStream Catalog()
        {
            var bytes = new MemoryStream();
            using (var gzip = new GZipOutputStream(bytes) { IsStreamOwner = false })
            using (var tar  = new TarOutputStream(gzip, System.Text.Encoding.UTF8))
            {
                AddFile(tar, "CWAN-meta-main/builds.json", "[\"1.1.0.0\", \"1.2.0.0\"]");
                AddFile(tar, "CWAN-meta-main/delisted.json", ListJson(Entry("GoneMod")));
                AddFile(tar, "CWAN-meta-main/TestMod/TestMod-1.0.ckan",
                        @"{ ""spec_version"": 1, ""identifier"": ""TestMod"", ""name"": ""Test mod"",
                            ""abstract"": ""A test"", ""author"": ""Tester"", ""version"": ""1.0"",
                            ""license"": ""MIT"", ""download"": ""https://example.com/TestMod.zip"" }");
                tar.Finish();
            }
            bytes.Position = 0;
            return bytes;
        }

        private static void AddFile(TarOutputStream tar, string name, string contents)
        {
            var data  = System.Text.Encoding.UTF8.GetBytes(contents);
            var entry = TarEntry.CreateTarEntry(name);
            entry.Size = data.Length;
            tar.PutNextEntry(entry);
            tar.Write(data, 0, data.Length);
            tar.CloseEntry();
        }
    }
}
