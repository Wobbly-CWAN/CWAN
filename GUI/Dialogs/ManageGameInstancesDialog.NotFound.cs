using System.Windows.Forms;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class ManageGameInstancesDialog
    {
        private GameNotFoundPanel? notFoundPanel;

        /// <summary>CWAN fork: say what to do instead of showing an empty list</summary>
        private void UpdateNotFoundPanel()
        {
            var notFound = GameInstancesListView.Items.Count == 0;
            if (notFound && notFoundPanel == null)
            {
                notFoundPanel = new GameNotFoundPanel(GameInstancesListView.Width,
                                                      LookAgain,
                                                      () => AddSourceMenuItem_Click(null, null))
                {
                    Bounds = GameInstancesListView.Bounds,
                    Anchor = GameInstancesListView.Anchor,
                };
                Controls.Add(notFoundPanel);
                notFoundPanel.BringToFront();
            }
            if (notFoundPanel != null)
            {
                notFoundPanel.Visible = notFound;
            }
            GameInstancesListView.Visible = !notFound;
            HeaderLabel.Visible           = !notFound;
        }
    }
}
