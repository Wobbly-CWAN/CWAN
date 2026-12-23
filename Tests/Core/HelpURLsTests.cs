using System;
using System.Linq;
using System.Reflection;

using NUnit.Framework;

using CKAN;
using CKAN.Games.WobblyLife;

namespace Tests.Core
{
    [TestFixture]
    public sealed class HelpURLsTests
    {
        [Test]
        public void AllLinks_AreHttps_AndOnlyTwoAreUpstreams()
        {
            var links = typeof(HelpURLs).GetFields(BindingFlags.Public | BindingFlags.Static)
                                        .Where(f => f.FieldType == typeof(string))
                                        .Select(f => (f.Name, Url: (string)f.GetValue(null)!))
                                        .Where(t => t.Url.Length > 0)
                                        .ToArray();

            foreach (var (name, url) in links)
            {
                Assert.AreEqual(Uri.UriSchemeHttps, new Uri(url).Scheme, name);
            }
            CollectionAssert.AreEquivalent(new string[] { nameof(HelpURLs.AuthTokens),
                                                          nameof(HelpURLs.CertificateErrors) },
                                           links.Where(t => t.Url.Contains("KSP-CKAN"))
                                                .Select(t => t.Name));
        }

        [Test]
        public void WobblyLife_SupportLinks_AreOurHelp()
        {
            var game = new WobblyLife();

            Assert.AreEqual(new Uri(HelpURLs.Help), game.DiscordURL);
            Assert.AreEqual(new Uri(HelpURLs.Help), game.ModSupportURL);
        }
    }
}
