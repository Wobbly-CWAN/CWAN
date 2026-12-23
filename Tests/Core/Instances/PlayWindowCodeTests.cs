#if NETFRAMEWORK || WINDOWS
using System.Collections.Generic;
using System.Linq;

using Mono.Cecil;
using Mono.Cecil.Cil;
using NUnit.Framework;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: the window's Play button can't run in a test, so check in its code that
    /// an Xbox game is looked at on the Wait screen, before anything else uses its registry
    /// </summary>
    [TestFixture]
    public class PlayWindowCodeTests : MonoCecilAnalysisBase
    {
        [Test]
        public void Play_AnXboxGameIsLookedAtBeforeItsRegistryIsUsed()
        {
            var calls = Calls("LaunchGame");

            var look = calls.IndexOf("Main.LookBeforeLaunch");
            Assert.IsTrue(calls.IndexOf("InPlaceHealth.Applies") >= 0 && look >= 0);
            CollectionAssert.DoesNotContain(calls, "RegistryManager.Instance");
            CollectionAssert.DoesNotContain(calls, "GameInstance.PrepareLaunch");
        }

        [Test]
        public void Play_TheLookRunsOnTheWaitScreen()
        {
            var calls = Calls("LookBeforeLaunch");

            CollectionAssert.Contains(calls, "Wait.StartWaiting");
            CollectionAssert.DoesNotContain(calls, "InPlaceHealth.PlayInWindow",
                                            "that would freeze the window");
            // What runs when nothing else can be clicked
            CollectionAssert.Contains(calls, "Main.DisableMainWindow");
            Assert.IsTrue(Methods().Any(m => m.DeclaringType.Name != "Main"
                                             && Calls(m).Contains("InPlaceHealth.PlayInWindow")),
                          "the work handed to the Wait screen looks at the game");
            // And it can be cancelled
            Assert.IsTrue(Methods().Any(m => Calls(m).Contains("InPlaceHealth.PlayInWindow")
                                             && Calls(m).Contains("Wait.add_OnCancel")
                                             && Calls(m).Contains("CancellationTokenSource.get_Token")));
        }

        [Test]
        public void Play_GoesOnOnlyWhenTheLookAllowsIt()
        {
            var calls = Calls("PostLookBeforeLaunch");

            // The list is read again when the look may have rewritten it
            var refresh = calls.IndexOf("Main.RefreshModList");
            var launch  = calls.IndexOf("Main.LaunchLookedAt");
            Assert.IsTrue(refresh >= 0 && refresh < launch);
            // The way past the refresh to the start asks again whether it may go on
            var canPlay = calls.LastIndexOf("CheckResult.get_CanPlay");
            Assert.IsTrue(canPlay > refresh && canPlay < launch);
        }

        [Test]
        public void Play_AsksAboutASlowStartBeforeStarting()
        {
            var calls = Calls("LaunchLookedAt");

            var notice = calls.IndexOf("InPlaceHealth.SlowStartNotice");
            Assert.IsTrue(notice >= 0 && calls.IndexOf("Main.YesNoDialog") > notice);
        }

        private static IEnumerable<MethodDefinition> Methods()
            => ModuleDefinition.ReadModule(typeof(CKAN.GUI.Main).Assembly.Location)
                               .Types
                               .Where(t => t.Name == "Main")
                               .SelectMany(GetAllNestedTypes)
                               .SelectMany(t => t.Methods)
                               .Where(m => m.HasBody);

        private static List<string> Calls(string method)
            => Calls(Methods().Single(m => m.DeclaringType.Name == "Main" && m.Name == method));

        private static List<string> Calls(MethodDefinition method)
            => method.Body.Instructions
                          .Where(i => i.OpCode.FlowControl == FlowControl.Call)
                          .Select(i => i.Operand)
                          .OfType<MethodReference>()
                          .Select(m => $"{m.DeclaringType.Name}.{m.Name}")
                          .ToList();
    }
}
#endif
