using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using Mono.Cecil;
using Mono.Cecil.Cil;
using NUnit.Framework;

using CKAN;
using CKAN.IO;
using CKAN.Instances;

namespace Tests.Core.Instances
{
    /// <summary>
    /// CWAN fork: the window, cwan upgrade and ConsoleUI put a transaction of their own
    /// around the installer. The window and ConsoleUI can't run in a test, so check in
    /// their code that the guard is opened before it and completed after it.
    /// </summary>
    [TestFixture]
    public class OuterTransactionTests : MonoCecilAnalysisBase
    {
        [Test]
        public void TransactionAroundTheInstaller_IsInsideAGuard()
        {
            var assemblies = new List<Assembly>
            {
                typeof(CKAN.CmdLine.MainClass).Assembly,
                typeof(CKAN.ConsoleUI.ConsoleCKAN).Assembly,
                #if NETFRAMEWORK || WINDOWS
                typeof(CKAN.GUI.Main).Assembly,
                #endif
            };
            var found = new List<string>();
            foreach (var method in assemblies.Select(a => ModuleDefinition.ReadModule(a.Location))
                                             .SelectMany(m => m.Types)
                                             .SelectMany(GetAllNestedTypes)
                                             .SelectMany(t => t.Methods)
                                             .Where(m => m.HasBody))
            {
                var calls = method.Body.Instructions
                                  .Where(i => i.OpCode.FlowControl == FlowControl.Call)
                                  .Select(i => i.Operand)
                                  .OfType<MethodReference>()
                                  .ToList();
                var transaction = calls.FindIndex(c => Is(c, nameof(CkanTransaction),
                                                          nameof(CkanTransaction.CreateTransactionScope)));
                if (transaction < 0
                    || !calls.Any(c => c.DeclaringType.Name == nameof(ModuleInstaller)))
                {
                    continue;
                }
                var name = SimpleName(method);
                found.Add(name);
                var begin = calls.FindIndex(c => Is(c, nameof(LoaderGuard), nameof(LoaderGuard.Begin)));
                Assert.IsTrue(begin >= 0 && begin < transaction, $"{name}: no guard before the transaction");
                // The transaction's using block: the first try after it's made
                var il     = method.Body.Instructions;
                var made   = il.First(i => i.Operand is MethodReference c
                                           && Is(c, nameof(CkanTransaction),
                                                 nameof(CkanTransaction.CreateTransactionScope)));
                var block  = method.Body.ExceptionHandlers
                                   .Where(h => h.HandlerType == ExceptionHandlerType.Finally
                                               && h.TryStart.Offset > made.Offset)
                                   .OrderBy(h => h.TryStart.Offset)
                                   .ThenByDescending(h => h.TryEnd.Offset)
                                   .First();
                var completes = il.Where(i => i.Operand is MethodReference c
                                              && Is(c, nameof(LoaderGuard), nameof(LoaderGuard.Complete)))
                                  .ToArray();
                Assert.IsNotEmpty(completes, $"{name}: guard never completed");
                Assert.IsTrue(completes.All(i => i.Offset >= block.HandlerEnd.Offset),
                              $"{name}: guard completed before the transaction is over");
            }
            CollectionAssert.AreEquivalent(
                new[]
                {
                    "Upgrade.UpgradeModules",
                    "InstallScreen.Run",
                    #if NETFRAMEWORK || WINDOWS
                    "Main.InstallMods",
                    #endif
                },
                found);
        }

        private static bool Is(MethodReference call, string type, string name)
            => call.DeclaringType.Name == type && call.Name == name;
    }
}
