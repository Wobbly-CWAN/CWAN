using System.Linq;

using NUnit.Framework;

using CKAN.Games;
using CKAN.Games.KerbalSpaceProgram;
using CKAN.Games.KerbalSpaceProgram2;
using CKAN.Games.WobblyLife;

namespace Tests.Core.Games
{
    [TestFixture]
    public sealed class KnownGamesTests
    {
        [Test]
        public void AllShortGameNames_Called_ReturnsAllGames()
        {
            // Arrange / Act
            var names = KnownGames.AllGameShortNames().ToArray();

            // Act / Assert
            CollectionAssert.AreEquivalent(new string[] { "KSP", "KSP2", "WobblyLife" },
                                           names);
        }

        [Test]
        public void GameByShortName_EachGame_CorrectType()
        {
            // Arrange / Act
            var ksp    = KnownGames.GameByShortName("KSP");
            var ksp2   = KnownGames.GameByShortName("KSP2");
            var wobbly = KnownGames.GameByShortName("WobblyLife");
            var ksp3   = KnownGames.GameByShortName("KSP3");

            // Act/ Assert
            Assert.IsTrue(ksp    is KerbalSpaceProgram);
            Assert.IsTrue(ksp2   is KerbalSpaceProgram2);
            Assert.IsTrue(wobbly is WobblyLife);
            Assert.IsNull(ksp3);
        }

        [TestCase("wobblylife"),
         TestCase("WOBBLYLIFE"),
         TestCase("WobblyLife")]
        public void GameByShortName_AnyCase_Found(string shortName)
        {
            Assert.IsTrue(KnownGames.GameByShortName(shortName) is WobblyLife);
        }

        [Test]
        public void AllInstanceAnchorFiles()
        {
            var ksp1   = new KerbalSpaceProgram();
            var ksp2   = new KerbalSpaceProgram2();
            var wobbly = new WobblyLife();

            CollectionAssert.AreEquivalent(
                ksp1.InstanceAnchorFiles.Concat(ksp2.InstanceAnchorFiles)
                                        .Concat(wobbly.InstanceAnchorFiles),
                KnownGames.AllInstanceAnchorFiles);
        }
    }
}
