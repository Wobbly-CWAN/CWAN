#if NETFRAMEWORK || WINDOWS

using System;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN;
using CKAN.GUI;

namespace Tests.GUI
{
    // CWAN fork (cwan.11)
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class ListAgeTests
    {
        [TestCase(0,           "less than an hour ago"),
         TestCase(59,          "less than an hour ago"),
         TestCase(60,          "1 hour ago"),
         TestCase(23 * 60,     "23 hours ago"),
         TestCase(24 * 60,     "1 day ago"),
         TestCase(6 * 24 * 60, "6 days ago"),
         TestCase(-500,        "less than an hour ago")]
        public void Text_Works(int minutes, string expected)
        {
            var culture = System.Threading.Thread.CurrentThread.CurrentUICulture;
            System.Threading.Thread.CurrentThread.CurrentUICulture = new System.Globalization.CultureInfo("en-GB");
            try
            {
                Assert.AreEqual(expected, ListAge.Text(TimeSpan.FromMinutes(minutes)));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentUICulture = culture;
            }
        }

        // The main window can't be built in a test; what it does after a failed refresh is decided here
        [Test]
        public void PostUpdateRepo_FailedWithSavedList_ShowsIt()
        {
            foreach (var error in new Exception[] { new CancelledActionKraken(),
                                                    new Kraken("no"),
                                                    new AggregateException() })
            {
                Assert.AreEqual(AfterFailedRefresh.LoadSavedList,
                                FailedRefresh.Then(error, true, false), error.GetType().Name);
            }
            // A fault in CWAN stays on screen first
            Assert.AreEqual(AfterFailedRefresh.FailurePageThenSavedList,
                            FailedRefresh.Then(new InvalidOperationException(), true, false));
        }

        [Test]
        public void PostUpdateRepo_AlreadyLoaded_KeepsTicks()
        {
            Assert.AreEqual(AfterFailedRefresh.KeepList,
                            FailedRefresh.Then(new CancelledActionKraken(), true, true));
            Assert.AreEqual(AfterFailedRefresh.KeepList, FailedRefresh.ShowSaved(true));
        }

        [Test]
        public void PostUpdateRepo_NoSavedList_FailurePage()
        {
            Assert.AreEqual(AfterFailedRefresh.FailurePage,
                            FailedRefresh.Then(new Kraken("no"), false, false));
            Assert.AreEqual(AfterFailedRefresh.FailurePage,
                            FailedRefresh.Then(new InvalidOperationException(), false, false));
            Assert.AreEqual(AfterFailedRefresh.SayNoList,
                            FailedRefresh.Then(new CancelledActionKraken(), false, false));
        }
    }
}

#endif
