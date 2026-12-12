namespace CKAN.Games.WobblyLife.DLC
{
    /// <summary>
    /// Detects the Unity Mono build of Wobbly Life (Steam), modded with BepInEx 5
    /// </summary>
    public sealed class MonoFlavourDetector : StandardFlavourDetectorBase
    {
        public MonoFlavourDetector()
            : base("WobblyLife-Mono",
                   "Wobbly Life_Data/Managed/Game.dll")
        { }
    }
}
