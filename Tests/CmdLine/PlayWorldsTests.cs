using System;
using System.Collections.Generic;

using Moq;
using NUnit.Framework;

using CKAN;
using CKAN.CmdLine;
using CKAN.Instances;

using Tests.Data;

namespace Tests.CmdLine
{
    /// <summary>CWAN fork: the look at the normal worlds after "cwan play"</summary>
    [TestFixture]
    public class PlayWorldsTests
    {
        [SetUp]
        public void SetUp()
        {
            fix    = new WorldsWatchFixture();
            said   = new List<string>();
            shown  = new List<WorldsNews>();
            user   = new Mock<IUser>();
            user.Setup(u => u.RaiseMessage(It.IsAny<string>(), It.IsAny<object[]>()))
                .Callback<string, object[]>((f, a) => said.Add("message: " + string.Format(f, a)));
            user.Setup(u => u.RaiseError(It.IsAny<string>(), It.IsAny<object[]>()))
                .Callback<string, object[]>((f, a) => said.Add("error: " + string.Format(f, a)));
        }

        [TearDown]
        public void TearDown() => fix.Dispose();

        [Test]
        public void Terminal_Older_SaysItChecksThenAll()
        {
            fix.Play();
            fix.Older();

            Play.LookAtWorlds(fix.Inst, user.Object, false, null, fix.Timing);

            Assert.AreEqual(2, said.Count);
            Assert.AreEqual("message: Checking your normal worlds. This takes about 30 seconds.", said[0]);
            StringAssert.StartsWith("error: Your normal worlds have changed", said[1]);
            StringAssert.EndsWith("The steps are here: https://wobbly-cwan.github.io/steam-cloud/", said[1]);
            Assert.IsTrue(fix.Told);
        }

        [Test]
        public void Terminal_NothingToCompare_NoLineAndNoWait()
        {
            Play.LookAtWorlds(fix.Inst, user.Object, false, null, fix.Timing);

            Assert.IsEmpty(said);
            Assert.AreEqual(TimeSpan.Zero, fix.Waited);
        }

        [Test]
        public void Headless_NoWait_WatchStays([Values] bool byOption)
        {
            fix.Play();
            fix.Older();
            user.Setup(u => u.Headless).Returns(!byOption);

            Play.LookAtWorlds(fix.Inst, user.Object, byOption, null, fix.Timing);

            Assert.IsEmpty(said);
            Assert.AreEqual(TimeSpan.Zero, fix.Waited);
            Assert.IsTrue(fix.Watched);
        }

        [Test]
        public void Shortcut_Gone_DialogOnce_NothingElse()
        {
            fix.Play();
            fix.Gone();
            user.Setup(u => u.Headless).Returns(true);

            Play.LookAtWorlds(fix.Inst, user.Object, false, shown.Add, fix.Timing);
            Play.LookAtWorlds(fix.Inst, user.Object, false, shown.Add, fix.Timing);

            Assert.AreEqual(1, shown.Count);
            Assert.AreEqual(WorldsChange.Gone, shown[0].Change);
            Assert.IsEmpty(said);
        }

        [Test]
        public void Shortcut_Mixed_Dialog()
        {
            fix.Mixed(() => fix.Play());

            Play.LookAtWorlds(fix.Inst, user.Object, false, shown.Add, fix.Timing);

            Assert.AreEqual(1, shown.Count);
        }

        [Test]
        public void Shortcut_Newer_NoDialog()
        {
            fix.Play();
            fix.Newer();

            Play.LookAtWorlds(fix.Inst, user.Object, false, shown.Add, fix.Timing);

            Assert.IsEmpty(shown);
            Assert.IsEmpty(said);
        }

        private WorldsWatchFixture fix = null!;
        private List<string>       said = null!;
        private List<WorldsNews>   shown = null!;
        private Mock<IUser>        user = null!;
    }
}
