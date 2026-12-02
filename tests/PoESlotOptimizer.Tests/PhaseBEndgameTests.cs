using PoESlotOptimizer.Core.Engine;
using PoESlotOptimizer.Core.Models;
using PoESlotOptimizer.Core.PoB;
using Xunit;
using Xunit.Abstractions;

namespace PoESlotOptimizer.Tests;

public sealed class PhaseBEndgameTests
{
    private readonly ITestOutputHelper _output;

    public PhaseBEndgameTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void EndgameScalingCatalog_EldritchImplicits_MatchSkillMechanicsAndStayLegal()
    {
        // 1. Starter/Map tiers (< 2) stay clean with zero Eldritch implicits
        var starterStrike = new SkillBaseProfile
        {
            SkillName = "Boneshatter",
            IsAttack = true,
            IsMelee = true,
            BasePhysHit = 500f,
            GemTags = ["attack", "melee", "strike", "physical"]
        };
        var t1 = EndgameScalingCatalog.SelectEldritchImplicits(starterStrike, ["Pride", "Determination"], "Armour", "", gearTier: 1, buildClear: true, buildEhp: true);
        Assert.Empty(t1.ImplicitsBySlot);

        // 2. Endgame Strike Melee gets +1 Strike + Maim on Gloves, Pride Effect on Body, Res Eff on Helm, Action Speed on Boots
        var t3Strike = EndgameScalingCatalog.SelectEldritchImplicits(starterStrike, ["Pride", "Determination"], "Armour", "", gearTier: 3, buildClear: true, buildEhp: true);
        Assert.Equal(4, t3Strike.ImplicitsBySlot.Count);
        Assert.All(t3Strike.ImplicitsBySlot.Values, pair => Assert.Equal(2, pair.Count));
        Assert.Contains(t3Strike.ImplicitsBySlot["Gloves"], m => m.Contains("Strike Skills target 1 additional"));
        Assert.Contains(t3Strike.ImplicitsBySlot["Gloves"], m => m.Contains("Maim on Hit"));
        Assert.Contains(t3Strike.ImplicitsBySlot["Body Armour"], m => m.Contains("Pride has 26% increased Aura Effect"));
        Assert.Contains(t3Strike.ImplicitsBySlot["Helmet"], m => m.Contains("9% increased Mana Reservation Efficiency"));
        Assert.Contains(t3Strike.ImplicitsBySlot["Boots"], m => m.Contains("5% increased Action Speed"));

        // 3. Hit Lightning Spell gets Unnerve + Lightning Exposure on Gloves with slot-gated buff flag "Unnerved:Gloves"
        var arcProf = new SkillBaseProfile
        {
            SkillName = "Arc",
            IsSpell = true,
            BaseLightHit = 800f,
            GemTags = ["spell", "lightning", "chaining"]
        };
        var t3Arc = EndgameScalingCatalog.SelectEldritchImplicits(arcProf, ["Wrath", "Determination"], "Armour", "", gearTier: 3, buildClear: true, buildEhp: true);
        Assert.Contains(t3Arc.ImplicitsBySlot["Gloves"], m => m.Contains("Unnerve"));
        Assert.Contains(t3Arc.ImplicitsBySlot["Gloves"], m => m.Contains("Lightning Exposure"));
        Assert.Contains("Unnerved:Gloves", t3Arc.UnlockedBuffFlags);

        // 4. Fire DoT gets Fire DoT Multi + faster Ignites on Boots
        var igniteProf = new SkillBaseProfile
        {
            SkillName = "Fire Trap",
            IsSpell = true,
            IsDoT = true,
            BaseFireHit = 600f,
            GemTags = ["spell", "fire", "duration"]
        };
        var t3Dot = EndgameScalingCatalog.SelectEldritchImplicits(igniteProf, ["Malevolence", "Determination"], "Armour", "", gearTier: 3, buildClear: true, buildEhp: true);
        Assert.Contains(t3Dot.ImplicitsBySlot["Gloves"], m => m.Contains("Fire Damage over Time Multiplier"));
        Assert.Contains(t3Dot.ImplicitsBySlot["Boots"], m => m.Contains("Ignites you inflict deal Damage 7% Faster"));
    }

    [Fact]
    public void EndgameScalingCatalog_WatchersEyeEnlightenAndFlaskUptime_AreStrictlyAntiPoBWarrior()
    {
        Assert.Equal(3, EndgameScalingCatalog.MaxAllowedEnlightenLevel);

        var physProfile = new SkillBaseProfile
        {
            SkillName = "Boneshatter",
            IsAttack = true,
            IsMelee = true,
            BasePhysHit = 500f,
            GemTags = ["attack", "melee", "strike", "physical"]
        };

        // Tier 2: strictly 1-mod Watcher's Eye (~150c)
        var weT2 = EndgameScalingCatalog.BuildRealisticWatchersEye(physProfile, ["Pride", "Determination"], isCI: false, isCrit: false, gearTier: 2);
        Assert.NotNull(weT2);
        Assert.Equal(EndgameScalingCatalog.WatchersEyeMidCostChaos, weT2.Value.EstimatedChaos);
        int auraLinesT2 = weT2.Value.RawText.Split('\n').Count(l => l.Contains("while affected by", StringComparison.OrdinalIgnoreCase) || l.Contains("while using", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1, auraLinesT2);

        // Tier 3: strictly at most 2 mods from TWO DIFFERENT auras (never double/triple same-aura!)
        var weT3 = EndgameScalingCatalog.BuildRealisticWatchersEye(physProfile, ["Pride", "Determination"], isCI: false, isCrit: false, gearTier: 3);
        Assert.NotNull(weT3);
        Assert.Equal(EndgameScalingCatalog.WatchersEyeHighCostChaos, weT3.Value.EstimatedChaos);
        var auraLinesT3 = weT3.Value.RawText.Split('\n')
            .Where(l => l.Contains("while affected by", StringComparison.OrdinalIgnoreCase) || l.Contains("while using", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.Equal(2, auraLinesT3.Count);
        Assert.Single(auraLinesT3, l => l.Contains("Pride", StringComparison.OrdinalIgnoreCase));
        Assert.Single(auraLinesT3, l => l.Contains("Determination", StringComparison.OrdinalIgnoreCase));

        // Honest Pinnacle Boss flask uptime: 1-use burst flasks disallowed on non-Pathfinder/non-Traitor bosses
        var (allowNormal, pctNormal, noteNormal) = EndgameScalingCatalog.EvaluateHonestFlaskUptime(
            "Inquisitor", "", ["Diamond", "Silver", "Granite", "Quicksilver"], isBossConfig: true);
        Assert.False(allowNormal);
        Assert.True(pctNormal <= 70.0);
        Assert.Contains("OFF", noteNormal);

        // Pathfinder or Balbala (The Traitor) genuinely sustains boss flasks
        var (allowPf, pctPf, _) = EndgameScalingCatalog.EvaluateHonestFlaskUptime(
            "Pathfinder", "", ["BottledFaith", "Diamond", "TasteOfHate", "Quicksilver"], isBossConfig: true);
        Assert.True(allowPf);
        Assert.True(pctPf >= 90.0);

        var (allowTraitor, pctTraitor, _) = EndgameScalingCatalog.EvaluateHonestFlaskUptime(
            "Inquisitor", "Balbala", ["BottledFaith", "Diamond", "Granite"], isBossConfig: true);
        Assert.True(allowTraitor);
        Assert.True(pctTraitor >= 90.0);
    }

    [Fact]
    public async Task LivePoB_EldritchSlotGating_WatchersEye_Enlighten3_AndHonestBossFlasks()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();

        // Find a real allocated jewel socket from the passive tree solver
        var treeData = await pool.ExportTreeDataAsync();
        var treeSolver = new PassiveTreeSolver(treeData!);

        var arcProfile = await pool.GetSkillBaseProfileAsync("Arc", "Spell", false, new BaselineConfig { GearTier = 3 }, [], false, true);
        Assert.NotNull(arcProfile);
        var solved = treeSolver.SolveBestTreeForSkill(arcProfile!, true, true, true, new TreeSolveDirective(GearTier: 3));
        var baseTree = solved.TreeSpec;

        // 1. Verify Eldritch Implicits strictly increase live PoB DPS on Arc
        var noEldTree = new SolvedTreeSpec
        {
            ClassId = baseTree.ClassId,
            AscendClassId = baseTree.AscendClassId,
            ClassName = baseTree.ClassName,
            AscendancyName = baseTree.AscendancyName,
            NodeIds = baseTree.NodeIds,
            MasterySelections = baseTree.MasterySelections,
            AuraGemNames = ["Wrath", "Determination"],
            AuraEnlightenLevel = 0,
            DefenseProfile = baseTree.DefenseProfile,
            AnointNotable = baseTree.AnointNotable,
            ActiveFlasks = ["Diamond", "Silver", "Granite", "Quicksilver"],
            GeneratedBuffFlags = [],
            TreeHash = baseTree.TreeHash + "_noeld"
        };
        var withEldTree = new SolvedTreeSpec
        {
            ClassId = baseTree.ClassId,
            AscendClassId = baseTree.AscendClassId,
            ClassName = baseTree.ClassName,
            AscendancyName = baseTree.AscendancyName,
            NodeIds = baseTree.NodeIds,
            MasterySelections = baseTree.MasterySelections,
            AuraGemNames = ["Wrath", "Determination"],
            AuraEnlightenLevel = 0,
            DefenseProfile = baseTree.DefenseProfile,
            AnointNotable = baseTree.AnointNotable,
            ActiveFlasks = ["Diamond", "Silver", "Granite", "Quicksilver"],
            EldritchImplicitsBySlot = new Dictionary<string, List<string>>
            {
                ["Body Armour"] = ["15% increased effect of Non-Curse Auras from your Skills", "Wrath has 26% increased Aura Effect"],
                ["Helmet"] = ["9% increased Mana Reservation Efficiency of Skills", "7% of Physical Damage from Hits taken as Cold Damage"],
                ["Gloves"] = ["25% chance to Unnerve Enemies for 4 seconds on Hit", "Inflict Lightning Exposure on Hit, applying -13% to Lightning Resistance"],
                ["Boots"] = ["5% increased Action Speed", "22% increased Cooldown Recovery Rate of Travel Skills"]
            },
            GeneratedBuffFlags = ["Unnerved:Gloves"],
            TreeHash = baseTree.TreeHash + "_witheld"
        };

        var baseline = new BaselineConfig { GearTier = 3, CharacterLevel = 95, IsBossConfig = true };
        var sups = new List<string> { "Spell Echo", "Lightning Penetration", "Controlled Destruction", "Added Lightning Damage", "Elemental Focus" };

        var evNoEld = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Arc",
            SupportGemNames = sups,
            WeaponBaseCategory = "Spell",
            UseTwoHandBaseline = false,
            OffhandMode = "Shield",
            SolvedTree = noEldTree,
            Baseline = baseline
        });
        var evWithEld = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Arc",
            SupportGemNames = sups,
            WeaponBaseCategory = "Spell",
            UseTwoHandBaseline = false,
            OffhandMode = "Shield",
            SolvedTree = withEldTree,
            Baseline = baseline
        });

        _output.WriteLine($"Arc without Eldritch: DPS={evNoEld.CombinedDps:N0}, UnresMana={evNoEld.ManaUnreserved:0}");
        _output.WriteLine($"Arc with Eldritch:    DPS={evWithEld.CombinedDps:N0}, UnresMana={evWithEld.ManaUnreserved:0} (+{(evWithEld.CombinedDps / Math.Max(1, evNoEld.CombinedDps) - 1) * 100:F1}%)");
        Assert.True(evNoEld.Success && evWithEld.Success);
        Assert.True(evWithEld.CombinedDps > evNoEld.CombinedDps * 1.15, $"Expected Eldritch to boost Arc DPS by >15%, got {evNoEld.CombinedDps:N0} -> {evWithEld.CombinedDps:N0}");
        Assert.True(evWithEld.ManaUnreserved > evNoEld.ManaUnreserved, "Expected Helmet 9% Mana Res Eff Eldritch implicit to increase unreserved mana!");

        // 2. Verify Slot-Gated Buff Honesty: equipping a Unique in Gloves disables "Unnerved:Gloves" inside PoB!
        string dummyUniqueGloves = "Rarity: UNIQUE\nSadima's Touch\nWool Gloves\nImplicits: 0\n+18 to maximum Energy Shield\n";
        var evGloveUnique = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Arc",
            SupportGemNames = sups,
            WeaponBaseCategory = "Spell",
            UseTwoHandBaseline = false,
            OffhandMode = "Shield",
            EquippedUniqueRawBySlot = new Dictionary<string, string> { ["Gloves"] = dummyUniqueGloves },
            SolvedTree = withEldTree,
            Baseline = baseline
        });
        // Same unique gloves WITHOUT "Unnerved:Gloves" in GeneratedBuffFlags must produce IDENTICAL DPS!
        var withEldNoFlag = new SolvedTreeSpec
        {
            ClassId = withEldTree.ClassId,
            AscendClassId = withEldTree.AscendClassId,
            ClassName = withEldTree.ClassName,
            AscendancyName = withEldTree.AscendancyName,
            NodeIds = withEldTree.NodeIds,
            MasterySelections = withEldTree.MasterySelections,
            AuraGemNames = withEldTree.AuraGemNames,
            AuraEnlightenLevel = 0,
            DefenseProfile = withEldTree.DefenseProfile,
            AnointNotable = withEldTree.AnointNotable,
            ActiveFlasks = withEldTree.ActiveFlasks,
            EldritchImplicitsBySlot = withEldTree.EldritchImplicitsBySlot,
            GeneratedBuffFlags = [],
            TreeHash = withEldTree.TreeHash + "_noflag"
        };
        var evGloveUniqueNoFlag = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Arc",
            SupportGemNames = sups,
            WeaponBaseCategory = "Spell",
            UseTwoHandBaseline = false,
            OffhandMode = "Shield",
            EquippedUniqueRawBySlot = new Dictionary<string, string> { ["Gloves"] = dummyUniqueGloves },
            SolvedTree = withEldNoFlag,
            Baseline = baseline
        });
        _output.WriteLine($"Slot-gated Unique Gloves check: withFlag={evGloveUnique.CombinedDps:N0} vs withoutFlag={evGloveUniqueNoFlag.CombinedDps:N0}");
        Assert.InRange(evGloveUnique.CombinedDps, evGloveUniqueNoFlag.CombinedDps * 0.999, evGloveUniqueNoFlag.CombinedDps * 1.001);

        // 3. Verify Enlighten Lv3 frees unreserved mana AND Lua strictly clamps Enlighten level to <= 3!
        var withEnl3 = new SolvedTreeSpec
        {
            ClassId = withEldTree.ClassId,
            AscendClassId = withEldTree.AscendClassId,
            ClassName = withEldTree.ClassName,
            AscendancyName = withEldTree.AscendancyName,
            NodeIds = withEldTree.NodeIds,
            MasterySelections = withEldTree.MasterySelections,
            AuraGemNames = ["Wrath", "Determination"],
            AuraEnlightenLevel = 3,
            DefenseProfile = withEldTree.DefenseProfile,
            AnointNotable = withEldTree.AnointNotable,
            ActiveFlasks = withEldTree.ActiveFlasks,
            EldritchImplicitsBySlot = withEldTree.EldritchImplicitsBySlot,
            GeneratedBuffFlags = withEldTree.GeneratedBuffFlags,
            TreeHash = withEldTree.TreeHash + "_enl3"
        };
        var withEnl4Attempt = new SolvedTreeSpec
        {
            ClassId = withEldTree.ClassId,
            AscendClassId = withEldTree.AscendClassId,
            ClassName = withEldTree.ClassName,
            AscendancyName = withEldTree.AscendancyName,
            NodeIds = withEldTree.NodeIds,
            MasterySelections = withEldTree.MasterySelections,
            AuraGemNames = ["Wrath", "Determination"],
            AuraEnlightenLevel = 4, // Attempt to cheat Enlighten 4 — Lua MUST clamp to 3!
            DefenseProfile = withEldTree.DefenseProfile,
            AnointNotable = withEldTree.AnointNotable,
            ActiveFlasks = withEldTree.ActiveFlasks,
            EldritchImplicitsBySlot = withEldTree.EldritchImplicitsBySlot,
            GeneratedBuffFlags = withEldTree.GeneratedBuffFlags,
            TreeHash = withEldTree.TreeHash + "_enl4"
        };
        var evEnl3 = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Arc", SupportGemNames = sups, WeaponBaseCategory = "Spell", UseTwoHandBaseline = false, OffhandMode = "Shield",
            SolvedTree = withEnl3, Baseline = baseline
        });
        var evEnl4Attempt = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Arc", SupportGemNames = sups, WeaponBaseCategory = "Spell", UseTwoHandBaseline = false, OffhandMode = "Shield",
            SolvedTree = withEnl4Attempt, Baseline = baseline
        });
        _output.WriteLine($"Enlighten UnresMana: Lv0={evWithEld.ManaUnreserved:0} -> Lv3={evEnl3.ManaUnreserved:0} | Lv4Attempt(clamped)={evEnl4Attempt.ManaUnreserved:0}");
        Assert.True(evEnl3.ManaUnreserved > evWithEld.ManaUnreserved, "Enlighten Lv3 must free unreserved mana!");
        Assert.Equal(Math.Round(evEnl3.ManaUnreserved, 1), Math.Round(evEnl4Attempt.ManaUnreserved, 1));

        // 4. Verify Honest Boss Flask Guard: BottledFaith on a non-Pathfinder Pinnacle Boss MUST stay inactive!
        var bfNonPfTree = new SolvedTreeSpec
        {
            ClassId = noEldTree.ClassId,
            AscendClassId = noEldTree.AscendClassId,
            ClassName = noEldTree.ClassName,
            AscendancyName = "Elementalist",
            NodeIds = noEldTree.NodeIds,
            MasterySelections = noEldTree.MasterySelections,
            AuraGemNames = noEldTree.AuraGemNames,
            DefenseProfile = noEldTree.DefenseProfile,
            ActiveFlasks = ["BottledFaith", "Silver", "Granite", "Quicksilver"],
            TreeHash = noEldTree.TreeHash + "_bf_nonpf"
        };
        var noBfTree = new SolvedTreeSpec
        {
            ClassId = noEldTree.ClassId,
            AscendClassId = noEldTree.AscendClassId,
            ClassName = noEldTree.ClassName,
            AscendancyName = "Elementalist",
            NodeIds = noEldTree.NodeIds,
            MasterySelections = noEldTree.MasterySelections,
            AuraGemNames = noEldTree.AuraGemNames,
            DefenseProfile = noEldTree.DefenseProfile,
            ActiveFlasks = ["Silver", "Granite", "Quicksilver"],
            TreeHash = noEldTree.TreeHash + "_nobf"
        };
        var evBfNonPf = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Arc", SupportGemNames = sups, WeaponBaseCategory = "Spell", UseTwoHandBaseline = false, OffhandMode = "Shield",
            SolvedTree = bfNonPfTree, Baseline = baseline
        });
        var evNoBf = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Arc", SupportGemNames = sups, WeaponBaseCategory = "Spell", UseTwoHandBaseline = false, OffhandMode = "Shield",
            SolvedTree = noBfTree, Baseline = baseline
        });
        _output.WriteLine($"Honest Boss Flask Guard (Elementalist): BottledFaith={evBfNonPf.CombinedDps:N0} vs NoBottledFaith={evNoBf.CombinedDps:N0}");
        Assert.InRange(evBfNonPf.CombinedDps, evNoBf.CombinedDps * 0.999, evNoBf.CombinedDps * 1.001);
    }

    [Fact]
    public async Task LivePoB_EndgameTier3Optimization_ProducesHonestHighEndBuilds()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();
        var engine = new SlotOptimizerEngine(pool);

        string[] skills = ["Arc", "Lightning Arrow", "Boneshatter", "Penance Brand of Conduction"];
        foreach (var sk in skills)
        {
            var settings = new OptimizerSettings
            {
                MaxUniqueSlots = 2,
                UseMaxBudget = true,
                MaxBudgetChaos = 12_000, // Tier 3 High Endgame
                BuildAccuracy = true,
                BuildClear = true,
                BuildEhp = true,
                RequireLivePrices = false,
                SkillFilter = sk
            };

            var builds = await engine.RunOptimizationAsync(catalog, null, settings);
            var b = Assert.Single(builds, x => x.SkillName.Equals(sk, StringComparison.OrdinalIgnoreCase));
            var tree = b.SolvedTree;
            Assert.NotNull(tree);

            _output.WriteLine(
                $"{b.SkillDisplayName,-38} | Lv{b.CharacterLevel} {tree!.AscendancyLabel,-12} | {b.WeaponTopologyLabel,-11} | " +
                $"PoB={b.PoBDps,11:N0} | EHP={b.EffectiveHealthPool,7:N0} | Clear={b.ClearScore,3:0} | Cost={b.TotalCostChaos,6:N0}c | " +
                $"Enl={tree.AuraEnlightenLevel} | WE={(string.IsNullOrEmpty(tree.WatchersEyeLabel) ? "none" : tree.WatchersEyeLabel)} | " +
                $"Flasks=[{string.Join(",", tree.ActiveFlasks)}] | {tree.EldritchSummary}");

            Assert.Equal(95, b.CharacterLevel);
            Assert.True(tree.AuraEnlightenLevel <= 3, $"Enlighten level exceeded 3: {tree.AuraEnlightenLevel}");
            Assert.DoesNotContain(b.SupportGemNames, s => s.Contains("Empower", StringComparison.OrdinalIgnoreCase) || s.Contains("Enlighten", StringComparison.OrdinalIgnoreCase));
            Assert.True(tree.EldritchImplicitsBySlot.Count >= 3, $"Expected Tier 3 Eldritch Implicits on {sk}");
            Assert.Contains(b.Slots, s => s.Kind == "Implicits");
            Assert.Contains(b.Slots, s => s.Kind == "Flasks");

            // Non-Pathfinder/non-Traitor Pinnacle Boss builds must NEVER pick BottledFaith or DyingSun!
            bool hasFlaskEngine = tree.AscendancyName.Equals("Pathfinder", StringComparison.OrdinalIgnoreCase)
                || tree.TimelessJewelName.Contains("Balbala", StringComparison.OrdinalIgnoreCase);
            if (!hasFlaskEngine)
            {
                Assert.DoesNotContain("BottledFaith", tree.ActiveFlasks);
                Assert.DoesNotContain("DyingSun", tree.ActiveFlasks);
            }
        }
    }

    [Fact]
    public async Task LivePoB_NebulisPragmatismNoHallucination_AndHyperbandPromotesPenanceBrand()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 4);
        var catalog = await pool.LoadCatalogAsync();
        var features = await pool.ExportModFeaturesAsync();

        // 1. Verify Nebulis does NOT map {FireResistOver75, ColdResistOver75, LightningResistOver75} to AllAttr!
        Assert.True(features.Uniques.TryGetValue("Nebulis", out var nebFeat));
        Assert.DoesNotContain(nebFeat!.TaggedDeltas, d => string.Equals(d.BilinearAxis, "AllAttr", StringComparison.OrdinalIgnoreCase));

        // 2. Verify Pragmatism nets ~0 GemLevels on a 6-link Body Armour (+12 - 2*6 = 0, NOT +12!)
        Assert.True(features.Uniques.TryGetValue("Pragmatism", out var pragFeat));
        float pragBodyLevels = pragFeat!.BaseVec.GemLevels
            + pragFeat.TaggedDeltas.Where(d => d.SocketedInSlot == "Body Armour").Sum(d => d.Delta.GemLevels);
        _output.WriteLine($"Pragmatism Body Armour net 6L GemLevels = {pragBodyLevels:F1} (must be <= 1)");
        Assert.True(pragBodyLevels <= 1.0f, $"Pragmatism hallucinated +{pragBodyLevels} GemLevels on a 6-link!");

        // 3. Verify Hyperband (> 30 skills sweep including Penance Brand of Conduction!) promotes it to Phase B
        //    and reaches > 15M live PoB DPS with Auto Brand Recall (never trapped on 169k Nebulis+Pragmatism!)
        var subSkills = catalog.ActiveSkills
            .Where(s => !s.IsMinion)
            .OrderBy(s => s.Name.Equals("Penance Brand of Conduction", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .Take(35)
            .ToList();
        var subCatalog = new PoBCatalog
        {
            PoBVersion = catalog.PoBVersion,
            ActiveSkills = subSkills,
            SupportGems = catalog.SupportGems,
            AllGemNames = catalog.AllGemNames,
            Uniques = catalog.Uniques
        };

        var engine = new SlotOptimizerEngine(pool);
        var settings = new OptimizerSettings
        {
            MaxUniqueSlots = 2,
            MaxSkillsToEvaluate = 35,
            UseMaxBudget = false,
            BuildAccuracy = true,
            BuildClear = true,
            BuildEhp = true,
            RequireLivePrices = false
        };
        var builds = await engine.RunOptimizationAsync(subCatalog, null, settings);
        var pb = Assert.Single(builds, b => b.SkillName.Equals("Penance Brand of Conduction", StringComparison.OrdinalIgnoreCase));
        _output.WriteLine($"Hyperband 35-skill sweep -> Penance Brand of Conduction: {pb.SkillDisplayName} | Tier={pb.GearTier} Lv={pb.CharacterLevel} Gem={pb.MainGemLevel} Cnt={pb.MainSkillCount} | Crit={pb.CritChance:F1}% CM={pb.CritMultiplier:F2} Spd={pb.Speed:F2} EHP={pb.EffectiveHealthPool:N0} Mana={pb.ManaUnreserved:0} | {pb.AscendancyDisplay} | PoB={pb.PoBDps:N0} | Supports={pb.SupportsSummary} | Tree={pb.TreeSummaryLine} | Uniques={pb.UniquesSummary}");
        Assert.True(pb.PoBDps >= 15_000_000, $"Expected Hyperband Penance Brand of Conduction >= 15M DPS, got {pb.PoBDps:N0} ({pb.UniquesSummary})");
        Assert.DoesNotContain("Pragmatism", pb.UniquesSummary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Nebulis", pb.UniquesSummary, StringComparison.OrdinalIgnoreCase);
    }
}
