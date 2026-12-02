using System.Diagnostics;
using PoESlotOptimizer.Core.Economy;
using PoESlotOptimizer.Core.Engine;
using PoESlotOptimizer.Core.Models;
using PoESlotOptimizer.Core.PoB;
using Xunit;
using Xunit.Abstractions;

namespace PoESlotOptimizer.Tests;

public class PoBBridgeTests
{
    private readonly ITestOutputHelper _output;

    public PoBBridgeTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task PoBWorker_LoadsCatalog_AndEvaluatesCycloneAndFireball()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();

        _output.WriteLine($"PoB Version: {catalog.PoBVersion}");
        _output.WriteLine($"Active Skills: {catalog.ActiveSkills.Count}, Supports: {catalog.SupportGems.Count}, Uniques: {catalog.Uniques.Count}");

        Assert.True(catalog.ActiveSkills.Count > 150, $"Expected >150 active skills, got {catalog.ActiveSkills.Count}");
        Assert.True(catalog.SupportGems.Count > 80, $"Expected >80 support gems, got {catalog.SupportGems.Count}");
        Assert.True(catalog.Uniques.Count > 500, $"Expected >500 uniques, got {catalog.Uniques.Count}");

        // Verify PoB's own weapon-restriction check on Staff Cyclone
        var staffSupports = await pool.GetCompatibleSupportsAsync("Cyclone", "Staff", true);
        _output.WriteLine($"Staff Cyclone compatible supports: {staffSupports.Count}");
        Assert.Contains(staffSupports, s => s.Contains("Shockwave", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(staffSupports, s => s.Contains("Close Combat", StringComparison.OrdinalIgnoreCase));

        // Evaluate Cyclone on baseline Judgement Staff
        var baseEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Cyclone",
            SupportGemNames = ["Melee Physical Damage", "Increased Critical Damage", "Pulverise", "Impale"],
            WeaponBaseCategory = "Staff",
            UseTwoHandBaseline = true,
            IncludeExportCode = true
        });

        _output.WriteLine($"Cyclone DPS: {baseEval.CombinedDps:N0}, Crit: {baseEval.CritChance:F1}%, Speed: {baseEval.Speed:F2}, Life: {baseEval.Life:N0}");
        Assert.True(baseEval.Success, baseEval.Error);
        Assert.True(baseEval.CombinedDps > 10_000, $"Expected realistic Cyclone DPS > 10k, got {baseEval.CombinedDps}");
        Assert.False(string.IsNullOrWhiteSpace(baseEval.PoBExportCode));

        // Evaluate Hrimsorrow swap on Cyclone
        var hrim = catalog.Uniques.FirstOrDefault(u => u.Name.Equals("Hrimsorrow", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(hrim);

        var coldEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Cyclone",
            SupportGemNames = ["Melee Physical Damage", "Elemental Damage with Attacks", "Increased Critical Damage", "Cold Penetration"],
            WeaponBaseCategory = "Staff",
            UseTwoHandBaseline = true,
            EquippedUniqueRawBySlot = new Dictionary<string, string> { ["Gloves"] = hrim!.RawText }
        });

        _output.WriteLine($"Cold Cyclone (Hrimsorrow) DPS: {coldEval.CombinedDps:N0}");
        Assert.True(coldEval.Success, coldEval.Error);
        Assert.True(coldEval.CombinedDps > 10_000);

        // Quick throughput benchmark (20 evals across 2 workers)
        var sw = Stopwatch.StartNew();
        var tasks = Enumerable.Range(0, 20).Select(_ => pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Fireball",
            SupportGemNames = ["Spell Echo", "Controlled Destruction", "Fire Penetration", "Inspiration"],
            WeaponBaseCategory = "Spell",
            UseTwoHandBaseline = false
        })).ToArray();
        var results = await Task.WhenAll(tasks);
        sw.Stop();

        Assert.All(results, r => Assert.True(r.Success && r.CombinedDps > 10_000));
        _output.WriteLine($"Fireball DPS: {results[0].CombinedDps:N0} | 20 evals in {sw.ElapsedMilliseconds} ms ({20_000.0 / Math.Max(1, sw.ElapsedMilliseconds):F0} evals/s on 2 workers)");

        // End-to-end SlotOptimizerEngine test on Cyclone across 3 budget tiers
        var engine = new Core.Engine.SlotOptimizerEngine(pool);
        var optSw = Stopwatch.StartNew();
        var builds = await engine.RunOptimizationAsync(catalog, null, new OptimizerSettings
        {
            SkillFilter = "Cyclone",
            MaxSkillsToEvaluate = 1,
            BudgetTiersChaos = [50, 300, 1500],
            MaxUniqueSlots = 4,
            TopUniquesPerSlot = 8
        });
        optSw.Stop();

        Assert.True(builds.Count > 0, $"Expected non-empty Cyclone builds; LastSkillError={engine.LastSkillError}");
        Assert.Contains(builds, b => b.IsParetoOptimal);
        foreach (var b in builds.OrderBy(x => x.TotalCostChaos))
        {
            _output.WriteLine($"  [{b.BudgetTierLabel}] {b.SkillName}: PoB DPS={b.PoBDps:N0}, Eff={b.EffectiveDps:N0}, Cost={b.TotalCostChaos:0}c, Slots={b.TotalSlotsUsed}, E={b.ScalingElasticity:F2}, Uniques={b.UniquesSummary}");
        }
        _output.WriteLine($"Full Cyclone 3-tier PoB optimization completed in {optSw.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public async Task BundledTrimmedPoB_BootsAndEvaluatesCleanly()
    {
        string bundledPob = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "dist", "publish", "pob"));
        if (!Directory.Exists(bundledPob)) return; // skip if publish hasn't run

        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 1, customPoBRoot: bundledPob);
        var catalog = await pool.LoadCatalogAsync();
        Assert.True(catalog.ActiveSkills.Count > 150);

        var ev = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Cyclone",
            SupportGemNames = ["Melee Physical Damage", "Shockwave"],
            WeaponBaseCategory = "Staff",
            UseTwoHandBaseline = true
        });
        Assert.True(ev.Success, ev.Error);
        Assert.True(ev.CombinedDps > 10_000, $"Bundled PoB Cyclone DPS was {ev.CombinedDps}");
        _output.WriteLine($"Verified trimmed dist/publish/pob: Cyclone+Shockwave DPS = {ev.CombinedDps:N0}");
    }

    [Fact]
    public async Task BladeBlast_LiveCovensEconomy_ExcludesTriggerAndExceptionalSupports_AndSeparatesBudgetTiers()
    {
        using var ninja = new PoeNinjaClient(requestSpacing: TimeSpan.FromMilliseconds(350));
        var leagues = await ninja.FetchActiveLeaguesAsync();
        Assert.NotEmpty(leagues);
        string league = leagues[0];
        _output.WriteLine($"Active poe.ninja leagues: {string.Join(", ", leagues)} | Testing: {league}");

        var snap = await ninja.FetchSnapshotAsync(league);
        _output.WriteLine($"Live {league} snapshot: 1 Div = {snap.DivineChaosRate:0.#}c, Uniques = {snap.UniquePrices.Count}, Gems = {snap.GemPrices.Count}");
        Assert.True(snap.DivineChaosRate > 20, $"Expected real Divine rate > 20c, got {snap.DivineChaosRate}");
        Assert.True(snap.UniquePrices.Count > 300, $"Expected >300 priced uniques, got {snap.UniquePrices.Count}");

        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();
        EconomyRepository.ApplySnapshotPrices(catalog, snap);

        // Verify Ralakesh's Impatience has real live price (not fake 10c!)
        if (snap.UniquePrices.TryGetValue("Ralakesh's Impatience", out var ral))
            _output.WriteLine($"Live Ralakesh's Impatience price in {league}: {ral.ChaosValue:N0}c ({ral.DivineValue:0.##} div)");

        var engine = new Core.Engine.SlotOptimizerEngine(pool);
        var builds = await engine.RunOptimizationAsync(catalog, snap, new OptimizerSettings
        {
            SkillFilter = "Blade Blast",
            MaxSkillsToEvaluate = 1,
            BudgetTiersChaos = [50, 300, 1500, 7500],
            MaxUniqueSlots = 5,
            TopUniquesPerSlot = 10,
            ExcludeExceptionalGems = true,
            RequireLivePrices = true
        });

        Assert.True(builds.Count > 0, $"Expected non-empty builds; LastSkillError={engine.LastSkillError}");
        string[] bannedSupports =
        [
            "Cast when Stunned", "Greater Spell Echo", "Sacrifice",
            "Innervate", "Ice Bite", "Onslaught", "Endurance Charge on Melee Stun"
        ];
        string[] bannedUniques =
        [
            "Death's Oath", "Beacon of Madness", "Garb of the Ephemeral",
            "Replica Tukohama's Fortress", "Malachai's Loop", "Gruthkul's Pelt", "Skin of the Lords"
        ];

        foreach (var b in builds.OrderBy(x => x.BudgetCeilingChaos))
        {
            _output.WriteLine($"  [{b.BudgetTierLabel}] {b.SkillName} [{b.Archetype}]: PoB DPS={b.PoBDps:N0}, Adj={b.EffectiveDps:N0}, Life={b.Life:N0}, MinRes={b.MinEleRes:0}%, Cost={b.TotalCostChaos:N0}c ({b.TotalCostDivines:0.##}d), Scaling={b.ScalingMultPer10x:0.00}x (E={b.ScalingElasticity:F2}) | Uniques: {b.UniquesSummary} | Supports: {b.SupportsSummary}");
            // Must carry (Setup) tag for 2-button Blade Blast
            Assert.Contains("(Setup)", b.Archetype, StringComparison.OrdinalIgnoreCase);
            // Scaling must be numerically bounded (never explode to 6.1x elasticity on 48c->52c!)
            Assert.InRange(b.ScalingElasticity, 0.0, 0.85);
            Assert.InRange(b.ScalingMultPer10x, 1.0, 7.2);

            foreach (var badSup in bannedSupports)
                Assert.DoesNotContain(badSup, b.SupportsSummary, StringComparison.OrdinalIgnoreCase);
            foreach (var badUniq in bannedUniques)
                Assert.DoesNotContain(badUniq, b.UniquesSummary, StringComparison.OrdinalIgnoreCase);

            // Anti-synergy guard: NEVER mix Chance to Poison with Added Fire Damage or Physical to Lightning!
            if (b.SupportsSummary.Contains("Chance to Poison", StringComparison.OrdinalIgnoreCase))
            {
                Assert.DoesNotContain("Added Fire Damage", b.SupportsSummary, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Physical to Lightning", b.SupportsSummary, StringComparison.OrdinalIgnoreCase);
            }
            // Realistic level-90 life (not inflated 7,900+ HP!) or authentic Chaos Inoculation (Life=1 + high ES!)
            bool isCi = b.Life <= 1.5 && b.EnergyShield >= 5000;
            if (!isCi)
                Assert.InRange(b.Life, 2500, 6000);
        }

        // Expert PoE Domain Check: Swapping 4 zero-res uniques MUST drop MinEleRes below 75% (real resist opportunity cost!)
        var zeroResUniques = catalog.Uniques
            .Where(u => u.Slot is GearSlot.Helmet or GearSlot.BodyArmour or GearSlot.Gloves or GearSlot.Boots)
            .Where(u => !u.ModLines.Any(m => m.Contains("Resistance", StringComparison.OrdinalIgnoreCase)))
            .GroupBy(u => u.Slot)
            .ToDictionary(g => g.Key.ToPoBSlotName(), g => g.First().RawText);
        if (zeroResUniques.Count >= 4)
        {
            var resTest = await pool.EvaluateAsync(new PoBEvalRequest
            {
                SkillGemName = "Cyclone",
                SupportGemNames = ["Melee Physical Damage", "Impale"],
                WeaponBaseCategory = "Staff",
                UseTwoHandBaseline = true,
                EquippedUniqueRawBySlot = zeroResUniques
            });
            double minRes = Math.Min(resTest.FireResist, Math.Min(resTest.ColdResist, resTest.LightningResist));
            _output.WriteLine($"Resist opportunity cost check (4 zero-res uniques): Fire={resTest.FireResist:0}%, Cold={resTest.ColdResist:0}%, Light={resTest.LightningResist:0}% (Min={minRes:0}%)");
            Assert.True(minRes < 75.0, $"Expected 4 zero-res uniques to drop MinEleRes below 75%, got {minRes:0}%");
        }

        // Expert PoE Domain Check: Boneshatter with realistic map weapon (~580 pDPS baseline)
        var boneBuilds = await engine.RunOptimizationAsync(catalog, snap, new OptimizerSettings
        {
            SkillFilter = "Boneshatter",
            MaxSkillsToEvaluate = 1,
            BudgetTiersChaos = [50, 300, 1500],
            MaxUniqueSlots = 5,
            TopUniquesPerSlot = 10,
            ExcludeExceptionalGems = true,
            RequireLivePrices = true
        });
        Assert.NotEmpty(boneBuilds);
        foreach (var b in boneBuilds.OrderBy(x => x.BudgetCeilingChaos))
        {
            _output.WriteLine($"  [{b.BudgetTierLabel}] {b.SkillName} [{b.Archetype}]: PoB DPS={b.PoBDps:N0}, Adj={b.EffectiveDps:N0}, Life={b.Life:N0}, MinRes={b.MinEleRes:0}%, Cost={b.TotalCostChaos:N0}c | Uniques: {b.UniquesSummary} | Supports: {b.SupportsSummary}");
            foreach (var badSup in bannedSupports)
                Assert.DoesNotContain(badSup, b.SupportsSummary, StringComparison.OrdinalIgnoreCase);
            foreach (var badUniq in bannedUniques)
                Assert.DoesNotContain(badUniq, b.UniquesSummary, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task FastPathBatchAndEvalCache_SpeedsUpMultiSkillSweepAndInstantReprice()
    {
        string tmpCache = Path.Combine(Path.GetTempPath(), $"poe_eval_cache_bench_{Guid.NewGuid():N}.db");
        try
        {
            int workers = Math.Clamp(Environment.ProcessorCount - 1, 2, 8);
            using var pool = await PoBWorkerPool.CreateAsync(workerCount: workers);
            var catalog = await pool.LoadCatalogAsync();
            var cache = new EvalCacheRepository(tmpCache);
            var engine = new Core.Engine.SlotOptimizerEngine(pool, cache);

            var settings = new OptimizerSettings
            {
                MaxSkillsToEvaluate = 40,
                BudgetTiersChaos = [50, 300, 1500, 7500],
                MaxUniqueSlots = 5,
                TopUniquesPerSlot = 12
            };

            // Cold pass across 40 skills (tests true two-stage matrix + PoB throughput!)
            var swCold = Stopwatch.StartNew();
            var coldBuilds = await engine.RunOptimizationAsync(catalog, null, settings);
            swCold.Stop();
            double coldSecPerSkill = swCold.Elapsed.TotalSeconds / 40.0;

            _output.WriteLine($"[COLD] 40 skills on {workers} workers: {coldBuilds.Count} builds in {swCold.Elapsed.TotalSeconds:F2}s ({coldSecPerSkill * 1000.0:F0} ms/skill -> est. {coldSecPerSkill * 320.0:F1}s for all 320 skills)");
            _output.WriteLine($"  BREAKDOWN (CPU-ms summed across {workers} workers): Profile={engine.LastProfileWallMs:0}ms, Stage1Matrix={engine.LastStage1MatrixCpuMs:0}ms, Stage2PoB={engine.LastStage2PoBCpuMs:0}ms ({engine.LastStage2PoBCalls} evals = {engine.LastStage2PoBCpuMs / Math.Max(1, engine.LastStage2PoBCalls):F1} ms/eval)");
            foreach (var sample in coldBuilds.Where(b => b.IsParetoOptimal).OrderByDescending(b => b.ScalingMultPer10x).ThenByDescending(b => b.EffectiveDps).Take(12))
                _output.WriteLine($"  3D-PARETO: {sample.SkillName} [{sample.Archetype}] ({sample.BudgetTierLabel}): Cost={sample.TotalCostChaos:N0}c, Scaling={sample.ScalingMultPer10x:0.00}x, PoB={sample.PoBDps:N0}, Adj={sample.EffectiveDps:N0}, MinRes={sample.MinEleRes:0}% | U: {sample.UniquesSummary}");
            Assert.NotEmpty(coldBuilds);

            // Warm re-run (NO Posterior.Clear() needed!) — proves in-run Phase A -> Phase B calibration is
            // 100% deterministic and cache-invariant: exact same builds, 0 cache misses, < 2.5s!
            var swWarm = Stopwatch.StartNew();
            var warmBuilds = await engine.RunOptimizationAsync(catalog, null, settings);
            swWarm.Stop();

            long hits = cache.CacheHits;
            long misses = cache.CacheMisses;
            _output.WriteLine($"[WARM] 40 skills deterministic re-run: {warmBuilds.Count} builds in {swWarm.ElapsedMilliseconds} ms (hits={hits}, misses={misses})");

            Assert.Equal(coldBuilds.Count, warmBuilds.Count);
            Assert.True(hits > 0 && misses == 0, $"Expected 100% cache hit rate on warm pass, got hits={hits}, misses={misses}");
            Assert.True(swWarm.ElapsedMilliseconds < 2500, $"Expected warm pass < 2.5s, took {swWarm.ElapsedMilliseconds} ms");

            var coldOrdered = coldBuilds.OrderBy(b => b.SkillName, StringComparer.OrdinalIgnoreCase).ToList();
            var warmOrdered = warmBuilds.OrderBy(b => b.SkillName, StringComparer.OrdinalIgnoreCase).ToList();
            for (int i = 0; i < coldOrdered.Count; i++)
            {
                Assert.Equal(coldOrdered[i].SkillName, warmOrdered[i].SkillName);
                Assert.Equal(coldOrdered[i].UniquesSummary, warmOrdered[i].UniquesSummary);
                Assert.Equal(coldOrdered[i].PoBDps, warmOrdered[i].PoBDps, precision: 1);
                Assert.Equal(coldOrdered[i].TotalCostChaos, warmOrdered[i].TotalCostChaos, precision: 1);
                Assert.Equal(coldOrdered[i].IsParetoOptimal, warmOrdered[i].IsParetoOptimal);
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(tmpCache)) File.Delete(tmpCache);
        }
    }

    [Fact]
    public async Task ModFeatureExtraction_CapturesCoreSupportsAndUniquesAccurately()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 1);
        var feat = await pool.ExportModFeaturesAsync();

        var bone = await pool.GetSkillBaseProfileAsync("Boneshatter", "Two Handed Axe", true, new BaselineConfig(), [], false, true);
        var bb = await pool.GetSkillBaseProfileAsync("Blade Blast", "Spell", false, new BaselineConfig(), [], false, true);
        var cyc = await pool.GetSkillBaseProfileAsync("Cyclone", "Staff", true, new BaselineConfig(), [], false, true);
        var arc = await pool.GetSkillBaseProfileAsync("Arc", "Spell", false, new BaselineConfig(), [], false, true);

        Assert.NotNull(bone);
        Assert.NotNull(bb);
        Assert.NotNull(cyc);
        Assert.NotNull(arc);

        var boneDom = feat.BuildSkillDomain(bone!);
        var bbDom = feat.BuildSkillDomain(bb!);
        var cycDom = feat.BuildSkillDomain(cyc!);
        var arcDom = feat.BuildSkillDomain(arc!);

        _output.WriteLine($"PROF Boneshatter: phys={bone.BasePhysHit:0.0} eff={bone.AddedDamageEffectiveness:0.00} spd={bone.BaseSpeed:0.00} flags=0x{bone.SkillModFlags:X} kw=0x{bone.SkillKeywordFlags:X} tags=[{string.Join(",", bone.GemTags)}]");
        _output.WriteLine($"PROF Cyclone:     phys={cyc.BasePhysHit:0.0} eff={cyc.AddedDamageEffectiveness:0.00} spd={cyc.BaseSpeed:0.00} flags=0x{cyc.SkillModFlags:X} kw=0x{cyc.SkillKeywordFlags:X} tags=[{string.Join(",", cyc.GemTags)}]");
        _output.WriteLine($"PROF BladeBlast:  phys={bb.BasePhysHit:0.0} eff={bb.AddedDamageEffectiveness:0.00} spd={bb.BaseSpeed:0.00} flags=0x{bb.SkillModFlags:X} kw=0x{bb.SkillKeywordFlags:X} tags=[{string.Join(",", bb.GemTags)}]");
        _output.WriteLine($"PROF Arc:         light={arc.BaseLightHit:0.0} eff={arc.AddedDamageEffectiveness:0.00} spd={arc.BaseSpeed:0.00} flags=0x{arc.SkillModFlags:X} kw=0x{arc.SkillKeywordFlags:X} tags=[{string.Join(",", arc.GemTags)}]");

        var bronnArc = arcDom.UniqueFeatures["Bronn's Lithe"];
        var bronnCyc = cycDom.UniqueFeatures["Bronn's Lithe"];
        var carcassArc = arcDom.UniqueFeatures["Carcass Jack"];
        var carcassBb = bbDom.UniqueFeatures["Carcass Jack"];
        _output.WriteLine($"Bronn's Lithe -> Arc: inc={bronnArc.IncGeneric:0.00} lvl={bronnArc.GemLevels:0} spd={bronnArc.IncSpeed:0.00} off={MatrixBuildScreener.HasAnyOffense(in bronnArc)}");
        _output.WriteLine($"Bronn's Lithe -> Cyc: inc={bronnCyc.IncGeneric:0.00} lvl={bronnCyc.GemLevels:0} spd={bronnCyc.IncSpeed:0.00} off={MatrixBuildScreener.HasAnyOffense(in bronnCyc)}");
        _output.WriteLine($"Carcass Jack  -> Arc: inc={carcassArc.IncGeneric:0.00} | BladeBlast: inc={carcassBb.IncGeneric:0.00}");

        // Systemic PoB tag-gating regression guards (Movement, Area, Attack/Spell, Projectile, Unarmed, GemProperty)
        Assert.Equal(0f, bronnArc.IncGeneric);
        Assert.Equal(0f, bronnArc.GemLevels);
        Assert.Equal(0f, bronnArc.IncSpeed);
        Assert.False(MatrixBuildScreener.HasAnyOffense(in bronnArc), "Bronn's Lithe must have ZERO offense on non-Movement Spell Arc!");

        Assert.True(bronnCyc.IncGeneric >= 0.60f, $"Bronn's Lithe must grant Movement Skill damage on Cyclone, got {bronnCyc.IncGeneric}");
        Assert.Equal(5f, bronnCyc.GemLevels);
        Assert.True(bronnCyc.IncSpeed >= 0.09f, $"Bronn's Lithe must grant 10% Attack Speed on Cyclone, got {bronnCyc.IncSpeed}");

        Assert.Equal(0f, carcassArc.IncGeneric);
        Assert.True(carcassBb.IncGeneric >= 0.40f, $"Carcass Jack must grant Area Damage on Blade Blast, got {carcassBb.IncGeneric}");

        // Core PoB ModList extraction accuracy guards
        Assert.True(bone.BasePhysHit > 500, $"Expected Boneshatter BasePhysHit > 500, got {bone.BasePhysHit}");
        Assert.True(bb.BasePhysHit > 50, $"Expected Blade Blast BasePhysHit > 50, got {bb.BasePhysHit}");
        Assert.True(boneDom.SupportFeatures["Added Cold Damage"].FlatCold < 250, "Added Cold should not double-count Attack+Spell mods");
        Assert.True(boneDom.SupportFeatures["Brutality"].Flags.HasFlag(FeatureFlags.NoElemental), "Brutality must set NoElemental flag");
        Assert.True(boneDom.UniqueFeatures["Hrimsorrow"].PhysToCold >= 0.99f, "Hrimsorrow must convert 100% Phys to Cold");
        Assert.True(bbDom.UniqueFeatures["Ming's Heart"].PhysExtraChaos >= 0.35f, "Ming's Heart (slotModList) must grant Phys as Extra Chaos");
        Assert.Equal(0f, boneDom.UniqueFeatures["Gloomfang"].EleExtraChaos);
        Assert.Equal(0f, boneDom.UniqueFeatures["Facebreaker"].LogMoreHitPhys);

        // Full end-to-end Arc optimization check: Bronn's Lithe must NEVER be selected on Arc!
        var catalog = await pool.LoadCatalogAsync();
        var engine = new SlotOptimizerEngine(pool);
        var arcBuilds = await engine.RunOptimizationAsync(catalog, null, new OptimizerSettings
        {
            SkillFilter = "Arc",
            MaxSkillsToEvaluate = 3,
            MaxUniqueSlots = 5,
            RequireLivePrices = false
        });
        var arcBuild = arcBuilds.FirstOrDefault(b => b.SkillName.Equals("Arc", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(arcBuild);
        _output.WriteLine($"END-TO-END ARC: PoB={arcBuild!.PoBDps:N0}, Cost={arcBuild.TotalCostChaos:N0}c, Uniques={arcBuild.UniquesSummary}");
        Assert.DoesNotContain("Bronn's Lithe", arcBuild.UniquesSummary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Carcass Jack", arcBuild.UniquesSummary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MultiLinkFullDps_BattlemageTriggersAndSlotPlacement_WorkEndToEnd()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var feat = await pool.ExportModFeaturesAsync();
        var catalog = await pool.LoadCatalogAsync();

        // 1. Wing of the Wyvern: Battlemage flag + per-element Cold/Chaos flat + 6L + Trigger detection!
        Assert.True(feat.Uniques.TryGetValue("Wing of the Wyvern", out var wyvern));
        Assert.True(wyvern!.BaseVec.Flags.HasFlag(FeatureFlags.Battlemage), "Wing of the Wyvern must set Battlemage flag!");
        Assert.True(wyvern.BaseVec.WeaponColdAvg > 150, $"Expected Wing of the Wyvern Cold avg > 150, got {wyvern.BaseVec.WeaponColdAvg}");
        Assert.True(wyvern.BaseVec.WeaponChaosAvg > 150, $"Expected Wing of the Wyvern Chaos avg > 150, got {wyvern.BaseVec.WeaponChaosAvg}");
        Assert.Equal(6, wyvern.MaxSockets);
        Assert.Contains(wyvern.ExtraSupports, e => e.IsTrigger);

        // 2. Pseudo-links & Triggers auto-discovered via PoB ExtraSupport LIST mods
        Assert.True(feat.Uniques.TryGetValue("The Covenant", out var cov));
        Assert.Contains(cov!.ExtraSupports, e => e.Name.Contains("Added Chaos", StringComparison.OrdinalIgnoreCase) && e.Slot == "Body Armour");
        Assert.True(feat.Uniques.TryGetValue("Pledge of Hands", out var pledge));
        Assert.Contains(pledge!.ExtraSupports, e => e.SkillId.Contains("SpellEcho", StringComparison.OrdinalIgnoreCase) && e.Slot == "Weapon 1");

        // 3. Shockwave FullDPS verification in exact PoB (Cyclone + Shockwave sums BOTH Cyclone AND Shockwave!)
        var cycShock = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Cyclone",
            SupportGemNames = ["Shockwave", "Melee Physical Damage", "Brutality", "Pulverise", "Impale"],
            MainSkillSlot = "Body Armour",
            WeaponBaseCategory = "Staff",
            UseTwoHandBaseline = true,
            UseFullDps = true,
            Baseline = new BaselineConfig()
        });
        Assert.True(cycShock.Success);
        Assert.True(cycShock.FullDps > cycShock.TotalDps, $"Expected Cyclone+Shockwave FullDPS ({cycShock.FullDps:N0}) > single-skill TotalDPS ({cycShock.TotalDps:N0})!");
        _output.WriteLine($"Cyclone+Shockwave: TotalDPS={cycShock.TotalDps:N0} -> FullDPS={cycShock.FullDps:N0} | Breakdown: {string.Join(", ", cycShock.SkillDpsBreakdown.Select(x => $"{x.Name}={x.Dps:N0}"))}");

        // 4. End-to-end Bow Multi-Link FullDPS (Lightning Arrow + Manaforged Arrows / Mirage Archer!)
        var engine = new SlotOptimizerEngine(pool);
        var laBuilds = await engine.RunOptimizationAsync(catalog, null, new OptimizerSettings
        {
            SkillFilter = "Lightning Arrow",
            MaxSkillsToEvaluate = 2,
            MaxUniqueSlots = 5,
            RequireLivePrices = false
        });
        var la = laBuilds.FirstOrDefault(b => b.SkillName.Equals("Lightning Arrow", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(la);
        _output.WriteLine($"END-TO-END LIGHTNING ARROW: FullDPS={la!.PoBDps:N0}, Links={la.LinksDisplay}\n{la.LinksTooltip}");
        Assert.True(la.SkillGroups.Count >= 2, $"Expected Lightning Arrow to adopt multi-link/Mirage FullDPS, got: {la.LinksTooltip}");

        // 5. End-to-end Blade Blast of Unloading (verifies multi-link composer + clean SkillGroups/LinksTooltip!)
        var bbuBuilds = await engine.RunOptimizationAsync(catalog, null, new OptimizerSettings
        {
            SkillFilter = "Blade Blast of Unloading",
            MaxSkillsToEvaluate = 2,
            MaxUniqueSlots = 5,
            RequireLivePrices = false
        });
        var bbu = bbuBuilds.FirstOrDefault(b => b.SkillName.Equals("Blade Blast of Unloading", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(bbu);
        _output.WriteLine($"END-TO-END BBU: FullDPS={bbu!.PoBDps:N0}, Uniques={bbu.UniquesSummary}\n{bbu.LinksTooltip}");
        Assert.NotEmpty(bbu.SkillGroups);
        Assert.False(string.IsNullOrWhiteSpace(bbu.LinksTooltip));
    }

    [Fact]
    public async Task ImportedCharacterAndPoBConfig_SearchesBestSkillsOnRealTreeAndConfig()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();

        // 1. Export a real PoB character code from PoB itself, then round-trip decode it!
        var seedEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Arc",
            SupportGemNames = ["Spell Echo", "Controlled Destruction", "Lightning Penetration", "Added Lightning Damage", "Increased Critical Damage"],
            WeaponBaseCategory = "Spell",
            UseTwoHandBaseline = false,
            IncludeExportCode = true,
            Baseline = new BaselineConfig()
        });
        Assert.True(seedEval.Success);
        Assert.False(string.IsNullOrWhiteSpace(seedEval.PoBExportCode));

        string decodedXml = await PoBWorkerPool.DecodePoBInputAsync(seedEval.PoBExportCode!);
        Assert.Contains("<PathOfBuilding", decodedXml);

        // 2. Import onto ALL workers and verify metadata + equipped gear extraction
        var imported = await pool.SetImportedBuildOnAllWorkersAsync(decodedXml);
        Assert.Equal(90, imported.Level);
        Assert.NotEmpty(imported.EquippedItems);
        Assert.False(string.IsNullOrWhiteSpace(imported.BuildHash));
        _output.WriteLine($"IMPORTED: {imported.SummaryBadge} | Weapon={imported.WeaponBaseCategory} | Items={imported.EquippedItems.Count}");

        // 3. Verify PoB-mirror Config checkboxes (Frenzy + Onslaught + 30% Shock) genuinely increase real PoB DPS!
        var baseCfg = new BaselineConfig { ImportedBuildHash = imported.BuildHash, PoBConfig = new PoBConfigState { EnemyIsBoss = "Pinnacle" } };
        var buffedCfg = new BaselineConfig
        {
            ImportedBuildHash = imported.BuildHash,
            PoBConfig = new PoBConfigState
            {
                EnemyIsBoss = "Pinnacle",
                UseFrenzyCharges = true,
                BuffOnslaught = true,
                ConditionEnemyShocked = true,
                ShockEffectPct = 30
            }
        };

        var evBase = await pool.EvaluateAsync(new PoBEvalRequest { SkillGemName = "Arc", SupportGemNames = ["Controlled Destruction"], Baseline = baseCfg });
        var evBuff = await pool.EvaluateAsync(new PoBEvalRequest { SkillGemName = "Arc", SupportGemNames = ["Controlled Destruction"], Baseline = buffedCfg });
        Assert.True(evBase.Success && evBuff.Success);
        Assert.True(evBuff.CombinedDps > evBase.CombinedDps * 1.45,
            $"Expected Frenzy+Onslaught+30% Shock to boost DPS > 45%, got {evBase.CombinedDps:N0} -> {evBuff.CombinedDps:N0}");
        _output.WriteLine($"PoB Config Check: Base={evBase.CombinedDps:N0} -> Buffed={evBuff.CombinedDps:N0} (+{(evBuff.CombinedDps / evBase.CombinedDps - 1) * 100:0.1}%)");

        // 4. Run full optimizer in "Keep My Gear" mode on the imported character
        var engine = new SlotOptimizerEngine(pool);
        var impBuilds = await engine.RunOptimizationAsync(catalog, null, new OptimizerSettings
        {
            SkillFilter = "Arc",
            MaxSkillsToEvaluate = 2,
            HasImportedCharacter = true,
            ImportedKeepGearOnly = true,
            ImportedWeaponCategory = imported.WeaponBaseCategory,
            ImportedUseTwoHand = imported.UseTwoHandBaseline,
            RequireLivePrices = false,
            Baseline = buffedCfg
        });
        var arcImp = impBuilds.FirstOrDefault(b => b.SkillName.Equals("Arc", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(arcImp);
        Assert.Equal("(Imported Character Gear)", arcImp!.UniquesSummary);
        Assert.True(arcImp.PoBDps > 50_000, $"Expected imported Arc build DPS > 50k, got {arcImp.PoBDps:N0}");
        _output.WriteLine($"IMPORTED KEEP-GEAR ARC: FullDPS={arcImp.PoBDps:N0} | Links={arcImp.LinksDisplay}");

        // 5. Clear imported build back to generic baseline cleanly
        await pool.ClearImportedBuildOnAllWorkersAsync();
    }

    [Fact]
    public async Task PassiveTreeSolver_ExportsSolvesAndEvaluatesCleanly()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        _output.WriteLine($"1. Pool booted in {sw.ElapsedMilliseconds} ms");
        sw.Restart();

        var treeData = await pool.ExportTreeDataAsync();
        _output.WriteLine($"2. ExportTreeDataAsync: {treeData.Classes.Count} classes, {treeData.Nodes.Count} nodes, {treeData.Auras.Count} auras in {sw.ElapsedMilliseconds} ms");
        Assert.True(treeData.Nodes.Count > 500);
        Assert.NotEmpty(treeData.Auras);

        sw.Restart();
        var solver = new PassiveTreeSolver(treeData);
        _output.WriteLine($"3. PassiveTreeSolver built: {solver.MainNodeCount} main nodes, {solver.AscendancyPathCount} asc paths in {sw.ElapsedMilliseconds} ms");
        Assert.True(solver.AscendancyPathCount > 20);

        sw.Restart();
        var profile = await pool.GetSkillBaseProfileAsync("Arc", "Spell", false, new BaselineConfig(), Array.Empty<string>(), false, true);
        Assert.NotNull(profile);
        _output.WriteLine($"4. SkillBaseProfile Arc in {sw.ElapsedMilliseconds} ms");
        sw.Restart();
        var solved = solver.SolveBestTreeForSkill(profile!);
        _output.WriteLine($"5. Solved Arc tree in {sw.ElapsedMilliseconds} ms: {solved.TreeSpec.SummaryLine} (IncLife={solved.TotalIncLife * 100:0}%)");
        Assert.True(solved.TreeSpec.MainPointsUsed >= 80);

        sw.Restart();
        var ev = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Arc",
            SupportGemNames = ["Spell Echo", "Lightning Penetration", "Elemental Focus", "Controlled Destruction", "Increased Critical Damage"],
            WeaponBaseCategory = "Spell",
            UseTwoHandBaseline = false,
            SolvedTree = solved.TreeSpec,
            Baseline = new BaselineConfig()
        });
        _output.WriteLine($"6. Eval Arc with real tree in {sw.ElapsedMilliseconds} ms: Success={ev.Success} DPS={ev.CombinedDps:N0} EHP={ev.EffectiveHealthPool:N0} Life={ev.Life:N0} Res={ev.FireResist:0}/{ev.ColdResist:0}/{ev.LightningResist:0}");
        Assert.True(ev.Success);
        Assert.True(ev.CombinedDps > 20_000, $"Expected Arc real-tree DPS > 20k, got {ev.CombinedDps:N0}");
    }

    [Fact]
    public async Task AuditLivePoBRealism_DiagnosticAcrossRepresentativeSkills()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 4);
        var catalog = await pool.LoadCatalogAsync();
        var engine = new SlotOptimizerEngine(pool);

        var targetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Arc", "Fireball", "Ice Nova", "Spark", "Righteous Fire", "Essence Drain", "Blight",
            "Blade Vortex", "Blade Blast", "Blade Blast of Unloading", "Forbidden Rite", "Hexblast",
            "Cyclone", "Boneshatter", "Flicker Strike", "Crushing Fist", "Eviscerate", "Shield Crush",
            "Lightning Arrow", "Tornado Shot", "Toxic Rain", "Explosive Arrow", "Kinetic Blast", "Power Siphon"
        };

        var subset = new PoBCatalog
        {
            PoBVersion = catalog.PoBVersion,
            ActiveSkills = catalog.ActiveSkills.Where(s => targetNames.Contains(s.Name)).ToList(),
            SupportGems = catalog.SupportGems,
            Uniques = catalog.Uniques
        };

        var builds = await engine.RunOptimizationAsync(subset, null, new OptimizerSettings
        {
            MaxSkillsToEvaluate = 40,
            MaxUniqueSlots = 5,
            RequireLivePrices = false
        });

        foreach (var b in builds.OrderByDescending(x => x.EffectiveDps))
        {
            _output.WriteLine($"{b.SkillName,-26} | {b.AscendancyDisplay,-14} | PoB={b.PoBDps,10:N0} | Adj={b.EffectiveDps,10:N0} | EHP={b.EhpCompact,6} | Mana={b.ManaUnreserved,4:0}/{b.ManaCost,2:0} ({b.SustainUptimePct,3:0}%) | {b.PlaystyleBadge} | Res={b.MinEleRes,3:0}% | {b.StatusBadge,-18} | Auras=[{(b.SolvedTree is not null ? string.Join(",", b.SolvedTree.AuraGemNames) : "")}] | U=[{b.UniquesSummary}] | L=[{b.LinksDisplay}]");
        }
        Assert.True(builds.Count > 0, $"Expected non-empty builds; LastSkillError={engine.LastSkillError}");

        // 1. Variable-roll / self-sacrifice bait uniques MUST NOT be recommended & real tree + hard CSP constraints MUST hold!
        string[] bannedBaits = ["The Utmost", "Ventor's Gamble", "Rathpith Globe"];
        foreach (var b in builds)
        {
            Assert.NotNull(b.SolvedTree);
            Assert.True(b.SolvedTree!.MainPointsUsed >= 80, $"Expected {b.SkillName} solved tree >= 80 pts, got {b.SolvedTree.MainPointsUsed}");
            Assert.NotEmpty(b.SolvedTree.AuraGemNames);
            Assert.False(string.IsNullOrWhiteSpace(b.SolvedTree.AscendancyName));

            // 1a. Hard Reservation Constraint: ZERO negative unreserved mana, and always enough mana to cast!
            Assert.True(b.ManaUnreserved >= 0, $"Expected {b.SkillName} ManaUnreserved >= 0, got {b.ManaUnreserved:0} (Auras: {string.Join(",", b.SolvedTree.AuraGemNames)})");
            if (b.ManaCost > 1.0)
                Assert.True(b.ManaUnreserved >= b.ManaCost, $"Expected {b.SkillName} ManaUnreserved ({b.ManaUnreserved:0}) >= ManaCost ({b.ManaCost:0})");

            // 1b. Hard Socket Topology Constraint: 1-socket Crest of Desire MUST NEVER hold > 1 gem (0 supports)!
            if (b.MainSkillSlot.Equals("Helmet", StringComparison.OrdinalIgnoreCase)
                && b.UniquesSummary.Contains("Crest of Desire", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Empty(b.SupportGemNames);
            }

            foreach (var bait in bannedBaits)
                Assert.DoesNotContain(bait, b.UniquesSummary, StringComparison.OrdinalIgnoreCase);

            // 1c. PoB feasibility telemetry MUST be populated AND auto-reject unsustainable ES-cost items (e.g. Replica Covenant on life baselines)!
            Assert.True(b.EffectiveHealthPool > 1000, $"Expected {b.SkillName} EHP > 1000, got {b.EffectiveHealthPool}");
            Assert.True(b.PhysMaxHit > 500, $"Expected {b.SkillName} PhysMaxHit > 500, got {b.PhysMaxHit}");
            Assert.True(b.EleMaxHit > 1000, $"Expected {b.SkillName} EleMaxHit > 1000, got {b.EleMaxHit}");
            if (b.EnergyShield < 1500)
            {
                Assert.DoesNotContain("Replica Covenant", b.UniquesSummary, StringComparison.OrdinalIgnoreCase);
            }
        }

        // 2. Shield Crush MUST evaluate cleanly with ArmourShield baseline (> 10k PoB DPS)
        var shieldCrush = builds.FirstOrDefault(b => b.SkillName.Equals("Shield Crush", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(shieldCrush);
        Assert.True(shieldCrush!.PoBDps > 10_000, $"Expected Shield Crush PoB DPS > 10k with ArmourShield baseline, got {shieldCrush.PoBDps:N0}");

        // 3. No 200% cast-time double-counting on hit spells (Fireball != Fire Trap, Ice Nova != Creeping Frost)
        var fireball = builds.FirstOrDefault(b => b.SkillName.Equals("Fireball", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(fireball);
        Assert.DoesNotContain("Fire Trap", fireball!.LinksDisplay, StringComparison.OrdinalIgnoreCase);

        var iceNova = builds.FirstOrDefault(b => b.SkillName.Equals("Ice Nova", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(iceNova);
        Assert.DoesNotContain("Creeping Frost", iceNova!.LinksDisplay, StringComparison.OrdinalIgnoreCase);

        // 4. The Covenant free Added Chaos MUST backfill a 5th socketed support (true 7-link, never 5-link)
        foreach (var b in builds.Where(x => x.UniquesSummary.Contains("The Covenant", StringComparison.OrdinalIgnoreCase)))
        {
            if (b.LinksDisplay.Contains("[Body Armour]", StringComparison.OrdinalIgnoreCase))
            {
                int supCount = b.SupportsSummary.Split(',', StringSplitOptions.RemoveEmptyEntries).Length;
                Assert.True(supCount >= 5, $"Expected {b.SkillName} in The Covenant to backfill 5 supports (true 7L), got {supCount}: [{b.SupportsSummary}]");
            }
        }

        // 5. Forbidden Rite carries (Setup) tag and Blade Blast of Unloading applies generic realism discount
        var fr = builds.FirstOrDefault(b => b.SkillName.Equals("Forbidden Rite", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(fr);
        Assert.Contains("(Setup)", fr!.Archetype, StringComparison.OrdinalIgnoreCase);

        var bbou = builds.FirstOrDefault(b => b.SkillName.Equals("Blade Blast of Unloading", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(bbou);
        Assert.True(bbou!.EffectiveDps < bbou.PoBDps * 0.35, $"Expected Blade Blast of Unloading generic realism adjustment, got PoB={bbou.PoBDps:N0} vs Adj={bbou.EffectiveDps:N0}");

        // 6. One-click PoB Export Code round-trips cleanly back into valid PathOfBuilding XML with REAL connected tree & Ascendancy (no dummy stat block!)
        var sampleBuild = builds.First();
        string pobCode = await pool.ExportBuildToPoBCodeAsync(sampleBuild, new BaselineConfig());
        Assert.False(string.IsNullOrWhiteSpace(pobCode));
        string decodedXml = await PoBWorkerPool.DecodePoBInputAsync(pobCode);
        Assert.Contains("<PathOfBuilding", decodedXml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(sampleBuild.SkillName, decodedXml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(sampleBuild.SolvedTree!.AscendancyName, decodedXml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("250% increased Damage", decodedXml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("+2500 to Accuracy Rating", decodedXml, StringComparison.OrdinalIgnoreCase);

        // Re-import exported code into PoB to prove the connected tree & auras load validly in PoB!
        var reimported = await pool.SetImportedBuildOnAllWorkersAsync(decodedXml);
        Assert.True(reimported.AllocatedNodes >= 85, $"Expected reimported real tree >= 85 nodes, got {reimported.AllocatedNodes}");
        Assert.Equal(sampleBuild.SolvedTree.AscendancyName, reimported.AscendancyName, ignoreCase: true);
        Assert.NotEmpty(reimported.ActiveAuras);
        await pool.ClearImportedBuildOnAllWorkersAsync();
    }

    [Fact]
    public void DynamicCpuScheduler_PolicyAndConcurrencyGate_BehaveDeterministically()
    {
        var simulated = SystemActivityState.SystemIdle;
        var sched = new DynamicCpuScheduler(totalWorkers: 6, customProbe: () => simulated);

        // 1. SystemIdle: Lowest priority (instant wake preemption), EcoQoS OFF (full clock speed), all 6 workers
        simulated = SystemActivityState.SystemIdle;
        var idle = sched.GetPolicy();
        Assert.Equal(ThreadPriority.Lowest, idle.Priority);
        Assert.False(idle.EnableEcoQos);
        Assert.Equal(6, idle.TargetActiveWorkers);

        // 2. AppFocused: Lowest priority (glass-smooth cursor/DWM/UI), EcoQoS OFF (full turbo), responsive cap
        simulated = SystemActivityState.AppFocused;
        var focused = sched.GetPolicy();
        Assert.Equal(ThreadPriority.Lowest, focused.Priority);
        Assert.False(focused.EnableEcoQos);
        Assert.InRange(focused.TargetActiveWorkers, 2, 6);

        // 3. OtherAppOrGame (fullscreen game/video or active foreground app): Lowest + EcoQoS ON + half workers (3)
        simulated = SystemActivityState.OtherAppOrGame;
        var gameSafe = sched.GetPolicy();
        Assert.Equal(ThreadPriority.Lowest, gameSafe.Priority);
        Assert.True(gameSafe.EnableEcoQos);
        Assert.Equal(3, gameSafe.TargetActiveWorkers);
        Assert.True(sched.IsYieldingToForegroundApp);

        // Concurrency gate MUST allow 3 concurrent leases when yielding, and hold a 4th until released
        using (var l1 = sched.AcquireExecutionSlot(CancellationToken.None))
        using (var l2 = sched.AcquireExecutionSlot(CancellationToken.None))
        using (var l3 = sched.AcquireExecutionSlot(CancellationToken.None))
        {
            using var cts = new CancellationTokenSource(120);
            Assert.Throws<OperationCanceledException>(() => sched.AcquireExecutionSlot(cts.Token));
        }

        // Live OS probe runs cleanly without throwing and applies/restores safely on current thread
        var liveSched = new DynamicCpuScheduler(totalWorkers: 6);
        var livePolicy = liveSched.GetPolicy();
        Assert.InRange(livePolicy.TargetActiveWorkers, 1, 6);
        Assert.False(string.IsNullOrWhiteSpace(liveSched.CurrentStateSummary));

        ThreadPriority origPri = Thread.CurrentThread.Priority;
        ThreadPriority lastPri = origPri;
        bool lastEco = false;
        try
        {
            liveSched.ApplyToCurrentThread(ref lastPri, ref lastEco);
        }
        finally
        {
            // Restore test runner thread state cleanly
            simulated = SystemActivityState.SystemIdle;
            sched.ApplyToCurrentThread(ref lastPri, ref lastEco);
            try { Thread.CurrentThread.Priority = origPri; } catch { }
        }
    }

    [Fact]
    public void EconomyRepository_SavesAndReloadsSnapshot_AndEnforcesCooldown()
    {
        string tmpDb = Path.Combine(Path.GetTempPath(), $"poe_slot_test_{Guid.NewGuid():N}.db");
        try
        {
            var repo = new EconomyRepository(tmpDb);
            var snap = new EconomySnapshot
            {
                League = "TestLeague",
                FetchedAtUtc = DateTime.UtcNow,
                DivineChaosRate = 180.0,
                TotalItems = 2,
                UniquePrices = new Dictionary<string, PriceEntry>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Hrimsorrow"] = new PriceEntry { Name = "Hrimsorrow", Category = "UniqueArmour", ChaosValue = 2.0, DivineValue = 0.011, ListingCount = 400 }
                },
                GemPrices = new Dictionary<string, PriceEntry>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Cyclone"] = new PriceEntry { Name = "Cyclone", Category = "SkillGem", ChaosValue = 5.0, DivineValue = 0.028, ListingCount = 120 }
                }
            };

            long id = repo.SaveSnapshot(snap);
            Assert.True(id > 0);

            var loaded = repo.LoadLatestSnapshot("TestLeague");
            Assert.NotNull(loaded);
            Assert.Equal(180.0, loaded!.DivineChaosRate);
            Assert.Equal(2.0, loaded.UniquePrices["Hrimsorrow"].ChaosValue);
            Assert.Equal(5.0, loaded.GemPrices["Cyclone"].ChaosValue);

            using var client = new PoeNinjaClient(minRefreshCooldown: TimeSpan.FromMinutes(45));
            var (allowed, remaining) = client.CanRefresh(loaded.FetchedAtUtc, force: false);
            Assert.False(allowed);
            Assert.True(remaining.TotalMinutes > 44.0);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(tmpDb)) File.Delete(tmpDb);
        }
    }
}
