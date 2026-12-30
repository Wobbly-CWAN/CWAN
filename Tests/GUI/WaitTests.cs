#if NETFRAMEWORK || WINDOWS

using System.Linq;
using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN.GUI;

// The WinForms designer namespaces have a CategoryAttribute too
using CategoryAttribute = NUnit.Framework.CategoryAttribute;

namespace Tests.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class WaitTests
    {
        [Test]
        [Category("Display")]
        public void Fail_ShowsMessageAndEmptyBar()
        {
            using (var wait = new Wait())
            {
                wait.Fail("x");

                Assert.AreEqual("x", Bar(wait).Text);
                Assert.AreEqual(0, Bar(wait).Value);
                Assert.IsTrue(Find<Button>(wait, "OkButton").Enabled);
            }
        }

        [Test]
        [Category("Display")]
        public void Finish_SaysDoneAndFillsBar()
        {
            using (var wait = new Wait())
            {
                wait.Finish();

                Assert.AreEqual(CKAN.GUI.Properties.Resources.MainWaitDone, Bar(wait).Text);
                Assert.AreEqual(100, Bar(wait).Value);
            }
        }

        [Test]
        [Category("Display")]
        public void ExplainFailure_PutsExplanationAboveLog()
        {
            using (var wait = new Wait())
            {
                wait.AddLogMessage("boom");
                wait.ExplainFailure("sorry");

                var log = Find<TextBox>(wait, "LogTextBox").Text;
                StringAssert.StartsWith("sorry", log);
                StringAssert.Contains("boom", log);
                StringAssert.Contains(CKAN.GUI.Properties.Resources.WaitFailureDetails, log);
            }
        }

        [Test]
        [Category("Display")]
        public void ExplainFailure_NoLog_OnlyExplanation()
        {
            using (var wait = new Wait())
            {
                wait.ExplainFailure("sorry");

                Assert.AreEqual("sorry", Find<TextBox>(wait, "LogTextBox").Text);
            }
        }

        private static ProgressBar Bar(Wait wait)
            => Find<ProgressBar>(wait, "DialogProgressBar");

        private static T Find<T>(Control parent, string name) where T : Control
            => parent.Controls.Find(name, true)
                              .OfType<T>()
                              .Single();
    }
}

#endif
