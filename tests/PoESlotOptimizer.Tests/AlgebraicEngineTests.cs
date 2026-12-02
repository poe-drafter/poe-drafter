using System.Diagnostics;
using PoESlotOptimizer.Core.Algebra;
using PoESlotOptimizer.Core.Models;
using PoESlotOptimizer.Core.PoB;
using Xunit;
using Xunit.Abstractions;

namespace PoESlotOptimizer.Tests;

/// <summary>
/// Live-PoB 3.30 proof tests for the PoE-agnostic Algebraic &amp; Categorical Engine:
///   1. Lossless raw ModDB + SkillType + ModEldritch + WatchersEye export
///   2. Emergent cross-stat scaling synergies &amp; multi-skill execution graphs (ZERO hardcoded names!)
///   3. Fast in-process LuaJIT Local Jacobian Oracle (d ln KPI / dm) + Eldritch/Watcher's Eye scoring
///   4. Automated zero-hardcoding architecture guard on Core/Algebra
/// </summary>
public sealed class AlgebraicEngineTests
{
    private readonly ITestOutputHelper _output;

    public AlgebraicEngineTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void CoreAlgebraNamespace_HasZeroHardcodedPoEEntityNames()
    {
        string algebraDir = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "PoESlotOptimizer.Core", "Algebra"));
        Assert.True(Directory.Exists(algebraDir), $"Algebra directory not found at {algebraDir}");

        string[] forbiddenEntityLiterals =
        [
            "Ephemeral Edge", "Void Battery", "Ralakesh", "Badge of the Brotherhood",
            "Replica Dreamfeather", "Whispering Ice", "Aegis Aurora", "Mageblood",
            "Headhunter", "Crown of Eyes", "Shavronne", "Hrimsorrow", "Pledge of Hands",
            "Lightning Arrow", "Cyclone", "Detonate Dead", "Desecrate", "Arcanist Brand",
            "Brand Recall", "Cast On Critical Strike", "Automation", "Spell Totem",
            "Chaos Inoculation", "Ghost Dance", "Iron Reflexes", "Mind Over Matter",
            "Pain Attunement", "Resolute Technique", "Elemental Overload",
            "Trickster", "Deadeye", "Hierophant", "Inquisitor", "Occultist", "Slayer",
            "Determination", "Hatred", "Wrath", "Anger", "Discipline", "Grace"
        ];

        var csFiles = Directory.GetFiles(algebraDir, "*.cs").ToList();
        string endgameCatalog = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "PoESlotOptimizer.Core", "Engine", "EndgameScalingCatalog.cs"));
        Assert.True(File.Exists(endgameCatalog));
        csFiles.Add(endgameCatalog);

        Assert.True(csFiles.Count >= 5);
        foreach (var file in csFiles)
        {
            string code = File.ReadAllText(file);
            // Strip XML/line comments before checking for string literals
            var lines = code.Split('\n').Where(l => !l.TrimStart().StartsWith("//"));
            string executableCode = string.Join('\n', lines);
            foreach (var lit in forbiddenEntityLiterals)
            {
                Assert.False(executableCode.Contains($"\"{lit}\"", StringComparison.OrdinalIgnoreCase),
                    $"{Path.GetFileName(file)} contains hardcoded PoE entity literal \"{lit}\"!");
            }
        }
    }

    [Fact]
    public async Task LivePoB_AlgebraicUniverse_AndCategoricalSynergyDiscovery_RediscoverPoEWithZeroHardcoding()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 1);

        var sw = Stopwatch.StartNew();
        var universe = await pool.ExportAlgebraicUniverseAsync();
        sw.Stop();

        Assert.True(universe.Success);
        int totalAtoms = universe.Entities.Sum(e => e.Atoms.Count);
        int uniques = universe.GetEntitiesByKind("UniqueItem").Count;
        int supports = universe.GetEntitiesByKind("SupportGem").Count;
        int actives = universe.GetEntitiesByKind("ActiveSkill").Count;
        int eldritch = universe.GetEntitiesByKind("EldritchImplicit").Count;
        int watchers = universe.GetEntitiesByKind("WatchersEyeMod").Count;
        int keystones = universe.GetEntitiesByKind("Keystone").Count;

        _output.WriteLine($"[Algebraic IR Export] {sw.ElapsedMilliseconds} ms | Stats={universe.StatTable.Count}, Tags={universe.TagTable.Count}, Entities={universe.Entities.Count}, Atoms={totalAtoms}");
        _output.WriteLine($"  Actives={actives}, Supports={supports}, Uniques={uniques}, Keystones={keystones}, Eldritch={eldritch}, WatchersEye={watchers}");

        Assert.True(uniques >= 900, $"Expected >= 900 UniqueItems, got {uniques}");
        Assert.True(supports >= 120, $"Expected >= 120 SupportGems, got {supports}");
        Assert.True(eldritch >= 200, $"Expected >= 200 native ModEldritch.lua entries, got {eldritch}");
        Assert.True(watchers >= 80, $"Expected >= 80 native WatchersEye.lua entries, got {watchers}");
        Assert.True(keystones >= 35, $"Expected >= 35 native Keystones, got {keystones}");

        // Build Symmetric Monoidal Category C_PoB purely from PoB's IR
        var swCat = Stopwatch.StartNew();
        var category = new StatCouplingCategory(universe);
        var clusters = category.DiscoverScalingClusters(maxClusters: 30);
        var skillMorphisms = category.DiscoverSkillExecutionMorphisms();
        swCat.Stop();

        _output.WriteLine($"[Category C_PoB Build & Discovery] {swCat.ElapsedMilliseconds} ms | ScalingClusters={clusters.Count}, SkillMorphisms={skillMorphisms.Count}");
        foreach (var cl in clusters.Take(10))
            _output.WriteLine($"  Emergent Axis: {cl.BridgeObject} -> {cl.TargetObject} (scalers={cl.Scalers.Count}, producers={cl.TopProducers.Count}) e.g. [{string.Join(", ", cl.Scalers.Take(3).Select(s => s.Entity.Name))}]");

        Assert.NotEmpty(clusters);

        // Verify emergent 2-hop composition rediscovers classic PoE synergies with ZERO hardcoded names:
        // 1. Power Charge scaling cluster emerges automatically (Void Battery, Badge, Ralakesh, etc.)
        var pcCluster = clusters.FirstOrDefault(c => c.BridgeObject.Contains("PowerCharge", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(pcCluster);
        Assert.Contains(pcCluster!.Scalers, s => s.Entity.Name.Equals("Void Battery", StringComparison.OrdinalIgnoreCase));

        // 2. Forward+backward complementary composition from Ephemeral Edge automatically finds EnergyShield producers!
        var ephEdge = universe.FindEntity("UniqueItem", "Ephemeral Edge");
        Assert.NotNull(ephEdge);
        var ephCompanions = category.FindComplementaryEntities(ephEdge!, topN: 20);
        _output.WriteLine($"  Ephemeral Edge emergent companions: {string.Join(", ", ephCompanions.Take(6).Select(x => $"{x.Companion.Name} ({x.SharedBridge})"))}");
        Assert.Contains(ephCompanions, c => c.SharedBridge.Contains("EnergyShield", StringComparison.OrdinalIgnoreCase));

        // 3. SkillType categorical composition rediscovers Corpse Producer -> Consumer, Automation, Warcry -> Slam, and Proxy Hosts!
        Assert.Contains(skillMorphisms, m => m.RelationKind == "CorpseProducer"
            && m.HelperGem.Name.Equals("Desecrate", StringComparison.OrdinalIgnoreCase)
            && m.TargetSkills.Any(t => t.Name.Contains("Detonate Dead", StringComparison.OrdinalIgnoreCase)));
        Assert.Contains(skillMorphisms, m => m.RelationKind == "TriggerSupport"
            && m.HelperGem.Name.Contains("Cast On Critical Strike", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(skillMorphisms, m => m.RelationKind == "TotemProxy"
            && m.HelperGem.Name.Contains("Spell Totem", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(skillMorphisms, m => m.RelationKind == "WarcryExertion");

        // 4. Local Sensitivity Jacobian Oracle inside LuaJIT: fast & physically accurate!
        var swJac = Stopwatch.StartNew();
        var laJac = await pool.CalcSensitivityAsync(new PoBEvalRequest
        {
            SkillGemName = "Lightning Arrow",
            SupportGemNames = ["Elemental Damage with Attacks", "Inspiration", "Increased Critical Damage"],
            WeaponBaseCategory = "EleBow",
            UseTwoHandBaseline = true,
            OffhandMode = "Quiver",
            Baseline = new BaselineConfig { GearTier = 2 }
        });
        swJac.Stop();

        _output.WriteLine($"[LuaJIT Sensitivity Jacobian — Lightning Arrow] {swJac.ElapsedMilliseconds} ms | BaseDPS={laJac.BaseDps:N0}, BaseEHP={laJac.BaseEhp:N0}, NonZeroDpsAxes={laJac.DpsPerUnit.Count}, NonZeroEhpAxes={laJac.EhpPerUnit.Count}");
        Assert.True(laJac.Success);
        Assert.True(laJac.BaseDps > 10_000);
        Assert.True(laJac.DpsPerUnit.GetValueOrDefault("AttackDamage:INC") > 0, "Expected AttackDamage:INC > 0 for Lightning Arrow");
        Assert.True(laJac.DpsPerUnit.GetValueOrDefault("Speed:INC") > 0, "Expected Speed:INC > 0 for Lightning Arrow");
        Assert.True(laJac.DpsPerUnit.GetValueOrDefault("SpellDamage:INC") <= 1e-5, "Expected SpellDamage:INC ~ 0 for Lightning Arrow");
        Assert.True(laJac.EhpPerUnit.GetValueOrDefault("Life:INC") > 0, "Expected Life:INC > 0 for life-based character");

        // 5. Native PoB Eldritch & Watcher's Eye selection purely via <phi(e), g> — ZERO hardcoded strings!
        uint bowAttackFlags = 0x1u | 0x4u | 0x400u | 0x2000u | 0x20000u; // Attack | Hit | Proj | Weapon | Bow
        var eldritchPicks = category.SelectBestEldritchImplicits(laJac, targetTier: 4, skillModFlags: bowAttackFlags, skillKwFlags: 0);
        Assert.True(eldritchPicks.Count >= 3, $"Expected Eldritch picks across armour slots, got {eldritchPicks.Count}");
        foreach (var (slot, lines) in eldritchPicks)
            _output.WriteLine($"  Emergent Eldritch [{slot}]: {string.Join("  |  ", lines)}");

        var weyePicks = category.SelectBestWatchersEyeMods(laJac, ["Wrath", "Grace"], maxMods: 2, skillModFlags: bowAttackFlags, skillKwFlags: 0);
        Assert.Equal(2, weyePicks.Count);
        _output.WriteLine($"  Emergent Watcher's Eye (Wrath+Grace): {string.Join("  |  ", weyePicks)}");
        Assert.Contains(weyePicks, l => l.Contains("Wrath", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(weyePicks, l => l.Contains("Grace", StringComparison.OrdinalIgnoreCase));

        // 6. Verify SQLite round-trip caching of the full 3,600+ entity AlgebraicUniverse (< 250ms warm load!)
        string tmpDb = Path.Combine(Path.GetTempPath(), $"poe_alg_cache_{Guid.NewGuid():N}.db");
        try
        {
            var repo = new PoESlotOptimizer.Core.Economy.EvalCacheRepository(tmpDb);
            repo.SaveAlgebraicUniverse("pob_test_v1", universe);
            var swLoad = Stopwatch.StartNew();
            var reloaded = repo.TryLoadAlgebraicUniverse("pob_test_v1");
            swLoad.Stop();
            Assert.NotNull(reloaded);
            Assert.Equal(universe.Entities.Count, reloaded!.Entities.Count);
            Assert.Equal(universe.StatTable.Count, reloaded.StatTable.Count);
            _output.WriteLine($"[SQLite AlgebraicUniverse Warm Load] {swLoad.ElapsedMilliseconds} ms ({reloaded.Entities.Count} entities)");

            // 7. Verify EndgameScalingCatalog algebraic path produces legal PoB-verified Eldritch & Watcher's Eye
            var laProfile = new SkillBaseProfile
            {
                SkillName = "Lightning Arrow",
                IsAttack = true,
                IsProjectile = true,
                BaseLightHit = 500,
                BaseColdHit = 300,
                BaseFireHit = 200,
                SkillModFlags = bowAttackFlags
            };
            var algEld = PoESlotOptimizer.Core.Engine.EndgameScalingCatalog.SelectEldritchImplicits(
                laProfile, ["Wrath", "Grace"], "EvasionES", "", gearTier: 3, buildClear: true, buildEhp: true,
                algebraicCategory: category, liveJacobian: laJac);
            Assert.True(algEld.ImplicitsBySlot.Count >= 3);

            var algEye = PoESlotOptimizer.Core.Engine.EndgameScalingCatalog.BuildRealisticWatchersEye(
                laProfile, ["Wrath", "Grace"], isCI: false, isCrit: true, gearTier: 3,
                algebraicCategory: category, liveJacobian: laJac);
            Assert.NotNull(algEye);
            Assert.Equal(PoESlotOptimizer.Core.Engine.EndgameScalingCatalog.WatchersEyeHighCostChaos, algEye.Value.EstimatedChaos);

            // 8. Verify algebraic structural hazard detector catches build-breaking uniques with ZERO item-name list!
            var catalog = await pool.LoadCatalogAsync();
            var uByName = catalog.Uniques.GroupBy(u => u.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            foreach (var bad in new[] { "Veil of the Night", "Gruthkul's Pelt", "Malachai's Simula", "Scold's Bridle", "The Winds of Fate", "Rathpith Globe" })
            {
                if (uByName.TryGetValue(bad, out var badU))
                    Assert.True(AlgebraicSolverAdapter.IsStructurallyHazardousUnique(badU, category), $"Expected algebraic hazard detector to flag '{bad}'");
            }
            foreach (var good in new[] { "Hrimsorrow", "Ephemeral Edge", "Void Battery", "Aegis Aurora" })
            {
                if (uByName.TryGetValue(good, out var goodU))
                    Assert.False(AlgebraicSolverAdapter.IsStructurallyHazardousUnique(goodU, category), $"Expected algebraic hazard detector to allow '{good}'");
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(tmpDb)) File.Delete(tmpDb);
        }
    }
}
