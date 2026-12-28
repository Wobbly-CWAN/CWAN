#if NETFRAMEWORK || WINDOWS

using NUnit.Framework;

using CKAN.GUI;

namespace Tests.GUI
{
    [TestFixture]
    public class QueueLayoutTests
    {
        // width, scale, details wanted, changes, opened => mode, details
        [TestCase(1340, 1, 320,  true,  0, false, QueueMode.Column, true),
         TestCase(1200, 1, 320,  true,  3, false, QueueMode.Column, true),
         TestCase(1199, 1, 320,  true,  3, false, QueueMode.Strip,  true),
         TestCase(1024, 1, 320,  true,  3, false, QueueMode.Strip,  true),
         TestCase(1024, 1, 320,  true,  3, true,  QueueMode.Column, false),
         TestCase(1024, 1, 320,  true,  0, false, QueueMode.Hidden, true),
         TestCase(1024, 1, 320,  false, 3, false, QueueMode.Column, false),
         TestCase(3840, 3, 960,  true,  3, false, QueueMode.Column, true),
         TestCase(3840, 3, 1200, true,  3, false, QueueMode.Column, true),
         TestCase(3840, 3, 1203, true,  3, false, QueueMode.Strip,  true),
         TestCase(880,  1, 320,  false, 3, false, QueueMode.Column, false),
         TestCase(879,  1, 320,  false, 3, false, QueueMode.Strip,  false)]
        public void For_Sizes_Mode(int width, int s, int detailsWidth, bool wantDetails,
                                   int changes, bool opened, QueueMode mode, bool details)
        {
            Assert.AreEqual((mode, details),
                            QueueLayout.For(width, detailsWidth, 280 * s, s, true,
                                            wantDetails, changes, opened));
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
