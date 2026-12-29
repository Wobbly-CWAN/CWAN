#if NETFRAMEWORK || WINDOWS

using System;

using NUnit.Framework;

using CKAN.GUI;

namespace Tests.GUI
{
    [TestFixture]
    public class QueueLayoutTests
    {
        // width, scale, details wanted, changes, opened => mode, details
        [TestCase(1340, 1, 320,  true,  0, false, QueueMode.Column, true),
         TestCase(1170, 1, 320,  true,  3, false, QueueMode.Column, true),
         TestCase(1169, 1, 320,  true,  3, false, QueueMode.Strip,  true),
         TestCase(1024, 1, 320,  true,  3, false, QueueMode.Strip,  true),
         TestCase(1024, 1, 320,  true,  3, true,  QueueMode.Column, false),
         TestCase(1024, 1, 320,  true,  0, false, QueueMode.Hidden, true),
         TestCase(1024, 1, 320,  false, 3, false, QueueMode.Column, false),
         TestCase(3840, 3, 960,  true,  3, false, QueueMode.Column, true),
         TestCase(3840, 3, 1200, true,  3, false, QueueMode.Column, true),
         TestCase(3840, 3, 1290, true,  3, false, QueueMode.Column, true),
         TestCase(3840, 3, 1291, true,  3, false, QueueMode.Strip,  true),
         TestCase(850,  1, 320,  false, 3, false, QueueMode.Column, false),
         TestCase(849,  1, 320,  false, 3, false, QueueMode.Strip,  false)]
        public void For_Sizes_Mode(int width, int s, int detailsWidth, bool wantDetails,
                                   int changes, bool opened, QueueMode mode, bool details)
        {
            Assert.AreEqual((mode, details),
                            QueueLayout.For(width, detailsWidth, 280 * s, s, true,
                                            wantDetails, changes, opened));
        }

        // CWAN fork: the list and the details page never want side details
        [TestCase(1024, 1f,   0, QueueMode.Column, TestName = "For_ModListNoDetails_1024_Column"),
         TestCase(880,  1f,   0, QueueMode.Column, TestName = "For_ModListNoDetails_880_Column"),
         TestCase(864,  1f,   0, QueueMode.Column, TestName = "For_ModListNoDetails_864_Column"),
         TestCase(849,  1f,   3, QueueMode.Strip,  TestName = "For_ModListNoDetails_849_Strip"),
         TestCase(1024, 1.5f, 3, QueueMode.Strip,  TestName = "For_1024At150_StripWhenChanges"),
         TestCase(1024, 1.5f, 0, QueueMode.Hidden, TestName = "For_1024At150_HiddenWhenEmpty")]
        public void For_ModListNoDetails(int width, float s, int changes, QueueMode mode)
        {
            var queueWidth = Math.Min((int)Math.Round(280 * s), (int)(width * 0.35));

            Assert.AreEqual((mode, false),
                            QueueLayout.For(width, 320, queueWidth, s, true, false, changes, false));
        }

        [TestCase(879,  true),
         TestCase(1340, false),
         TestCase(3840, true)]
        public void For_OtherTab_Hidden(int width, bool wantDetails)
        {
            Assert.AreEqual((QueueMode.Hidden, wantDetails),
                            QueueLayout.For(width, 320, 280, 1, false, wantDetails, 3, true));
        }
    }
}

#endif
