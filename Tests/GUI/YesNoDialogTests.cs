#if NETFRAMEWORK || WINDOWS

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN.GUI;

namespace Tests.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class YesNoDialogTests
    {
        // Text that fits the guess keeps the guessed size
        [TestCase(150,  20,  60, 150, false)]
        [TestCase(150,  90,  60, 150, false)]
        // It wraps to more lines than guessed: grow
        [TestCase(150, 200,  60, 260, false)]
        // Too tall for the dialog: scroll
        [TestCase(150, 541,  60, 600, true)]
        [TestCase(150, 540,  60, 600, false)]
        // The guess is over the maximum
        [TestCase(900,  20,  60, 600, true)]
        public void FitHeight_NeverHidesTextWithoutAScrollbar(int  estimate, int textHeight, int chrome,
                                                              int  height,   bool scroll)
        {
            Assert.AreEqual((height, scroll),
                            YesNoDialog.FitHeight(estimate, textHeight, chrome, 600));
        }
    }
}

#endif
