using System;
using System.Collections.Generic;
using System.Linq;

namespace CKAN.Games.WobblyLife
{
    /// <summary>CWAN fork: the edition of the game a catalog entry is made for</summary>
    public enum ModEdition { Steam, GamePass }

    /// <summary>
    /// CWAN fork: finds a mod entry's edition from its dependencies on the build pseudo-modules
    /// </summary>
    public static class ModEditions
    {
        public const string MonoFlavour   = "WobblyLife-Mono";
        public const string Il2CppFlavour = "WobblyLife-IL2CPP";

        /// <summary>
        /// Follow the plain depends to the pseudo-modules; any_of means "either" and is skipped
        /// </summary>
        /// <param name="module">The entry</param>
        /// <param name="latest">The newest version of an identifier in the catalog, or null</param>
        /// <returns>null if it has no edition (works on both, or says nothing)</returns>
        public static ModEdition? Of(CkanModule module, Func<string, CkanModule?> latest)
        {
            var steam    = false;
            var gamePass = false;
            var stack    = new Stack<CkanModule>();
            var seen     = new HashSet<string>() { module.identifier };
            stack.Push(module);
            while (stack.Count > 0)
            {
                var deps = stack.Pop().depends ?? Enumerable.Empty<RelationshipDescriptor>();
                foreach (var rel in deps.OfType<ModuleRelationshipDescriptor>())
                {
                    if (rel.name == MonoFlavour)
                    {
                        steam = true;
                    }
                    else if (rel.name == Il2CppFlavour)
                    {
                        gamePass = true;
                    }
                    else if (seen.Count < 64 && seen.Add(rel.name)
                             && latest(rel.name) is CkanModule next)
                    {
                        stack.Push(next);
                    }
                }
            }
            return Only(steam, gamePass);
        }

        /// <returns>null if the instance has neither build's pseudo-module, or both</returns>
        public static ModEdition? OfInstance(ICollection<string> installedDlc)
            => Only(installedDlc.Contains(MonoFlavour), installedDlc.Contains(Il2CppFlavour));

        private static ModEdition? Only(bool steam, bool gamePass)
            => steam && !gamePass ? ModEdition.Steam
             : gamePass && !steam ? ModEdition.GamePass
             : (ModEdition?)null;
    }
}
