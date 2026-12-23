using System;

namespace CKAN
{
    /// <summary>
    /// CWAN fork (D112): what GUI and command line say about a delisted mod
    /// </summary>
    public static class DelistedTexts
    {
        /// <summary>For after the mod's name in a list</summary>
        public static string Suffix(this DelistedMod mod, bool installed = true)
            => mod.Reason == DelistReason.Harmful
                   ? installed ? Properties.Resources.DelistedSuffixHarmful
                               : Properties.Resources.DelistedSuffixHarmfulNotInstalled
                   : Properties.Resources.DelistedSuffix;

        /// <param name="mod">The delisted mod</param>
        /// <param name="name">The mod's name, or its identifier if it isn't installed</param>
        public static string Notice(this DelistedMod mod, string name)
            => string.Format(mod.Reason switch
                             {
                                 DelistReason.Harmful => Properties.Resources.DelistedNoticeHarmful,
                                 DelistReason.Author  => Properties.Resources.DelistedNoticeAuthor,
                                 _                    => Properties.Resources.DelistedNoticeUnknown,
                             },
                             name);

        /// <summary>The notice as the command line says it</summary>
        public static string CommandLineNotice(this DelistedMod mod, string name)
            => mod.Reason == DelistReason.Harmful
                   ? string.Format(Properties.Resources.DelistedNoticeHarmfulCmd, name, mod.Identifier)
                   : mod.Notice(name);

        /// <summary>For the command line, when asked to install a delisted mod that's already there</summary>
        public static string AlreadyInstalled(this DelistedMod mod, string name)
            => mod.Reason == DelistReason.Harmful
                   ? mod.CommandLineNotice(name)
                   : string.Format(Properties.Resources.DelistedAlreadyInstalled, name);

        public static string CantInstall(this DelistedMod mod)
            => string.Format(Properties.Resources.DelistedCantInstall, mod.Identifier)
               + (mod.Reason == DelistReason.Harmful
                      ? Properties.Resources.DelistedCantInstallHarmful
                      : "");

        /// <summary>For a mod or modpack that depends on this one</summary>
        public static string Needed(this DelistedMod mod)
            => string.Format(Properties.Resources.DelistedNeeded, mod.Identifier);
    }
}
