using System;
using System.IO;

using NUnit.Framework;

using CKAN.CmdLine;

namespace Tests.CmdLine
{
    /// <summary>
    /// CWAN fork (D130): the command line's warning about a risk to the Steam worlds
    /// </summary>
    [TestFixture]
    public class UnsupportedCheckTests
    {
        //        typed       allowed canAsk goes on
        [TestCase("",         true,   false, true,  Description = "Flag, nobody there")]
        [TestCase("",         true,   true,  true,  Description = "Flag doesn't ask")]
        [TestCase("n\n",      false,  false, false, Description = "Can't ask")]
        [TestCase("n\n",      false,  true,  true)]
        [TestCase("\n",       false,  true,  false, Description = "Enter")]
        [TestCase("y\n",      false,  true,  false)]
        [TestCase("",         false,  true,  false, Description = "Ctrl-D")]
        public void GoOn(string typed, bool allowed, bool canAsk, bool goesOn)
        {
            var (oldIn, oldOut, oldErr) = (Console.In, Console.Out, Console.Error);
            var printed = new StringWriter();
            try
            {
                var input = new StringReader(typed);
                Console.SetIn(input);
                Console.SetOut(printed);
                Console.SetError(printed);

                Assert.AreEqual(goesOn, UnsupportedCheck.GoOn(new ConsoleUser(false), "the warning",
                                                              "Go back?", allowed, canAsk));

                StringAssert.Contains("the warning", printed.ToString());
                Assert.AreEqual(!allowed && canAsk, printed.ToString().Contains("Go back?"), "asked");
                Assert.AreEqual(!allowed && !canAsk,
                                printed.ToString().Contains(UnsupportedCheck.AllowOption), "named the flag");
            }
            finally
            {
                Console.SetIn(oldIn);
                Console.SetOut(oldOut);
                Console.SetError(oldErr);
            }
        }
    }
}
