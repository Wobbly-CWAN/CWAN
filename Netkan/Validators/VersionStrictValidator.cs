using CKAN.Versioning;
using CKAN.NetKAN.Model;

namespace CKAN.NetKAN.Validators
{
    internal sealed class VersionStrictValidator : IValidator
    {
        public void Validate(Metadata metadata)
        {
            var json = metadata.AllJson;
            if (metadata.SpecVersion != null
                && metadata.SpecVersion < v1p16 && json.ContainsKey("ksp_version_strict"))
            {
                throw new Kraken("spec_version v1.16+ required for 'ksp_version_strict'");
            }
            if (metadata.SpecVersion != null
                && metadata.SpecVersion < v1p37 && SpecVersionAnalyzer.HasFourPartGameVersion(json))
            {
                throw new Kraken("spec_version v1.37+ required for four-part game versions");
            }
        }

        private static readonly ModuleVersion v1p16 = new ModuleVersion("v1.16");
        private static readonly ModuleVersion v1p37 = new ModuleVersion("v1.37");
    }
}
