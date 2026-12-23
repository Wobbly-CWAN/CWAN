using CKAN.Instances;

namespace CKAN.CmdLine
{
    /// <summary>CWAN fork: how commands say that a game modded in place can't be changed</summary>
    internal static class InPlaceRefusal
    {
        /// <summary>T23 ends with what to do about it here</summary>
        public static void Hint(IUser user, Problem problem)
        {
            if (problem.Code == ProblemCode.T23)
            {
                user.RaiseError("{0}", Properties.Resources.InstanceRepairHint);
            }
        }

        public static int Report(IUser user, InPlaceRefusedKraken kraken)
        {
            user.RaiseError("{0}", kraken.Message);
            if (kraken.Problem is { Code: ProblemCode.T8 }
                               or { Code: ProblemCode.T24, Arg: Problem.Unmodding })
            {
                user.RaiseError("{0}", Properties.Resources.InstanceRemoveAllModsHint);
            }
            Hint(user, kraken.Problem);
            return Exit.ERROR;
        }
    }
}
