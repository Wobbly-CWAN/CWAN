using System;
using System.Threading.Tasks;

using CKAN.GUI.Attributes;


namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork (D47): mod icons and screenshots for the mod list and the mod details
    /// </summary>
    public partial class Main
    {
        /// <summary>
        /// Pick the media index of the current game and load it in the background
        /// </summary>
        private void MediaInstanceUpdated()
        {
            var newMedia = CurrentInstance == null ? null : ModMedia.ForGame(CurrentInstance.Game);
            if (newMedia != media)
            {
                if (media != null)
                {
                    media.IndexChanged -= OnMediaIndexChanged;
                }
                media = newMedia;
                if (media != null)
                {
                    media.IndexChanged += OnMediaIndexChanged;
                }
                ManageMods.Media = media;
                ModInfo.Media    = media;
                if (detailsPage != null)
                {
                    detailsPage.Media = media;
                }
            }
            if (media is ModMedia m)
            {
                Task.Run(() =>
                {
                    m.LoadCached();
                    OnMediaIndexChanged();
                    // With refresh on startup, the catalog refresh updates the index afterwards
                    if (!(configuration?.RefreshOnStartup ?? false))
                    {
                        m.Refresh();
                    }
                });
            }
        }

        /// <summary>
        /// Download the media index again, after a catalog refresh
        /// </summary>
        private void RefreshMediaInBackground()
        {
            if (media is ModMedia m)
            {
                Task.Run(() =>
                {
                    try
                    {
                        m.Refresh();
                    }
                    catch (Exception exc)
                    {
                        log.Warn("Media index refresh failed", exc);
                    }
                });
            }
        }

        [ForbidGUICalls]
        private void OnMediaIndexChanged()
        {
            Util.AsyncInvoke(this, () =>
            {
                ManageMods.MediaChanged();
                ModInfo.MediaChanged();
                detailsPage?.MediaChanged();
            });
        }

        private ModMedia? media;
    }
}
