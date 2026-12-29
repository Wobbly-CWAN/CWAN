using CKAN.Games.WobblyLife;

namespace CKAN.GUI
{
    /// <summary>CWAN fork: how the edition of a mod entry is said</summary>
    public static class EditionTexts
    {
        public static string Label(ModEdition? e)
            => e switch
            {
                ModEdition.Steam    => Properties.Resources.EditionSteam,
                ModEdition.GamePass => Properties.Resources.EditionGamePass,
                _                   => "",
            };

        public static string WithName(string name, ModEdition? e)
            => e == null ? name
                         : string.Format(Properties.Resources.ModNameWithEdition, name, Label(e));

        public static ModEdition Other(ModEdition e)
            => e == ModEdition.Steam ? ModEdition.GamePass : ModEdition.Steam;
    }
}
