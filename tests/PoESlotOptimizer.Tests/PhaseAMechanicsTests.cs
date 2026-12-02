using System.IO;
using PoESlotOptimizer.Core.Economy;
using PoESlotOptimizer.Core.Engine;
using PoESlotOptimizer.Core.Models;
using PoESlotOptimizer.Core.PoB;
using Xunit;
using Xunit.Abstractions;

namespace PoESlotOptimizer.Tests;

public sealed class PhaseAMechanicsTests
{
    private readonly ITestOutputHelper _output;

    public PhaseAMechanicsTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void BuildFeelEvaluator_BrandsAndMovementSpeed_ScoreAccurately()
    {
        var penanceSkill = new ActiveSkillInfo
        {
            Name = "Penance Brand of Conduction",
            IsSpell = true,
            IsArea = true,
            Tags = ["Spell", "Area", "Lightning", "Brand"]
        };

        // Previously Penance Brand of Conduction scored 26 Clear because single-pulse AoE is ~1.6m!
        // Now with 5 active brands + 3.0m attachment range + Auto Brand Recall + Runebinder, it must score >= 60!
        var brandEv = new PoBEvalResult
        {
            Success = true,
            CombinedDps = 5_000_000,
            AreaOfEffectRadius = 1.6,
            ActiveBrandLimit = 5,
            BrandAttachmentRange = 3.0,
            MovementSpeedMod = 1.55,
            Speed = 2.5
        };
        var brandTree = new SolvedTreeSpec
        {
            AscendancyName = "Inquisitor",
            AllocatedKeystones = ["Runebinder"]
        };
        var autoRecall = new List<SecondarySkillGroupRequest>
        {
            new() { SkillGemName = "Brand Recall", SupportGemNames = ["Automation", "Second Wind"], Slot = "Helmet" }
        };

        var feelBrand = BuildFeelEvaluator.Evaluate(
            penanceSkill, brandEv, ["Spell Echo", "Lightning Penetration", "Concentrated Effect", "Added Lightning Damage", "Elemental Focus"],
            autoRecall, Array.Empty<UniqueItemInfo>(), brandTree, isOneButton: true, sustainUptime: 0.95, comboLabel: "Auto Brand Recall");

        _output.WriteLine($"Penance Brand of Conduction (Auto Recall, +55% MS): Clear={feelBrand.ClearScore}, Ease={feelBrand.EaseScore} | {feelBrand.ClearBreakdown}");
        Assert.True(feelBrand.ClearScore >= 60.0, $"Expected Brand clear >= 60, got {feelBrand.ClearScore} ({feelBrand.ClearBreakdown})");
        Assert.Contains("brand", feelBrand.ClearBreakdown, StringComparison.OrdinalIgnoreCase);

        // Movement speed must strictly improve Clear score for the same skill/AoE!
        var baseArc = new ActiveSkillInfo { Name = "Arc", IsSpell = true, Tags = ["Spell", "Lightning"] };
        var slowEv = new PoBEvalResult { Success = true, CombinedDps = 1_000_000, ChainCount = 3, Speed = 3.0, MovementSpeedMod = 1.05 };
        var fastEv = new PoBEvalResult { Success = true, CombinedDps = 1_000_000, ChainCount = 3, Speed = 3.0, MovementSpeedMod = 1.95 };

        var slowFeel = BuildFeelEvaluator.Evaluate(baseArc, slowEv, ["Spell Echo"], [], [], null, true, 1.0);
        var fastFeel = BuildFeelEvaluator.Evaluate(baseArc, fastEv, ["Spell Echo"], [], [], null, true, 1.0);
        _output.WriteLine($"Arc +5% MS: Clear={slowFeel.ClearScore} ({slowFeel.ClearBreakdown}) vs +95% MS: Clear={fastFeel.ClearScore} ({fastFeel.ClearBreakdown})");
        Assert.True(fastFeel.ClearScore > slowFeel.ClearScore + 10.0, $"Expected +95% MS clear ({fastFeel.ClearScore}) >> +5% MS clear ({slowFeel.ClearScore})");
        Assert.Contains("MS", fastFeel.ClearBreakdown);
    }

    [Fact]
    public void EhpRecoverySustain_DistinguishesHealthyThinAndNetDegen()
    {
        var healthy = new PoBEvalResult
        {
            Success = true,
            Life = 4500,
            LifeUnreserved = 4500,
            NetLifeRegen = 400,
            LifeLeechGainRate = 500,
            BlockChance = 50,
            LifeOnBlock = 150
        };
        var (recH, scH, degenH, sumH) = SlotOptimizerEngine.ComputeEhpRecoverySustain(healthy);
        _output.WriteLine($"Healthy build: {sumH} (score={scH:F2})");
        Assert.False(degenH);
        Assert.True(recH >= 15.0 && scH >= 0.99);

        var thin = new PoBEvalResult
        {
            Success = true,
            Life = 4500,
            LifeUnreserved = 4500,
            NetLifeRegen = 60,
            LifeLeechGainRate = 0
        };
        var (recT, scT, degenT, sumT) = SlotOptimizerEngine.ComputeEhpRecoverySustain(thin);
        _output.WriteLine($"Thin recovery build: {sumT} (score={scT:F2})");
        Assert.False(degenT);
        Assert.True(recT < 3.5 && scT < 0.75);

        var degen = new PoBEvalResult
        {
            Success = true,
            Life = 4500,
            LifeUnreserved = 4500,
            NetLifeRegen = -420,
            LifeLeechGainRate = 0
        };
        var (recD, scD, degenD, sumD) = SlotOptimizerEngine.ComputeEhpRecoverySustain(degen);
        _output.WriteLine($"Net degen build: {sumD} (score={scD:F2})");
        Assert.True(degenD);
        Assert.True(recD < 0 && scD <= 0.40);
    }

    [Fact]
    public async Task LivePoB_WeaponTopologies_DualWield2HShieldAndGlancingBlowsGuard()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();
        var engine = new SlotOptimizerEngine(pool);

        // 1. Direct PoB verification: Dual Wield vs 1H + Shield vs 2H + MovementSpeed/Block telemetry
        var dwEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Dual Strike",
            SupportGemNames = ["Multistrike", "Melee Physical Damage", "Brutality", "Impale", "Ruthless"],
            WeaponBaseCategory = "Claw",
            UseTwoHandBaseline = false,
            OffhandMode = "DualWield",
            Baseline = new BaselineConfig { GearTier = 2 }
        });
        _output.WriteLine($"Dual Strike (DualWield): ok={dwEval.Success}, DPS={dwEval.CombinedDps:N0}, MS={dwEval.MovementSpeedMod:F2}x, Block={dwEval.BlockChance:0}%");
        Assert.True(dwEval.Success && dwEval.CombinedDps > 50_000, $"Dual Strike DW failed: {dwEval.CombinedDps}");
        Assert.True(dwEval.MovementSpeedMod >= 1.20, $"Expected MovementSpeedMod >= 1.20 (from boots), got {dwEval.MovementSpeedMod}");

        // 2. Full optimizer run on Dual Strike + Lightning Arrow + Boneshatter + Penance Brand of Conduction
        var settings = new OptimizerSettings
        {
            MaxUniqueSlots = 2,
            BuildAccuracy = true,
            BuildClear = true,
            BuildEhp = true,
            RequireLivePrices = false,
            SkillFilter = "Dual Strike"
        };
        var dsBuilds = await engine.RunOptimizationAsync(catalog, null, settings);
        var ds = Assert.Single(dsBuilds, b => b.SkillName.Equals("Dual Strike", StringComparison.OrdinalIgnoreCase));
        _output.WriteLine($"Optimized Dual Strike: {ds.WeaponTopologyLabel} | PoB={ds.PoBDps:N0} | EHP={ds.EffectiveHealthPool:N0} | MS={ds.MovementSpeedPct:+0;-0;0}% | Rec={ds.EhpRecoveryPctPerSec:F1}%/s | KS=[{string.Join(", ", ds.SolvedTree?.AllocatedKeystones ?? [])}] | Auras=[{string.Join(", ", ds.SolvedTree?.AuraGemNames ?? [])}]");
        Assert.Equal("Dual Wield", ds.WeaponTopologyLabel);
        Assert.DoesNotContain("Glancing Blows", ds.SolvedTree?.AllocatedKeystones ?? []);
        Assert.DoesNotContain("Tempest Shield", ds.SolvedTree?.AuraGemNames ?? []);
        Assert.Contains(ds.Slots, s => s.Slot == "Weapon 2");

        // Lightning Arrow (EleBow) must NEVER allocate Glancing Blows or Tempest Shield!
        settings.SkillFilter = "Lightning Arrow";
        var laBuilds = await engine.RunOptimizationAsync(catalog, null, settings);
        var la = Assert.Single(laBuilds, b => b.SkillName.Equals("Lightning Arrow", StringComparison.OrdinalIgnoreCase));
        _output.WriteLine($"Optimized Lightning Arrow: {la.WeaponTopologyLabel} | PoB={la.PoBDps:N0} | EHP={la.EffectiveHealthPool:N0} | MS={la.MovementSpeedPct:+0;-0;0}% | Rec={la.EhpRecoveryPctPerSec:F1}%/s | KS=[{string.Join(", ", la.SolvedTree?.AllocatedKeystones ?? [])}]");
        Assert.Equal("Bow + Quiver", la.WeaponTopologyLabel);
        Assert.DoesNotContain("Glancing Blows", la.SolvedTree?.AllocatedKeystones ?? []);
        Assert.DoesNotContain("Tempest Shield", la.SolvedTree?.AuraGemNames ?? []);

        // Penance Brand of Conduction must have realistic Clear >= 55 (not 26!) and show Weapon 2 cleanly!
        settings.SkillFilter = "Penance Brand of Conduction";
        var pbBuilds = await engine.RunOptimizationAsync(catalog, null, settings);
        var pb = Assert.Single(pbBuilds);
        _output.WriteLine($"Optimized Penance Brand of Conduction: {pb.WeaponTopologyLabel} | PoB={pb.PoBDps:N0} | Clear={pb.ClearScore} ({pb.ClearBreakdown}) | Rec={pb.EhpRecoveryPctPerSec:F1}%/s | MS={pb.MovementSpeedPct:+0;-0;0}%");
        Assert.True(pb.ClearScore >= 55.0, $"Expected Penance Brand of Conduction Clear >= 55, got {pb.ClearScore} ({pb.ClearBreakdown})");
    }

    [Fact]
    public void EvalCacheRepository_SmartUpgradePreservesValidPoBEvalsOnAppOnlyBump()
    {
        string tmpDb = Path.Combine(Path.GetTempPath(), $"poe_smart_cache_{Guid.NewGuid():N}.db");
        try
        {
            var repo = new EvalCacheRepository(tmpDb);
            repo.EnsureCacheMatchesAppVersion("0.29.0");
            repo.PutEval("test_eval_key", new PoBEvalResult { Success = true, CombinedDps = 123_456 });
            repo.FlushPendingWrites();
            repo.SaveLastBuilds([new EvaluatedBuild { SkillName = "Arc", PoBDps = 123_456 }], "v0.29.0 run");

            // Same PhysicsSchemaVersion, new AppVersion ("0.29.1"): MUST clear last_run_cache, MUST preserve eval_cache!
            var repo2 = new EvalCacheRepository(tmpDb);
            bool cleared = repo2.EnsureCacheMatchesAppVersion("0.29.1");
            Assert.True(cleared);
            Assert.Null(repo2.LoadLastBuilds());
            Assert.True(repo2.TryGetEval("test_eval_key", out var preserved) && preserved is not null && preserved.CombinedDps == 123_456);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(tmpDb)) File.Delete(tmpDb);
        }
    }
}
