using System;

namespace CKAN.Games
{
    /// <summary>
    /// CWAN fork (D47): a game whose mods have icons and screenshots, listed in a media index
    /// keyed by mod identifier. Only games that implement this show mod images.
    /// </summary>
    public interface IModMediaGame : IGame
    {
        /// <summary>Where the media index (index.json) lives; image paths in it are relative to it</summary>
        Uri ModMediaIndexUrl { get; }
    }
}
