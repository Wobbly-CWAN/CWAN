#if NETFRAMEWORK || WINDOWS

using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN.GUI;
using Tests.Data;

// The WinForms designer namespaces have a CategoryAttribute too
using CategoryAttribute = NUnit.Framework.CategoryAttribute;

namespace Tests.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    public class CompatibleGameVersionsDialogTests
    {
        [Test, Apartment(ApartmentState.STA), Category("Display")]
        public void OnLoad_LargeFont_NothingOverlapsAtTheBottom()
        {
            using (var inst   = new DisposableKSP())
            using (var dialog = new CompatibleGameVersionsDialog(inst.KSP, false))
            {
                dialog.Font = new Font(dialog.Font.FontFamily, dialog.Font.SizeInPoints * 2);
                dialog.Show();
                Application.DoEvents();

                var add    = Find(dialog, "AddVersionToListButton");
                var list   = Find(dialog, "SelectedVersionsCheckedListBox");
                var clear  = Find(dialog, "ClearSelectionButton");
                var label  = Find(dialog, "AddVersionLabel");
                var cancel = Find(dialog, "CancelChooseCompatibleVersionsButton");
                var save   = Find(dialog, "SaveButton");
                Assert.LessOrEqual(add.Right, add.Parent!.ClientSize.Width - 1);
                Assert.Less(list.Bottom, clear.Top);
                Assert.Less(list.Bottom, add.Top);
                Assert.Less(cancel.Right, save.Left);
                Assert.GreaterOrEqual(label.Left, clear.Right);
                dialog.Close();
            }
        }

        private static Control Find(CompatibleGameVersionsDialog dialog, string field)
            => (Control)typeof(CompatibleGameVersionsDialog)
                            .GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!
                            .GetValue(dialog)!;
    }
}

#endif
