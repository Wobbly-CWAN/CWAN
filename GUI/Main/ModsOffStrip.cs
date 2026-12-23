using CKAN.Instances;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: whether the window has to say that a game's mods are off. Without that the
    /// ticked boxes look as if all were well.
    /// </summary>
    public static class ModsOffStrip
    {
        /// <returns>Why the mods are off, null if they are on or there are none</returns>
        public static Problem? Problem(GameInstance inst, RepositoryDataManager repoData)
            => InPlaceHealth.Applies(inst)
               // Read without the lock: a game that couldn't be opened is asked too
               && RegistryManager.ReadOnlyRegistry(inst, repoData) is Registry registry
                   ? InPlaceHealth.ModsOff(inst, registry)
                   : null;

        /// <summary>What the strip says, its button, and whether it warns</summary>
        public static (string text, string button, bool serious) Words(Problem problem)
            => problem.Code == ProblemCode.T30
                   // The mods are not off, which is the trouble
                   ? (problem.Text, Properties.Resources.MainInPlaceTryAgain, true)
             : problem.FirstInstall
                   ? (new Problem(ProblemCode.T24).Text, Properties.Resources.ManageGameInstancesFinish, false)
                   : (Properties.Resources.MainInPlaceModsOffHeadline,
                      Properties.Resources.MainInPlaceTurnOn, false);
    }
}
