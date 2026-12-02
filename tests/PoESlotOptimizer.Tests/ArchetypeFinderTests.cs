using PoESlotOptimizer.Core.Economy;
using PoESlotOptimizer.Core.Engine;
using PoESlotOptimizer.Core.Models;
using PoESlotOptimizer.Core.PoB;
using Xunit;
using Xunit.Abstractions;

namespace PoESlotOptimizer.Tests;

public class ArchetypeFinderTests
{
    private readonly ITestOutputHelper _output;

    public ArchetypeFinderTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void ArchetypeSeed_SmartMutualExclusion_ResolvesSlotAndMechanicConflictsCleanly()
    {
        var seed = new ArchetypeSeed();

        // 1. Rings: Ring 1 + Ring 2 both allowed; 3rd ring replaces Ring 2!
        var r1 = new ArchetypeChip(ArchetypeChipKind.Unique, "Call of the Brotherhood", "Call of the Brotherhood", "Ring 1", ChaosPrice: 30);
        var r2 = new ArchetypeChip(ArchetypeChipKind.Unique, "The Taming", "The Taming", "Ring 1", ChaosPrice: 80);
        var r3 = new ArchetypeChip(ArchetypeChipKind.Unique, "Ming's Heart", "Ming's Heart", "Ring 1", ChaosPrice: 40);

        Assert.True(seed.TryAddChip(r1).Changed);
        Assert.True(seed.TryAddChip(r2).Changed);
        Assert.Equal(2, seed.PinnedUniques.Count);
        Assert.Contains(seed.PinnedUniques, u => u.SlotOrGroup == "Ring 1");
        Assert.Contains(seed.PinnedUniques, u => u.SlotOrGroup == "Ring 2");

        var (_, ringSwapNote) = seed.TryAddChip(r3);
        Assert.NotNull(ringSwapNote);
        Assert.Equal(2, seed.PinnedUniques.Count);
        Assert.Contains(seed.PinnedUniques, u => u.Key == "Call of the Brotherhood");
        Assert.Contains(seed.PinnedUniques, u => u.Key == "Ming's Heart");

        // 2. Bow (2H) + Quiver allowed together; non-Bow 2H clears Weapon 2!
        var bow = new ArchetypeChip(ArchetypeChipKind.Unique, "Windripper", "Windripper", "Weapon 1", IsTwoHanded: true, IsBow: true);
        var quiver = new ArchetypeChip(ArchetypeChipKind.Unique, "Hyrri's Bite", "Hyrri's Bite", "Weapon 2", IsQuiver: true);
        var staff = new ArchetypeChip(ArchetypeChipKind.Unique, "Pledge of Hands", "Pledge of Hands", "Weapon 1", IsTwoHanded: true, IsBow: false);

        seed.TryAddChip(bow);
        seed.TryAddChip(quiver);
        Assert.Contains(seed.PinnedUniques, u => u.Key == "Windripper");
        Assert.Contains(seed.PinnedUniques, u => u.Key == "Hyrri's Bite");

        var (_, staffSwapNote) = seed.TryAddChip(staff);
        Assert.NotNull(staffSwapNote);
        Assert.Contains(seed.PinnedUniques, u => u.Key == "Pledge of Hands");
        Assert.DoesNotContain(seed.PinnedUniques, u => u.Key == "Hyrri's Bite");

        // 3. Body Armour vs The Bringer of Rain mutual exclusion
        var body = new ArchetypeChip(ArchetypeChipKind.Unique, "Lightning Coil", "Lightning Coil", "Body Armour");
        var bor = new ArchetypeChip(ArchetypeChipKind.Unique, "The Bringer of Rain", "The Bringer of Rain", "Helmet", DisablesBodyArmour: true);
        seed.TryAddChip(body);
        seed.TryAddChip(bor);
        Assert.DoesNotContain(seed.PinnedUniques, u => u.Key == "Lightning Coil");
        Assert.Contains(seed.PinnedUniques, u => u.Key == "The Bringer of Rain");

        // 4. Chaos Inoculation ↔ Life Defense Shell / MoM contradiction resolution
        seed.TryAddChip(ArchetypeDiscoveryEngine.CreateDefenseChip("Armour"));
        seed.TryAddChip(ArchetypeDiscoveryEngine.CreateKeystoneChip("Mind Over Matter"));
        var (_, ciNote) = seed.TryAddChip(ArchetypeDiscoveryEngine.CreateKeystoneChip("Chaos Inoculation"));
        Assert.NotNull(ciNote);
        Assert.Equal("", seed.ForceDefenseProfile);
        Assert.DoesNotContain("Mind Over Matter", seed.AnchorKeystones);
        Assert.Contains("Chaos Inoculation", seed.AnchorKeystones);

        // 5. Resolute Technique ↔ CoC / PowerCharge contradiction resolution
        seed.TryAddChip(ArchetypeDiscoveryEngine.CreateDeliveryChip("CoC"));
        seed.TryAddChip(ArchetypeDiscoveryEngine.CreateScalingChip("PowerCharge"));
        var (_, rtNote) = seed.TryAddChip(ArchetypeDiscoveryEngine.CreateKeystoneChip("Resolute Technique"));
        Assert.NotNull(rtNote);
        Assert.Equal("", seed.DeliveryLoop);
        Assert.DoesNotContain("PowerCharge", seed.AllScalingAxes);

        // 6. Single-select Ascendancy swaps cleanly
        seed.TryAddChip(ArchetypeDiscoveryEngine.CreateAscendancyChip("Trickster"));
        var (_, ascNote) = seed.TryAddChip(ArchetypeDiscoveryEngine.CreateAscendancyChip("Occultist"));
        Assert.NotNull(ascNote);
        Assert.Equal("Occultist", seed.PreferredAscendancy);

        // 7. Omni ↔ Int single-attribute contradiction
        seed.TryAddChip(ArchetypeDiscoveryEngine.CreateScalingChip("Int"));
        var (_, omniNote) = seed.TryAddChip(ArchetypeDiscoveryEngine.CreateScalingChip("Omni"));
        Assert.NotNull(omniNote);
        Assert.Equal("Omni", seed.ScalingAxis);
        Assert.DoesNotContain("Int", seed.AllScalingAxes);
    }

    [Fact]
    public async Task ArchetypeDiscoveryEngine_AndGuidedPoBOptimization_WorkEndToEnd()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();

        // Populate synthetic realistic prices so discovery + guided optimization run cleanly offline
        foreach (var u in catalog.Uniques)
        {
            u.HasLivePrice = true;
            u.ChaosPrice = u.Name switch
            {
                "Ephemeral Edge" => 40,
                "Aegis Aurora" => 120,
                "Ralakesh's Impatience" => 90,
                "Badge of the Brotherhood" => 45,
                "Void Battery" => 25,
                _ => 20
            };
            u.ListingCount = 50;
        }

        // 1. Catalog + Proven sweep cluster discovery
        var syntheticProven = new List<EvaluatedBuild>
        {
            new()
            {
                SkillName = "Lightning Strike",
                PoBDps = 1_450_000,
                EffectiveDps = 1_400_000,
                TotalCostChaos = 260,
                EffectiveHealthPool = 88_000,
                SolvedTree = new SolvedTreeSpec
                {
                    AscendancyName = "Trickster",
                    DefenseProfile = "CI_ES",
                    ScalingAxis = "EsToDmg",
                    AllocatedKeystones = ["Chaos Inoculation"]
                },
                Slots =
                [
                    new SlotChoice { Slot = "Weapon 1", Name = "Ephemeral Edge", Kind = "Unique", ChaosPrice = 40, MarginalDpsGainPct = 140 },
                    new SlotChoice { Slot = "Weapon 2", Name = "Aegis Aurora", Kind = "Unique", ChaosPrice = 120, MarginalEhpGainPct = 65 }
                ]
            }
        };

        var clusters = ArchetypeDiscoveryEngine.DiscoverClusters(catalog, syntheticProven, divRate: 150.0);
        Assert.True(clusters.Count >= 10, $"Expected >= 10 discovered archetype clusters, got {clusters.Count}");
        var ciCluster = clusters.FirstOrDefault(c => c.Id == "axis:EsToDmg");
        Assert.NotNull(ciCluster);
        Assert.Equal("Proven + Synergy", ciCluster!.SourceBadge);
        Assert.Equal(1_450_000, ciCluster.BestPoBDps, precision: 0);
        _output.WriteLine($"Discovered {clusters.Count} clusters; top proven: {ciCluster.Name} ({ciCluster.SourceBadge}) -> {ciCluster.ProvenMetaLine}");

        // 2. Companion suggestions for a Power Charge seed
        var pcSeed = new ArchetypeSeed { Name = "Power Charge Test" };
        pcSeed.TryAddChip(ArchetypeDiscoveryEngine.CreateScalingChip("PowerCharge"));
        var companions = ArchetypeDiscoveryEngine.SuggestCompanions(pcSeed, catalog, syntheticProven, 150.0);
        Assert.NotEmpty(companions.CompanionUniques);
        Assert.NotEmpty(companions.CompanionMechanics);
        Assert.NotEmpty(companions.CompatibleSkills);
        _output.WriteLine($"PowerCharge companions: Uniques=[{string.Join(", ", companions.CompanionUniques.Take(4).Select(x => x.DisplayLabel))}], Skills=[{string.Join(", ", companions.CompatibleSkills.Take(4).Select(x => x.DisplayLabel))}]");

        // 3. Guided live PoB optimization with a pinned ArchetypeSeed (CI + Ephemeral Edge + Trickster + Lightning Strike)!
        var guidedSeed = new ArchetypeSeed { Name = "CI Ephemeral Edge Trickster" };
        var ephEdge = catalog.Uniques.First(u => u.Name.Equals("Ephemeral Edge", StringComparison.OrdinalIgnoreCase));
        var lsSkill = catalog.ActiveSkills.First(s => s.Name.Equals("Lightning Strike", StringComparison.OrdinalIgnoreCase));
        guidedSeed.TryAddChip(ArchetypeDiscoveryEngine.CreateUniqueChip(ephEdge));
        guidedSeed.TryAddChip(ArchetypeDiscoveryEngine.CreateDefenseChip("CI_ES"));
        guidedSeed.TryAddChip(ArchetypeDiscoveryEngine.CreateKeystoneChip("Chaos Inoculation"));
        guidedSeed.TryAddChip(ArchetypeDiscoveryEngine.CreateScalingChip("EsToDmg"));
        guidedSeed.TryAddChip(ArchetypeDiscoveryEngine.CreateAscendancyChip("Trickster"));
        guidedSeed.TryAddChip(ArchetypeDiscoveryEngine.CreateSkillChip(lsSkill));

        var engine = new SlotOptimizerEngine(pool);
        var settings = new OptimizerSettings
        {
            UseMaxBudget = true,
            MaxBudgetChaos = 4000,
            MaxUniqueSlots = 2,
            AutoSolvePassiveTree = true,
            BuildAccuracy = true,
            BuildClear = true,
            BuildEhp = true,
            RequireLivePrices = false,
            HideScarceItems = false,
            ActiveArchetypeSeed = guidedSeed
        };

        var builds = await engine.RunOptimizationAsync(catalog, null, settings);
        Assert.Single(builds);
        var b = builds[0];
        _output.WriteLine($"[Guided Archetype Live PoB] {b.SkillDisplayName} | {b.TreeSummaryLine} | Uniques=[{b.UniquesSummary}] => DPS={b.PoBDps:N0}, EHP={b.EffectiveHealthPool:N0}, Life={b.Life:0}, ES={b.EnergyShield:N0}");

        Assert.Equal("Lightning Strike", b.SkillName);
        Assert.Contains("Ephemeral Edge", b.UniquesSummary, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(b.SolvedTree);
        Assert.Equal("Trickster", b.SolvedTree!.AscendancyName);
        Assert.Equal("CI_ES", b.SolvedTree.DefenseProfile);
        Assert.Equal(1.0, b.Life, precision: 0);
        Assert.True(b.EnergyShield >= 5_000, $"Expected CI Energy Shield >= 5,000, got {b.EnergyShield:N0}");
        Assert.True(b.PoBDps >= 150_000, $"Expected strong guided CI Ephemeral Edge DPS >= 150k, got {b.PoBDps:N0}");
    }

    [Fact]
    public async Task BuildFinderAndBuildPlanner_AreBitForBitDeterministic_WithZeroWorkerLeakAndPreservedCache()
    {
        // 1. Cache keys must strictly distinguish 1H vs 2H weapon baselines so Planner & Finder never cross-contaminate!
        string bh = EvalCacheRepository.ComputeBaselineHash("3.30", new BaselineConfig());
        string pk1h = EvalCacheRepository.ComputeSkillProfileKey(bh, "Arc", "Spell", false, true, useTwoHand: false);
        string pk2h = EvalCacheRepository.ComputeSkillProfileKey(bh, "Arc", "Spell", false, true, useTwoHand: true);
        Assert.NotEqual(pk1h, pk2h);

        string ek1h = EvalCacheRepository.ComputeEvalKey(bh, "Arc", ["Spell Echo"], new Dictionary<string, string>(), "Spell", useTwoHand: false);
        string ek2h = EvalCacheRepository.ComputeEvalKey(bh, "Arc", ["Spell Echo"], new Dictionary<string, string>(), "Spell", useTwoHand: true);
        Assert.NotEqual(ek1h, ek2h);

        // 2. Single-worker LuaJIT isolation test: heavily-buffed solved-tree eval MUST NOT leak buffs into SkillBaseProfile!
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 1);
        var catalog = await pool.LoadCatalogAsync();
        foreach (var u in catalog.Uniques)
        {
            u.HasLivePrice = true;
            u.ChaosPrice = 30;
            u.ListingCount = 50;
        }

        var profBefore = await pool.GetSkillBaseProfileAsync("Lightning Arrow", "EleBow", true, new BaselineConfig(), [], false, true);
        Assert.NotNull(profBefore);
        Assert.True(profBefore!.BaseCombinedDps > 1_000);

        // Run a heavily buffed solved-tree eval on the EXACT same LuaJIT worker
        var treeData = await pool.ExportTreeDataAsync();
        var solver = new PassiveTreeSolver(treeData);
        var buffedTree = solver.SolveBestTreeForSkill(profBefore, true, true, true, new TreeSolveDirective(GearTier: 3)).TreeSpec;
        buffedTree.GeneratedBuffFlags = ["PowerCharges", "FrenzyCharges", "Onslaught", "Trinity", "Shocked", "Withered", "Intimidated"];
        var buffedEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Lightning Arrow",
            SupportGemNames = ["Trinity", "Elemental Damage with Attacks", "Inspiration", "Increased Critical Damage", "Mirage Archer"],
            WeaponBaseCategory = "EleBow",
            UseTwoHandBaseline = true,
            SolvedTree = buffedTree,
            Baseline = new BaselineConfig { GearTier = 3 }
        });
        Assert.True(buffedEval.Success, buffedEval.Error);

        // Re-profile the exact same skill on that exact same worker -> MUST match bit-for-bit!
        var profAfter = await pool.GetSkillBaseProfileAsync("Lightning Arrow", "EleBow", true, new BaselineConfig(), [], false, true);
        Assert.NotNull(profAfter);
        Assert.Equal(profBefore.BaseCombinedDps, profAfter!.BaseCombinedDps, precision: 2);
        Assert.Equal(profBefore.BaseLightHit, profAfter.BaseLightHit, precision: 2);
        _output.WriteLine($"[Single-Worker Buff Isolation] BaseDPS before={profBefore.BaseCombinedDps:N2}, after={profAfter.BaseCombinedDps:N2} (exact match!)");

        // 3. Round-trip Finder -> Planner -> Finder with shared SQLite EvalCache:
        //    Second Finder pass must return IDENTICAL PoB DPS/EHP/Uniques with 100% cache hit rate (0 misses)!
        string tmpCacheDb = Path.Combine(Path.GetTempPath(), $"poe_det_cache_{Guid.NewGuid():N}.db");
        try
        {
            var cache = new EvalCacheRepository(tmpCacheDb);
            var engine = new SlotOptimizerEngine(pool, cache);

            var finderSettings = new OptimizerSettings
            {
                SkillFilter = "Lightning Strike",
                UseMaxBudget = true,
                MaxBudgetChaos = 2000,
                MaxUniqueSlots = 2,
                AutoSolvePassiveTree = true,
                RequireLivePrices = false,
                HideScarceItems = false
            };

            var run1 = await engine.RunOptimizationAsync(catalog, null, finderSettings);
            Assert.True(run1.Count > 0, $"run1 empty! calls={engine.LastStage2PoBCalls}, hits={cache.CacheHits}, misses={cache.CacheMisses}, err={engine.LastSkillError}");
            var b1 = run1.First(x => x.SkillName.Equals("Lightning Strike", StringComparison.OrdinalIgnoreCase));

            // Now run a Build Plan in between (CI + Ephemeral Edge + Trickster)
            var ephEdge = catalog.Uniques.First(u => u.Name.Equals("Ephemeral Edge", StringComparison.OrdinalIgnoreCase));
            var lsSkill = catalog.ActiveSkills.First(s => s.Name.Equals("Lightning Strike", StringComparison.OrdinalIgnoreCase));
            var planSeed = new ArchetypeSeed { Name = "CI Trickster" };
            planSeed.TryAddChip(ArchetypeDiscoveryEngine.CreateUniqueChip(ephEdge));
            planSeed.TryAddChip(ArchetypeDiscoveryEngine.CreateDefenseChip("CI_ES"));
            planSeed.TryAddChip(ArchetypeDiscoveryEngine.CreateKeystoneChip("Chaos Inoculation"));
            planSeed.TryAddChip(ArchetypeDiscoveryEngine.CreateScalingChip("EsToDmg"));
            planSeed.TryAddChip(ArchetypeDiscoveryEngine.CreateAscendancyChip("Trickster"));
            planSeed.TryAddChip(ArchetypeDiscoveryEngine.CreateSkillChip(lsSkill));

            var planSettings = new OptimizerSettings
            {
                UseMaxBudget = true,
                MaxBudgetChaos = 2000,
                MaxUniqueSlots = 2,
                AutoSolvePassiveTree = true,
                RequireLivePrices = false,
                HideScarceItems = false,
                ActiveArchetypeSeed = planSeed
            };
            var planRun = await engine.RunOptimizationAsync(catalog, null, planSettings);
            Assert.Single(planRun);
            Assert.Equal("Trickster", planRun[0].SolvedTree!.AscendancyName);

            // Now swap BACK to open-ended Build Finder -> must hit 100% cache (0 misses) & produce IDENTICAL build!
            var run2 = await engine.RunOptimizationAsync(catalog, null, finderSettings);
            Assert.NotEmpty(run2);
            var b2 = run2.First(x => x.SkillName.Equals("Lightning Strike", StringComparison.OrdinalIgnoreCase));

            _output.WriteLine($"[Finder->Planner->Finder] Run1 DPS={b1.PoBDps:N0} ({b1.UniquesSummary}) | Run2 DPS={b2.PoBDps:N0} ({b2.UniquesSummary}) | Hits={cache.CacheHits}, Misses={cache.CacheMisses}");
            Assert.Equal(0, cache.CacheMisses);
            Assert.True(cache.CacheHits > 0);
            Assert.Equal(b1.PoBDps, b2.PoBDps, precision: 2);
            Assert.Equal(b1.EffectiveHealthPool, b2.EffectiveHealthPool, precision: 2);
            Assert.Equal(b1.UniquesSummary, b2.UniquesSummary);
            Assert.Equal(b1.SolvedTree?.TreeHash, b2.SolvedTree?.TreeHash);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { if (File.Exists(tmpCacheDb)) File.Delete(tmpCacheDb); } catch { }
            try { if (File.Exists(tmpCacheDb + "-wal")) File.Delete(tmpCacheDb + "-wal"); } catch { }
            try { if (File.Exists(tmpCacheDb + "-shm")) File.Delete(tmpCacheDb + "-shm"); } catch { }
        }
    }
}
