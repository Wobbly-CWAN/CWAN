namespace CKAN.GUI
{
    /// <summary>CWAN fork: how the queue of waiting changes is shown</summary>
    public enum QueueMode
    {
        Hidden,
        /// <summary>The full list, on the right</summary>
        Column,
        /// <summary>One line at the bottom</summary>
        Strip,
    }

    /// <summary>
    /// CWAN fork: whether there is room for the queue next to the mod details
    /// </summary>
    public static class QueueLayout
    {
        /// <summary>Width the mod list keeps when everything is side by side, at 100%</summary>
        // 880 wide outside is 864 inside on Windows, 872 on Mono; less the 280 queue
        private const int listWidth = 570;

        /// <param name="width">Width of the window</param>
        /// <param name="detailsWidth">Width of the mod details when open</param>
        /// <param name="queueWidth">Width of the queue column</param>
        /// <param name="s">Scale of the window</param>
        /// <param name="onModList">true if the mod list is the visible tab</param>
        /// <param name="wantDetails">true if a mod is selected, so its details should show</param>
        /// <param name="changes">Number of waiting changes</param>
        /// <param name="opened">true if the player opened the queue</param>
        /// <returns>How to show the queue, and whether the mod details stay</returns>
        public static (QueueMode mode, bool details) For(int   width,
                                                         int   detailsWidth,
                                                         int   queueWidth,
                                                         float s,
                                                         bool  onModList,
                                                         bool  wantDetails,
                                                         int   changes,
                                                         bool  opened)
            => !onModList ? (QueueMode.Hidden, wantDetails)
             // Also when empty, so the list doesn't jump at the first click
             : width - queueWidth - (wantDetails ? detailsWidth : 0) >= listWidth * s
                 ? (QueueMode.Column, wantDetails)
             // The queue takes the place of the details until it is hidden
             : opened      ? (QueueMode.Column, false)
             : changes > 0 ? (QueueMode.Strip,  wantDetails)
             :               (QueueMode.Hidden, wantDetails);
    }
}
