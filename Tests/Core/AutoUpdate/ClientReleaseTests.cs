using NUnit.Framework;

using CKAN;

// Not Tests.Core.AutoUpdate: that would hide the AutoUpdate class from other tests
namespace Tests.Core.ClientReleases
{
    /// <summary>
    /// CWAN fork: release tags of the client
    /// </summary>
    [TestFixture]
    public class ClientReleaseTests
    {
        [TestCase("v1.36.5-cwan.7",  "v1.36.5-cwan.8")]
        [TestCase("v1.36.5-cwan.8",  "v1.36.5-cwan.10")]
        [TestCase("v1.36.5-cwan.10", "v1.36.6-cwan.1")]
        [TestCase("v1.36.6-cwan.1",  "v1.38.0-cwan.1")]
        [TestCase("v1.36.5-cwan.99", "v1.38.0-cwan.1")]
        [TestCase("v1.38.0-cwan.1",  "v1.38.0-cwan.2")]
        public void CompareTo_OlderAndNewer_InOrder(string older, string newer)
        {
            var a = ClientRelease.Parse(older)!;
            var b = ClientRelease.Parse(newer)!;

            Assert.Less(a.CompareTo(b), 0);
            Assert.Greater(b.CompareTo(a), 0);
        }

        [Test]
        public void CompareTo_WithAndWithoutV_Equal()
        {
            var a = ClientRelease.Parse("v1.36.5-cwan.7")!;
            var b = ClientRelease.Parse(" 1.36.5-cwan.7 ")!;

            Assert.AreEqual(0, a.CompareTo(b));
            Assert.AreEqual("v1.36.5-cwan.7", b.ToString());
        }

        [Test]
        public void CompareTo_Null_NullSortsFirst()
        {
            Assert.Greater(ClientRelease.Parse("v1.36.5-cwan.7")!.CompareTo(null), 0);
        }

        [TestCase("v1.36.5")]
        [TestCase("v1.36.5.26357")]
        [TestCase("1.36.5-cwan")]
        [TestCase("v1.36.5-cwan.7-dirty")]
        [TestCase("v1.36-cwan.1")]
        [TestCase("")]
        [TestCase(null)]
        [TestCase("v1.36.5-cwan.99999999999")]
        public void Parse_NotAReleaseTag_Null(string? tag)
        {
            Assert.IsNull(ClientRelease.Parse(tag));
        }
    }
}
