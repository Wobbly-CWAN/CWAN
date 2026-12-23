using System;

namespace CKAN.Games
{
    /// <summary>
    /// CWAN fork (D112): a game whose catalog lists the mods that were taken out of it,
    /// so players who still have one can be told
    /// </summary>
    public interface IDelistingGame : IGame
    {
        /// <summary>Where the list of delisted mods (delisted.json) lives</summary>
        Uri DelistedModsUrl { get; }
    }
}
