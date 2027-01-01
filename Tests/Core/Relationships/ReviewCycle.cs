using System.Linq; using NUnit.Framework; using CKAN; using Tests.Data; using Newtonsoft.Json.Linq;
namespace Tests.Core.Relationships { [TestFixture] public class ReviewCycle {
 [TestCase(true), TestCase(false)]
 public void PairAboveACycle(bool picked) {
  var user = new NullUser();
  var more = new string[] {
    EditionCatalog.Mod("Lib", "1.0", EditionCatalog.Need("Part"), EditionCatalog.Need("WobblyLife-Mono")),
    EditionCatalog.Mod("Part", "1.0", EditionCatalog.Need("Lib"), EditionCatalog.Need("ModdingToolkit")),
    EditionCatalog.Mod("Tool", "1.0", EditionCatalog.Need("Lib")),
    EditionCatalog.Mod("Tool-IL2CPP", "1.0", EditionCatalog.Need("WobblyLife-IL2CPP")),
    EditionCatalog.Mod("Pack", "1.0", EditionCatalog.Pair("Tool")) };
  using (var dir = new TemporaryDirectory()) using (var repo = new TemporaryRepository(EditionCatalog.Mods.Concat(more).ToArray())) using (var data = new TemporaryRepositoryData(user, repo.repo)) {
   EditionCatalog.MakeInstall(dir, false);
   var inst = new CKAN.GameInstance(new CKAN.Games.WobblyLife.WobblyLife(), dir, "x");
   try { using (var rm = RegistryManager.Instance(inst, data.Manager, new Repository[] { repo.repo })) {
     rm.ScanDlc(); var st = inst.StabilityToleranceConfig;
     var req = (picked ? new string[] { "Pack", "Tool" } : new string[] { "Pack" }).Select(i => rm.registry.LatestAvailable(i, st, inst.VersionCriteria())!).ToArray();
     var got = new RelationshipResolver(req, null, RelationshipResolverOptions.DependsOnlyOpts(st), rm.registry, inst.Game, inst.VersionCriteria()).ModList().Where(m => !m.IsDLC).Select(m => m.identifier).ToArray();
     CollectionAssert.AreEquivalent(new string[] { "Pack", "Tool", "Lib", "Part", "ModdingToolkit", "BepInEx" }, got);
   } } finally { RegistryManager.DisposeInstance(inst); } } } } }
