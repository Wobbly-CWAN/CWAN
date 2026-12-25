using System;
using System.IO;
using System.Linq;

using NUnit.Framework;

using CKAN;
using CKAN.Games;
using CKAN.Games.WobblyLife;
using CKAN.Instances;
using CKAN.IO;
using CKAN.Versioning;
using Tests.Data;
using Play = CKAN.CmdLine.Play;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork (D130): what every Play button warns about on a copy, and the one state it
    /// doesn't start
    /// </summary>
    [TestFixture]
    public class PlayGuardTests
    {
        [Test]
        public void Check_NotACopy_Null()
        {
            using (var dir = new TemporaryDirectory())
            {
                WobblyLifeDirs.Make(dir);
                var inst = new GameInstance(new WobblyLife(), dir, "Modded");

                Assert.IsNull(PlayGuard.Check(inst, null));
                Assert.IsNull(PlayGuard.Refusal(inst));
            }
        }

        /// <summary>A game modded in place has an instance.json too, and its own checks</summary>
        [Test]
        public void InPlaceGameWithoutItsLoader_NoCopyWarnings_ButPlayRefuses()
        {
            using (var f = new InPlaceFixture())
            {
                var inst = f.Modded();
                File.Delete(f.InGame("winhttp.dll"));
                var registry = f.Registry(inst).registry;

                Assert.IsNull(PlayGuard.Refusal(inst));
                Assert.IsNull(PlayGuard.Check(inst, registry));
                Assert.IsNull(PlayGuard.UpgradeProblem(inst, registry, GameVersion.Parse("9.9")));
                Assert.IsNotNull(Play.ProblemWith(inst, (ICopyBasedGame)inst.Game));
            }
        }

        [Test]
        public void Check_CompleteCopyThatFits_Null()
        {
            using (var cat = Installed("1.2.0.0", ("0.2.0", "1.2", "1.2")))
            {
                Assert.IsNull(Check(cat));
            }
        }

        [Test]
        public void Check_ToolkitPutInByHand_Null()
        {
            using (var cat = new ToolkitCatalog("1.3.0.0", ("0.2.0", "1.2", "1.2")))
            {
                WobblyLifeDirs.AddToolkit(cat.Dir);

                Assert.IsNull(Check(cat));
            }
        }

        [Test]
        public void Check_FileGone_ReinstallBoth()
        {
            using (var cat = Installed("1.2.0.0", ("0.2.0", "1.2", "1.2")))
            {
                Break(cat);

                var warning = Check(cat)!;

                Assert.AreEqual(SaferStep.Reinstall, warning.Step);
                Assert.IsTrue(warning.FilesMissing);
                Assert.IsFalse(warning.NotInstalled);
                CollectionAssert.AreEqual(new[] { "BepInEx 5.4.0 5.4.0", "ModdingToolkit 0.2.0 0.2.0" },
                                          Repairs(warning, cat));
                StringAssert.Contains("files that load the mods in Modded are missing", Text(warning, cat));
            }
        }

        [Test]
        public void Check_OnlyTheVersionIsWrong_Update()
        {
            using (var cat = Installed("1.3.0.0", ("0.2.0", "1.2", "1.2"), ("0.3.0", "1.2", "1.3")))
            {
                var warning = Check(cat)!;

                Assert.AreEqual(SaferStep.Update, warning.Step);
                CollectionAssert.AreEqual(new[] { "ModdingToolkit 0.2.0 0.3.0" }, Repairs(warning, cat));
                var text = Text(warning, cat);
                StringAssert.Contains("needs an update for Wobbly Life 1.3.0.0", text);
                StringAssert.DoesNotContain("are missing", text);
                StringAssert.Contains("update Modding Toolkit first", text);
            }
        }

        [Test]
        public void Check_FileGoneAndNewerReleaseNeeded_ReinstallWithTheNewerOne()
        {
            using (var cat = Installed("1.3.0.0", ("0.2.0", "1.2", "1.2"), ("0.3.0", "1.2", "1.3")))
            {
                Break(cat);

                var warning = Check(cat)!;

                Assert.AreEqual(SaferStep.Reinstall, warning.Step);
                CollectionAssert.AreEqual(new[] { "BepInEx 5.4.0 5.4.0", "ModdingToolkit 0.2.0 0.3.0" },
                                          Repairs(warning, cat));
                var text = Text(warning, cat);
                StringAssert.Contains("are missing", text);
                StringAssert.Contains("needs an update", text);
            }
        }

        [Test]
        public void Check_FileGoneNotSupportedOlderKept_RollBack()
        {
            using (var cat = Installed("1.3.0.0", ("0.2.0", "1.2", "1.2")))
            {
                Break(cat);
                Keep(cat, "1.2.0.0");

                var warning = Check(cat)!;

                Assert.AreEqual(SaferStep.RollBack, warning.Step);
                var text = Text(warning, cat);
                StringAssert.Contains("are missing", text);
                StringAssert.Contains("doesn't support Wobbly Life 1.3.0.0", text);
                StringAssert.Contains("roll Modded back to 1.2.0.0", text);
                StringAssert.DoesNotContain("put the files back", text);
                StringAssert.Contains("Pick it in the list", text);
            }
        }

        [Test]
        public void Check_FileGoneNotSupportedNothingKept_Reinstall()
        {
            using (var cat = Installed("1.3.0.0", ("0.2.0", "1.2", "1.2")))
            {
                Break(cat);

                Assert.AreEqual(SaferStep.Reinstall, Check(cat)!.Step);
            }
        }

        [Test]
        public void Check_NotInstalledReleaseFits_Install()
        {
            using (var cat = new ToolkitCatalog("1.2.0.0", ("0.2.0", "1.2", "1.2")))
            {
                var warning = Check(cat)!;

                Assert.AreEqual(SaferStep.Install, warning.Step);
                Assert.IsTrue(warning.NotInstalled);
                Assert.IsFalse(warning.FilesMissing);
                Assert.AreEqual("ModdingToolkit", warning.Toolkit!.identifier);
                StringAssert.Contains("isn't installed in Modded", Text(warning, cat));
            }
        }

        [Test]
        public void Check_NotInstalledEmptyCatalog_GoBackToRefresh()
        {
            using (var cat = new ToolkitCatalog("1.2.0.0"))
            {
                var warning = Check(cat)!;

                Assert.AreEqual(SaferStep.GoBack, warning.Step);
                StringAssert.Contains("refresh the mod list and install", Text(warning, cat));
            }
        }

        [Test]
        public void Check_NotSupportedKeptVersionIsNewer_GoBackToWait()
        {
            using (var cat = Installed("1.3.0.0", ("0.2.0", "1.2", "1.2")))
            {
                Keep(cat, "1.4.0.0");

                var warning = Check(cat)!;

                Assert.AreEqual(SaferStep.GoBack, warning.Step);
                StringAssert.Contains("wait for an update", Text(warning, cat));
            }
        }

        [Test]
        public void Check_FilesMissingNoRegistry_GoBack()
        {
            using (var cat = Installed("1.2.0.0", ("0.2.0", "1.2", "1.2")))
            {
                Break(cat);

                var warning = PlayGuard.Check(cat.Instance, null)!;

                Assert.AreEqual(SaferStep.GoBack, warning.Step);
                Assert.IsTrue(warning.FilesMissing);
            }
        }

        [TestCase(UpgradeOperation.Upgrade,  UpgradePhase.Stashing)]
        [TestCase(UpgradeOperation.Upgrade,  UpgradePhase.Filling)]
        [TestCase(UpgradeOperation.Rollback, UpgradePhase.Finishing)]
        public void Refusal_HalfDone_SaysOpenCwan(UpgradeOperation operation, UpgradePhase phase)
        {
            using (var cat = Installed("1.2.0.0", ("0.2.0", "1.2", "1.2")))
            {
                new UpgradeJournal() { Operation = operation, Phase = phase }.Save(cat.Dir);

                var refusal = PlayGuard.Refusal(cat.Instance);

                StringAssert.Contains("open it again", refusal);
                StringAssert.Contains("Modded", refusal);
            }
        }

        [Test]
        public void UpgradeProblem_ToAVersionTheToolkitDoesNotSupport_SaysBoth()
        {
            using (var cat = Installed("1.2.0.0", ("0.2.0", "1.2", "1.2")))
            {
                var text = Problem(cat, "1.3.0.0")!;

                StringAssert.Contains("Wobbly Life 1.3.0.0 yet", text);
                StringAssert.Contains("stay on 1.2.0.0", text);
            }
        }

        [TestCase("1.2.0.0", "1.3")]
        [TestCase("1.2.0.0", "1.2", "1.3")]
        public void UpgradeProblem_TheCatalogHasSupport_Null(string copy, string max, string? newer = null)
        {
            var releases = newer == null
                               ? new[] { ("0.2.0", "1.2", max) }
                               : new[] { ("0.2.0", "1.2", max), ("0.3.0", newer, newer) };
            using (var cat = Installed(copy, releases))
            {
                Assert.IsNull(Problem(cat, "1.3.0.0"));
            }
        }

        [TestCase("1.2.0.0", "1.2.1.0")]
        [TestCase("1.4.0.0", "1.3.0.0")]
        [TestCase("1.3.0.0", "1.3.0.0")]
        [TestCase("1.2.0.0", null)]
        public void UpgradeProblem_CoveredOrNotNewerOrNoTarget_Null(string copy, string? target)
        {
            using (var cat = Installed(copy, ("0.2.0", "1.2", "1.2")))
            {
                Assert.IsNull(Problem(cat, target));
            }
        }

        [Test]
        public void UpgradeProblem_NoRegistry_Null()
        {
            using (var cat = Installed("1.2.0.0", ("0.2.0", "1.2", "1.2")))
            {
                Assert.IsNull(PlayGuard.UpgradeProblem(cat.Instance, null, new GameVersion(1, 3, 0, 0)));
            }
        }

        private static string? Problem(ToolkitCatalog cat, string? target)
            => PlayGuard.UpgradeProblem(cat.Instance, cat.Registry,
                                        target == null ? null : GameVersion.Parse(target));

        [TestCase("{ not json")]
        [TestCase("")]
        public void Refusal_UnreadableJournal_SaysSo(string json)
        {
            using (var cat = Installed("1.2.0.0", ("0.2.0", "1.2", "1.2")))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(UpgradeJournal.PathIn(cat.Dir))!);
                File.WriteAllText(UpgradeJournal.PathIn(cat.Dir), json);

                StringAssert.Contains("can't read", PlayGuard.Refusal(cat.Instance));
            }
        }

        [Test]
        public void Refusal_UpgradeInFinishingOrNoJournal_Null()
        {
            using (var cat = Installed("1.2.0.0", ("0.2.0", "1.2", "1.2")))
            {
                Assert.IsNull(PlayGuard.Refusal(cat.Instance));

                new UpgradeJournal() { Operation = UpgradeOperation.Upgrade, Phase = UpgradePhase.Finishing }
                    .Save(cat.Dir);

                Assert.IsNull(PlayGuard.Refusal(cat.Instance));
            }
        }

        [Test]
        public void Text_BackupMade_GivesItsFolder()
        {
            using (var cat = Installed("1.3.0.0", ("0.2.0", "1.2", "1.2")))
            {
                var text = PlayGuard.Text(Check(cat)!, cat.Instance,
                                          new WorldsBackup(WorldsBackupState.Made, cat.Dir), true);

                StringAssert.Contains("has a backup", text);
                StringAssert.Contains(Platform.FormatPath(cat.Dir), text);
                StringAssert.Contains("change your Steam worlds", text);
                StringAssert.DoesNotContain("couldn't back up", text);
                Assert.Less(text.IndexOf("It's safer", StringComparison.Ordinal),
                            text.IndexOf(Platform.FormatPath(cat.Dir), StringComparison.Ordinal),
                            "The advice comes before the backup's path");
            }
        }

        [Test]
        public void Text_BackupFailed_PromisesNone()
        {
            using (var cat = Installed("1.3.0.0", ("0.2.0", "1.2", "1.2")))
            {
                var text = PlayGuard.Text(Check(cat)!, cat.Instance,
                                          new WorldsBackup(WorldsBackupState.Failed), true);

                StringAssert.Contains("couldn't back up", text);
                StringAssert.DoesNotContain("has a backup", text);
            }
        }

        [Test]
        public void Text_NoWorlds_SaysNothingAboutThem()
        {
            using (var cat = Installed("1.3.0.0", ("0.2.0", "1.2", "1.2")))
            {
                var text = PlayGuard.Text(Check(cat)!, cat.Instance,
                                          new WorldsBackup(WorldsBackupState.NothingThere), true);

                StringAssert.DoesNotContain("Steam worlds", text);
                StringAssert.DoesNotContain("back up", text);
                StringAssert.Contains("your mods may not load", text);
            }
        }

        [Test]
        public void Text_ApplyOnlyInTheWindow_CwansWindowOnlyOutside()
        {
            using (var cat = Installed("1.2.0.0", ("0.2.0", "1.2", "1.2")))
            {
                Break(cat);
                var warning = Check(cat)!;
                var backup  = new WorldsBackup(WorldsBackupState.NothingThere);

                var window  = PlayGuard.Text(warning, cat.Instance, backup, true);
                var outside = PlayGuard.Text(warning, cat.Instance, backup, false);

                StringAssert.Contains("Apply", window);
                StringAssert.DoesNotContain("CWAN's window", window);
                StringAssert.DoesNotContain("Apply", outside);
                StringAssert.Contains("CWAN's window", outside);
            }
        }

        private static ToolkitCatalog Installed(string game, params (string version, string min, string max)[] releases)
        {
            var cat = new ToolkitCatalog(game, releases);
            cat.Install("0.2.0", "1.2", "1.2");
            return cat;
        }

        private static void Break(ToolkitCatalog cat)
            => File.Delete(Path.Combine(cat.Dir, "winhttp.dll"));

        /// <summary>A rollback folder as an upgrade leaves it</summary>
        private static void Keep(ToolkitCatalog cat, string version)
        {
            var dir = Path.Combine(InstanceUpgrader.RollbackRoot(cat.Dir), version);
            Directory.CreateDirectory(Path.Combine(dir, InstanceUpgrader.GameSubdir));
            File.WriteAllText(Path.Combine(dir, RollbackInfo.FileName), $"{{\"version\": \"{version}\"}}");
        }

        private static PlayWarning? Check(ToolkitCatalog cat)
            => PlayGuard.Check(cat.Instance, cat.Registry);

        private static string Text(PlayWarning warning, ToolkitCatalog cat)
            => PlayGuard.Text(warning, cat.Instance, new WorldsBackup(WorldsBackupState.NothingThere), true);

        private static string[] Repairs(PlayWarning warning, ToolkitCatalog cat)
            => PlayGuard.Repairs(warning, cat.Instance, cat.Registry)
                        .Select(r => $"{r.from.identifier} {r.from.version} {r.to.version}")
                        .ToArray();
    }
}
