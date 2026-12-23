using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

using NUnit.Framework;

using CKAN;
using CKAN.Games.WobblyLife;
using CKAN.Instances;
using CKAN.IO;
using CKAN.Versioning;

using Tests.Core.Configuration;
using Tests.Data;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: finding the Xbox app's install of the game, and what may be done with it
    /// </summary>
    [TestFixture]
    public class XboxLibraryTests
    {
        private const string Family = "10192RubberBandGames.WobblyLife_cy31b6rjjkmkj";

        [Test]
        public void Find_DefaultFolder_CompleteInstall()
        {
            using (var drive = new TemporaryDirectory())
            {
                var content = FakeXboxSystem.Install(drive);

                var install = XboxLibrary.Find(new FakeXboxSystem(drive)).Single();

                Assert.AreEqual(CKANPathUtils.NormalizePath(content), install.ContentDir);
                Assert.AreEqual(Family, install.PackageFamily);
                Assert.AreEqual(new GameVersion(1, 2, 0, 0), install.Version);
                Assert.IsTrue(install.Complete);
                Assert.IsTrue(install.RegisteredForThisUser);
            }
        }

        [Test]
        public void Find_SecondDriveThroughGamingRoot_FoundWhateverTheFolderIsCalled()
        {
            using (var first  = new TemporaryDirectory())
            using (var second = new TemporaryDirectory())
            {
                var content = FakeXboxSystem.Install(second, Path.Combine("Games", "Xbox"), "Renamed");
                var sys = new FakeXboxSystem(first, second);
                sys.GamingRoots[second] = FakeXboxSystem.GamingRoot("Empty", @"Games\Xbox");

                var install = XboxLibrary.Find(sys).Single();

                Assert.AreEqual(CKANPathUtils.NormalizePath(content), install.ContentDir);
            }
        }

        [TestCase("magic"),
         TestCase("truncated"),
         TestCase("short"),
         TestCase("huge count"),
         TestCase("rooted")]
        public void Find_BadGamingRoot_IgnoredAndDefaultFolderKept(string what)
        {
            using (var drive = new TemporaryDirectory())
            {
                FakeXboxSystem.Install(drive);
                FakeXboxSystem.Install(drive, "Other");
                var data = FakeXboxSystem.GamingRoot(what == "rooted" ? "/Other" : "Other");
                switch (what)
                {
                    case "magic":      data[0] = (byte)'X';                    break;
                    case "truncated":  data = data.Take(data.Length - 2).ToArray(); break;
                    case "short":      data = data.Take(5).ToArray();          break;
                    case "huge count": data[4] = 17;                           break;
                }
                var sys = new FakeXboxSystem(drive);
                sys.GamingRoots[drive] = data;

                var install = XboxLibrary.Find(sys).Single();

                StringAssert.Contains("/XboxGames/", install.ContentDir);
            }
        }

        [Test]
        public void Find_OtherGamesAndBadXml_Skipped()
        {
            using (var drive = new TemporaryDirectory())
            {
                File.WriteAllText(Path.Combine(FakeXboxSystem.Install(drive, name: "Other"),
                                               "MicrosoftGame.config"),
                                  WobblyLifeDirs.GameConfig(name: "Some.OtherGame"));
                File.WriteAllText(Path.Combine(FakeXboxSystem.Install(drive, name: "Damaged"),
                                               "MicrosoftGame.config"),
                                  "<Game>");
                Directory.CreateDirectory(Path.Combine(drive, "XboxGames", "Empty"));

                CollectionAssert.IsEmpty(XboxLibrary.Find(new FakeXboxSystem(drive)));
            }
        }

        [TestCase("Wobbly Life.exe"),
         TestCase("GameAssembly.dll"),
         TestCase("UnityPlayer.dll"),
         TestCase("Wobbly Life_Data/il2cpp_data/Metadata/global-metadata.dat")]
        public void Find_HalfInstalled_NotComplete(string missing)
        {
            using (var drive = new TemporaryDirectory())
            {
                File.Delete(Path.Combine(FakeXboxSystem.Install(drive), missing));

                Assert.IsFalse(XboxLibrary.Find(new FakeXboxSystem(drive)).Single().Complete);
            }
        }

        [Test]
        public void Find_NotRegisteredForThisUser_SaysSoWithTheUsualFamily()
        {
            using (var drive = new TemporaryDirectory())
            {
                FakeXboxSystem.Install(drive);

                var install = XboxLibrary.Find(new FakeXboxSystem(drive) { FullName = null }).Single();

                Assert.IsFalse(install.RegisteredForThisUser);
                Assert.AreEqual(Family, install.PackageFamily);
            }
        }

        // .NET Framework throws ArgumentException for characters a path can't have
        [TestCase(typeof(IOException)),
         TestCase(typeof(UnauthorizedAccessException)),
         TestCase(typeof(ArgumentException))]
        public void Find_GamingRootThatThrows_DefaultFolderAndOtherDrivesStillSearched(Type error)
        {
            using (var broken = new TemporaryDirectory())
            using (var fine   = new TemporaryDirectory())
            {
                FakeXboxSystem.Install(broken);
                FakeXboxSystem.Install(fine);
                var sys = new FakeXboxSystem(broken, fine);
                sys.Broken.Add(broken);
                sys.Error = (Exception)Activator.CreateInstance(error)!;
                var unread = new List<string>();

                Assert.AreEqual(2, XboxLibrary.Find(sys, unread).Count);
                CollectionAssert.AreEqual(new string[] { broken }, unread);
            }
        }

        [Test]
        public void Behind_ParentOrPackageFolder_TheGameFolder()
        {
            using (var drive = new TemporaryDirectory())
            {
                var content = FakeXboxSystem.Install(drive);
                var found   = XboxLibrary.Find(new FakeXboxSystem(drive));
                var apps    = Path.Combine(drive, "Program Files", "WindowsApps");

                foreach (var picked in new[]
                                       {
                                           content,
                                           Path.GetDirectoryName(content)!,
                                           Path.Combine(apps, "10192RubberBandGames.WobblyLife_1.2.0.0_x64__cy31b6rjjkmkj"),
                                       })
                {
                    Assert.AreSame(found[0], XboxLibrary.Behind(picked, found), picked);
                }
                Assert.IsNull(XboxLibrary.Behind(Path.Combine(apps, "Some.OtherGame_1_x64__abc"), found));
                Assert.IsNull(XboxLibrary.Behind(Path.Combine(drive, "XboxGames"), found));
            }
        }

        [Test]
        public void FindSources_XboxInstall_ListedAfterSteamWithoutWritingIntoIt()
        {
            using (var steam = new SteamFixture())
            using (var drive = new TemporaryDirectory())
            {
                var content = FakeXboxSystem.Install(drive, version: "1.3.0.0");
                var sys     = new FakeXboxSystem(drive);
                steam.Manager.XboxSystem = sys;

                var sources = steam.Manager.FindSources();

                CollectionAssert.AreEqual(new[] { GameSourceKind.Steam, GameSourceKind.Xbox },
                                          sources.Select(s => s.Kind));
                var xbox = sources[1];
                Assert.AreEqual(new GameVersion(1, 3, 0, 0), xbox.Version);
                Assert.AreEqual(Family, xbox.PackageFamily);
                Assert.IsTrue(xbox.Valid);
                Assert.IsTrue(xbox.Complete);
                Assert.IsTrue(xbox.RegisteredForThisUser);
                Assert.IsTrue(steam.Manager.IsSource(content));
                // Looked once, until told to look again
                Assert.AreEqual(1, sys.Scans);
                steam.Manager.ForgetXboxInstalls();
                steam.Manager.FindSources();
                Assert.AreEqual(2, sys.Scans);
                DirectoryAssert.DoesNotExist(Path.Combine(content, GameInstance.CkanDirName));
            }
        }

        [Test]
        public void FindSources_CompleteAndHalfInstalled_OnlyTheCompleteOne()
        {
            using (var steam = new SteamFixture())
            using (var one   = new TemporaryDirectory())
            using (var two   = new TemporaryDirectory())
            {
                File.Delete(Path.Combine(FakeXboxSystem.Install(one), "GameAssembly.dll"));
                var whole = FakeXboxSystem.Install(two);
                steam.Manager.XboxSystem = new FakeXboxSystem(one, two);

                var xbox = steam.Manager.FindSources().Single(s => s.Kind == GameSourceKind.Xbox);

                Assert.IsTrue(xbox.IsAt(whole));
            }
        }

        [Test]
        public void AddSourceAndAddInstance_ParentFolder_UseTheGameFolder()
        {
            using (var steam = new SteamFixture())
            using (var drive = new TemporaryDirectory())
            {
                var content = FakeXboxSystem.Install(drive);
                steam.Manager.XboxSystem = new FakeXboxSystem(drive);
                var parent = Path.GetDirectoryName(content)!;

                var source = steam.Manager.AddSource(parent);

                Assert.AreEqual(GameSourceKind.Xbox, source.Kind);
                Assert.IsTrue(source.IsAt(content));
                CollectionAssert.IsEmpty(steam.Config.GameSources);
                // A source isn't registered as an instance, so nothing is written into it
                Assert.Throws<PathErrorKraken>(() => steam.Manager.AddInstance(parent, "Xbox", new NullUser()));
                DirectoryAssert.DoesNotExist(Path.Combine(content, GameInstance.CkanDirName));
            }
        }

        [Test]
        public void CopyFromSource_XboxGame_Refused()
        {
            using (var steam  = new SteamFixture())
            using (var drive  = new TemporaryDirectory())
            using (var target = new TemporaryDirectory())
            {
                FakeXboxSystem.Install(drive);
                steam.Manager.XboxSystem = new FakeXboxSystem(drive);
                var source = steam.Manager.FindSources().Single(s => s.Kind == GameSourceKind.Xbox);
                var copy   = Path.Combine(target, "copy");

                var exc = Assert.Throws<Kraken>(() => steam.Manager.CopyFromSource(source, "Copy", copy,
                                                                                    null, CancellationToken.None));
                StringAssert.Contains("can't be copied", exc!.Message);
                Assert.Throws<Kraken>(() => steam.Manager.CopyFromSteamDepot(
                                                source, new SteamDepotBuild(), "Copy", copy, d => Assert.Fail()));
                DirectoryAssert.DoesNotExist(copy);
            }
        }

        [Test]
        public void CopyFromSource_HandCopyOfTheXboxGame_StaysAddedAndIsRefused()
        {
            using (var steam  = new SteamFixture())
            using (var drive  = new TemporaryDirectory())
            using (var hand   = new TemporaryDirectory())
            using (var target = new TemporaryDirectory())
            {
                FakeXboxSystem.Install(drive);
                steam.Manager.XboxSystem = new FakeXboxSystem(drive);
                WobblyLifeDirs.MakeGamePass(hand);

                var source = steam.Manager.AddSource(hand);

                Assert.AreEqual(GameSourceKind.Added, source.Kind);
                var exc = Assert.Throws<Kraken>(() => steam.Manager.CopyFromSource(
                                                          source, "Copy", Path.Combine(target, "copy"),
                                                          null, CancellationToken.None));
                StringAssert.Contains("copy of the Xbox game", exc!.Message);
                DirectoryAssert.DoesNotExist(Path.Combine(target, "copy"));
            }
        }

        [Test]
        public void InPlaceFolderAt_FoundMissingAndHandCopy()
        {
            using (var steam = new SteamFixture())
            using (var drive = new TemporaryDirectory())
            using (var hand  = new TemporaryDirectory())
            {
                var content = FakeXboxSystem.Install(drive);
                steam.Manager.XboxSystem = new FakeXboxSystem(drive);
                WobblyLifeDirs.MakeGamePass(hand);

                Assert.AreEqual(InPlaceFolder.TheGame,  steam.Manager.InPlaceFolderAt(content));
                Assert.AreEqual(InPlaceFolder.HandCopy, steam.Manager.InPlaceFolderAt(hand));
                Assert.AreEqual(InPlaceFolder.CantTell,
                                steam.Manager.InPlaceFolderAt(Path.Combine(drive, "unplugged")));
            }
        }

        [Test]
        public void InPlaceFolderAt_DriveThatCantBeRead_CantTell()
        {
            using (var steam = new SteamFixture())
            using (var drive = new TemporaryDirectory())
            {
                // Named only by .GamingRoot, so it's missed when that can't be read
                var content = FakeXboxSystem.Install(drive, "Games");
                var sys     = new FakeXboxSystem(drive);
                sys.Broken.Add(drive);
                steam.Manager.XboxSystem = sys;

                Assert.AreEqual(InPlaceFolder.CantTell, steam.Manager.InPlaceFolderAt(content));
                // Still never opened as a plain instance
                Assert.Throws<PathErrorKraken>(() => steam.Manager.AddInstance(content, "x", new NullUser()));
                DirectoryAssert.DoesNotExist(Path.Combine(content, GameInstance.CkanDirName));
            }
        }

        [Test]
        public void InPlaceFolderAt_ConfigBeingRewritten_CantTell()
        {
            using (var steam = new SteamFixture())
            using (var drive = new TemporaryDirectory())
            {
                var content = FakeXboxSystem.Install(drive);
                File.WriteAllText(Path.Combine(content, "MicrosoftGame.config"), "");
                steam.Manager.XboxSystem = new FakeXboxSystem(drive);

                Assert.AreEqual(InPlaceFolder.CantTell, steam.Manager.InPlaceFolderAt(content));
            }
        }

        [Test]
        public void InPlaceFolderAt_InstalledAfterTheFirstLook_LooksOnceMore()
        {
            using (var steam = new SteamFixture())
            using (var drive = new TemporaryDirectory())
            using (var hand  = new TemporaryDirectory())
            {
                var sys = new FakeXboxSystem(drive);
                steam.Manager.XboxSystem = sys;
                CollectionAssert.IsEmpty(steam.Manager.XboxInstalls);
                var content = FakeXboxSystem.Install(drive);
                WobblyLifeDirs.MakeGamePass(hand);

                Assert.AreEqual(InPlaceFolder.TheGame, steam.Manager.InPlaceFolderAt(content));
                steam.Manager.InPlaceFolderAt(hand);
                var scans = sys.Scans;
                steam.Manager.InPlaceFolderAt(hand);
                Assert.AreEqual(scans, sys.Scans, "one more look per folder, not one per call");
            }
        }

        [Test]
        public void AddInstance_HalfInstalledBesideACompleteOne_Refused()
        {
            using (var steam = new SteamFixture())
            using (var one   = new TemporaryDirectory())
            using (var two   = new TemporaryDirectory())
            {
                var half = FakeXboxSystem.Install(one);
                File.Delete(Path.Combine(half, "GameAssembly.dll"));
                FakeXboxSystem.Install(two);
                steam.Manager.XboxSystem = new FakeXboxSystem(one, two);

                Assert.IsTrue(steam.Manager.IsSource(half));
                Assert.Throws<PathErrorKraken>(() => steam.Manager.AddInstance(half, "x", new NullUser()));
                Assert.Throws<PathErrorKraken>(() => steam.Manager.InstanceAt(half));
                DirectoryAssert.DoesNotExist(Path.Combine(half, GameInstance.CkanDirName));
            }
        }

        [Test]
        public void AddInstance_HandCopyWithoutInstanceJson_Refused()
        {
            using (var steam = new SteamFixture())
            using (var hand  = new TemporaryDirectory())
            {
                WobblyLifeDirs.MakeGamePass(hand);

                var exc = Assert.Throws<PathErrorKraken>(
                              () => steam.Manager.AddInstance(hand, "x", new NullUser()));

                StringAssert.Contains("copy of the Xbox game", exc!.Message);
                DirectoryAssert.DoesNotExist(Path.Combine(hand, GameInstance.CkanDirName));
            }
        }

        [TestCase("10192RubberBandGames.WobblyLife_1.2.0.0_x64__cy31b6rjjkmkj",
                  "10192RubberBandGames.WobblyLife_cy31b6rjjkmkj"),
         TestCase("10192RubberBandGames.WobblyLife_1.2.0.0_neutral_split.scale-100_cy31b6rjjkmkj", null),
         TestCase("10192RubberBandGames.WobblyLife_1.2.0.0_x64__", null)]
        public void FamilyName_FullName_NameAndPublisher(string fullName, string? expected)
        {
            Assert.AreEqual(expected, XboxLibrary.FamilyName("10192RubberBandGames.WobblyLife", fullName));
        }
    }
}
