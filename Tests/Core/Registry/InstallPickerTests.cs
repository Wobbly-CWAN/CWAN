using System;
using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

using CKAN;
using CKAN.Versioning;
using Tests.Core.Configuration;
using Tests.Core.Relationships;
using Tests.Data;

namespace Tests.Core
{
    // CWAN fork (cwan.11)
    [TestFixture]
    public class InstallPickerTests
    {
        [Test]
        public void Pick_OlderFitsNow_NewestWithKitUpdate()
        {
            With((registry, inst) =>
            {
                var pick = Picker(registry, inst).Pick("Multi");

                Assert.AreEqual("Multi 2.0", pick.Module?.ToString());
                CollectionAssert.AreEqual(new string[] { "Kit 2.0" },
                                          pick.Updates.Select(t => t.module.ToString()));
                Assert.IsNull(pick.Newer);
                Assert.IsNull(pick.WhyNotNewer);
            });
        }

        [Test]
        public void Pick_NothingInstalled_Newest()
        {
            With((registry, inst) =>
            {
                var pick = Picker(registry, inst).Pick("Multi");

                Assert.AreEqual("Multi 2.0", pick.Module?.ToString());
                CollectionAssert.IsEmpty(pick.Updates);
                Assert.IsNull(pick.WhyNotNewer);
            }, installed: new string[] { });
        }

        [Test]
        public void Pick_KitHeld_OlderAndHeldTarget()
        {
            With((registry, inst) =>
            {
                var pick = Picker(registry, inst, "Kit").Pick("Multi");

                Assert.AreEqual("Multi 1.0", pick.Module?.ToString());
                Assert.AreEqual("Multi 2.0", pick.IfHeldUpdated?.ToString());
                CollectionAssert.AreEqual(new string[] { "Kit 2.0" },
                                          pick.HeldNeeded.Select(m => m.ToString()));
                Assert.AreEqual("You'll get Nice Multi 1.0, not 2.0. "
                                + "It needs Nice Kit 2.0, and you chose to stay on 1.0.",
                                pick.WhyNotNewer);
            });
        }

        [TestCase("OtherGame", "another version of the game",
                  TestName = "Pick_NewestForOtherGame_OlderWithReason"),
         TestCase("Missing",   "it needs Nowhere",
                  TestName = "Pick_NewestNeedsMissingMod_OlderWithReason"),
         TestCase("NewClash",  "doesn't go together with your other mods",
                  TestName = "Pick_NewestsNewDependencyClashes_Older"),
         TestCase("OnlyMissing", "it needs Nowhere",
                  TestName = "Pick_NewestNeedsOnlyMissingMod_OlderWithReason"),
         TestCase("OnlyNewClash", "doesn't go together with your other mods",
                  TestName = "Pick_NewestsOnlyNewDependencyClashes_OlderWithReason"),
         TestCase("Clash",     "together with Holder 1.0",
                  TestName = "Pick_NewestClashesWithInstalled_Older"),
         TestCase("Breaker",   "You have Nice Lib 1.0, and there's no update that fits",
                  TestName = "Pick_KitUpdateBreaksHolder_OlderWithReason")]
        public void Pick_Older(string identifier, string reason)
        {
            With((registry, inst) =>
            {
                var pick = Picker(registry, inst).Pick(identifier);

                Assert.AreEqual($"{identifier} 1.0", $"{pick.Module?.identifier} {pick.Module?.version}");
                Assert.AreEqual("2.0", pick.Newer?.version.ToString());
                StringAssert.StartsWith("You'll get ", pick.WhyNotNewer);
                StringAssert.Contains(reason, pick.WhyNotNewer);
            });
        }

        [Test]
        public void Pick_ClashIsRemoved_Newest()
        {
            With((registry, inst) =>
            {
                var pick = new InstallPicker(registry, inst, Array.Empty<string>(),
                                             removing: new string[] { "Holder" })
                               .Pick("Clash");

                Assert.AreEqual("2.0", pick.Module?.version.ToString());
                Assert.IsNull(pick.WhyNotNewer);
            });
        }

        [Test]
        public void Pick_WithOtherNewMod_GoesTogether()
        {
            With((registry, inst) =>
            {
                var picker = Picker(registry, inst);
                var first  = picker.Pick("Left").Module!;
                Assert.AreEqual("2.0", first.version.ToString());

                var second = picker.Pick("Right", new CkanModule[] { first });

                Assert.AreEqual("1.0", second.Module?.version.ToString());
            });
        }

        // The installed mods can be at odds already, which must not empty the mod list
        [Test]
        public void Pick_InstalledModsAtOdds_StillPicks()
        {
            With((registry, inst) =>
            {
                Assert.AreEqual("Multi 2.0", Picker(registry, inst).Pick("Multi").Module?.ToString());
            }, installed: new string[]
            {
                @"{ ""identifier"": ""Kit"",   ""name"": ""Nice Kit"", ""version"": ""1.0"" }",
                Mod("Needy", "1.0", @", ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""2.0"" } ]"),
            });
        }

        [Test]
        public void Pick_Unknown_Empty()
        {
            With((registry, inst) =>
            {
                var pick = Picker(registry, inst).Pick("NotThere");

                Assert.IsNull(pick.Module);
                Assert.IsNull(pick.IfHeldUpdated);
                Assert.IsNull(pick.Newer);
                Assert.IsNull(pick.WhyNotNewer);
            });
        }

        [Test]
        public void Pick_GamePass_NewestWithKitUpdate()
        {
            const string flavour = @"{ ""name"": ""WobblyLife-IL2CPP"" }";
            With((registry, inst) =>
                 {
                     var pick = Picker(registry, inst).Pick("Mod-IL2CPP");

                     Assert.AreEqual("2.0", pick.Module?.version.ToString());
                     CollectionAssert.AreEqual(new string[] { "ModdingToolkit-IL2CPP 2.0" },
                                               pick.Updates.Select(t => t.module.ToString()));
                 },
                 installed: new string[]
                 {
                     $@"{{ ""identifier"": ""WobblyLife-IL2CPP"", ""version"": ""1.0"" }}",
                     $@"{{ ""identifier"": ""ModdingToolkit-IL2CPP"", ""version"": ""1.0"", ""depends"": [ {flavour} ] }}",
                 },
                 extra: new string[]
                 {
                     $@"{{ ""identifier"": ""ModdingToolkit-IL2CPP"", ""version"": ""2.0"", ""depends"": [ {flavour} ] }}",
                     $@"{{ ""identifier"": ""Mod-IL2CPP"", ""version"": ""1.0"",
                           ""depends"": [ {flavour}, {{ ""name"": ""ModdingToolkit-IL2CPP"" }} ] }}",
                     $@"{{ ""identifier"": ""Mod-IL2CPP"", ""version"": ""2.0"",
                           ""depends"": [ {flavour}, {{ ""name"": ""ModdingToolkit-IL2CPP"", ""min_version"": ""2.0"" }} ] }}",
                 });
        }

        private static InstallPicker Picker(CKAN.Registry registry, GameInstance inst, params string[] held)
            => new InstallPicker(registry, inst, held);

        private static string Mod(string identifier, string version, string rest = "")
            => $@"{{ ""identifier"": ""{identifier}"", ""version"": ""{version}""{rest} }}";

        private static readonly string[] Installed = new string[]
        {
            @"{ ""identifier"": ""Kit"",    ""name"": ""Nice Kit"", ""version"": ""1.0"" }",
            @"{ ""identifier"": ""Lib"",    ""name"": ""Nice Lib"", ""version"": ""1.0"" }",
            @"{ ""identifier"": ""Holder"", ""name"": ""Holder"",   ""version"": ""1.0"",
                ""depends"": [ { ""name"": ""Lib"", ""max_version"": ""1.0"" } ] }",
        };

        private static void With(Action<CKAN.Registry, GameInstance> test,
                                 string[]?                           installed = null,
                                 string[]?                           extra     = null)
        {
            installed ??= Installed;
            var available = Installed.Concat(installed).Distinct().Concat(new string[]
            {
                @"{ ""identifier"": ""Kit"", ""name"": ""Nice Kit"", ""version"": ""2.0"" }",
                @"{ ""identifier"": ""Lib"", ""name"": ""Nice Lib"", ""version"": ""2.0"" }",
                Mod("Multi", "1.0", @", ""name"": ""Nice Multi"", ""depends"": [ { ""name"": ""Kit"" } ]"),
                Mod("Multi", "2.0", @", ""name"": ""Nice Multi"", ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""2.0"" } ]"),
                Mod("OtherGame", "1.0"),
                Mod("OtherGame", "2.0", @", ""ksp_version"": ""0.1"""),
                // A newer version that needs an update and something that doesn't work
                Mod("Missing", "1.0"),
                Mod("Missing", "2.0", @", ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""2.0"" }, { ""name"": ""Nowhere"" } ]"),
                // A new dependency that can't stay beside an installed mod
                Mod("Between", "1.0", @", ""conflicts"": [ { ""name"": ""Holder"" } ]"),
                Mod("NewClash", "1.0"),
                Mod("NewClash", "2.0", @", ""depends"": [ { ""name"": ""Kit"", ""min_version"": ""2.0"" }, { ""name"": ""Between"" } ]"),
                Mod("OnlyMissing", "1.0"),
                Mod("OnlyMissing", "2.0", @", ""depends"": [ { ""name"": ""Nowhere"" } ]"),
                Mod("OnlyNewClash", "1.0"),
                Mod("OnlyNewClash", "2.0", @", ""depends"": [ { ""name"": ""Between"" } ]"),
                Mod("Clash", "1.0"),
                Mod("Clash", "2.0", @", ""conflicts"": [ { ""name"": ""Holder"" } ]"),
                Mod("Breaker", "1.0"),
                Mod("Breaker", "2.0", @", ""depends"": [ { ""name"": ""Lib"", ""min_version"": ""2.0"" } ]"),
                Mod("Left", "1.0"),
                Mod("Left", "2.0"),
                Mod("Right", "1.0"),
                Mod("Right", "2.0", @", ""conflicts"": [ { ""name"": ""Left"" } ]"),
            }).Concat(extra ?? Array.Empty<string>()).ToArray();
            var user = new NullUser();
            using (var inst     = new DisposableKSP())
            using (var config   = new FakeConfiguration(inst.KSP, inst.KSP.Name))
            using (var repo     = new TemporaryRepository(
                                      RelationshipResolverTests.MergeWithDefaults(available).ToArray()))
            using (var repoData = new TemporaryRepositoryData(user, repo.repo))
            {
                var registry = new CKAN.Registry(repoData.Manager, repo.repo);
                foreach (var m in RelationshipResolverTests.MergeWithDefaults(installed)
                                                           .Select(CkanModule.FromJson))
                {
                    registry.RegisterModule(m, Array.Empty<string>(), inst.KSP, false);
                }
                test(registry, inst.KSP);
            }
        }
    }
}
