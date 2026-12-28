#if NETFRAMEWORK || WINDOWS

using System.Drawing;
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
    public class UpdateButtonCellTests
    {
        [TestCase(false, null, "Update"),
         TestCase(true,  null, "Queued"),
         TestCase(false, "X",  "Queued")]
        public void CurrentLook_Value_Follows(bool value, string? comesAlongFor, string expected)
        {
            var cell = new UpdateButtonCell() { Value = value, ComesAlongFor = comesAlongFor };

            Assert.AreEqual(expected, cell.CurrentLook.ToString());
        }

        [Test]
        public void Clone_KeepsComesAlongFor()
        {
            var cell = new UpdateButtonCell() { ComesAlongFor = "X" };

            var clone = (UpdateButtonCell)cell.Clone();

            Assert.AreEqual("X", clone.ComesAlongFor);
        }

        [Test]
        [Category("Display")]
        public void ContentBounds_InShownGrid_NearlyWholeCell()
        {
            using (var form = new Form() { StartPosition = FormStartPosition.Manual,
                                           Location      = new Point(0, 0) })
            using (var grid = new DataGridView() { Dock = DockStyle.Fill, AllowUserToAddRows = false })
            {
                grid.Columns.Add(new DataGridViewCheckBoxColumn() { Width = 80 });
                var row = new DataGridViewRow();
                row.Cells.Add(new UpdateButtonCell() { Value = false });
                grid.Rows.Add(row);
                form.Controls.Add(grid);
                form.Show();
                Application.DoEvents();

                var cell = grid.Rows[0].Cells[0];

                Assert.GreaterOrEqual(cell.ContentBounds.Width, 0.9f * cell.Size.Width);
                form.Close();
            }
        }
    }
}

#endif
