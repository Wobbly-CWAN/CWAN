using System.Linq;
using System.Windows.Forms;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: keep Tab and Shift+Tab from getting stuck on Mono
    /// </summary>
    public partial class Main
    {
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (howToLink?.MonoKey(this, keyData) == true)
            {
                return true;
            }
            if (Platform.IsMono
                && (keyData == Keys.Tab || keyData == (Keys.Shift | Keys.Tab))
                && TabOrder.Stops(this).FirstOrDefault(c => c.Focused) is Control current)
            {
                var forward = keyData == Keys.Tab;
                // Forward, Mono only gets stuck on a link. Backwards, leave the keys
                // alone for controls that use them.
                if ((forward ? current is LinkLabel
                             : current is not (DataGridView { StandardTab: false }
                                               or TextBoxBase { AcceptsTab: true, Multiline: true }))
                    && TabOrder.Neighbour(this, forward) is Control next)
                {
                    next.Select();
                    if (!next.Focused)
                    {
                        // Mono leaves the focus on a link it was on
                        next.Focus();
                    }
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
