#if NETFRAMEWORK || WINDOWS

using System.Drawing;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN.GUI;
using CKAN.Games.WobblyLife;

namespace Tests.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class TileInfoTests
    {
        private static TileInfo Info(DetailsActions a, bool incompatible = false,
                                     bool autodetected = false, string? conflict = null)
            => TileInfo.For("Mod", "Abstract", "1.0", "1.2", incompatible, autodetected, a,
                            conflict, null);

        private static DetailsActions Queued(bool own, bool withUndo, string? conflict = null)
            => DetailsActions.For(true, true, true, "1.2",
                                  new QueueRow("Mod", "Mod", "Update 1.0 → 1.2", null, conflict,
                                               own, withUndo ? Change() : null));

        private static ModChange Change()
            #pragma warning disable SYSLIB0050
            => (ModChange)System.Runtime.Serialization.FormatterServices
                                 .GetUninitializedObject(typeof(ModChange));
            #pragma warning restore SYSLIB0050

        private static void Check(TileInfo info, TileBand band, TileButton left, TileButton right)
        {
            Assert.AreEqual(band,  info.Band);
            Assert.AreEqual(left,  info.Left);
            Assert.AreEqual(right, info.Right);
        }

        [Test]
        public void For_Queued()
        {
            var a    = Queued(true, true);
            var info = Info(a);

            Check(info, TileBand.Queued, TileButton.Undo, TileButton.Details);
            Assert.AreEqual(a.Status, info.Status);
            Assert.AreEqual(a.Status, info.StatusTip);
            Assert.AreSame(a.Undo, info.Undo);
            Assert.AreEqual("Mod, " + a.Status, info.AccessibleName);
        }

        [Test]
        public void For_QueuedNoUndo()
            => Check(Info(Queued(true, false)),
                     TileBand.Queued, TileButton.Details, TileButton.None);

        [Test]
        public void For_ComesAlong()
            => Check(Info(Queued(false, false)),
                     TileBand.Queued, TileButton.Details, TileButton.None);

        [Test]
        public void For_Install()
        {
            var info = Info(DetailsActions.For(false, true, false, "1.2", null));

            Check(info, TileBand.Neutral, TileButton.Install, TileButton.Details);
            Assert.AreEqual(string.Format(CKAN.GUI.Properties.Resources.ModTileNotInstalled, "1.2"),
                            info.Status);
        }

        [Test]
        public void For_Update()
        {
            var info = Info(DetailsActions.For(true, true, true, "1.2", null));

            Check(info, TileBand.Update, TileButton.Update, TileButton.Remove);
            Assert.AreEqual(string.Format(CKAN.GUI.Properties.Resources.ModTileUpdate, "1.0", "1.2"),
                            info.Status);
            StringAssert.Contains("1.2", info.UpdateLong);
        }

        [Test]
        public void For_Installed()
        {
            var info = Info(DetailsActions.For(true, true, false, "1.0", null));

            Check(info, TileBand.Neutral, TileButton.Details, TileButton.Remove);
            Assert.AreEqual(string.Format(CKAN.GUI.Properties.Resources.ModTileInstalled, "1.0"),
                            info.Status);
        }

        private static TileInfo ForEdition(DetailsActions a, ModEdition edition, bool other,
                                           bool incompatible = true)
            => TileInfo.For("Mod", "Abstract", "1.0", "1.2", incompatible, false, a,
                            null, null, edition, other);

        [Test]
        public void For_Authors_ByLineAndAccessibleName()
        {
            var info = TileInfo.For("Mod", "Abstract", null, "1.2", false, false,
                                    DetailsActions.For(false, true, false, "1.2", null),
                                    null, null, ModEdition.GamePass, false,
                                    new string[] { "Ann", "Bo" });

            Assert.AreEqual("by Ann and Bo", info.By);
            Assert.AreEqual("Mod, by Ann and Bo, PC Game Pass, " + info.Status, info.AccessibleName);
            Assert.AreEqual("", Info(NoBox()).By);
        }

        private static DetailsActions NoBox()
            => DetailsActions.For(false, false, false, "1.2", null);

        [Test]
        public void For_Edition_TextTipAndAccessibleName()
        {
            var info = ForEdition(DetailsActions.For(false, true, false, "1.2", null),
                                  ModEdition.GamePass, false, false);

            Assert.AreEqual("PC Game Pass", info.Edition);
            Assert.AreEqual("For the PC Game Pass version of the game", info.EditionTip);
            Assert.AreEqual("Mod, PC Game Pass, " + info.Status, info.AccessibleName);
            Assert.AreEqual("", Info(NoBox()).Edition);
            Assert.AreEqual("", Info(NoBox()).EditionTip);
        }

        [Test]
        public void For_OtherEditionNoBox_OnlyFor()
        {
            var info = ForEdition(NoBox(), ModEdition.GamePass, true);

            Assert.AreEqual("Only for PC Game Pass", info.Status);
            Assert.AreEqual("This entry is for the PC Game Pass version of the game. Yours is the Steam version, so it can't be installed here.",
                            info.StatusTip);
        }

        [Test]
        public void For_OtherEditionWithBox_OldText()
            => StringAssert.DoesNotStartWith("Only for",
                                             ForEdition(DetailsActions.For(false, true, false, "1.2", null),
                                                        ModEdition.GamePass, true).Status);

        [Test]
        public void For_SameEditionIncompatible_OldText()
            => Assert.AreEqual(CKAN.GUI.Properties.Resources.ModTileIncompatible,
                               ForEdition(NoBox(), ModEdition.Steam, false).Status);

        [TestCase(false, true,  "ModTileAutodetected"),
         TestCase(true,  false, "ModTileIncompatible"),
         TestCase(false, false, "ModTileUnavailable")]
        public void For_NoBox(bool incompatible, bool autodetected, string key)
        {
            var info = Info(DetailsActions.For(false, false, false, "1.2", null),
                            incompatible, autodetected);

            Check(info, TileBand.Neutral, TileButton.Details, TileButton.None);
            Assert.AreEqual(CKAN.GUI.Properties.Resources.ResourceManager.GetString(key), info.Status);
        }

        [Test]
        public void For_Conflict()
        {
            var fromList = Info(DetailsActions.For(false, true, false, "1.2", null),
                                conflict: "clash");
            Assert.AreEqual(TileBand.Conflict, fromList.Band);
            Assert.AreEqual("clash", fromList.StatusTip);

            Assert.AreEqual(TileBand.Conflict, Info(Queued(true, true, "clash")).Band);
        }
    }
}

#endif
