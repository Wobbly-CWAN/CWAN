using CKAN.Instances;

namespace CKAN.CmdLine
{
    /// <summary>CWAN fork: how commands say that a game modded in place can't be changed</summary>
    internal static class InPlaceRefusal
    {
        public static int Report(IUser user, InPlaceRefusedKraken kraken)
        {
            user.RaiseError("{0}", kraken.Message);
            if (kraken.Problem.Code == ProblemCode.T8)
            {
                user.RaiseError("{0}", Properties.Resources.InstanceRemoveAllModsHint);
            }
            return Exit.ERROR;
        }
    }
}
