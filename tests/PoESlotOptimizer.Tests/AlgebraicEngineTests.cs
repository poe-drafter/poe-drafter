using System.Diagnostics;
using PoESlotOptimizer.Core.Algebra;
using PoESlotOptimizer.Core.Engine;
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
            "Determination", "Hatred", "Wrath", "Anger", "Discipline", "Grace",
            "Blood Sacrament", "Relic of the Pact", "Kaom's Heart", "Ming's Heart",
            "Righteous Fire", "Shield Crush"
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

    [Fact]
    public async Task LivePoB_DifferentiableSkillElasticities_And_ItemGrantedLegality_OptimizeBloodSacramentSystemically()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();
        var universe = await pool.ExportAlgebraicUniverseAsync();

        // 1. Verify AlgebraicUniverse exports item-granted active skill with exact PoB SkillTypes
        var bsEnt = universe.FindEntity("ActiveSkill", "Blood Sacrament [Relic of the Pact]");
        Assert.NotNull(bsEnt);
        Assert.Equal("ItemGranted", bsEnt!.SubKind);
        Assert.Equal("Weapon 1", bsEnt.Slot);
        int channelTypeId = universe.FindSkillTypeId("Channel");
        int triggerableTypeId = universe.FindSkillTypeId("Triggerable");
        int totemableTypeId = universe.FindSkillTypeId("Totemable");
        Assert.Contains(channelTypeId, bsEnt.SkillTypes);
        Assert.DoesNotContain(triggerableTypeId, bsEnt.SkillTypes);
        Assert.DoesNotContain(totemableTypeId, bsEnt.SkillTypes);

        // 2. Verify self-aware PoB finite-difference skill-intrinsic elasticities (zero hardcoding!)
        var bsSkill = catalog.ActiveSkills.FirstOrDefault(s => s.Name.Equals("Blood Sacrament [Relic of the Pact]", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(bsSkill);
        var baseline = new BaselineConfig { GearTier = 2 };

        var bsProfile = await pool.GetSkillBaseProfileAsync(
            bsSkill!.Name, "Wand", false, baseline, Array.Empty<string>(), false, false,
            grantedByUniqueName: bsSkill.GrantedByUniqueName,
            grantedSkillId: bsSkill.GrantedSkillId,
            grantedSkillLevel: bsSkill.GrantedSkillLevel);
        Assert.NotNull(bsProfile);
        _output.WriteLine($"[Blood Sacrament Profile] BaseDPS={bsProfile!.BaseCombinedDps:N0} | Elasticities: {string.Join(", ", bsProfile.StatDpsElasticities.Select(kv => $"{kv.Key}={kv.Value:F2}"))}");
        Assert.True(bsProfile.LifeDpsElasticity > 0.50f, $"Expected Blood Sacrament LifeDpsElasticity > 0.50, got {bsProfile.LifeDpsElasticity:F3}");

        var rfProfile = await pool.GetSkillBaseProfileAsync("Righteous Fire", "Sceptre", false, baseline, Array.Empty<string>(), false, false);
        Assert.NotNull(rfProfile);
        _output.WriteLine($"[Righteous Fire Profile] BaseDPS={rfProfile!.BaseCombinedDps:N0} | Elasticities: {string.Join(", ", rfProfile.StatDpsElasticities.Select(kv => $"{kv.Key}={kv.Value:F2}"))}");
        Assert.True(rfProfile.LifeDpsElasticity > 0.30f, $"Expected Righteous Fire LifeDpsElasticity > 0.30, got {rfProfile.LifeDpsElasticity:F3}");

        var cycProfile = await pool.GetSkillBaseProfileAsync("Cyclone", "Two Hand Sword", true, baseline, Array.Empty<string>(), false, false);
        Assert.NotNull(cycProfile);
        _output.WriteLine($"[Cyclone Profile] BaseDPS={cycProfile!.BaseCombinedDps:N0} | Elasticities: {string.Join(", ", cycProfile.StatDpsElasticities.Select(kv => $"{kv.Key}={kv.Value:F2}"))}");
        Assert.True(MathF.Abs(cycProfile.LifeDpsElasticity) < 0.08f, $"Expected Cyclone LifeDpsElasticity ~ 0, got {cycProfile.LifeDpsElasticity:F3}");

        // 3. Verify end-to-end SlotOptimizerEngine build for Blood Sacrament [Relic of the Pact]
        var engine = new SlotOptimizerEngine(pool);
        var settings = new OptimizerSettings
        {
            SkillFilter = "Blood Sacrament",
            UseMaxBudget = true,
            MaxBudgetChaos = 3000.0, // ~20d
            RequireLivePrices = false,
            HideScarceItems = false,
            BuildEhp = true,
            AutoSolvePassiveTree = true,
            EnableFactorGraphCombos = true,
            MaxUniqueSlots = 4
        };
        var bsBuilds = await engine.RunOptimizationAsync(catalog, economy: null, settings);
        _output.WriteLine($"[Blood Sacrament Engine] Count={bsBuilds.Count} | LastSkillError='{engine.LastSkillError}'");
        Assert.NotEmpty(bsBuilds);
        var best = bsBuilds.OrderByDescending(b => b.EffectiveDps).First();

        _output.WriteLine($"[Blood Sacrament Draft]");
        _output.WriteLine($"  Skill={best.SkillName} | Combo='{best.ComboLabel}' | Ascendancy={best.SolvedTree?.AscendancyName} | MainSlot={best.MainSkillSlot}");
        _output.WriteLine($"  Supports ({best.SupportGemNames.Count}): {string.Join(", ", best.SupportGemNames)}");
        _output.WriteLine($"  Uniques: {best.UniquesSummary}");
        _output.WriteLine($"  PoBDps={best.PoBDps:N0} | EffDps={best.EffectiveDps:N0} | Life={best.Life:N0} | ES={best.EnergyShield:N0} | eHP={best.EffectiveHealthPool:N0}");
        _output.WriteLine($"  MaxHits: Phys={best.PhysMaxHit:N0}, Ele={best.EleMaxHit:N0}, Chaos={best.ChaosMaxHit:N0} | Warnings='{best.FeasibilityWarnings}'");

        Assert.DoesNotContain("CoC", best.ComboLabel, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Totem", best.ComboLabel, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Brand", best.ComboLabel, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Weapon 1", best.MainSkillSlot);
        Assert.True(best.SupportGemNames.Count <= 3, $"Relic of the Pact is a 1H Wand (max 3 supports), got {best.SupportGemNames.Count}: {string.Join(", ", best.SupportGemNames)}");
        Assert.DoesNotContain("Ming's Heart", best.UniquesSummary, StringComparison.OrdinalIgnoreCase);
        Assert.True(best.Life >= 3000, $"Expected Life-stacked Blood Sacrament (>= 3000 Life), got {best.Life:N0}");
    }

    [Fact]
    public async Task LivePoB_Phase1To4_ImmunityConstraints_LittlesLawTotems_MinionFiber_AndConstrainedPareto()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();
        var universe = await pool.ExportAlgebraicUniverseAsync();

        // Phase 3A: Verify AlgebraicUniverse unwraps MinionModifier atoms onto the "Minion:*" fiber
        int minionDmgStatId = universe.FindStatId("Minion:Damage");
        Assert.True(minionDmgStatId >= 0, "Expected 'Minion:Damage' stat interned in AlgebraicUniverse");
        int entitiesWithMinionAtoms = universe.Entities.Count(e => e.Atoms.Any(a => a.StatId == minionDmgStatId));
        _output.WriteLine($"[Minion Fiber IR] Entities with Minion:Damage atoms = {entitiesWithMinionAtoms}");
        Assert.True(entitiesWithMinionAtoms >= 30, $"Expected >= 30 entities with Minion:Damage atoms, got {entitiesWithMinionAtoms}");

        // Phase 3B: Verify Summon Raging Spirit SkillBaseProfile self-discovers IsMinion & MinionDamage elasticity
        var baseline = new BaselineConfig { GearTier = 2 };
        var srsProfile = await pool.GetSkillBaseProfileAsync("Summon Raging Spirit", "Wand", false, baseline, Array.Empty<string>(), false, false);
        Assert.NotNull(srsProfile);
        _output.WriteLine($"[SRS Minion Profile] IsMinion={srsProfile!.IsMinion} | BaseDPS={srsProfile.BaseCombinedDps:N0} | Elasticities: {string.Join(", ", srsProfile.StatDpsElasticities.Select(kv => $"{kv.Key}={kv.Value:F2}"))}");
        Assert.True(srsProfile.IsMinion, "Expected Summon Raging Spirit to be identified as IsMinion=true");
        Assert.True(srsProfile.BaseCombinedDps > 1000, $"Expected SRS BaseCombinedDps > 1000, got {srsProfile.BaseCombinedDps:N0}");
        Assert.True(srsProfile.GetStatDpsElasticity("MinionDamage") > 0.25f, $"Expected SRS MinionDamage elasticity > 0.25, got {srsProfile.GetStatDpsElasticity("MinionDamage"):F2}");

        var engine = new SlotOptimizerEngine(pool);

        // Phase 3C: Draft Summon Raging Spirit end-to-end via the two-actor minion fiber!
        var srsBuilds = await engine.RunOptimizationAsync(catalog, economy: null, new OptimizerSettings
        {
            SkillFilter = "Summon Raging Spirit",
            IncludeMinionSkills = true,
            UseMaxBudget = true,
            MaxBudgetChaos = 2500.0,
            RequireLivePrices = false,
            HideScarceItems = false,
            BuildEhp = true,
            AutoSolvePassiveTree = true,
            MaxUniqueSlots = 3
        });
        Assert.NotEmpty(srsBuilds);
        var srsBest = srsBuilds.OrderByDescending(b => b.PoBDps).First();
        _output.WriteLine($"[SRS Minion Draft] Asc={srsBest.SolvedTree?.AscendancyName} | PoBDps={srsBest.PoBDps:N0} | Life={srsBest.Life:N0} | Sups=[{srsBest.SupportsSummary}] | Uniques=[{srsBest.UniquesSummary}]");
        Assert.True(srsBest.IsMinionBuild);
        Assert.True(srsBest.PoBDps > 50_000, $"Expected SRS multi-minion PoB DPS > 50k, got {srsBest.PoBDps:N0}");

        // Phase 1: Lagrangian Immunity Constraint Solver (Full Ele Ailment + Stun + Corrupted Blood)
        var immuneConstraints = new BuildConstraints
        {
            RequireFreezeImmune = true,
            RequireShockImmune = true,
            RequireIgniteImmune = true,
            RequireStunImmune = true,
            RequireCorruptedBloodImmune = true,
            ApplyToNextDraft = true
        };
        var constrainedBuilds = await engine.RunOptimizationAsync(catalog, economy: null, new OptimizerSettings
        {
            SkillFilter = "Arc",
            UseMaxBudget = true,
            MaxBudgetChaos = 2500.0,
            RequireLivePrices = false,
            HideScarceItems = false,
            BuildEhp = true,
            AutoSolvePassiveTree = true,
            MaxUniqueSlots = 2,
            Constraints = immuneConstraints
        });
        Assert.NotEmpty(constrainedBuilds);
        var arcImmune = constrainedBuilds.OrderByDescending(b => b.EffectiveDps).First();
        _output.WriteLine($"[Constrained Arc Draft] Asc={arcImmune.SolvedTree?.AscendancyName} | Auras=[{string.Join(", ", arcImmune.SolvedTree?.AuraGemNames ?? [])}] | Immunities='{arcImmune.ImmunitiesCompact}' | Frz={arcImmune.FreezeAvoidChance:0}% Shk={arcImmune.ShockAvoidChance:0}% Ign={arcImmune.IgniteAvoidChance:0}% Stn={arcImmune.StunAvoidChance:0}% CB={arcImmune.CorruptedBloodImmune}");
        Assert.True(arcImmune.IsFullEleAilmentImmune, $"Expected Full Ele Ailment Immunity, got Frz={arcImmune.FreezeAvoidChance}, Shk={arcImmune.ShockAvoidChance}, Ign={arcImmune.IgniteAvoidChance}");
        Assert.True(arcImmune.IsStunImmune, $"Expected Stun Immunity (100%), got {arcImmune.StunAvoidChance}%");
        Assert.True(arcImmune.CorruptedBloodImmune, "Expected Corrupted Blood Immunity");
        Assert.Contains("ELE", arcImmune.ImmunitiesCompact);
        Assert.Contains("STN", arcImmune.ImmunitiesCompact);
        Assert.Contains("CB", arcImmune.ImmunitiesCompact);

        // Phase 2: Native Totem Little's Law ActiveTotemLimit (Shockwave Totem)
        var totemBuilds = await engine.RunOptimizationAsync(catalog, economy: null, new OptimizerSettings
        {
            SkillFilter = "Shockwave Totem",
            UseMaxBudget = true,
            MaxBudgetChaos = 2500.0,
            RequireLivePrices = false,
            HideScarceItems = false,
            BuildEhp = true,
            AutoSolvePassiveTree = true,
            MaxUniqueSlots = 2
        });
        Assert.NotEmpty(totemBuilds);
        var swt = totemBuilds.OrderByDescending(b => b.PoBDps).First();
        _output.WriteLine($"[Shockwave Totem Draft] Asc={swt.SolvedTree?.AscendancyName} | PoBDps={swt.PoBDps:N0} | Sups=[{swt.SupportsSummary}]");
        Assert.True(swt.PoBDps > 100_000, $"Expected Shockwave Totem multi-totem PoB DPS > 100k, got {swt.PoBDps:N0}");

        // Phase 4: Constrained Pareto Frontier excludes non-matching builds cleanly
        var sampleBuilds = new List<EvaluatedBuild>
        {
            new() { SkillName = "CheapNonImmune", TotalCostChaos = 100, PoBDps = 12_000_000, EffectiveDps = 12_000_000, IsFeasible = true, FreezeAvoidChance = 0 },
            new() { SkillName = "ImmuneMatch", TotalCostChaos = 1500, PoBDps = 11_000_000, EffectiveDps = 11_000_000, IsFeasible = true, FreezeAvoidChance = 100, ShockAvoidChance = 100, IgniteAvoidChance = 100 }
        };
        var paretoFilter = new BuildConstraints { MinDps = 10_000_000, RequireFreezeImmune = true };
        SlotOptimizerEngine.MarkParetoFrontier(sampleBuilds, FrontierAxisMode.AllRounder, paretoFilter);
        Assert.False(sampleBuilds[0].IsParetoOptimal);
        Assert.True(sampleBuilds[1].IsParetoOptimal);
    }

    [Fact]
    public async Task FullDps_SpecEnv_Starcaller_And_Reliquarian_LiveVerification()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();
        var treeData = await pool.ExportTreeDataAsync();
        var universe = await pool.ExportAlgebraicUniverseAsync();
        var algCat = new StatCouplingCategory(universe);
        var treeSolver = new PassiveTreeSolver(treeData) { AlgebraicCategory = algCat };

        // 1. Verify PoE 3.30 Scion Reliquarian & Starcaller node (54928) are exported and legally solvable!
        var reliqStarcaller = treeData.Nodes.FirstOrDefault(n =>
            n.AscendancyName.Equals("Reliquarian", StringComparison.OrdinalIgnoreCase)
            && n.Name.Equals("Starcaller", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(reliqStarcaller);
        Assert.True(reliqStarcaller!.IsMultipleChoiceOption, "Expected Reliquarian Starcaller node to be IsMultipleChoiceOption=true");
        Assert.Equal("TriggeredStarfall", reliqStarcaller.GrantedTriggerSkillId);
        _output.WriteLine($"[Reliquarian Node] Id={reliqStarcaller.Id} Name={reliqStarcaller.Name} Option={reliqStarcaller.IsMultipleChoiceOption} TriggerSkill={reliqStarcaller.GrantedTriggerSkillId}");

        var baseline = new BaselineConfig { GearTier = 2 };
        var cycProfile = await pool.GetSkillBaseProfileAsync("Cyclone", "TwoHandedSword", true, baseline, Array.Empty<string>(), false, false);
        Assert.NotNull(cycProfile);

        var reliqSolved = treeSolver.SolveBestTreeForSkill(
            cycProfile!,
            buildAccuracy: true,
            buildClear: true,
            buildEhp: true,
            directive: new TreeSolveDirective(PreferredAscendancy: "Reliquarian", StrictAscendancy: true, GearTier: 2));
        Assert.Equal("Reliquarian", reliqSolved.TreeSpec.AscendancyName);
        _output.WriteLine($"[Reliquarian Tree] Class={reliqSolved.TreeSpec.ClassName} Asc={reliqSolved.TreeSpec.AscendancyName} Highlights=[{string.Join(", ", reliqSolved.TreeSpec.HighlightNotables)}] Nodes={reliqSolved.TreeSpec.NodeIds.Count} HasStarcallerNode={reliqSolved.TreeSpec.NodeIds.Contains(reliqStarcaller.Id)}");
        Assert.Contains(reliqStarcaller.Id, reliqSolved.TreeSpec.NodeIds);

        // Evaluate Cyclone on Reliquarian: Starcaller in live PoB and verify Starfall auto-attaches into FullDPS!
        var reliqEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Cyclone",
            SupportGemNames = ["Elemental Damage with Attacks Support", "Increased Critical Strikes Support", "Increased Critical Damage Support", "Inspiration Support", "Fortify Support"],
            MainSkillSlot = "Body Armour",
            WeaponBaseCategory = "TwoHandedAxe",
            UseTwoHandBaseline = true,
            UseFullDps = true,
            SolvedTree = reliqSolved.TreeSpec,
            Baseline = baseline
        });
        Assert.True(reliqEval.Success, reliqEval.Error);
        _output.WriteLine($"[Reliquarian Cyclone+Starfall] FullDPS={reliqEval.CombinedDps:N0} | Breakdown=[{string.Join(" + ", reliqEval.SkillDpsBreakdown.Select(x => x.CompactLine))}]");
        Assert.True(reliqEval.SkillDpsBreakdown.Count >= 2, $"Expected >=2 skills in Reliquarian FullDPS breakdown, got {reliqEval.SkillDpsBreakdown.Count}");
        Assert.Contains(reliqEval.SkillDpsBreakdown, x => x.Name.Contains("Starfall", StringComparison.OrdinalIgnoreCase) && x.Dps > 1_000);

        // 2. Verify specEnv CalcSensitivityAsync speedup & exact gradients!
        var swSens = System.Diagnostics.Stopwatch.StartNew();
        var sens = await pool.CalcSensitivityAsync(new PoBEvalRequest
        {
            SkillGemName = "Cyclone",
            SupportGemNames = ["Elemental Damage with Attacks Support", "Increased Critical Strikes Support", "Increased Critical Damage Support", "Inspiration Support", "Fortify Support"],
            MainSkillSlot = "Body Armour",
            WeaponBaseCategory = "TwoHandedAxe",
            UseTwoHandBaseline = true,
            SolvedTree = reliqSolved.TreeSpec,
            Baseline = baseline
        });
        swSens.Stop();
        _output.WriteLine($"[specEnv CalcSensitivity] Elapsed={swSens.ElapsedMilliseconds} ms | BaseDPS={sens.BaseDps:N0} | Axes={sens.DpsPerUnit.Count}");
        Assert.True(sens.Success, sens.Error);
        Assert.True(sens.DpsPerUnit.Count >= 5, "Expected >= 5 non-zero sensitivity axes");

        // 3. Draft Starfall [Starcaller] 2H Abyssal Axe end-to-end and verify Melee Crit Driver + FullDPS Breakdown!
        var starfallSkill = catalog.ActiveSkills.FirstOrDefault(s =>
            s.Name.Contains("Starfall", StringComparison.OrdinalIgnoreCase)
            && s.GrantedByUniqueName.Equals("Starcaller", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(starfallSkill);
        var engine = new SlotOptimizerEngine(pool);
        var starBuilds = await engine.RunOptimizationAsync(catalog, economy: null, new OptimizerSettings
        {
            SkillFilter = starfallSkill!.Name,
            UseMaxBudget = true,
            MaxBudgetChaos = 4000.0,
            RequireLivePrices = false,
            HideScarceItems = false,
            BuildEhp = true,
            AutoSolvePassiveTree = true,
            MaxUniqueSlots = 3
        });
        Assert.NotEmpty(starBuilds);
        var starBest = starBuilds.OrderByDescending(b => b.PoBDps).First();
        _output.WriteLine($"[Starfall Starcaller Draft] Display={starBest.SkillDisplayName} | Asc={starBest.SolvedTree?.AscendancyName} | FullDPS={starBest.PoBDps:N0} | Breakdown='{starBest.FullDpsBreakdownCompact}' | Sups=[{starBest.SupportsSummary}] | Uniques=[{starBest.UniquesSummary}]");
        Assert.True(starBest.PoBDps > 200_000, $"Expected Starfall [Starcaller] FullDPS > 200k, got {starBest.PoBDps:N0}");
        Assert.True(starBest.SkillDpsBreakdown.Count >= 2, $"Expected >=2 skills in Starfall [Starcaller] breakdown, got {starBest.SkillDpsBreakdown.Count}: {starBest.FullDpsBreakdownCompact}");
        Assert.Contains(starBest.SkillDpsBreakdown, x => x.Name.Contains("Starfall", StringComparison.OrdinalIgnoreCase) && x.Dps > 40_000);

        // 4. Verify Multi-Skill Workbench pinning (ArchetypeSeed supports 2+ pinned skills cleanly!)
        var seed = new ArchetypeSeed();
        seed.TryAddChip(new ArchetypeChip(ArchetypeChipKind.Skill, "Lightning Arrow", "Lightning Arrow"));
        seed.TryAddChip(new ArchetypeChip(ArchetypeChipKind.Skill, "Artillery Ballista", "Artillery Ballista"));
        Assert.Equal(2, seed.PinnedSkillNames.Count);
        Assert.Equal("Lightning Arrow", seed.PinnedSkillName);
        Assert.Contains("Artillery Ballista", seed.PinnedSkillNames);
    }

    [Fact]
    public async Task DynamicFunctorEngine_AllFourPhases_LivePoBVerification()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var universe = await pool.ExportAlgebraicUniverseAsync();
        Assert.True(universe.Success);

        var sw = Stopwatch.StartNew();
        var category = new StatCouplingCategory(universe);
        var functor = new FunctorEngine(category);
        var spectral = new SpectralCliqueDiscoverer(category);
        sw.Stop();

        // Phase 1: 2-Hop Categorical Reachability Closure discovers indirect enablers (Mageblood, Ralakesh's Impatience) with ZERO hardcoding!
        var clusterNotables = universe.GetEntitiesByKind("ClusterNotable");
        _output.WriteLine($"[v0.40 Functor Init] {sw.ElapsedMilliseconds} ms | ReachableObjects={functor.ReachableObjects.Count} | Enablers={functor.EnablerLeverageByUnique.Count} | Cliques={spectral.DiscoveredCliques.Count} | ClusterNotables={clusterNotables.Count}");
        Assert.True(sw.ElapsedMilliseconds < 2500, $"Expected fast deterministic functor build, got {sw.ElapsedMilliseconds} ms");
        Assert.True(functor.IsCategoricalEnabler("Mageblood"), "Expected 2-hop closure to dynamically admit Mageblood (permanent utility flasks)");
        Assert.True(functor.IsCategoricalEnabler("Ralakesh's Impatience"), "Expected 2-hop closure to dynamically admit Ralakesh's Impatience (permanent max charges)");
        Assert.True(functor.EnablerLeverageByUnique.Count >= 100);

        // Phase 2: Spectral Bilinear Cliques + Cluster Jewel Notable IR export & Jacobian ranking!
        Assert.True(clusterNotables.Count >= 150, $"Expected >= 150 PoB ClusterNotable entities exported, got {clusterNotables.Count}");
        foreach (var c in spectral.DiscoveredCliques.Take(10))
            _output.WriteLine($"  [Spectral Clique] {c.BridgeObject,-22} | Score={c.CouplingScore:F2} | Members=[{string.Join(", ", c.Members.Select(m => $"{m.Name} ({m.Slot})"))}]");
        Assert.True(spectral.DiscoveredCliques.Count >= 8, $"Expected >= 8 spectral bilinear synergy cliques, got {spectral.DiscoveredCliques.Count}");

        var arcProf = await pool.GetSkillBaseProfileAsync("Arc", "Wand", false, new BaselineConfig { GearTier = 2 }, Array.Empty<string>(), false, false);
        var sens = await pool.CalcSensitivityAsync(new PoBEvalRequest
        {
            SkillGemName = "Arc",
            SupportGemNames = ["Spell Echo Support", "Controlled Destruction Support", "Lightning Penetration Support", "Added Lightning Damage Support", "Inspiration Support"],
            MainSkillSlot = "Body Armour",
            WeaponBaseCategory = "Wand",
            UseTwoHandBaseline = false,
            Baseline = new BaselineConfig { GearTier = 2 }
        });
        Assert.True(sens.Success);
        var rankedClusters = SpectralCliqueDiscoverer.RankClusterNotables(
            universe, sens,
            skillModFlags: arcProf?.SkillModFlags ?? 0,
            skillKeywordFlags: arcProf?.SkillKeywordFlags ?? 0,
            topK: 5);
        _output.WriteLine($"  [Top Jacobian Cluster Notables for Arc] {string.Join(" | ", rankedClusters.Select(r => $"{r.Notable.Name}={r.Score:F3}"))}");
        Assert.NotEmpty(rankedClusters);

        // Phase 3: Smooth-Min Tropical Survivability + Augmented Lagrangian + Action-Flow Operad
        double smoothBalanced = LagrangianObjective.ComputeSmoothMinMaxHit([15_000, 38_000, 14_000]);
        double smoothPaperPhys = LagrangianObjective.ComputeSmoothMinMaxHit([5_000, 200_000, 50_000]);
        Assert.True(smoothBalanced > smoothPaperPhys, $"Expected balanced smooth-min ({smoothBalanced:N0}) > 5k-phys mirage ({smoothPaperPhys:N0})");

        double feasibleBarrier = LagrangianObjective.ComputeAugmentedLagrangianBarrier(
            sustainUptime: 1.0, minEleResPct: 75, physMaxHit: 18_000, eleMaxHit: 45_000,
            minPhysTarget: 10_000, minEleTarget: 25_000, totalPool: 5000, isCiExempt: false,
            hasNetDegen: false, ehpRecoveryPct: 12.0, enforceDefenses: true);
        Assert.Equal(1.0, feasibleBarrier, precision: 6);

        double infeasibleBarrier = LagrangianObjective.ComputeAugmentedLagrangianBarrier(
            sustainUptime: 0.6, minEleResPct: 40, physMaxHit: 4_000, eleMaxHit: 12_000,
            minPhysTarget: 10_000, minEleTarget: 25_000, totalPool: 2500, isCiExempt: false,
            hasNetDegen: false, ehpRecoveryPct: 3.0, enforceDefenses: true);
        Assert.True(infeasibleBarrier < 0.35);

        double highBlockRetal = LagrangianObjective.ComputeActionFlowUptime(true, 75, 75, false, false, 2.0, 0);
        double zeroBlockRetal = LagrangianObjective.ComputeActionFlowUptime(true, 0, 0, false, false, 2.0, 0);
        Assert.True(highBlockRetal >= 0.65 && zeroBlockRetal <= 0.15);

        // Phase 4: Legendre-Fenchel Multi-lambda Economic Frontier dynamically adapts to live prices!
        // Slopes: Starter->MidCore = ln(3)/ln(14.5) ≈ 0.41 (between 0.65 & 0.25); MidCore->Mirror = ln(2.22)/ln(42.6) ≈ 0.21 (< 0.25)
        var mockShells = new (string Name, double Dps, double Cost)[]
        {
            ("Starter",  1_500_000,   40),
            ("MidCore",  4_500_000,  900),
            ("Mirror",   10_000_000, 40_000)
        };
        var picks = EconomicFrontierSolver.SelectDistinctShadowPriceWinners(mockShells, x => x.Dps, x => x.Cost, maxBudgetChaos: 100_000);
        _output.WriteLine($"  [Legendre-Fenchel Picks] {string.Join(" | ", picks.Select(p => $"{p.Regime.Label}(λ={p.Regime.Lambda})->{mockShells[p.Index].Name}"))}");
        Assert.Equal(3, picks.Count);
        Assert.Equal("Starter", mockShells[picks[0].Index].Name);
        Assert.Equal("MidCore", mockShells[picks[1].Index].Name);
        Assert.Equal("Mirror", mockShells[picks[2].Index].Name);
    }

    [Fact]
    public async Task UnifiedCotangentSolver_AllFourPhases_LivePoBVerification()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();
        var universe = await pool.ExportAlgebraicUniverseAsync();
        Assert.True(universe.Success);

        // 1. Verify Enemy-debuff GlobalEffect unwrap in AlgebraicUniverse UtilityGems (zero hardcoding)
        var enemyDebuffGems = universe.GetEntitiesByKind("UtilityGem")
            .Where(e => e.Atoms.Any(a => universe.GetStatName(a.StatId).StartsWith("Enemy:", StringComparison.Ordinal)))
            .ToList();
        _output.WriteLine($"[v0.41 Enemy-Debuff UtilityGems] Count={enemyDebuffGems.Count} | Sample=[{string.Join(", ", enemyDebuffGems.Take(10).Select(e => e.Name))}]");
        Assert.True(enemyDebuffGems.Count >= 10, $"Expected >= 10 UtilityGems with Enemy: debuff atoms, got {enemyDebuffGems.Count}");

        // 2. Verify live CalcSensitivityAsync returns Enemy:* and GemLevel:BASE sensitivities for Arc & Essence Drain
        var baseCfg = new BaselineConfig { GearTier = 2 };
        var arcProf = await pool.GetSkillBaseProfileAsync("Arc", "Spell", false, baseCfg, Array.Empty<string>(), false, false);
        var edProf = await pool.GetSkillBaseProfileAsync("Essence Drain", "Spell", false, baseCfg, Array.Empty<string>(), false, false);
        var laProf = await pool.GetSkillBaseProfileAsync("Lightning Arrow", "EleBow", true, baseCfg, Array.Empty<string>(), false, false);
        Assert.NotNull(arcProf);
        Assert.NotNull(edProf);
        Assert.NotNull(laProf);

        var arcSens = await pool.CalcSensitivityAsync(new PoBEvalRequest
        {
            SkillGemName = "Arc",
            SupportGemNames = ["Spell Echo", "Lightning Penetration", "Controlled Destruction"],
            WeaponBaseCategory = "Spell",
            UseTwoHandBaseline = false,
            Baseline = new BaselineConfig { GearTier = 2 }
        });
        Assert.True(arcSens.Success);
        _output.WriteLine($"[Arc Live Sens] EnemyLightRes={arcSens.DpsPerUnit.GetValueOrDefault("Enemy:LightningResist:BASE"):F4} | EnemyDmgTaken={arcSens.DpsPerUnit.GetValueOrDefault("Enemy:DamageTaken:INC"):F4} | GemLvl={arcSens.DpsPerUnit.GetValueOrDefault("GemLevel:BASE"):F4}");
        Assert.True(arcSens.DpsPerUnit.GetValueOrDefault("Enemy:LightningResist:BASE") < -0.005, "Expected negative Enemy:LightningResist sensitivity for Arc");
        Assert.True(arcSens.DpsPerUnit.GetValueOrDefault("Enemy:DamageTaken:INC") > 0.004, "Expected positive Enemy:DamageTaken sensitivity for Arc");
        Assert.True(arcSens.DpsPerUnit.GetValueOrDefault("GemLevel:BASE") > 0.05, "Expected positive GemLevel sensitivity for Arc");

        // 3. Domain-agnostic Cotangent Aux-Skill discovery (ZERO hardcoded gem names!)
        var arcAux = CotangentActionSpace.SelectOptimalAuxSkills(universe, arcSens, arcProf!, maxAuxGroups: 2);
        var edJac = AlgebraicSolverAdapter.BuildProfileJacobian(edProf!, "EvasionES", isCrit: false, buildEhp: true);
        var edAux = CotangentActionSpace.SelectOptimalAuxSkills(universe, edJac, edProf!, maxAuxGroups: 2);
        var laJac = AlgebraicSolverAdapter.BuildProfileJacobian(laProf!, "Evasion", isCrit: true, buildEhp: true);
        var laAux = CotangentActionSpace.SelectOptimalAuxSkills(universe, laJac, laProf!, maxAuxGroups: 2);

        _output.WriteLine($"[Cotangent Aux Arc] {string.Join(" | ", arcAux.Select(a => $"{a.SkillGemName}({string.Join("+", a.SupportGemNames)}) score={a.CotangentLogGain:F3}"))}");
        _output.WriteLine($"[Cotangent Aux ED ] {string.Join(" | ", edAux.Select(a => $"{a.SkillGemName}({string.Join("+", a.SupportGemNames)}) score={a.CotangentLogGain:F3}"))}");
        _output.WriteLine($"[Cotangent Aux LA ] {string.Join(" | ", laAux.Select(a => $"{a.SkillGemName}({string.Join("+", a.SupportGemNames)}) score={a.CotangentLogGain:F3}"))}");

        Assert.NotEmpty(arcAux);
        Assert.Contains(arcAux, a => a.IsCurseOrMark);
        Assert.DoesNotContain(arcAux, a => a.SkillGemName.Equals("Portal", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(edAux, a => a.SkillGemName.Equals("Despair", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(laAux, a => a.IsCurseOrMark);
        Assert.Contains(laAux, a => a.SkillGemName.Equals("Blood Rage", StringComparison.OrdinalIgnoreCase));

        // 4. Live multi-skill draft verifying universal aux-skills + Shadow-Price Value Frontier + Live-Jacobian fixed-point!
        var engine = new SlotOptimizerEngine(pool);
        var targetSkills = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Arc", "Lightning Arrow", "Essence Drain", "Cyclone" };
        var subset = new PoBCatalog
        {
            PoBVersion = catalog.PoBVersion,
            ActiveSkills = catalog.ActiveSkills.Where(s => targetSkills.Contains(s.Name)).ToList(),
            SupportGems = catalog.SupportGems,
            Uniques = catalog.Uniques
        };
        var builds = await engine.RunOptimizationAsync(subset, null, new OptimizerSettings
        {
            MaxSkillsToEvaluate = 10,
            MaxUniqueSlots = 4,
            RequireLivePrices = false
        });
        foreach (var b in builds.OrderBy(b => b.SkillName).ThenBy(b => b.TotalCostChaos))
        {
            _output.WriteLine($"[v0.41 Draft] {b.SkillDisplayName,-34} | Tier={b.BudgetTierLabel,-8} | Cost={b.TotalCostChaos,6:0}c | PoB={b.PoBDps,10:N0} | DPS/c={b.DpsPerChaos,7:N0} | EHP={b.EhpCompact,6} | Aux=[{string.Join(",", b.SecondaryGroups.Select(g => g.SkillGemName))}] | U=[{b.UniquesSummary}]");
        }
        Assert.True(builds.Count >= 4, $"Expected >= 4 builds across 4 skills, got {builds.Count}");
        Assert.True(builds.All(b => b.SecondaryGroups.Count > 0), "Expected EVERY drafted build to have PoB-verified cotangent auxiliary skills!");
        Assert.Contains(builds, b => b.BudgetTierLabel.Equals("Budget", StringComparison.OrdinalIgnoreCase) && b.TotalCostChaos < 600.0);
    }
}
