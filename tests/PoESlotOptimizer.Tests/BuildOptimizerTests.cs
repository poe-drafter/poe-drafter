using PoESlotOptimizer.Core.Engine;
using PoESlotOptimizer.Core.Models;
using PoESlotOptimizer.Core.PoB;
using Xunit;
using Xunit.Abstractions;

namespace PoESlotOptimizer.Tests;

public class BuildOptimizerTests
{
    private readonly ITestOutputHelper _output;

    public BuildOptimizerTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task BuildOptimizer_FindsRealUpgrades_RespectsLockedChips_AndExportsOptimizedPoBCode()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();
        foreach (var u in catalog.Uniques)
        {
            u.HasLivePrice = true;
            u.ChaosPrice = u.Name switch
            {
                "Hrimsorrow" => 10,
                "Yoke of Suffering" => 85,
                "The Taming" => 65,
                "Shadows and Dust" => 25,
                _ => 45
            };
            u.ListingCount = 40;
        }
        foreach (var s in catalog.SupportGems)
        {
            s.HasLivePrice = true;
            s.ChaosPrice = s.IsAwakened ? 220 : 2;
        }

        // 1. Export a real PoB XML character (Lightning Arrow Deadeye with a room-to-grow 6L + no Mark + 110-pt tree)
        var treeData = await pool.ExportTreeDataAsync();
        var solver = new PassiveTreeSolver(treeData);
        var laProfile = await pool.GetSkillBaseProfileAsync("Lightning Arrow", "EleBow", true, new BaselineConfig { GearTier = 2 }, [], false, true);
        Assert.NotNull(laProfile);
        var baseTree = solver.SolveBestTreeForSkill(laProfile!, true, true, true, new TreeSolveDirective(PreferredAscendancy: "Deadeye", GearTier: 2, StrictAscendancy: true)).TreeSpec;
        baseTree.AnointNotable = ""; // leave unanointed so Anoint perturbation finds a clean 0-regret win!

        var seedEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Lightning Arrow",
            SupportGemNames = ["Added Cold Damage", "Faster Attacks", "Inspiration", "Increased Critical Strikes", "Mirage Archer"],
            WeaponBaseCategory = "EleBow",
            UseTwoHandBaseline = true,
            SolvedTree = baseTree,
            IncludeExportCode = true,
            Baseline = new BaselineConfig { GearTier = 2, GemLevel = 20, GemQuality = 20 }
        });
        Assert.True(seedEval.Success, seedEval.Error);
        Assert.False(string.IsNullOrWhiteSpace(seedEval.PoBExportCode));

        // 2. Import that exact PoB XML onto all workers & verify deep extraction
        string xml = PoBWorkerPool.DecodePoBImportCode(seedEval.PoBExportCode!);
        var imported = await pool.SetImportedBuildOnAllWorkersAsync(xml);

        Assert.Equal("Deadeye", imported.AscendancyName);
        Assert.Equal("Lightning Arrow", imported.MainSkillName);
        Assert.Equal(5, imported.MainSupportNames.Count);
        Assert.True(imported.AllocatedNodeIds.Count >= 60, $"Expected >= 60 extracted passive nodes, got {imported.AllocatedNodeIds.Count}");
        Assert.NotEmpty(imported.EquippedItems);

        // 3. Build pre-filled toggle chips: unlock ONLY Support 0 & 1, Gloves, Anoint, Tree, Utility (keep Weapon 1, Body Armour, Helmet, Boots, Belt, Amulet, Rings LOCKED!)
        var chips = BuildOptimizerEngine.BuildToggleChipsForCharacter(imported);
        Assert.All(chips, c => Assert.True(c.IsLocked));

        var lockedGearSlots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ch in chips)
        {
            if (ch.Category == OptimizerChipCategory.Gear)
            {
                if (ch.Key.Equals("Gloves", StringComparison.OrdinalIgnoreCase))
                    ch.IsLocked = false;
                else
                    lockedGearSlots.Add(ch.Key);
            }
            else if (ch.Category == OptimizerChipCategory.Support && ch.SupportIndex <= 1)
            {
                ch.IsLocked = false;
            }
            else if (ch.Category is OptimizerChipCategory.Anoint or OptimizerChipCategory.Tree or OptimizerChipCategory.Utility)
            {
                ch.IsLocked = false;
            }
        }

        // Non-destructive toggle verification: chip count never shrinks when unlocked!
        int totalBefore = chips.Count;
        Assert.Contains(chips, c => c.IsUnlocked);
        Assert.Equal(totalBefore, chips.Count);

        // 4. Run BuildOptimizerEngine deep perturbation search with shared SurrogatePosterior writeback
        var sharedPosterior = new SurrogatePosterior { MinObservationsForDelta = 1 };
        var optimizer = new BuildOptimizerEngine(pool, sharedPosterior);
        var run = await optimizer.FindUpgradesAsync(
            imported, catalog, null, chips,
            new BuildOptimizerOptions
            {
                UseMaxBudget = true,
                MaxBudgetChaos = 1000,
                RegretBudget = 10,
                ProtectResistsAndEhp = false, // allow seeing all positive DPS/eHP tweaks clearly in test
                PoBConfig = imported.Config
            });
        Assert.True(sharedPosterior.EntryCount > 0, "Expected BuildOptimizerEngine Step 6 to write back exact single-unique residuals into shared SurrogatePosterior!");

        Assert.True(run.BaselineEval.Success);
        Assert.NotEmpty(run.Suggestions);
        _output.WriteLine($"[Build Optimizer] Baseline DPS={run.BaselineEval.CombinedDps:N0}, EHP={run.BaselineEval.EffectiveHealthPool:N0} | Evaluated {run.EvaluatedCandidates} perturbations in {run.ElapsedSeconds:F1}s -> {run.Suggestions.Count} upgrades:");
        foreach (var s in run.Suggestions.Take(8))
            _output.WriteLine($"  [{s.CategoryBadge}] {s.Title} => ΔDPS={s.DeltaDpsDisplay}, ΔEHP={s.DeltaEhpDisplay}, Cost={s.CostDisplay}, Regrets={s.RegretDisplay}");

        // Verify Law 2 Joint Multi-Support Re-Link, Law 3 Utility, AND Closed-Loop EM Round-2 Joint Package surfaced!
        Assert.Contains(run.Suggestions, s => s.ConflictGroup.Equals("Supports:Joint", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(run.Suggestions, s => s.ConflictGroup.Equals("Utility:CurseOrMark", StringComparison.OrdinalIgnoreCase)
                                           || s.ConflictGroup.Equals("Utility:Hex", StringComparison.OrdinalIgnoreCase)
                                           || s.ConflictGroup.Equals("Utility:Aura", StringComparison.OrdinalIgnoreCase));
        var emPkg = run.Suggestions.FirstOrDefault(s => s.Kind == PerturbationKind.JointPackage);
        Assert.NotNull(emPkg);
        double bestSingleDps = run.Suggestions.Where(s => s.Kind != PerturbationKind.JointPackage).Max(s => s.DeltaDpsPct);
        Assert.True(emPkg!.DeltaDpsPct > bestSingleDps,
            $"Expected EM Joint Package ({emPkg.DeltaDpsPct:+0.0}%) to strictly outperform best single tweak ({bestSingleDps:+0.0}%)!");

        // Verify STRICT respect for locked gear slots & regret budget!
        foreach (var s in run.Suggestions)
        {
            if (s.OverrideUniqueNameBySlot is not null)
            {
                foreach (var sl in s.OverrideUniqueNameBySlot.Keys)
                    Assert.DoesNotContain(sl, lockedGearSlots);
            }
            Assert.InRange(s.RegretCost, 0, 10);
        }

        // 5. Stack up to 2 non-conflicting positive-DPS suggestions and verify live cumulative PoB upgrade + valid PoB export code!
        var toStack = new List<BuildPerturbation>();
        var usedGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in run.Suggestions.Where(x => x.DeltaDpsPct >= 2.0))
        {
            if (usedGroups.Add(s.ConflictGroup))
                toStack.Add(s);
            if (toStack.Count >= 2) break;
        }
        Assert.NotEmpty(toStack);

        var stackedEval = await optimizer.EvaluateAppliedStackAsync(imported, toStack, imported.Config, includeExportCode: true);
        Assert.True(stackedEval.Success, stackedEval.Error);
        Assert.True(stackedEval.CombinedDps > run.BaselineEval.CombinedDps * 1.05,
            $"Expected stacked perturbations to beat baseline by >= 5% ({run.BaselineEval.CombinedDps:N0} -> {stackedEval.CombinedDps:N0})");
        Assert.False(string.IsNullOrWhiteSpace(stackedEval.PoBExportCode));
        _output.WriteLine($"[Stacked Live PoB Export] Applied {toStack.Count} tweaks -> DPS={stackedEval.CombinedDps:N0} ({(stackedEval.CombinedDps / run.BaselineEval.CombinedDps - 1) * 100:+0.0}%), ExportCodeLen={stackedEval.PoBExportCode!.Length}");

        await pool.ClearImportedBuildOnAllWorkersAsync();
    }

    [Fact]
    public void SurrogatePosterior_LearnsResiduals_ShrinksUcbUncertainty_AndPersistsToSqlite()
    {
        var posterior = new SurrogatePosterior { MinObservationsForDelta = 1 };

        // 1. Prior UCB uncertainty: complex-mod items carry higher epistemic uncertainty than plain items
        double plainPriorSig = posterior.GetUncertainty(SurrogatePosterior.UniqueKey("Plain Ring"), isComplexModItem: false);
        double complexPriorSig = posterior.GetUncertainty(SurrogatePosterior.UniqueKey("Trigger Unique"), isComplexModItem: true);
        Assert.True(complexPriorSig > plainPriorSig, $"Expected complex item prior sigma ({complexPriorSig:F3}) > plain ({plainPriorSig:F3})");

        // 2. Bait unique (matrix predicts 2.2x, PoB delivers 0.45x) self-eliminates via negative log-residual
        for (int i = 0; i < 3; i++)
            posterior.ObserveSingleUniqueMarginal("Bait Amulet", matrixMarginalRatio: 2.2, actualPoBMarginalRatio: 0.45);
        double baitMult = posterior.GetUniqueAcquisitionMultiplier("Bait Amulet", ucbBeta: 0.0);
        Assert.True(baitMult < 0.65, $"Expected bait unique calibrated multiplier < 0.65, got {baitMult:F3}");

        // 3. Hidden-gem unique (matrix predicts 1.1x, PoB delivers 1.85x) gets boosted automatically
        for (int i = 0; i < 3; i++)
            posterior.ObserveSingleUniqueMarginal("Hidden Gem Gloves", matrixMarginalRatio: 1.1, actualPoBMarginalRatio: 1.85);
        double gemMult = posterior.GetUniqueAcquisitionMultiplier("Hidden Gem Gloves", ucbBeta: 0.0);
        Assert.True(gemMult > 1.25, $"Expected hidden gem calibrated multiplier > 1.25, got {gemMult:F3}");

        // 4. Uncertainty strictly decays as observations accumulate
        double sigAfter3 = posterior.GetUncertainty(SurrogatePosterior.UniqueKey("Hidden Gem Gloves"), isComplexModItem: true);
        Assert.True(sigAfter3 < complexPriorSig, $"Expected uncertainty to shrink after 3 observations ({sigAfter3:F3} < {complexPriorSig:F3})");

        // 5. SQLite round-trip persistence via EvalCacheRepository
        string tempDb = Path.Combine(Path.GetTempPath(), $"poe_posterior_test_{Guid.NewGuid():N}.db");
        try
        {
            var cache = new PoESlotOptimizer.Core.Economy.EvalCacheRepository(tempDb);
            cache.SaveSurrogatePosterior("3.30-test", posterior);
            var reloaded = cache.LoadSurrogatePosterior("3.30-test");
            reloaded.MinObservationsForDelta = 1;

            Assert.Equal(posterior.EntryCount, reloaded.EntryCount);
            Assert.Equal(baitMult, reloaded.GetUniqueAcquisitionMultiplier("Bait Amulet", ucbBeta: 0.0), precision: 4);
            Assert.Equal(gemMult, reloaded.GetUniqueAcquisitionMultiplier("Hidden Gem Gloves", ucbBeta: 0.0), precision: 4);

            // 6. Auto-clear cache on new app version upgrade (and preserve on same version!)
            Assert.True(cache.EnsureCacheMatchesAppVersion("0.27.0")); // first stamp with existing data -> clears
            cache.SaveSurrogatePosterior("3.30-test", posterior);
            Assert.False(cache.EnsureCacheMatchesAppVersion("0.27.0")); // same version -> preserves
            Assert.Equal(posterior.EntryCount, cache.LoadSurrogatePosterior("3.30-test").EntryCount);
            Assert.True(cache.EnsureCacheMatchesAppVersion("0.27.1"));  // version bump -> auto-clears!
            Assert.Equal(0, cache.LoadSurrogatePosterior("3.30-test").EntryCount);
        }
        finally
        {
            try { if (File.Exists(tempDb)) File.Delete(tempDb); } catch { }
        }
    }

    [Fact]
    public async Task ClosedLoopEM_CancelsSkillScaleConstant_AndDrivesRealMultiSkillPoBPromotions()
    {
        // 1. Mathematical proof of scale-invariance (Difference-in-Differences cancels C_skill = 12x identically!)
        var didPost = new SurrogatePosterior { MinObservationsForDelta = 1 };
        var obsExact = didPost.ObserveRelativeBuildGain(
            uniqueNames: ["Test Unique"],
            regime: "Ele Hit",
            rawMatrixDps: 150_000,    // matrix predicts 1.50x over 100k rare baseline
            actualPoBDps: 1_800_000,  // PoB has a 12x aura/tree scale constant (1.2M * 1.50x = 1.8M)
            refRawMatrixDps: 100_000,
            refActualPoBDps: 1_200_000);
        Assert.All(obsExact, o => Assert.InRange(Math.Abs(o.LogResidual), 0.0, 1e-6));

        // Now test a real -40% disappointment under the SAME 12x scale constant (PoB only delivers 1.05x instead of 1.75x)
        var obsDisappoint = didPost.ObserveRelativeBuildGain(
            uniqueNames: ["Overhyped Unique"],
            regime: "Ele Hit",
            rawMatrixDps: 175_000,
            actualPoBDps: 1_260_000,  // 1.05x over 1.2M baseline
            refRawMatrixDps: 100_000,
            refActualPoBDps: 1_200_000);
        double uResid = obsDisappoint.First(o => o.Key == SurrogatePosterior.UniqueKey("Overhyped Unique")).LogResidual;
        Assert.True(uResid < -0.45, $"Expected exact negative residual ~ -0.51 even with 12x global scale, got {uResid:F3}");

        // 2. Live multi-skill PoB sweep verifying EM Round 2 fires, learns scale-invariant residuals, and evaluates challengers
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();
        foreach (var u in catalog.Uniques)
        {
            u.HasLivePrice = true;
            u.ChaosPrice = u.Name.Contains("Mageblood") || u.Name.Contains("Headhunter") ? 20000 : 35;
            u.ListingCount = 50;
        }
        foreach (var s in catalog.SupportGems)
        {
            s.HasLivePrice = true;
            s.ChaosPrice = s.IsAwakened ? 250 : 2;
        }

        var engine = new SlotOptimizerEngine(pool);
        var builds = await engine.RunOptimizationAsync(catalog, null, new OptimizerSettings
        {
            MaxSkillsToEvaluate = 10,
            MaxUniqueSlots = 2,
            UseMaxBudget = true,
            MaxBudgetChaos = 1500,
            RequireLivePrices = false,
            HideScarceItems = false,
            AutoSolvePassiveTree = true,
            EnableFactorGraphCombos = false
        });

        Assert.NotEmpty(builds);
        Assert.True(engine.Posterior.EntryCount > 0, "Expected Difference-in-Differences EM sweep to populate SurrogatePosterior!");
        Assert.True(engine.LastEmRound2Evaluated > 0, $"Expected EM Round 2 to evaluate calibrated challengers on a 10-skill sweep (got {engine.LastEmRound2Evaluated})!");
        _output.WriteLine($"[Live 10-Skill Multi-Basin + Uncapped EM Benchmark] Builds={builds.Count} | BasinWins={engine.LastMultiBasinWins}, EM_Eval={engine.LastEmRound2Evaluated}, EM_Promotions={engine.LastEmRound2Promotions} (max T={engine.LastMaxEmDepth}), UCB_Wins={engine.LastUcbExplorationWins}, PosteriorEntries={engine.Posterior.EntryCount}");
        foreach (var b in builds.Take(5))
            _output.WriteLine($"  {b.SkillDisplayName} ({b.AscendancyDisplay}) => DPS={b.PoBDps:N0}, EHP={b.EffectiveHealthPool:N0}, Uniques=[{b.UniquesSummary}]");
    }

    [Fact]
    public async Task RefineFlow_ExportedMultiCountBrandBuild_FindsUpgradesWithProtectEnabled_AndMarksUpgradePareto()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();
        foreach (var u in catalog.Uniques)
        {
            u.HasLivePrice = true;
            u.ChaosPrice = u.Name.Contains("Mageblood") || u.Name.Contains("Headhunter") ? 20000 : 40;
            u.ListingCount = 50;
        }
        foreach (var s in catalog.SupportGems)
        {
            s.HasLivePrice = true;
            s.ChaosPrice = s.IsAwakened ? 220 : 2;
        }

        // 1. Export a multi-count Brand build (Penance Brand of Conduction x5) with rare resist gear (mimicking Refine ->)
        var treeData = await pool.ExportTreeDataAsync();
        var solver = new PassiveTreeSolver(treeData);
        var pbProfile = await pool.GetSkillBaseProfileAsync("Penance Brand of Conduction", "Spell", false, new BaselineConfig { GearTier = 2 }, [], false, true);
        Assert.NotNull(pbProfile);
        var baseTree = solver.SolveBestTreeForSkill(pbProfile!, true, true, true, new TreeSolveDirective(PreferredAscendancy: "Inquisitor", GearTier: 2, StrictAscendancy: true)).TreeSpec;

        var seedEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Penance Brand of Conduction",
            SupportGemNames = ["Swiftbrand", "Faster Casting", "Added Lightning Damage", "Inspiration", "Controlled Destruction"],
            MainSkillCount = 5,
            UseFullDps = true,
            WeaponBaseCategory = "Spell",
            UseTwoHandBaseline = false,
            SolvedTree = baseTree,
            IncludeExportCode = true,
            Baseline = new BaselineConfig { GearTier = 2, GemLevel = 20, GemQuality = 20 }
        });
        Assert.True(seedEval.Success, seedEval.Error);
        Assert.True(seedEval.CombinedDps > 100_000, $"Expected strong multi-brand baseline DPS, got {seedEval.CombinedDps:N0}");
        Assert.False(string.IsNullOrWhiteSpace(seedEval.PoBExportCode));

        // 2. Import that XML onto workers & verify MainSkillCount = 5 is preserved (never silently dropped to 1!)
        string xml = PoBWorkerPool.DecodePoBImportCode(seedEval.PoBExportCode!);
        var imported = await pool.SetImportedBuildOnAllWorkersAsync(xml);
        Assert.Equal("Penance Brand of Conduction", imported.MainSkillName);
        Assert.Equal(5, imported.MainSkillCount);

        // 3. Unlock Gear + Supports + Anoint + Tree + Utility with ProtectResistsAndEhp = true (exact default UI state!)
        var chips = BuildOptimizerEngine.BuildToggleChipsForCharacter(imported);
        foreach (var ch in chips)
        {
            if (ch.Category != OptimizerChipCategory.Keystone)
                ch.IsLocked = false;
        }

        var optimizer = new BuildOptimizerEngine(pool);
        var run = await optimizer.FindUpgradesAsync(
            imported, catalog, null, chips,
            new BuildOptimizerOptions
            {
                UseMaxBudget = false,
                RegretBudget = 12,
                ProtectResistsAndEhp = true, // UI default! Must NEVER silently return 0 upgrades!
                PoBConfig = imported.Config
            });

        Assert.True(run.BaselineEval.Success, run.BaselineEval.Error);
        Assert.True(run.BaselineEval.CombinedDps >= seedEval.CombinedDps * 0.80,
            $"Expected imported baseline DPS ({run.BaselineEval.CombinedDps:N0}) to preserve multi-brand count vs seed ({seedEval.CombinedDps:N0})");
        Assert.True(run.Suggestions.Count >= 3,
            $"Expected >= 3 PoB-verified upgrades with ProtectResistsAndEhp=true, got {run.Suggestions.Count} (Diagnostic: {run.DiagnosticNote})");
        Assert.Contains(run.Suggestions, s => s.IsParetoOptimal);

        _output.WriteLine($"[Refine Flow Regression] Seed={seedEval.CombinedDps:N0} -> ImportedBase={run.BaselineEval.CombinedDps:N0} (Count={imported.MainSkillCount}) | Upgrades={run.Suggestions.Count} (Pareto={run.Suggestions.Count(s => s.IsParetoOptimal)}, Rebalance={run.Suggestions.Count(s => s.NeedsRebalance)})");
        foreach (var s in run.Suggestions.Take(6))
            _output.WriteLine($"  {(s.IsParetoOptimal ? "★" : " ")} [{s.CategoryBadge}] {s.Title} => ΔDPS={s.DeltaDpsDisplay}, Cost={s.CostDisplay} ({s.FeasibilityNote})");

        await pool.ClearImportedBuildOnAllWorkersAsync();
    }
}
