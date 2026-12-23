using System.Collections.Generic;
using System.Linq;

namespace CKAN.CmdLine
{
    /// <summary>
    /// CWAN fork (D112): tell command line users about mods taken out of the catalog
    /// </summary>
    internal static class DelistedNotices
    {
        /// <summary>One notice per installed delisted mod</summary>
        public static void Print(IUser                 user,
                                 CKAN.GameInstance     instance,
                                 Registry              registry,
                                 RepositoryDataManager repoData)
        {
            if (DelistedMods.ForGame(instance.Game)?.Installed(registry, repoData) is { } delisted)
            {
                foreach (var (mod, why) in delisted)
                {
                    user.RaiseMessage("");
                    user.RaiseMessage("{0}", why.CommandLineNotice(mod.Module.name));
                }
            }
        }

        /// <summary>
        /// The mods a failed install needed that can't be had because they're delisted
        /// </summary>
        public static IEnumerable<DelistedMod> Needed(DependenciesNotSatisfiedKraken kraken,
                                                      CKAN.GameInstance              instance,
                                                      Registry                       registry,
                                                      RepositoryDataManager          repoData)
            => DelistedMods.ForGame(instance.Game) is { } delisted
                   ? kraken.unsatisfied
                           .Select(u => u.depends.Last().relationship)
                           .OfType<ModuleRelationshipDescriptor>()
                           .Select(rel => rel.name)
                           .Distinct()
                           .Where(name => !registry.Installed().ContainsKey(name))
                           .Select(name => delisted.Find(name, repoData, registry.Repositories.Values))
                           .OfType<DelistedMod>()
                   : Enumerable.Empty<DelistedMod>();
    }
}
