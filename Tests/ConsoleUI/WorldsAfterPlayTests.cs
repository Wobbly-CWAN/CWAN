using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Moq;
using NUnit.Framework;

using CKAN;
using CKAN.ConsoleUI;

using Tests.Data;

namespace Tests.ConsoleUI
{
    /// <summary>CWAN fork: the look at the normal worlds after a Play from the console UI</summary>
    [TestFixture]
    public class WorldsAfterPlayTests
    {
        [SetUp]
        public void SetUp()
        {
            fix  = new WorldsWatchFixture();
            said = new List<string>();
            user = new Mock<IUser>();
            user.Setup(u => u.RaiseError(It.IsAny<string>(), It.IsAny<object[]>()))
                .Callback<string, object[]>((f, a) => said.Add(string.Format(f, a)));
        }

        [TearDown]
        public void TearDown() => fix.Dispose();

        [Test]
        public void SaidAfterTheExit_AndThenDone()
        {
            fix.Play();
            var looked = new TaskCompletionSource<bool>();

            var exit = ModListScreen.LookOnExit(fix.Inst, user.Object, fix.Timing, looked);
            fix.Older();
            Assert.IsFalse(looked.Task.IsCompleted);
            Assert.IsEmpty(said);

            exit();

            Assert.IsTrue(looked.Task.Wait(10_000));
            Assert.AreEqual(1, said.Count);
            StringAssert.StartsWith("Your normal worlds have changed", said[0]);
        }

        private WorldsWatchFixture fix = null!;
        private List<string>       said = null!;
        private Mock<IUser>        user = null!;
    }
}
