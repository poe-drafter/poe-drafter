using PoESlotOptimizer.Core.Engine;
using PoESlotOptimizer.Core.Models;
using PoESlotOptimizer.Core.PoB;
using Xunit;
using Xunit.Abstractions;

namespace PoESlotOptimizer.Tests;

public sealed class MathematicalAlignmentTests
{
    private readonly ITestOutputHelper _output;

    public MathematicalAlignmentTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task EvalContextState_WeaponSwitchUnlocksSwordPassivesAndCloseCombat()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var treeData = await pool.ExportTreeDataAsync();
        Assert.NotNull(treeData);
        var modTable = await pool.ExportModFeaturesAsync();
        Assert.NotNull(modTable);

        var lsProfile = await pool.GetSkillBaseProfileAsync(
            "Lightning Strike", "Claw", false, new BaselineConfig { GearTier = 3 }, [], false, true);
        Assert.NotNull(lsProfile);

        var clawCtx = EvalContextState.FromSkillAndTopology(lsProfile!, "Claw", false, "Shield");
        var swordCtx = EvalContextState.FromSkillAndTopology(lsProfile!, "One Handed Sword", false, "Shield");

        // 1. Live PoB AllowedWeaponTypes on supports: Close Combat requires Sword or Axe (forbidden on Claw!)
        var clawDomain = modTable!.BuildSkillDomain(lsProfile!, gearTier: 3, context: clawCtx);
        var swordDomain = modTable.BuildSkillDomain(lsProfile!, gearTier: 3, context: swordCtx);

        Assert.False(clawDomain.IsSupportCompatibleWithWeapon("Close Combat"),
            "Close Combat must NOT be compatible when equipped weapon is Claw!");
        Assert.True(swordDomain.IsSupportCompatibleWithWeapon("Close Combat"),
            "Close Combat MUST unlock dynamically when equipped weapon switches to One Handed Sword!");
        Assert.True(clawDomain.IsSupportCompatibleWithWeapon("Nightblade"),
            "Nightblade must remain compatible on Claw!");
        Assert.False(swordDomain.IsSupportCompatibleWithWeapon("Nightblade"),
            "Nightblade must be gated off on One Handed Sword!");

        // 2. PassiveTreeSolver re-projects all 1,450 nodes under live EvalContextState:
        //    Switching from Claw -> One Handed Sword activates Sword notables and zeroes Claw notables!
        var solver = new PassiveTreeSolver(treeData!);
        var clawTrickster = solver.SolveBestTreeForSkill(lsProfile!, true, true, true, new TreeSolveDirective(PreferredAscendancy: "Trickster", StrictAscendancy: true, GearTier: 3), context: clawCtx);
        var swordTrickster = solver.SolveBestTreeForSkill(lsProfile!, true, true, true, new TreeSolveDirective(PreferredAscendancy: "Trickster", StrictAscendancy: true, GearTier: 3), context: swordCtx);
        var swordPathfinder = solver.SolveBestTreeForSkill(lsProfile!, true, true, true, new TreeSolveDirective(PreferredAscendancy: "Pathfinder", StrictAscendancy: true, GearTier: 3), context: swordCtx);

        var nodeById = treeData!.Nodes.ToDictionary(n => n.Id);
        var swordPfNames = swordPathfinder.TreeSpec.NodeIds.Where(nodeById.ContainsKey).Select(id => nodeById[id].Name).ToList();
        var clawTrNames = clawTrickster.TreeSpec.NodeIds.Where(nodeById.ContainsKey).Select(id => nodeById[id].Name).ToList();
        var swordTrNames = swordTrickster.TreeSpec.NodeIds.Where(nodeById.ContainsKey).Select(id => nodeById[id].Name).ToList();

        int swordAllocOnSwordPf = swordPfNames.Count(n => n.Contains("Blade", StringComparison.OrdinalIgnoreCase) || n.Contains("Sword", StringComparison.OrdinalIgnoreCase));
        int clawAllocOnSwordPf = swordPfNames.Count(n => n.Contains("Claw", StringComparison.OrdinalIgnoreCase));
        int clawAllocOnSwordTr = swordTrNames.Count(n => n.Contains("Claw", StringComparison.OrdinalIgnoreCase));
        int clawAllocOnClawTr = clawTrNames.Count(n => n.Contains("Claw", StringComparison.OrdinalIgnoreCase) || n.Equals("Soul Raker", StringComparison.OrdinalIgnoreCase));

        _output.WriteLine($"Trickster (ClawCtx):   Claw nodes={clawAllocOnClawTr}, TotalNodes={clawTrickster.TreeSpec.NodeIds.Count}");
        _output.WriteLine($"Trickster (SwordCtx):  Claw nodes={clawAllocOnSwordTr}, TotalNodes={swordTrickster.TreeSpec.NodeIds.Count}");
        _output.WriteLine($"Pathfinder (SwordCtx): Sword/Blade nodes={swordAllocOnSwordPf}, Claw nodes={clawAllocOnSwordPf}");

        Assert.Equal(0, clawAllocOnSwordPf);
        Assert.Equal(0, clawAllocOnSwordTr);
        Assert.True(swordAllocOnSwordPf >= 1, $"Expected Sword-context Pathfinder tree to allocate Sword/Blade notables, got: {string.Join(", ", swordPfNames.Where(n => n.Length > 0).Take(25))}");
        Assert.True(clawAllocOnClawTr >= 1, $"Expected Claw-context Trickster tree to allocate Claw notables, got: {string.Join(", ", clawTrNames.Where(n => n.Length > 0).Take(25))}");
    }

    [Fact]
    public async Task ModCompiler_LogMoreCritAndExcludedConditions_AreMultiplicativeAndAccurate()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 1);
        var modTable = await pool.ExportModFeaturesAsync();
        Assert.NotNull(modTable);

        var arcProfile = await pool.GetSkillBaseProfileAsync(
            "Arc", "Spell", false, new BaselineConfig { GearTier = 3 }, [], false, true);
        Assert.NotNull(arcProfile);

        var domain = modTable!.BuildSkillDomain(arcProfile!, gearTier: 3);

        // 1. Controlled Destruction (80% LESS Critical Strike Chance) must live in LogMoreCrit (~ln(0.2) = -1.609), NOT additive IncCrit!
        Assert.True(domain.SupportFeatures.TryGetValue("Controlled Destruction", out var cdVec),
            "Controlled Destruction must exist in Arc's ModFeatureDomain!");
        _output.WriteLine($"Controlled Destruction: LogMoreCrit={cdVec.LogMoreCrit:F3}, IncCrit={cdVec.IncCrit:F1}, LogMoreHitGeneric={cdVec.LogMoreHitGeneric:F3}");
        Assert.True(cdVec.LogMoreCrit < -1.50f && cdVec.LogMoreCrit > -1.75f,
            $"Expected Controlled Destruction LogMoreCrit ~= ln(0.2) = -1.609, got {cdVec.LogMoreCrit:F3}");

        // Verify EvaluateVector actually multiplies crit by exp(LogMoreCrit) even with +350% inc crit!
        var baseCfg = new BaselineConfig { GearTier = 3 };
        var highCritNoCd = new ModFeatureVec { IncCrit = 3.50f, CritMulti = 2.00f };
        var highCritWithCd = highCritNoCd;
        highCritWithCd.LogMoreCrit = cdVec.LogMoreCrit;

        double dpsNoCd = MatrixBuildScreener.EvaluateVector(arcProfile!, in highCritNoCd, baseCfg, uniqueSlotsUsed: 0, slotTaxPct: 0.0).TotalDps;
        double dpsWithCd = MatrixBuildScreener.EvaluateVector(arcProfile!, in highCritWithCd, baseCfg, uniqueSlotsUsed: 0, slotTaxPct: 0.0).TotalDps;
        _output.WriteLine($"Arc (+350% inc crit, +200% multi): NoCD={dpsNoCd:N0}, WithCD(-80% LESS crit only)={dpsWithCd:N0}");
        // At 6% base crit * 4.5 = 27% crit * 3.5x multi -> ~1.675x crit factor; with 80% less crit -> 5.4% crit -> ~1.135x crit factor (>25% drop!)
        Assert.True(dpsWithCd < dpsNoCd * 0.80,
            $"Expected 80% LESS crit to significantly slash crit DPS even at +350% inc crit ({dpsNoCd:N0} -> {dpsWithCd:N0})");

        // 2. Marylene's Fallacy (40% LESS Critical Strike Chance) must also have negative LogMoreCrit (~ln(0.6) = -0.511)
        if (domain.UniqueFeatures.TryGetValue("Marylene's Fallacy", out var maryleneVec))
        {
            _output.WriteLine($"Marylene's Fallacy: LogMoreCrit={maryleneVec.LogMoreCrit:F3}, CritMulti={maryleneVec.CritMulti:F2}");
            Assert.True(maryleneVec.LogMoreCrit < -0.40f && maryleneVec.LogMoreCrit > -0.65f,
                $"Expected Marylene's Fallacy LogMoreCrit ~= ln(0.6) = -0.511, got {maryleneVec.LogMoreCrit:F3}");
        }

        // 3. ExcludedConditions on TaggedModDelta must gate off negated conditions (e.g. !IsShield) via BuildSkillDomain!
        var synthTable = new ModFeatureTable
        {
            Uniques = new Dictionary<string, TaggedItemFeature>(StringComparer.OrdinalIgnoreCase)
            {
                ["SyntheticNoShieldRing"] = new TaggedItemFeature
                {
                    TaggedDeltas =
                    [
                        new TaggedModDelta
                        {
                            ExcludedConditions = (uint)ConditionTokens.IsShield,
                            Delta = new ModFeatureVec { IncGeneric = 0.50f }
                        }
                    ]
                }
            }
        };
        var shieldDomain = synthTable.BuildSkillDomain(arcProfile!, gearTier: 3, context: EvalContextState.FromSkillAndTopology(arcProfile!, "Spell", false, "Shield", gearTier: 3));
        var dwDomain = synthTable.BuildSkillDomain(arcProfile!, gearTier: 3, context: EvalContextState.FromSkillAndTopology(arcProfile!, "Spell", false, "DualWield", gearTier: 3));
        Assert.Equal(0f, shieldDomain.UniqueFeatures["SyntheticNoShieldRing"].IncGeneric, 3);
        Assert.Equal(0.50f, dwDomain.UniqueFeatures["SyntheticNoShieldRing"].IncGeneric, 3);
    }

    [Fact]
    public async Task ConvexCapAttractors_TrueMaxBlockAndMaxRes_EmergeOrganicallyInPoB()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var treeData = await pool.ExportTreeDataAsync();
        Assert.NotNull(treeData);

        // 1. Verify condition-tagged defensive stat export from live PoB 3.30 passive tree!
        int shieldBlockNodes = treeData!.Nodes.Count(n => n.ShieldBlockChance > 0);
        int spellBlockNodes = treeData.Nodes.Count(n => n.SpellBlockChance > 0 || n.ShieldSpellBlockChance > 0);
        int maxResNodes = treeData.Nodes.Count(n => n.MaxFireRes > 0 || n.MaxColdRes > 0 || n.MaxLightRes > 0);
        int physShiftNodes = treeData.Nodes.Count(n => n.PhysTakenAsEle > 0);

        _output.WriteLine($"PoB 3.30 Tree Defensive Export: ShieldBlockNodes={shieldBlockNodes}, SpellBlockNodes={spellBlockNodes}, MaxResNodes={maxResNodes}, PhysShiftNodes={physShiftNodes}");
        Assert.True(shieldBlockNodes >= 15, $"Expected >=15 shield block nodes exported from PoB tree, got {shieldBlockNodes}");
        Assert.True(spellBlockNodes >= 10, $"Expected >=10 spell block nodes exported from PoB tree, got {spellBlockNodes}");
        Assert.True(maxResNodes >= 10, $"Expected >=10 max ele res nodes exported from PoB tree, got {maxResNodes}");

        // 2. Solve a TrueMaxBlock basin on 1H Axe + Shield Lacerate (NO forced Glancing Blows!)
        var solver = new PassiveTreeSolver(treeData);
        var lacProfile = await pool.GetSkillBaseProfileAsync(
            "Lacerate", "One Handed Axe", false, new BaselineConfig { GearTier = 3 }, [], false, true);
        Assert.NotNull(lacProfile);

        var shieldCtx = EvalContextState.FromSkillAndTopology(lacProfile!, "One Handed Axe", false, "Shield");
        var maxBlockSolved = solver.SolveBestTreeForSkill(
            lacProfile!, buildAccuracy: true, buildClear: true, buildEhp: true,
            directive: new TreeSolveDirective(ForceDefenseProfile: "MaxBlock", GearTier: 3),
            context: shieldCtx);

        Assert.DoesNotContain("Glancing Blows", maxBlockSolved.TreeSpec.AllocatedKeystones, StringComparer.OrdinalIgnoreCase);

        var maxBlockEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Lacerate",
            SupportGemNames = ["Brutality", "Multistrike", "Melee Physical Damage", "Close Combat", "Ruthless"],
            WeaponBaseCategory = "One Handed Axe",
            UseTwoHandBaseline = false,
            OffhandMode = "Shield",
            SolvedTree = maxBlockSolved.TreeSpec,
            Baseline = new BaselineConfig { GearTier = 3, CharacterLevel = 95, IsBossConfig = true }
        });

        _output.WriteLine($"TrueMaxBlock ({maxBlockSolved.TreeSpec.AscendancyName}): Block={maxBlockEval.BlockChance:F0}%, SpellBlock={maxBlockEval.SpellBlockChance:F0}%, EHP={maxBlockEval.EffectiveHealthPool:N0}, PhysMaxHit={maxBlockEval.PhysMaxHit:N0}, Keystones=[{string.Join(", ", maxBlockSolved.TreeSpec.AllocatedKeystones)}], Auras=[{string.Join(", ", maxBlockSolved.TreeSpec.AuraGemNames)}]");
        Assert.True(maxBlockEval.Success);
        Assert.True(maxBlockEval.BlockChance >= 55.0, $"Expected TrueMaxBlock basin to reach >=55% non-Glancing Attack Block in live PoB, got {maxBlockEval.BlockChance:F1}%");
        Assert.True(maxBlockEval.SpellBlockChance >= 45.0, $"Expected TrueMaxBlock basin to reach >=45% non-Glancing Spell Block in live PoB, got {maxBlockEval.SpellBlockChance:F1}%");

        // 3. Solve a MaxEleRes basin and verify PoB max elemental resists rise above 75%!
        var maxResSolved = solver.SolveBestTreeForSkill(
            lacProfile!, buildAccuracy: true, buildClear: true, buildEhp: true,
            directive: new TreeSolveDirective(ForceDefenseProfile: "MaxRes", GearTier: 3),
            context: shieldCtx);

        var maxResEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Lacerate",
            SupportGemNames = ["Brutality", "Multistrike", "Melee Physical Damage", "Close Combat", "Ruthless"],
            WeaponBaseCategory = "One Handed Axe",
            UseTwoHandBaseline = false,
            OffhandMode = "Shield",
            SolvedTree = maxResSolved.TreeSpec,
            Baseline = new BaselineConfig { GearTier = 3, CharacterLevel = 95, IsBossConfig = true }
        });

        double highestRes = Math.Max(maxResEval.FireResist, Math.Max(maxResEval.ColdResist, maxResEval.LightningResist));
        _output.WriteLine($"MaxEleRes ({maxResSolved.TreeSpec.AscendancyName}): Res={maxResEval.FireResist:F0}/{maxResEval.ColdResist:F0}/{maxResEval.LightningResist:F0}, EleMaxHit={maxResEval.EleMaxHit:N0}, EHP={maxResEval.EffectiveHealthPool:N0}");
        Assert.True(maxResEval.Success);
        Assert.True(highestRes >= 78.0, $"Expected MaxEleRes basin to raise elemental resist cap to >=78% in live PoB, got {maxResEval.FireResist:F0}/{maxResEval.ColdResist:F0}/{maxResEval.LightningResist:F0}");
    }

    [Fact]
    public void SurvivabilityFunctional_RejectsOneMillionEhpOneTapMirage()
    {
        // 1. Paper-Block Mirage: 1,000,000 PoB EHP via block/evasion, but only 7k Phys Max Hit / 5.5k Chaos Max Hit!
        var mirageEval = new PoBEvalResult
        {
            Success = true,
            Life = 3_500,
            EnergyShield = 300,
            EffectiveHealthPool = 1_000_000,
            PhysMaxHit = 7_000,
            EleMaxHit = 22_000,
            ChaosMaxHit = 5_500,
            BlockChance = 75,
            SpellBlockChance = 75
        };

        // 2. True Balanced Tank: 180,000 PoB EHP, 28k Phys / 75k Ele / 35k Chaos Max Hit
        var tankEval = new PoBEvalResult
        {
            Success = true,
            Life = 5_800,
            EnergyShield = 400,
            EffectiveHealthPool = 180_000,
            PhysMaxHit = 28_000,
            EleMaxHit = 75_000,
            ChaosMaxHit = 35_000
        };

        // 3. Chaos Inoculation Tank: Life = 1, ES = 8,500, ChaosMaxHit = 0 (immune!)
        var ciTankEval = new PoBEvalResult
        {
            Success = true,
            Life = 1,
            EnergyShield = 8_500,
            EffectiveHealthPool = 220_000,
            PhysMaxHit = 24_000,
            EleMaxHit = 80_000,
            ChaosMaxHit = 0
        };

        var mirageSurv = BuildFeelEvaluator.ComputeSurvivability(mirageEval, ehpRecoveryScore: 1.0);
        var tankSurv = BuildFeelEvaluator.ComputeSurvivability(tankEval, ehpRecoveryScore: 1.0);
        var ciSurv = BuildFeelEvaluator.ComputeSurvivability(ciTankEval, ehpRecoveryScore: 1.0);

        _output.WriteLine($"Paper Mirage (1.0M EHP, 7k Phys / 5.5k Chaos): SurvScore={mirageSurv.SurvivabilityScore:F2}x (Floor={mirageSurv.OneShotFloor:F2}, Avoid={mirageSurv.AvoidanceMultiplier:F2})");
        _output.WriteLine($"True Tank    (180k EHP, 28k Phys / 35k Chaos): SurvScore={tankSurv.SurvivabilityScore:F2}x (Floor={tankSurv.OneShotFloor:F2}, Avoid={tankSurv.AvoidanceMultiplier:F2})");
        _output.WriteLine($"CI Tank      (220k EHP, 24k Phys / CI Immune): SurvScore={ciSurv.SurvivabilityScore:F2}x (Floor={ciSurv.OneShotFloor:F2}, Avoid={ciSurv.AvoidanceMultiplier:F2})");

        // Concave avoidance multiplier MUST be strictly bounded below 1.85x even at 1,000,000 EHP!
        Assert.True(mirageSurv.AvoidanceMultiplier <= 1.851, $"Avoidance factor must saturate <= 1.85, got {mirageSurv.AvoidanceMultiplier:F3}");

        // True Tank and CI Tank MUST crush the 1M-EHP paper mirage!
        Assert.True(tankSurv.SurvivabilityScore > mirageSurv.SurvivabilityScore * 2.0,
            $"Expected True Tank ({tankSurv.SurvivabilityScore:F2}) > 2x Paper Mirage ({mirageSurv.SurvivabilityScore:F2})");
        Assert.True(ciSurv.SurvivabilityScore > mirageSurv.SurvivabilityScore * 1.8,
            $"Expected CI Tank ({ciSurv.SurvivabilityScore:F2}) > 1.8x Paper Mirage ({mirageSurv.SurvivabilityScore:F2})");
        Assert.Equal(24_000, ciSurv.MinRawMaxHit);

        // Tanky Pareto Frontier MUST reject the 1M-EHP mirage when a true tank achieves equal DPS!
        var builds = new List<EvaluatedBuild>
        {
            new()
            {
                Id = "mirage",
                SkillName = "Paper Block Mirage",
                IsFeasible = true,
                EffectiveDps = 5_000_000,
                EffectiveHealthPool = mirageEval.EffectiveHealthPool,
                PhysMaxHit = mirageEval.PhysMaxHit,
                EleMaxHit = mirageEval.EleMaxHit,
                ChaosMaxHit = mirageEval.ChaosMaxHit,
                MinMaxHit = mirageSurv.MinRawMaxHit,
                SurvivabilityScore = mirageSurv.SurvivabilityScore
            },
            new()
            {
                Id = "tank",
                SkillName = "True Balanced Tank",
                IsFeasible = true,
                EffectiveDps = 5_000_000,
                EffectiveHealthPool = tankEval.EffectiveHealthPool,
                PhysMaxHit = tankEval.PhysMaxHit,
                EleMaxHit = tankEval.EleMaxHit,
                ChaosMaxHit = tankEval.ChaosMaxHit,
                MinMaxHit = tankSurv.MinRawMaxHit,
                SurvivabilityScore = tankSurv.SurvivabilityScore
            }
        };

        SlotOptimizerEngine.MarkParetoFrontier(builds, FrontierAxisMode.DpsVsEhp);
        Assert.True(builds[1].IsParetoOptimal, "True Balanced Tank MUST be Pareto-optimal on the Tanky Frontier!");
        Assert.False(builds[0].IsParetoOptimal, "1M-EHP / 7k Phys One-Tap Mirage MUST be dominated on the Tanky Frontier!");
    }
}
