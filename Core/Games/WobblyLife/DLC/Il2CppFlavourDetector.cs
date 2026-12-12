namespace CKAN.Games.WobblyLife.DLC
{
    /// <summary>
    /// Detects the Unity IL2CPP build of Wobbly Life (Xbox app / PC Game Pass),
    /// modded with BepInEx 6
    /// </summary>
    public sealed class Il2CppFlavourDetector : StandardFlavourDetectorBase
    {
        public Il2CppFlavourDetector()
            : base("WobblyLife-IL2CPP",
                   "GameAssembly.dll")
        { }
    }
}
