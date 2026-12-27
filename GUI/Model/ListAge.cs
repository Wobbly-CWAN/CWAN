// CWAN fork (cwan.11): a list of mods that couldn't be refreshed

using System;

namespace CKAN.GUI
{
    /// <summary>
    /// How old the saved list is, in words
    /// </summary>
    public static class ListAge
    {
        /// <param name="age">Negative if the clock was set back since</param>
        public static string Text(TimeSpan age)
            => age < TimeSpan.FromHours(1) ? Properties.Resources.ListAgeUnderAnHour
             : age < TimeSpan.FromHours(2) ? Properties.Resources.ListAgeOneHour
             : age < TimeSpan.FromDays(1)  ? string.Format(Properties.Resources.ListAgeHours, (int)age.TotalHours)
             : age < TimeSpan.FromDays(2)  ? Properties.Resources.ListAgeOneDay
             : string.Format(Properties.Resources.ListAgeDays, (int)age.TotalDays);
    }

    /// <summary>
    /// What the main window does when a refresh of the mod list didn't work
    /// </summary>
    public enum AfterFailedRefresh
    {
        /// <summary>The list on screen is the saved one already, keep it with the ticks</summary>
        KeepList,
        /// <summary>Fill the list from the saved one</summary>
        LoadSavedList,
        /// <summary>Cancelled and there's no saved list: say that</summary>
        SayNoList,
        /// <summary>Show what went wrong</summary>
        FailurePage,
        /// <summary>A fault in CWAN: show it to be reported, then the saved list after OK</summary>
        FailurePageThenSavedList,
    }

    public static class FailedRefresh
    {
        /// <param name="error">What the refresh threw</param>
        /// <param name="savedList">Whether there's a saved list to fall back on</param>
        /// <param name="onScreen">Whether that list is loaded for this game already</param>
        public static AfterFailedRefresh Then(Exception error, bool savedList, bool onScreen)
            => error switch
               {
                   CancelledActionKraken or AggregateException or Kraken
                       when savedList => ShowSaved(onScreen),
                   CancelledActionKraken => AfterFailedRefresh.SayNoList,
                   AggregateException or Kraken => AfterFailedRefresh.FailurePage,
                   _ => savedList ? AfterFailedRefresh.FailurePageThenSavedList
                                  : AfterFailedRefresh.FailurePage,
               };

        public static AfterFailedRefresh ShowSaved(bool onScreen)
            => onScreen ? AfterFailedRefresh.KeepList
                        : AfterFailedRefresh.LoadSavedList;
    }
}
