using System.Collections.Generic;
using System.Linq;

using Mono.Cecil;
using Mono.Cecil.Cil;
using NUnit.Framework;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: ConsoleUI can't run in a test, so check in its code that a game modded in
    /// place is looked at before its registry is opened
    /// </summary>
    [TestFixture]
    public class InPlaceConsoleCodeTests : MonoCecilAnalysisBase
    {
        [Test]
        public void OpeningAGame_LooksBeforeTheRegistry()
        {
            var calls = Calls("GameInstanceListScreen", "TryGetInstance");

            var look = calls.IndexOf("InPlaceConsole.Look");
            Assert.IsTrue(look >= 0 && look < calls.IndexOf("RegistryManager.Instance"));
        }

        [TestCase("GameInstanceListScreen"), TestCase("SplashScreen")]
        public void GamesAreOpenedThroughTheLook(string type)
        {
            Assert.IsTrue(Methods(type).Any(m => Calls(m).Contains("GameInstanceListScreen.TryGetInstance")));
            if (type == "SplashScreen")
            {
                Assert.IsFalse(Methods(type).Any(m => Calls(m).Contains("RegistryManager.Instance")));
            }
        }

        /// <summary>Opening a lost registry would write an empty one</summary>
        [Test]
        public void EditingAGame_DoesntOpenARegistryThatIsToBeRestored()
        {
            var calls = Calls("GameInstanceEditScreen", ".ctor");

            var rewrite = calls.IndexOf("InPlaceHealth.MayRewrite");
            Assert.IsTrue(rewrite >= 0 && rewrite < calls.IndexOf("RegistryManager.Instance"));
            CollectionAssert.DoesNotContain(calls, "InPlaceConsole.Look");
        }

        [Test]
        public void Play_LooksWithTheSameDialogs()
        {
            var calls = Calls("ModListScreen", "PlayGame", 1);

            var play = calls.IndexOf("InPlaceConsole.Play");
            Assert.IsTrue(play >= 0 && play < calls.IndexOf("GameInstance.PlayGame"));
            CollectionAssert.DoesNotContain(calls, "InPlaceHealth.WhyNotStart",
                                            "the look says why");
            // And the list is read again after a repair
            CollectionAssert.Contains(calls, "CheckResult.get_Repaired");
            CollectionAssert.Contains(calls, "ModListScreen.UpdateRegistry");
            CollectionAssert.Contains(calls, "ModListScreen.LeaveRemovedGame");
        }

        private static IEnumerable<MethodDefinition> Methods(string type)
            => ModuleDefinition.ReadModule(typeof(CKAN.ConsoleUI.ConsoleCKAN).Assembly.Location)
                               .Types
                               .Where(t => t.Name == type)
                               .SelectMany(GetAllNestedTypes)
                               .SelectMany(t => t.Methods)
                               .Where(m => m.HasBody);

        private static List<string> Calls(string type, string method, int parameters = -1)
            => Calls(Methods(type).Single(m => m.DeclaringType.Name == type && m.Name == method
                                               && (parameters < 0 || m.Parameters.Count == parameters)));

        private static List<string> Calls(MethodDefinition method)
            => method.Body.Instructions
                          .Where(i => i.OpCode.FlowControl == FlowControl.Call)
                          .Select(i => i.Operand)
                          .OfType<MethodReference>()
                          .Select(m => $"{m.DeclaringType.Name}.{m.Name}")
                          .ToList();
    }
}
