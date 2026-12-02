using PoESlotOptimizer.Core.Engine;
using PoESlotOptimizer.Core.Models;
using PoESlotOptimizer.Core.PoB;
using Xunit;
using Xunit.Abstractions;

namespace PoESlotOptimizer.Tests;

public class FactorGraphAndFeelTests
{
    private readonly ITestOutputHelper _output;

    public FactorGraphAndFeelTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void BuildFeelEvaluator_DistinguishesStationaryChannelerFromScreenWideMapper()
    {
        var tendrils = new ActiveSkillInfo { Name = "Lightning Tendrils", IsSpell = true, IsArea = true, Tags = ["Spell", "Area", "Channelling", "Lightning"] };
        var tendrilsEval = new PoBEvalResult { Success = true, CombinedDps = 450_000, AreaOfEffectRadius = 2.6, Speed = 4.0 };
        var tendrilsFeel = BuildFeelEvaluator.Evaluate(
            tendrils, tendrilsEval,
            ["Infused Channelling Support", "Controlled Destruction Support", "Concentrated Effect Support"],
            [], [], null, isOneButton: true, sustainUptime: 1.0);

        var la = new ActiveSkillInfo { Name = "Lightning Arrow", IsAttack = true, IsProjectile = true, Tags = ["Attack", "Projectile", "Bow", "Lightning"] };
        var laEval = new PoBEvalResult { Success = true, CombinedDps = 320_000, ProjectileCount = 5, ChainCount = 2, PierceCount = 2, Speed = 3.5 };
        var laTree = new SolvedTreeSpec { AscendancyName = "Deadeye", AuraGemNames = ["Grace", "Herald of Ice"] };
        var laFeel = BuildFeelEvaluator.Evaluate(
            la, laEval,
            ["Mirage Archer Support", "Trinity Support", "Returning Projectiles Support"],
            [], [], laTree, isOneButton: true, sustainUptime: 1.0);

        _output.WriteLine($"Lightning Tendrils -> Clear={tendrilsFeel.ClearScore} ({tendrilsFeel.ClearBreakdown}), Ease={tendrilsFeel.EaseScore} ({tendrilsFeel.EaseBreakdown})");
        _output.WriteLine($"Lightning Arrow    -> Clear={laFeel.ClearScore} ({laFeel.ClearBreakdown}), Ease={laFeel.EaseScore} ({laFeel.EaseBreakdown})");

        Assert.True(tendrilsFeel.ClearScore < 48, $"Expected Lightning Tendrils Clear < 48, got {tendrilsFeel.ClearScore}");
        Assert.True(tendrilsFeel.EaseScore < 50, $"Expected Lightning Tendrils Ease < 50, got {tendrilsFeel.EaseScore}");
        Assert.True(laFeel.ClearScore >= 92, $"Expected Lightning Arrow Clear >= 92 (~1.4+ screens), got {laFeel.ClearScore}");
        Assert.True(laFeel.EaseScore >= 80, $"Expected Lightning Arrow Ease >= 80, got {laFeel.EaseScore}");

        // Adding Inpulsa's + Spell Totem proxy dramatically rescues Tendrils' Clear & Ease!
        var tendrilsProxyFeel = BuildFeelEvaluator.Evaluate(
            tendrils, tendrilsEval,
            ["Spell Totem Support", "Increased Area of Effect Support"],
            [], [new UniqueItemInfo { Name = "Inpulsa's Broken Heart" }], null, isOneButton: true, sustainUptime: 1.0, comboLabel: "Spell Totem Proxy");
        _output.WriteLine($"Tendrils Totem+Inpulsa -> Clear={tendrilsProxyFeel.ClearScore}, Ease={tendrilsProxyFeel.EaseScore}");
        Assert.True(tendrilsProxyFeel.ClearScore > tendrilsFeel.ClearScore + 25);
        Assert.True(tendrilsProxyFeel.EaseScore > tendrilsFeel.EaseScore + 30);
    }

    [Fact]
    public void SaturationCaps_PreventOverbuildingAccuracyPast100AndClearPastOnePointFiveScreens()
    {
        // 1. Accuracy strictly saturates at 100% (marginal return above 100% is 0) AND is a 100% no-op for Spells!
        double acc85 = BuildFeelEvaluator.AccuracyUtility(85.0, isAttack: true);
        double acc100 = BuildFeelEvaluator.AccuracyUtility(100.0, isAttack: true);
        double acc120 = BuildFeelEvaluator.AccuracyUtility(120.0, isAttack: true);
        Assert.True(acc100 > acc85 * 1.20);
        Assert.Equal(acc100, acc120, precision: 6);
        Assert.Equal(1.0, BuildFeelEvaluator.AccuracyUtility(50.0, isAttack: false));

        double spellObjAccOn = BuildFeelEvaluator.ComputeMultiFactorObjective(250_000, 40_000, 75, 80, 62.0, isAttack: false, buildAccuracy: true, buildClear: true, buildEhp: true);
        double spellObjAccOff = BuildFeelEvaluator.ComputeMultiFactorObjective(250_000, 40_000, 75, 80, 62.0, isAttack: false, buildAccuracy: false, buildClear: true, buildEhp: true);
        Assert.Equal(spellObjAccOff, spellObjAccOn, precision: 6);

        // 2. Clear calibrated so 100/100 literally equals 1.5 screens (PoE engine cap), flat past 100!
        Assert.Equal(1.50, BuildFeelEvaluator.ClearScoreToScreens(100.0), precision: 2);
        Assert.Equal(0.75, BuildFeelEvaluator.ClearScoreToScreens(50.0), precision: 2);
        double clear35 = BuildFeelEvaluator.ClearUtility(35.0);
        double clear100 = BuildFeelEvaluator.ClearUtility(100.0);
        double clear120 = BuildFeelEvaluator.ClearUtility(120.0);
        Assert.True(clear100 / clear35 > 2.00, $"Expected big Clear gain 35->100, got {clear100 / clear35:0.00}x");
        Assert.Equal(1.0, clear100, precision: 6);
        Assert.Equal(clear100, clear120, precision: 6);

        // 3. eHP rewards building toward 65k Pinnacle comfort, then flattens so builds never become zdps tanks
        double ehp15k = BuildFeelEvaluator.EhpUtility(15_000);
        double ehp65k = BuildFeelEvaluator.EhpUtility(65_000);
        double ehp220k = BuildFeelEvaluator.EhpUtility(220_000);
        Assert.True(ehp65k / ehp15k > 1.50);
        Assert.True(ehp220k / ehp65k < 1.12);

        // 4. PassiveTreeSolver Accuracy estimation caps cleanly at 100%
        double lowHit = PassiveTreeSolver.EstimatePinnacleHitChancePct(0, 0, 50);
        double capHit = PassiveTreeSolver.EstimatePinnacleHitChancePct(1200, 0.80, 150);
        Assert.True(lowHit < 85.0);
        Assert.Equal(100.0, capHit, precision: 1);
    }

    [Fact]
    public async Task ProducerConsumerFactorGraph_DiscoversAndVerifiesRealMultiSkillCombosInPoB()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();
        var graph = new ProducerConsumerGraph(catalog);

        // 1. Blade Blast of Unloading -> must discover Blade Vortex producer with conserved blade stages!
        var bbou = catalog.ActiveSkills.First(s => s.Name.Equals("Blade Blast of Unloading", StringComparison.OrdinalIgnoreCase));
        var bbouGraphs = graph.DiscoverGraphsForSkill(
            bbou, ["Controlled Destruction Support", "Concentrated Effect Support", "Increased Critical Damage Support", "Empower Support"],
            "Body Armour", 6, new HashSet<string> { "Body Armour", "Boots" }, sl => sl == "Body Armour" ? 6 : 4, oneButtonOnly: false);

        var bvCombo = bbouGraphs.FirstOrDefault(g => g.SecondaryGroups.Any(sg => sg.SkillGemName.Equals("Blade Vortex", StringComparison.OrdinalIgnoreCase)));
        Assert.NotNull(bvCombo);
        Assert.True(bvCombo!.MainSkillStageCount is >= 3 and <= 10);
        _output.WriteLine($"[BBoU] Discovered: {bvCombo.ComboLabel} | {bvCombo.FlowSummary}");

        // Verify live in PoB LuaJIT!
        var bbouEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = bbou.Name,
            SupportGemNames = bvCombo.MainSupports,
            MainSkillSlot = bvCombo.MainSlot,
            SecondaryGroups = bvCombo.SecondaryGroups,
            UseFullDps = true,
            MainSkillStageCount = bvCombo.MainSkillStageCount,
            WeaponBaseCategory = "Spell",
            UseTwoHandBaseline = false,
            Baseline = new BaselineConfig()
        });
        Assert.True(bbouEval.Success, bbouEval.Error);
        Assert.True(bbouEval.CombinedDps > 10_000, $"Expected positive PoB DPS for BBoU+BV, got {bbouEval.CombinedDps}");
        Assert.True(bbouEval.AreaOfEffectRadius > 0.5, $"Expected real PoB AoE radius > 0.5m, got {bbouEval.AreaOfEffectRadius}");
        _output.WriteLine($"[BBoU+BV Live PoB] FullDPS={bbouEval.CombinedDps:N0}, AoE={bbouEval.AreaOfEffectRadius:0.0}m");

        // 2. Ice Nova -> must discover 3-hop Automation -> Brand Recall -> Arcanist Brand AND Cyclone CoC!
        var iceNova = catalog.ActiveSkills.First(s => s.Name.Equals("Ice Nova", StringComparison.OrdinalIgnoreCase));
        var inGraphs = graph.DiscoverGraphsForSkill(
            iceNova, ["Spell Echo Support", "Added Cold Damage Support", "Inspiration Support", "Increased Critical Damage Support", "Hypothermia Support"],
            "Body Armour", 6, new HashSet<string> { "Body Armour", "Boots" }, sl => sl == "Body Armour" ? 6 : 4, oneButtonOnly: true);

        var brandLoop = inGraphs.FirstOrDefault(g => g.ComboLabel.Contains("Arcanist Brand", StringComparison.OrdinalIgnoreCase));
        var cocLoop = inGraphs.FirstOrDefault(g => g.ComboLabel.Contains("CoC", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(brandLoop);
        Assert.NotNull(cocLoop);
        Assert.Contains(brandLoop!.SecondaryGroups, sg => sg.SkillGemName.Equals("Brand Recall", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(brandLoop.SecondaryGroups[0].SupportGemNames, s => s.Contains("Automation", StringComparison.OrdinalIgnoreCase));
        _output.WriteLine($"[Ice Nova] Discovered 3-hop: {brandLoop.ComboLabel} | {brandLoop.FlowSummary}");
        _output.WriteLine($"[Ice Nova] Discovered 2-hop: {cocLoop!.ComboLabel} | {cocLoop.FlowSummary}");

        // Verify Automation + Brand Recall + Arcanist Brand live in PoB LuaJIT!
        var brandEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = iceNova.Name,
            SupportGemNames = brandLoop.MainSupports,
            MainSkillSlot = brandLoop.MainSlot,
            SecondaryGroups = brandLoop.SecondaryGroups,
            UseFullDps = true,
            MainSkillCount = brandLoop.MainSkillCount,
            WeaponBaseCategory = "Spell",
            UseTwoHandBaseline = false,
            Baseline = new BaselineConfig()
        });
        Assert.True(brandEval.Success, brandEval.Error);
        Assert.True(brandEval.CombinedDps > 10_000, $"Expected real PoB DPS for Arcanist Brand+Recall, got {brandEval.CombinedDps}");
        _output.WriteLine($"[Arcanist Brand + Automation Recall Live PoB] FullDPS={brandEval.CombinedDps:N0}, AoE={brandEval.AreaOfEffectRadius:0.0}m");

        // 3. Lightning Tendrils -> must discover Spell Totem Proxy conversion!
        var tendrils = catalog.ActiveSkills.First(s => s.Name.Equals("Lightning Tendrils", StringComparison.OrdinalIgnoreCase));
        var tendrilGraphs = graph.DiscoverGraphsForSkill(
            tendrils, ["Infused Channelling Support", "Controlled Destruction Support", "Increased Critical Damage Support", "Lightning Penetration Support"],
            "Body Armour", 6, new HashSet<string> { "Body Armour", "Boots" }, sl => sl == "Body Armour" ? 6 : 4, oneButtonOnly: true);
        Assert.Contains(tendrilGraphs, g => g.ComboLabel.Contains("Spell Totem", StringComparison.OrdinalIgnoreCase));
        _output.WriteLine($"[Lightning Tendrils] Discovered: {string.Join(", ", tendrilGraphs.Select(g => g.ComboLabel))}");

        // 4. Hexblast -> must discover Mandatory Hex Producer (Blasphemy) AND Hexblast Mines + Saboteur!
        var hexblast = catalog.ActiveSkills.FirstOrDefault(s => s.Name.Equals("Hexblast", StringComparison.OrdinalIgnoreCase));
        if (hexblast is not null)
        {
            var hbGraphs = graph.DiscoverGraphsForSkill(
                hexblast, ["Void Manipulation Support", "Added Chaos Damage Support", "Increased Critical Damage Support", "Trap and Mine Damage Support"],
                "Body Armour", 6, new HashSet<string> { "Body Armour", "Boots" }, sl => sl == "Body Armour" ? 6 : 4, oneButtonOnly: true);
            Assert.Contains(hbGraphs, g => g.ComboLabel.Contains("Blasphemy", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(hbGraphs, g => g.TreeDirective?.PreferredAscendancy == "Saboteur");
            _output.WriteLine($"[Hexblast] Discovered: {string.Join(", ", hbGraphs.Select(g => g.ComboLabel))}");
        }

        // 5. Attack skill -> must discover zero-click Mark on Hit!
        var la = catalog.ActiveSkills.First(s => s.Name.Equals("Lightning Arrow", StringComparison.OrdinalIgnoreCase));
        var laGraphs = graph.DiscoverGraphsForSkill(
            la, ["Trinity Support", "Elemental Damage with Attacks Support", "Inspiration Support", "Increased Critical Damage Support"],
            "Body Armour", 6, new HashSet<string> { "Body Armour", "Boots" }, sl => sl == "Body Armour" ? 6 : 4, oneButtonOnly: true);
        Assert.Contains(laGraphs, g => g.ComboLabel.Contains("Mark on Hit", StringComparison.OrdinalIgnoreCase));
        _output.WriteLine($"[Lightning Arrow] Discovered: {string.Join(", ", laGraphs.Select(g => g.ComboLabel))}");
    }

    [Fact]
    public async Task KeystonesTimelessFlasksSpellSafetyAndStatStackPivots_WorkEndToEndInPoB()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();
        var treeData = await pool.ExportTreeDataAsync();
        var solver = new PassiveTreeSolver(treeData);

        Assert.True(solver.IndexedKeystoneCount >= 35, $"Expected >= 35 indexed Keystones, got {solver.IndexedKeystoneCount}");
        Assert.True(solver.TimelessSocketPairCount >= 10, $"Expected >= 10 Jewel Socket -> Keystone radius pairs, got {solver.TimelessSocketPairCount}");
        _output.WriteLine($"Indexed {solver.IndexedKeystoneCount} tree Keystones & {solver.TimelessSocketPairCount} Timeless Socket-Keystone radius pairs.");

        // 1. STRICT SPELL SAFETY: Build Accuracy ON vs OFF on Ice Nova MUST produce identical tree & hash!
        var iceProfile = await pool.GetSkillBaseProfileAsync("Ice Nova", "Spell", false, new BaselineConfig(), [], false, true);
        Assert.NotNull(iceProfile);
        var spellAccOn = solver.SolveBestTreeForSkill(iceProfile!, buildAccuracy: true, buildClear: true, buildEhp: true);
        var spellAccOff = solver.SolveBestTreeForSkill(iceProfile!, buildAccuracy: false, buildClear: true, buildEhp: true);
        Assert.Equal(spellAccOff.TreeSpec.TreeHash, spellAccOn.TreeSpec.TreeHash);
        Assert.Equal(spellAccOff.TreeSpec.NodeIds, spellAccOn.TreeSpec.NodeIds);
        Assert.Equal(spellAccOff.TreeSpec.AuraGemNames, spellAccOn.TreeSpec.AuraGemNames);
        Assert.Equal(4, spellAccOn.TreeSpec.ActiveFlasks.Count);
        Assert.False(string.IsNullOrWhiteSpace(spellAccOn.TreeSpec.AnointNotable));
        _output.WriteLine($"[Spell Safety OK] Ice Nova TreeHash={spellAccOn.TreeSpec.TreeHash} | Keystones=[{string.Join(", ", spellAccOn.TreeSpec.AllocatedKeystones)}] | Flasks=[{string.Join(", ", spellAccOn.TreeSpec.ActiveFlasks)}] | Anoint={spellAccOn.TreeSpec.AnointNotable}");

        // 2. TIMELESS JEWEL CONQUEROR KEYSTONE: Xibaqua (Divine Flesh) live in PoB LuaJIT!
        var dfTree = solver.SolveBestTreeForSkill(
            iceProfile!, buildAccuracy: true, buildClear: true, buildEhp: true,
            directive: new TreeSolveDirective(TimelessConqueror: "Xibaqua", ForceDefenseProfile: "Armour")).TreeSpec;
        Assert.True(dfTree.TimelessSocketNodeId > 0, "Expected Timeless Jewel Socket node ID to be allocated!");
        Assert.Contains("Divine Flesh", dfTree.AllocatedKeystones);

        var baseEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Ice Nova",
            SupportGemNames = ["Spell Echo", "Added Cold Damage", "Inspiration", "Controlled Destruction"],
            WeaponBaseCategory = "Spell",
            UseTwoHandBaseline = false,
            SolvedTree = spellAccOn.TreeSpec,
            Baseline = new BaselineConfig()
        });
        _output.WriteLine($"[Live PoB Keystones+Flasks] {spellAccOn.TreeSpec.SummaryLine} => DPS={baseEval.CombinedDps:N0}, EHP={baseEval.EffectiveHealthPool:N0}, Life={baseEval.Life:N0}, ES={baseEval.EnergyShield:N0}, PhysMax={baseEval.PhysMaxHit:N0}, EleMax={baseEval.EleMaxHit:N0}, ChaosRes={baseEval.ChaosResist:0}%");

        var dfEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Ice Nova",
            SupportGemNames = ["Spell Echo", "Added Cold Damage", "Inspiration", "Controlled Destruction"],
            WeaponBaseCategory = "Spell",
            UseTwoHandBaseline = false,
            SolvedTree = dfTree,
            Baseline = new BaselineConfig()
        });
        Assert.True(dfEval.Success, dfEval.Error);
        _output.WriteLine($"[Live PoB Timeless + Flasks (0-unique)] {dfTree.SummaryLine} => DPS={dfEval.CombinedDps:N0}, EHP={dfEval.EffectiveHealthPool:N0}, Life={dfEval.Life:N0}, ES={dfEval.EnergyShield:N0}, PhysMax={dfEval.PhysMaxHit:N0}, EleMax={dfEval.EleMaxHit:N0}, ChaosRes={dfEval.ChaosResist:0}%");

        // Prove Divine Flesh ACTIVATED natively in PoB (80% max Chaos Res!) and never paired with Eldritch Battery!
        Assert.DoesNotContain("Eldritch Battery", dfTree.AllocatedKeystones);
        Assert.Equal(80.0, dfEval.ChaosResist, precision: 0);
        Assert.True(dfEval.EffectiveHealthPool >= 20_000, $"Expected 0-unique Divine Flesh + Flasks eHP >= 20k, got {dfEval.EffectiveHealthPool:N0}");

        // Multi-Hop Defensive Factor Graph: The Fourth Vow + Timeless Divine Flesh + Automated Granite/Basalt/Amethyst Flasks!
        var fourthVow = catalog.Uniques.FirstOrDefault(u => u.Name.Equals("The Fourth Vow", StringComparison.OrdinalIgnoreCase));
        if (fourthVow is not null)
        {
            var fvEval = await pool.EvaluateAsync(new PoBEvalRequest
            {
                SkillGemName = "Ice Nova",
                SupportGemNames = ["Spell Echo", "Added Cold Damage", "Inspiration", "Controlled Destruction"],
                EquippedUniqueRawBySlot = new Dictionary<string, string> { ["Body Armour"] = fourthVow.RawText },
                WeaponBaseCategory = "Spell",
                UseTwoHandBaseline = false,
                SolvedTree = dfTree,
                Baseline = new BaselineConfig()
            });
            Assert.True(fvEval.Success, fvEval.Error);
            _output.WriteLine($"[Live PoB Multi-Hop: Fourth Vow + Divine Flesh + Flasks] DPS={fvEval.CombinedDps:N0}, EHP={fvEval.EffectiveHealthPool:N0}, PhysMax={fvEval.PhysMaxHit:N0}, EleMax={fvEval.EleMaxHit:N0}, ChaosRes={fvEval.ChaosResist:0}%");
            Assert.True(fvEval.EffectiveHealthPool > dfEval.EffectiveHealthPool * 1.25,
                $"Expected Fourth Vow + Divine Flesh multi-hop synergy to boost eHP > +25% (got {dfEval.EffectiveHealthPool:N0} -> {fvEval.EffectiveHealthPool:N0})");
        }

        // 3. NON-GREEDY STAT-STACKING PIVOT DISCOVERY (Data-driven from PoB SynergyTags!)
        var laSkill = catalog.ActiveSkills.First(s => s.Name.Equals("Lightning Arrow", StringComparison.OrdinalIgnoreCase));
        var laProfile = await pool.GetSkillBaseProfileAsync("Lightning Arrow", "Bow", true, new BaselineConfig(), [], false, true);
        var bySlot = catalog.Uniques.GroupBy(u => u.Slot).ToDictionary(g => g.Key, g => g.ToList());
        var pivots = ProducerConsumerGraph.DiscoverNonGreedyStatPivots(laSkill, laProfile!, bySlot, useTwoHand: true, maxBudgetChaos: 10_000, gearTier: 3, maxUniqueSlots: 3);
        Assert.NotEmpty(pivots);
        _output.WriteLine($"[Non-Greedy Bilinear Subspaces for LA]: {string.Join(" | ", pivots.Select(p => $"{p.Label} [{p.SlotName}]"))}");
    }

    [Fact]
    public async Task MultiBasinDefenses_CiPureEs_EvaEsSuppression_Masteries_Jewels_AndBilinearCouplings_WorkInPoB()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();
        var treeData = await pool.ExportTreeDataAsync();
        var solver = new PassiveTreeSolver(treeData);

        Assert.True(solver.IndexedMasteryCount >= 40, $"Expected >= 40 indexed Mastery groups, got {solver.IndexedMasteryCount}");
        _output.WriteLine($"Indexed {solver.IndexedMasteryCount} Passive Tree Mastery groups.");

        // 1. EVA/ES + 100% SPELL SUPPRESSION BASIN (Trickster / Ranger / Shadow)
        var lsProfile = await pool.GetSkillBaseProfileAsync("Lightning Strike", "One Handed Sword", false, new BaselineConfig { GearTier = 3 }, [], false, true);
        Assert.NotNull(lsProfile);
        var evaEsRes = solver.SolveBestTreeForSkill(
            lsProfile!, buildAccuracy: true, buildClear: true, buildEhp: true,
            directive: new TreeSolveDirective(ForceDefenseProfile: "EvasionES", GearTier: 3));
        var evaEsTree = evaEsRes.TreeSpec;

        Assert.NotEmpty(evaEsTree.MasterySelections);
        Assert.NotEmpty(evaEsTree.SocketedJewels);
        var evaEsEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Lightning Strike",
            SupportGemNames = ["Trinity", "Elemental Damage with Attacks", "Multistrike", "Lightning Penetration", "Inspiration"],
            WeaponBaseCategory = "One Handed Sword",
            UseTwoHandBaseline = false,
            SolvedTree = evaEsTree,
            IncludeExportCode = true,
            Baseline = new BaselineConfig { GearTier = 3, GemLevel = 21, GemQuality = 20 }
        });
        Assert.True(evaEsEval.Success, evaEsEval.Error);
        Assert.False(string.IsNullOrWhiteSpace(evaEsEval.PoBExportCode));
        _output.WriteLine($"[Eva/ES + Suppress Live PoB] {evaEsTree.SummaryLine} | Masteries={evaEsTree.MasterySelections.Count} | Jewels={evaEsTree.SocketedJewels.Count} => DPS={evaEsEval.CombinedDps:N0}, EHP={evaEsEval.EffectiveHealthPool:N0}, Life={evaEsEval.Life:N0}, ES={evaEsEval.EnergyShield:N0}, Suppress={evaEsEval.SpellSuppressChance:0}%");
        Assert.True(evaEsEval.SpellSuppressChance >= 85.0, $"Expected high Spell Suppression >= 85% on Eva/ES basin, got {evaEsEval.SpellSuppressChance:0}%");
        Assert.True(evaEsEval.EnergyShield >= 500, $"Expected meaningful hybrid ES >= 500 on Eva/ES basin, got {evaEsEval.EnergyShield:N0}");

        // 2. CI PURE ES BASIN + EPHEMERAL EDGE (EsToDmg Bilinear Subspace!)
        var ciRes = solver.SolveBestTreeForSkill(
            lsProfile!, buildAccuracy: true, buildClear: true, buildEhp: true,
            directive: new TreeSolveDirective(ScalingAxis: "EsToDmg", ForceDefenseProfile: "CI_ES", GearTier: 3));
        var ciTree = ciRes.TreeSpec;
        Assert.Equal("CI_ES", ciTree.DefenseProfile);
        Assert.Contains("Chaos Inoculation", ciTree.AllocatedKeystones);
        Assert.Contains("Discipline", ciTree.AuraGemNames);
        Assert.Equal(5, ciTree.ActiveFlasks.Count); // CI gets 5 utility flasks!

        var ephEdge = catalog.Uniques.FirstOrDefault(u => u.Name.Equals("Ephemeral Edge", StringComparison.OrdinalIgnoreCase));
        var eqCi = ephEdge is not null
            ? new Dictionary<string, string> { ["Weapon 1"] = ephEdge.RawText }
            : new Dictionary<string, string>();
        var ciEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Lightning Strike",
            SupportGemNames = ["Elemental Damage with Attacks", "Multistrike", "Lightning Penetration", "Energy Leech", "Volatility"],
            EquippedUniqueRawBySlot = eqCi,
            WeaponBaseCategory = "One Handed Sword",
            UseTwoHandBaseline = false,
            SolvedTree = ciTree,
            IncludeExportCode = true,
            Baseline = new BaselineConfig { GearTier = 3, GemLevel = 21, GemQuality = 20 }
        });
        Assert.True(ciEval.Success, ciEval.Error);
        Assert.False(string.IsNullOrWhiteSpace(ciEval.PoBExportCode));
        _output.WriteLine($"[CI Pure ES + Ephemeral Edge Live PoB] {ciTree.SummaryLine} | Keystones=[{string.Join(", ", ciTree.AllocatedKeystones)}] | Masteries=[{string.Join(" ; ", ciTree.MasteryDescriptions)}] | Jewels={ciTree.SocketedJewels.Count} => DPS={ciEval.CombinedDps:N0}, EHP={ciEval.EffectiveHealthPool:N0}, Life={ciEval.Life:N0}, ES={ciEval.EnergyShield:N0}, PhysMax={ciEval.PhysMaxHit:N0}, EleMax={ciEval.EleMaxHit:N0}, Res=({ciEval.FireResist:0}/{ciEval.ColdResist:0}/{ciEval.LightningResist:0}), Suppress={ciEval.SpellSuppressChance:0}%");
        Assert.Equal(1.0, ciEval.Life, precision: 0); // Authentic Chaos Inoculation = 1 Max Life!
        Assert.True(ciEval.EnergyShield >= 10_000, $"Expected high CI Energy Shield >= 10,000 at Tier 3, got {ciEval.EnergyShield:N0}");
        Assert.True(ciEval.EffectiveHealthPool >= 60_000, $"Expected massive CI ES EHP >= 60k, got {ciEval.EffectiveHealthPool:N0}");
        Assert.True(ciEval.CombinedDps >= 200_000, $"Expected strong 1-unique CI Ephemeral Edge DPS >= 200k, got {ciEval.CombinedDps:N0}");
    }

    [Fact]
    public async Task Law1_2_3_ConditionGatedBilinear_TriEle_DualWield_BugFixes_AndOrthogonalComposition_WorkEndToEndInPoB()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();
        var features = await pool.ExportModFeaturesAsync();
        var treeData = await pool.ExportTreeDataAsync();
        var solver = new PassiveTreeSolver(treeData);

        // 1. Bug #3 Fix: Player negative self-resistance (Lightning Coil -60% Light Res) must NEVER be parsed as enemy Penetration!
        var laEleProfile = await pool.GetSkillBaseProfileAsync("Lightning Arrow", "EleBow", true, new BaselineConfig { GearTier = 3 }, [], false, true);
        Assert.NotNull(laEleProfile);
        var laDomain = features.BuildSkillDomain(laEleProfile!, gearTier: 3);
        Assert.True(laDomain.UniqueGlobalFeatures.TryGetValue("Lightning Coil", out var coilVec));
        Assert.True(coilVec.PenLight <= 0.001f, $"Lightning Coil self-res penalty leaked into PenLight={coilVec.PenLight}");
        Assert.True(coilVec.TotalEleRes < -20f, $"Expected negative TotalEleRes on Lightning Coil, got {coilVec.TotalEleRes}");

        // 2. Law 1 Condition-Gated Supports & Uniques: Trinity, Hypothermia, Energy Leech, Yoke, Paradoxica, Ephemeral Edge!
        Assert.True(MatrixBuildScreener.HasAnyOffense(laDomain.SupportFeatures["Trinity"]), "Trinity Support should be active on Tri-Ele Bow!");
        Assert.True(MatrixBuildScreener.HasAnyOffense(laDomain.SupportFeatures["Hypothermia"]), "Hypothermia should be active when Cold hit is present!");
        Assert.True(MatrixBuildScreener.HasAnyOffense(laDomain.UniqueGlobalFeatures["Yoke of Suffering"]), "Yoke of Suffering EnemyModifier should have non-zero offense!");

        // Bilinear Ephemeral Edge under EsToDmg CI stat profile -> massive flat Lightning damage!
        var lsProfile = await pool.GetSkillBaseProfileAsync("Lightning Strike", "One Handed Sword", false, new BaselineConfig { GearTier = 3 }, [], false, true);
        Assert.NotNull(lsProfile);
        var ciSubDomain = features.BuildSkillDomain(
            lsProfile!,
            BilinearStatProfile.CreateForSubspace(lsProfile!, "EsToDmg", 3),
            BilinearStatProfile.BuildDefaultConditions(lsProfile!, isCi: true),
            gearTier: 3);
        Assert.True(ciSubDomain.UniqueGlobalFeatures.TryGetValue("Ephemeral Edge", out var eeVec));
        Assert.True(eeVec.FlatLight > 500f, $"Expected bilinear Ephemeral Edge FlatLight > 500 at 13k ES, got {eeVec.FlatLight}");
        Assert.True(ciSubDomain.UniqueGlobalFeatures.TryGetValue("Paradoxica", out var paraVec));
        Assert.True(paraVec.DoubleDamage >= 0.99f, $"Expected Paradoxica DoubleDamage=1.0 via {{Hand}}Attack, got {paraVec.DoubleDamage}");

        // 3. Law 2 + Law 3 Live PoB: Tri-Elemental Bow + Tier-3 Quiver + Trinity (50 Resonance) + Orthogonal Mark on Hit + CWDT Immortal Call!
        solver.AlgebraicCategory = new PoESlotOptimizer.Core.Algebra.StatCouplingCategory(await pool.ExportAlgebraicUniverseAsync());
        var laTree = solver.SolveBestTreeForSkill(laEleProfile!, true, true, true, new TreeSolveDirective(ForceDefenseProfile: "EvasionES", GearTier: 3)).TreeSpec;
        var laBaseNoOrtho = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Lightning Arrow",
            SupportGemNames = ["Trinity", "Elemental Damage with Attacks", "Mirage Archer", "Inspiration", "Increased Critical Damage"],
            WeaponBaseCategory = "EleBow",
            UseTwoHandBaseline = true,
            SolvedTree = laTree,
            Baseline = new BaselineConfig { GearTier = 3, GemLevel = 21, GemQuality = 20 }
        });
        var laEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Lightning Arrow",
            SupportGemNames = ["Trinity", "Elemental Damage with Attacks", "Mirage Archer", "Inspiration", "Increased Critical Damage"],
            WeaponBaseCategory = "EleBow",
            UseTwoHandBaseline = true,
            SecondaryGroups =
            [
                new SecondarySkillGroupRequest { SkillGemName = "Sniper's Mark", SupportGemNames = ["Mark On Hit"], Slot = "Helmet", IncludeInFullDPS = false },
                new SecondarySkillGroupRequest { SkillGemName = "Immortal Call", SupportGemNames = ["Cast when Damage Taken"], Slot = "Gloves", IncludeInFullDPS = false }
            ],
            SolvedTree = laTree,
            Baseline = new BaselineConfig { GearTier = 3, GemLevel = 21, GemQuality = 20 }
        });
        Assert.True(laBaseNoOrtho.Success, laBaseNoOrtho.Error);
        Assert.True(laEval.Success, laEval.Error);
        _output.WriteLine($"[Tri-Ele Bow + Trinity Base] DPS={laBaseNoOrtho.CombinedDps:N0}, EHP={laBaseNoOrtho.EffectiveHealthPool:N0}");
        _output.WriteLine($"[Tri-Ele Bow + Trinity + Orthogonal Mark+CWDT Live PoB] {laTree.SummaryLine} => DPS={laEval.CombinedDps:N0}, EHP={laEval.EffectiveHealthPool:N0}, Suppress={laEval.SpellSuppressChance:0}%, ManaUnres={laEval.ManaUnreserved:0}");
        Assert.True(laEval.CombinedDps > laBaseNoOrtho.CombinedDps * 1.15, $"Expected Orthogonal Sniper's Mark + CWDT to boost DPS >= 15% ({laBaseNoOrtho.CombinedDps:N0} -> {laEval.CombinedDps:N0})");
        // Honest Guard Uptime: CWDT Immortal Call must report honest CDR-aware uptime WITHOUT fake 100%-uptime EHP/Max-Hit inflation!
        Assert.True(laEval.GuardUptimePct > 5.0, $"Expected honest CWDT Immortal Call GuardUptimePct > 5%, got {laEval.GuardUptimePct:F1}%");
        Assert.InRange(laEval.EffectiveHealthPool, laBaseNoOrtho.EffectiveHealthPool * 0.98, laBaseNoOrtho.EffectiveHealthPool * 1.05);
        Assert.True(laEval.CombinedDps >= 300_000, $"Expected strong 0-unique Tri-Ele Bow + Trinity + Sniper's Mark DPS >= 300k, got {laEval.CombinedDps:N0}");
        Assert.True(laEval.ManaUnreserved >= 0, $"Expected positive unreserved mana, got {laEval.ManaUnreserved}");
    }

    [Fact]
    public void DynamicCpuScheduler_ComputesHardwareAwareWorkerCountAcrossSystemSpecs()
    {
        const long GiB = 1024L * 1024 * 1024;
        // Honest ~300 MB/worker RAM-calibrated Auto profile across budget laptops to HEDT workstations
        // 4-thread / 8 GB laptop -> 3 workers (~900 MB, cores - 1)
        Assert.Equal(3, DynamicCpuScheduler.ComputeOptimalWorkerCount(4, 8 * GiB, PerformanceProfile.Auto));
        // 8-thread / 8 GB laptop -> 3 workers (RAM-capped at 12% of 8 GB so 8 GB never pages)
        Assert.Equal(3, DynamicCpuScheduler.ComputeOptimalWorkerCount(8, 8 * GiB, PerformanceProfile.Auto));
        // 16-thread / 16 GB gaming PC -> 6 workers (~1.8 GB, safe alongside Path of Exile)
        Assert.Equal(6, DynamicCpuScheduler.ComputeOptimalWorkerCount(16, 16 * GiB, PerformanceProfile.Auto));
        // 16-thread / 32 GB desktop -> 8 workers (50% physical-core sweet spot)
        Assert.Equal(8, DynamicCpuScheduler.ComputeOptimalWorkerCount(16, 32 * GiB, PerformanceProfile.Auto));
        // 20-thread / 32 GB hybrid laptop -> 10 workers
        Assert.Equal(10, DynamicCpuScheduler.ComputeOptimalWorkerCount(20, 32 * GiB, PerformanceProfile.Auto));
        // 32-thread / 64 GB workstation -> capped at 16 workers
        Assert.Equal(16, DynamicCpuScheduler.ComputeOptimalWorkerCount(32, 64 * GiB, PerformanceProfile.Auto));
        // 64-thread / 128 GB Threadripper -> capped at 16 workers
        Assert.Equal(16, DynamicCpuScheduler.ComputeOptimalWorkerCount(64, 128 * GiB, PerformanceProfile.Auto));

        // Performance profiles scale cleanly: Quiet <= Auto <= MaxSpeed
        int quiet20 = DynamicCpuScheduler.ComputeOptimalWorkerCount(20, 32 * GiB, PerformanceProfile.Quiet);
        int auto20 = DynamicCpuScheduler.ComputeOptimalWorkerCount(20, 32 * GiB, PerformanceProfile.Auto);
        int max20 = DynamicCpuScheduler.ComputeOptimalWorkerCount(20, 32 * GiB, PerformanceProfile.MaxSpeed);
        Assert.True(quiet20 < auto20 && auto20 < max20, $"Expected Quiet({quiet20}) < Auto({auto20}) < MaxSpeed({max20})");
        Assert.Equal(6, quiet20);
        Assert.Equal(14, max20);

        // Homogeneous single-group >= 8T CPUs exclude logical CPUs 0 & 1; <8T, hybrid P+E, and >64T multi-group stay untouched
        Assert.Equal(0b1111UL, DynamicCpuScheduler.ComputeWorkerAffinityMask(0b1111UL)); // 4 cores -> unchanged
        Assert.Equal(0b1111_1100UL, DynamicCpuScheduler.ComputeWorkerAffinityMask(0b1111_1111UL)); // 8 homogeneous cores -> exclude 0 & 1
        Assert.Equal(0xF_FFFFUL, DynamicCpuScheduler.ComputeWorkerAffinityMask(0xF_FFFFUL, isHybridCpu: true)); // Hybrid P+E -> untouched for Thread Director
        Assert.Equal(0xFFFF_FFFF_FFFF_FFFFUL, DynamicCpuScheduler.ComputeWorkerAffinityMask(0xFFFF_FFFF_FFFF_FFFFUL, isHybridCpu: false, processorGroupCount: 2)); // >64T multi-group -> untouched

        // Quiet profile enforces EcoQoS even when app is focused
        var quietSched = new DynamicCpuScheduler(6, () => SystemActivityState.AppFocused, PerformanceProfile.Quiet);
        Assert.True(quietSched.GetPolicy().EnableEcoQos);
        Assert.Equal(3, quietSched.GetPolicy().TargetActiveWorkers);

        // Live host call always in valid bounds
        int hostWorkers = DynamicCpuScheduler.ComputeOptimalWorkerCount();
        Assert.InRange(hostWorkers, 2, 16);
        _output.WriteLine($"Host ({Environment.ProcessorCount} logical cores, Hybrid={DynamicCpuScheduler.IsHostHybridCpu}, Groups={DynamicCpuScheduler.HostProcessorGroupCount}) -> {hostWorkers} Auto workers");
    }
}
