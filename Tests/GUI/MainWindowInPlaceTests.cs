#if NETFRAMEWORK || WINDOWS

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif
using System.Threading;
using System.Windows.Forms;

using Autofac;
using Mono.Cecil;
using Mono.Cecil.Cil;
using NUnit.Framework;

using CKAN;
using CKAN.Configuration;
using CKAN.GUI;
using CKAN.Instances;

using Tests.Core;
using Tests.Data;

namespace Tests.GUI
{
    /// <summary>
    /// CWAN fork: what the main window shows for a game modded in place. The window itself
    /// can't be built in a test, so its parts are, and the rest is checked in its code.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture, Apartment(ApartmentState.STA)]
    public class MainWindowInPlaceTests : MonoCecilAnalysisBase
    {
        private const string Headline = "Your mods are off right now.";

        #region The "mods are off" dialog

        [Test]
        public void ModsOffDialog_ClosedByTheBox_IsNotNow()
        {
            using (var dlg = new ModsOffDialog(Headline, "Because.", "Try again"))
            {
                dlg.Show();
                dlg.Close();

                Assert.AreEqual(ModsOffChoice.NotNow, dlg.Choice);
            }
        }

        [TestCase("TryAgain",  ModsOffChoice.TryAgain),
         TestCase("RemoveAll", ModsOffChoice.RemoveAll),
         TestCase("NotNow",    ModsOffChoice.NotNow)]
        public void ModsOffDialog_EachButton_ItsChoice(string name, ModsOffChoice choice)
        {
            using (var dlg = new ModsOffDialog(Headline, "Because.", "Try again"))
            {
                dlg.Show();

                Find<Button>(dlg, name).PerformClick();

                Assert.AreEqual(choice, dlg.Choice);
                Assert.IsFalse(dlg.Visible);
            }
        }

        /// <summary>
        /// Also with a caption that wraps, and scaled as for 150% text size on Windows
        /// </summary>
        [TestCase("Try again", 1f),
         TestCase("Try again", 1.5f),
         TestCase("Put the mods back into the game now, and then start the game "
                  + "with all the mods that were there before", 1f),
         TestCase("Put the mods back into the game now, and then start the game "
                  + "with all the mods that were there before", 1.5f)]
        public void ModsOffDialog_ButtonsEquallyHigh(string first, float scale)
        {
            using (var dlg = new ModsOffDialog(Headline, "Because.", first))
            {
                dlg.Scale(new SizeF(scale, scale));
                dlg.Show();

                var buttons = new[] { "TryAgain", "RemoveAll", "NotNow" }
                                  .Select(name => Find<Button>(dlg, name))
                                  .ToArray();
                var height = buttons[0].Height;
                CollectionAssert.AreEqual(new[] { height, height, height },
                                          buttons.Select(b => b.Height));
                // Tall, and the whole caption fits
                Assert.GreaterOrEqual(height, 2 * buttons[0].Font.Height);
                var text = TextRenderer.MeasureText(first, buttons[0].Font,
                                                    new Size(buttons[0].Width - 8, int.MaxValue),
                                                    TextFormatFlags.WordBreak);
                Assert.GreaterOrEqual(height, text.Height);
            }
        }

        [Test]
        public void ModsOffDialog_HeadlineThenTheReason()
        {
            var (headline, body) = ModsOffDialog.Words(new Problem(ProblemCode.T23,
                                                                   reason: new Problem(ProblemCode.R1)),
                                                       false);
            StringAssert.StartsWith("CWAN needs the internet", body);
            using (var dlg = new ModsOffDialog(headline, body, "Put mods back"))
            {
                dlg.Show();

                Assert.AreEqual(Headline, Find<Label>(dlg, "Heading").Text);
                Assert.IsTrue(Find<Label>(dlg, "Heading").Font.Bold);
                Assert.AreEqual(body, Find<Label>(dlg, "Body").Text);
                var buttons = new[] { "TryAgain", "RemoveAll", "NotNow" }
                                  .Select(n => Find<Button>(dlg, n))
                                  .ToArray();
                CollectionAssert.AreEqual(new[] { "Put mods back", "Remove all mods", "Not now" },
                                          buttons.Select(b => b.Text));
                // Under each other, each as wide as the others
                Assert.IsTrue(buttons[0].Bottom <= buttons[1].Top && buttons[1].Bottom <= buttons[2].Top);
                Assert.AreEqual(1, buttons.Select(b => b.Width).Distinct().Count());
                Assert.GreaterOrEqual(buttons[0].Width, 400);
                Assert.AreSame(buttons[0], dlg.AcceptButton);
                Assert.AreSame(buttons[2], dlg.CancelButton);
                Assert.AreSame(buttons[0], dlg.ActiveControl);
            }
        }

        [TestCase(CheckQuestion.PutModsBack,   false, "Try again"),
         TestCase(CheckQuestion.UpdateToolkit, false, "Try again"),
         TestCase(CheckQuestion.PutModsBack,   true,  "Put mods back"),
         TestCase(CheckQuestion.None,          true,  "Put mods back"),
         TestCase(CheckQuestion.UpdateToolkit, true,  "Update it")]
        public void ModsOffDialog_FirstButton(CheckQuestion question, bool atPlay, string expected)
            => Assert.AreEqual(expected,
                               ModsOffDialog.FirstButton(new Problem(ProblemCode.T23,
                                                                     reason: new Problem(ProblemCode.R9)),
                                                         question, atPlay));

        /// <summary>
        /// The first install failed or was cancelled: this player never had mods. The look
        /// at Play wraps the same problem in T23.
        /// </summary>
        [TestCase(false, false), TestCase(false, true), TestCase(true, true)]
        public void ModsOffDialog_FirstInstallNotDone_OwnWords(bool wrapped, bool atPlay)
        {
            var problem = new Problem(ProblemCode.T24);
            if (wrapped)
            {
                problem = new Problem(ProblemCode.T23, reason: problem);
            }

            Assert.AreEqual(("Mods aren't ready yet.",
                             "Almost ready: CWAN still has to download Modding Toolkit."
                             + (atPlay ? " To play without mods now, start the game from the Xbox app." : "")),
                            ModsOffDialog.Words(problem, atPlay));
            Assert.AreEqual("Finish", ModsOffDialog.FirstButton(problem, CheckQuestion.None, atPlay));
        }

        [Test]
        public void ModsOffDialog_RemovalNotDone_IsNoFirstInstall()
            => Assert.AreEqual(Headline,
                               ModsOffDialog.Words(new Problem(ProblemCode.T23,
                                                               reason: new Problem(ProblemCode.T24, Problem.Unmodding)),
                                                   false).headline);

        #endregion

        #region Removing the toolkit

        [TestCase(1,  "Mod01"),
         TestCase(10, "Mod01, Mod02, Mod03, Mod04, Mod05, Mod06, Mod07, Mod08, Mod09, Mod10"),
         TestCase(12, "Mod01, Mod02, Mod03, Mod04, Mod05, Mod06, Mod07, Mod08, Mod09, Mod10, and 2 more")]
        public void ModsGoToo_AtMostTenNames(int count, string names)
            => Assert.AreEqual($"Without Modding Toolkit, these mods go too: {names}. "
                               + "The game goes back to normal, with your Xbox worlds. "
                               + "The worlds you made with mods are kept. Remove them?",
                               ToolkitRemoval.ModsGoToo(Enumerable.Range(1, count)
                                                                  .Select(i => $"Mod{i:00}")
                                                                  .ToArray()));

        [TestCase(true,  true,  ToolkitRemoval.Answer.RemoveAll, 1),
         TestCase(true,  false, ToolkitRemoval.Answer.Stop,      1),
         TestCase(false, true,  ToolkitRemoval.Answer.Stop,      0)]
        public void Ask_ToolkitStays_OffersToRemoveEverything(bool yes, bool sure,
                                                              ToolkitRemoval.Answer expected, int confirms)
        {
            var (answer, asked, confirmed) = Ask(ToolkitAlone, yes, sure);

            Assert.AreEqual(expected, answer);
            Assert.AreEqual(("Modding Toolkit keeps your Xbox worlds safe, so it has to stay while "
                             + "other mods are installed. Do you want to remove all mods instead?",
                             "Remove all mods", "Go back", false),
                            asked.Single());
            Assert.AreEqual(confirms, confirmed);
        }

        [TestCase(true,  ToolkitRemoval.Answer.GoOnForGood),
         TestCase(false, ToolkitRemoval.Answer.Stop)]
        public void Ask_EverythingGoes_NamesTheOtherMods(bool yes, ToolkitRemoval.Answer expected)
        {
            var (answer, asked, confirmed) = Ask(Everything, yes, !yes);

            Assert.AreEqual(expected, answer);
            var (text, ok, no, defaultNo) = asked.Single();
            StringAssert.StartsWith("Without Modding Toolkit, these mods go too: TestMod-IL2CPP.", text);
            Assert.AreEqual(("Remove all mods", "Go back", true), (ok, no, defaultNo));
            Assert.AreEqual(0, confirmed, "one question");
        }

        [TestCase(true,  ToolkitRemoval.Answer.GoOnForGood),
         TestCase(false, ToolkitRemoval.Answer.Stop)]
        public void Ask_OnlyTheToolkitAndLoaderGo_AsksAboutRemovingAll(bool sure, ToolkitRemoval.Answer expected)
        {
            var (answer, asked, confirmed) = Ask(AllWithoutOtherMods, true, sure);

            Assert.AreEqual(expected, answer);
            Assert.IsEmpty(asked);
            Assert.AreEqual(1, confirmed);
        }

        [Test]
        public void Ask_AModGoes_NothingToAsk()
        {
            var (answer, asked, confirmed) = Ask(OneMod, true, true);

            Assert.AreEqual(ToolkitRemoval.Answer.GoOn, answer);
            Assert.IsEmpty(asked);
            Assert.AreEqual(0, confirmed);
        }

        [Test]
        public void Effect_AnUpgradeOfTheToolkit_IsFine()
        {
            WithAGame((f, inst, registry) =>
                Assert.AreEqual(ToolkitEffect.Fine,
                                ToolkitRemoval.Effect(inst, registry, new ModChange[]
                                {
                                    new ModUpgrade(registry.InstalledModule(GamePassCatalog.Toolkit)!.Module,
                                                   f.Catalog.Module(GamePassCatalog.Toolkit, "0.4.11"),
                                                   Configuration),
                                }).Effect));
        }

        [Test]
        public void MayChange_NotWhileTheModsAreOff()
        {
            WithAGame((f, inst, registry) =>
            {
                Assert.IsTrue(ToolkitRemoval.MayChange(inst));
                LoaderSwitch.Off(f.Game, true);
                Assert.IsFalse(ToolkitRemoval.MayChange(inst));
            });
        }

        #endregion

        #region The strip

        [Test]
        public void Strip_FollowsModsOff()
        {
            WithAGame((f, inst, registry) =>
            {
                Assert.IsNull(ModsOffStrip.Problem(inst, f.RepoData), "on");

                LoaderSwitch.Off(f.Game, true);

                Assert.AreEqual(ProblemCode.T23, ModsOffStrip.Problem(inst, f.RepoData)?.Code);
            });
        }

        [TestCase(ProblemCode.T23, "Your mods are off right now.", "Turn on", false),
         TestCase(ProblemCode.T24, "Almost ready: CWAN still has to download Modding Toolkit.", "Finish", false)]
        public void Strip_SaysWhatIsTrue(ProblemCode code, string text, string button, bool serious)
            => Assert.AreEqual((text, button, serious), ModsOffStrip.Words(new Problem(code)));

        /// <summary>The mods may still run then, so nothing may say that they are off</summary>
        [Test]
        public void Strip_CannotSwitchOff_WarnsInstead()
        {
            var (text, button, serious) = ModsOffStrip.Words(new Problem(ProblemCode.T30));

            StringAssert.StartsWith("Please don't start Wobbly Life yet.", text);
            StringAssert.DoesNotContain(Headline, text);
            Assert.AreEqual("Try again", button);
            Assert.IsTrue(serious);
        }

        [Test]
        public void Strip_OneButton()
        {
            using (var form = new Form())
            {
                var bar = new VersionNoticeBar();
                form.Controls.Add(bar);
                form.Show();
                var clicked = 0;

                bar.Show(Headline, "Turn on", () => ++clicked, System.Drawing.Color.Yellow);

                var buttons = bar.Controls.OfType<FlowLayoutPanel>().Single()
                                 .Controls.OfType<Button>().ToArray();
                Assert.AreEqual("Turn on", buttons.Single(b => b.Visible).Text);
                buttons.Single(b => b.Visible).PerformClick();
                Assert.AreEqual(1, clicked);
                Assert.AreEqual(System.Drawing.Color.Yellow, bar.BackColor);

                // The news about a new release still has two
                bar.Show("News", "Get it", () => { }, "Skip", () => { }, false);
                Assert.AreEqual(2, buttons.Count(b => b.Visible));
            }
        }

        #endregion

        #region The window's code

        [Test]
        public void Code_ToolkitQuestionComesBeforeTheWindowIsDisabled()
        {
            var calls = Calls("Changeset_OnConfirmChanges");

            var confirm = calls.IndexOf("Main.ConfirmToolkitRemoval");
            Assert.IsTrue(confirm >= 0 && confirm < calls.IndexOf("Main.DisableMainWindow"));
            CollectionAssert.Contains(Calls("ConfirmToolkitRemoval"), "Main.ConfirmInPlaceToolkitRemoval");
        }

        [Test]
        public void Code_InPlaceRemovalStartsNoGame()
        {
            var writes = PlayAfterInstall(Method("ConfirmInPlaceToolkitRemoval"));

            CollectionAssert.AreEqual(new[] { Code.Ldnull, Code.Ldnull }, writes);
        }

        /// <summary>
        /// Every way to the dialog with three buttons leaves nothing to be started
        /// </summary>
        [Test]
        public void Code_ModsOffNeverGoesOnToPlay()
        {
            var callers = Methods().Where(m => Calls(m).Contains("Main.SayModsOff")
                                               && m.Name != "SayModsOff")
                                   .Select(m => m.Name)
                                   .ToArray();
            CollectionAssert.AreEqual(new[] { "PostInstallMods", "PostInstallMods" },
                                      Methods().Where(m => m.Name != "SayModsOff")
                                               .SelectMany(m => Calls(m).Where(c => c == "Main.SayModsOff")
                                                                        .Select(c => m.Name)),
                                      string.Join(", ", callers));
            var install = Method("PostInstallMods");
            // Cleared before both dialogs: the list's refresh starts what is still waiting
            CollectionAssert.AreEqual(new[] { Code.Ldnull, Code.Ldnull }, PlayAfterInstall(install));
            var success = Calls(install).LastIndexOf("Main.SayModsOff");
            CollectionAssert.DoesNotContain(Calls(install).Skip(success).ToList(), "Main.PlayIfPending");
            foreach (var name in new[] { "SayModsOff", "RepairOpenGame", "PostRepairInPlaceGame",
                                         "UnmodOpenGame", "PostUnmodOpenGame" })
            {
                CollectionAssert.IsEmpty(PlayAfterInstall(Method(name)), name);
            }
        }

        [Test]
        public void Code_AfterAChange_TheDialogReplacesTheRedText()
        {
            var calls = Calls("PostInstallMods");

            Assert.AreEqual(2, calls.Count(c => c == "Main.SayModsOff"));
            CollectionAssert.Contains(calls, "Main.SayModsAreOn");
        }

        /// <summary>
        /// A refusal because the mods are off gets the dialog's buttons, any other its own text
        /// </summary>
        [Test]
        public void Code_RefusedBecauseTheModsAreOff_TheDialogToo()
        {
            var code = Method("PostInstallMods").Body.Instructions;
            var at   = code.Single(i => i.Operand is MethodReference { Name: "get_Problem",
                                                                       DeclaringType: { Name: "InPlaceRefusedKraken" } });

            Assert.AreEqual("get_Code", (at.Next.Operand as MethodReference)?.Name);
            Assert.AreEqual((int)ProblemCode.T23, Number(at.Next.Next));
            Assert.Less(at.Offset, code.First(i => i.Operand is MethodReference { Name: "SayModsOff" }).Offset);
        }

        /// <summary>
        /// "Skip the first install once" is about one game and one refresh. Left over, it
        /// would skip a new copy's first install.
        /// </summary>
        [Test]
        public void Code_SkippingTheFirstInstallIsForgotten()
        {
            var pending = Method("InstallToolkitIfPending").Body.Instructions;
            var reset   = pending.Single(i => i.OpCode.Code == Code.Stfld
                                              && i.Operand is FieldReference { Name: "skipToolkitInstall" });
            Assert.AreEqual(Code.Ldc_I4_0, reset.Previous.OpCode.Code);
            Assert.Less(reset.Offset, pending.First(i => i.OpCode.FlowControl is FlowControl.Return
                                                                              or FlowControl.Cond_Branch).Offset,
                        "before anything can return");

            var updated = Method("CurrentInstanceUpdated").Body.Instructions;
            Assert.AreEqual(Code.Ldc_I4_0,
                            updated.Single(i => i.OpCode.Code == Code.Stfld
                                                && i.Operand is FieldReference { Name: "skipToolkitInstall" })
                                   .Previous.OpCode.Code);
        }

        [Test]
        public void Code_TheWindowInstallsTheToolkitItself()
        {
            var open = Methods().SelectMany(m => m.Body.Instructions)
                                .Single(i => i.Operand is MethodReference { Name: "OpenInWindow" });

            Assert.AreEqual(Code.Ldc_I4_1, open.Previous.OpCode.Code, "installsToolkit");
        }

        [Test]
        public void Code_TheStripIsRefreshedAfterEveryLookChangeAndRepair()
        {
            foreach (var name in new[] { "Wait_OnOk", "PostLookBeforeLaunch", "PostUnmodOpenGame",
                                         "SayModsOff" })
            {
                CollectionAssert.Contains(Calls(name), "Main.UpdateModsOffStrip", name);
            }
            // After a look and a repair the list is read again, which refreshes it
            CollectionAssert.Contains(Calls("PostRepairInPlaceGame"), "Main.RefreshModList");
            Assert.IsTrue(Methods().Any(m => m.Name != "Wait_OnOk"
                                             && Calls(m).Contains("Main.InstallToolkitIfPending")
                                             && Calls(m).Contains("Main.UpdateModsOffStrip")));
            CollectionAssert.Contains(Calls("LeaveGame"), "Main.HideModsOffStrip");
        }

        [Test]
        public void Code_RepairAndRemovalRunOnTheWaitScreen()
        {
            foreach (var (start, work) in new[] { ("RepairOpenGame", "InPlaceHealth.RepairInWindow"),
                                                  ("UnmodOpenGame",  "InPlaceHealth.RemoveAllInWindow") })
            {
                var calls = Calls(start);
                CollectionAssert.Contains(calls, "Wait.StartWaiting", start);
                CollectionAssert.Contains(calls, "Main.DisableMainWindow", start);
                CollectionAssert.DoesNotContain(calls, work, "that would freeze the window");
                Assert.IsTrue(Methods().Any(m => Calls(m).Contains(work)), work);
            }
        }

        [Test]
        public void Code_AfterRemovingAllTheGamesWindowOpens()
        {
            foreach (var name in new[] { "PostLookAtInPlaceGame", "PostLookBeforeLaunch",
                                         "PostRepairInPlaceGame", "PostUnmodOpenGame" })
            {
                CollectionAssert.Contains(Calls(name), "Main.ShowGamesAfterRemoval", name);
            }
        }

        [Test]
        public void Code_LockedAtOpening_AsksOnlyWhenUndecided()
        {
            var calls = Calls("PostLookAtInPlaceGame");

            CollectionAssert.DoesNotContain(calls, "File.Delete");
            CollectionAssert.Contains(calls, "Main.OpenInPlaceGame");
            CollectionAssert.Contains(Strings("PostLookAtInPlaceGame"), "get_MainInPlaceTryAgain");
            CollectionAssert.Contains(Strings("PostLookAtInPlaceGame"), "get_MainInPlaceGoBack");
            CollectionAssert.Contains(calls, "Main.LockQuestion");
            CollectionAssert.Contains(Strings("PostLookAtInPlaceGame"), "get_MainLockLeft");
        }

        /// <summary>
        /// "Go back" at start-up opens "Manage instances" even with one game, so only the check
        /// after a registry of a newer CWAN looks for locked games
        /// </summary>
        [Test]
        public void Code_GoBackAtStartUpDoesNotGiveUp()
        {
            var looks = Methods().Where(m => m.Name.Contains("OnShown"))
                                 .SelectMany(Calls)
                                 .Count(c => c == "GameInstance.get_IsMaybeLocked");

            Assert.AreEqual(1, looks);
        }

        [Test]
        public void Code_TheWaitTabSaysWhatItDoes()
        {
            foreach (var name in new[] { "OpenInPlaceGame", "LookBeforeLaunch" })
            {
                CollectionAssert.Contains(Strings(name), "get_MainInPlaceChecking", name);
            }
        }

        [Test]
        public void Code_RemovingIsNeverTheDefault()
        {
            var method = Method("ConfirmRemoveAll");
            var show   = method.Body.Instructions
                               .Single(i => i.Operand is MethodReference { Name: "ShowYesNoDialog" });

            Assert.AreEqual(Code.Ldc_I4_1, show.Previous.OpCode.Code, "defaultNo");
            CollectionAssert.Contains(Calls("AddRemoveAllModsMenuItem"), "ToolStripItemCollection.Insert");
            Assert.IsTrue(Methods().Any(m => m.Name != "UnmodOpenGame"
                                             && Calls(m).Contains("Main.ConfirmRemoveAll")
                                             && Calls(m).Contains("Main.UnmodOpenGame")
                                             && m.Name != "SayModsOff"),
                          "the menu asks first");
        }

        #endregion

        #region Small things

        [TestCase(""), TestCase("de-DE"), TestCase("es-ES"), TestCase("fr-FR"), TestCase("it-IT"),
         TestCase("ja-JP"), TestCase("ko-KR"), TestCase("nl-NL"), TestCase("pl-PL"),
         TestCase("pt-BR"), TestCase("ru-RU"), TestCase("zh-CN")]
        public void ErrorDialog_IsCalledCWAN(string language)
            => Assert.AreEqual("CWAN",
                               new ComponentResourceManager(typeof(ErrorDialog))
                                   .GetString("$this.Text", new CultureInfo(language)));

        #endregion

        private static IConfiguration Configuration
            => ServiceLocator.Container.Resolve<IConfiguration>();

        private static (ToolkitRemoval.Answer, List<(string, string, string, bool)>, int) Ask(
            Func<Registry, IEnumerable<string>> pick, bool yes, bool sure)
        {
            var asked     = new List<(string, string, string, bool)>();
            var confirmed = 0;
            var answer    = ToolkitRemoval.Answer.GoOn;
            WithAGame((f, inst, registry) =>
            {
                var changes = pick(registry)
                                  .Select(id => new ModChange(registry.InstalledModule(id)!.Module,
                                                              GUIModChangeType.Remove, Configuration))
                                  .ToArray();
                answer = ToolkitRemoval.Ask(ToolkitRemoval.Effect(inst, registry, changes),
                                            (text, ok, no, defaultNo) =>
                                            {
                                                asked.Add((text, ok, no, defaultNo));
                                                return yes;
                                            },
                                            () =>
                                            {
                                                ++confirmed;
                                                return sure;
                                            });
            }, pick == AllWithoutOtherMods);
            return (answer, asked, confirmed);
        }

        private static IEnumerable<string> ToolkitAlone(Registry registry)
            => new[] { GamePassCatalog.Toolkit };

        private static IEnumerable<string> OneMod(Registry registry)
            => new[] { GamePassCatalog.TestMod };

        private static IEnumerable<string> Everything(Registry registry)
            => registry.InstalledModules.Select(m => m.identifier).ToArray();

        private static IEnumerable<string> AllWithoutOtherMods(Registry registry)
            => Everything(registry);

        private static void WithAGame(Action<InPlaceFixture, GameInstance, Registry> test,
                                      bool toolkitOnly = false)
        {
            using (var f = new InPlaceFixture())
            {
                try
                {
                    var inst = f.Modded();
                    if (toolkitOnly)
                    {
                        HashSet<string>? dirs = null;
                        new CKAN.IO.ModuleInstaller(inst, f.Manager.Cache!, f.Config, f.User)
                            .UninstallList(new[] { GamePassCatalog.TestMod }, ref dirs,
                                           f.Registry(inst), ConfirmPrompt: false);
                    }
                    test(f, inst, f.Registry(inst).registry);
                }
                finally
                {
                    RegistryManager.DisposeAll();
                }
            }
        }

        private static T Find<T>(Control parent, string name) where T : Control
            => (T)parent.Controls.Find(name, true).Single();

        private static IEnumerable<MethodDefinition> Methods()
            => ModuleDefinition.ReadModule(typeof(CKAN.GUI.Main).Assembly.Location)
                               .Types
                               .Where(t => t.Name == "Main")
                               .SelectMany(GetAllNestedTypes)
                               .SelectMany(t => t.Methods)
                               .Where(m => m.HasBody);

        private static MethodDefinition Method(string name)
            => Methods().Single(m => m.DeclaringType.Name == "Main" && m.Name == name);

        private static List<string> Calls(string method)
            => Calls(Method(method));

        private static List<string> Calls(MethodDefinition method)
            => method.Body.Instructions
                          .Where(i => i.OpCode.FlowControl == FlowControl.Call)
                          .Select(i => i.Operand)
                          .OfType<MethodReference>()
                          .Select(m => $"{m.DeclaringType.Name}.{m.Name}")
                          .ToList();

        /// <summary>The resources a method reads</summary>
        private static List<string> Strings(string method)
            => Method(method).Body.Instructions
                             .Select(i => i.Operand)
                             .OfType<MethodReference>()
                             .Where(m => m.DeclaringType.Name == "Resources")
                             .Select(m => m.Name)
                             .ToList();

        private static int? Number(Instruction i)
            => i.OpCode.Code switch
               {
                   Code.Ldc_I4_S                                => (sbyte)i.Operand,
                   Code.Ldc_I4                                  => (int)i.Operand,
                   >= Code.Ldc_I4_0 and <= Code.Ldc_I4_8        => i.OpCode.Code - Code.Ldc_I4_0,
                   _                                            => null,
               };

        /// <summary>What each write of playAfterInstall puts there</summary>
        private static List<Code> PlayAfterInstall(MethodDefinition method)
            => method.Body.Instructions
                          .Where(i => i.OpCode.Code == Code.Stfld
                                      && i.Operand is FieldReference { Name: "playAfterInstall" })
                          .Select(i => i.Previous.OpCode.Code)
                          .ToList();
    }
}

#endif
