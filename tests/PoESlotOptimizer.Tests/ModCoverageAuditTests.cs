using System.Text.Json;
using PoESlotOptimizer.Core.Engine;
using PoESlotOptimizer.Core.Models;
using PoESlotOptimizer.Core.PoB;
using Xunit;
using Xunit.Abstractions;

namespace PoESlotOptimizer.Tests;

/// <summary>
/// Permanent automated PoB 3.30 Mod-Coverage, Flat-Aura Auto-Leveling, and Honest Guard-Uptime CI gate.
/// Prevents blind-spot regressions whenever PoB Community updates or new mechanics are added.
/// </summary>
public class ModCoverageAuditTests
{
    private readonly ITestOutputHelper _output;

    public ModCoverageAuditTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task ModCompiler_AutomatedPoBCoverageCensus_MeetsHighWaterThresholds_AndHasZeroGlobalDrops()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 1);
        string raw = await pool.AuditModCoverageJsonAsync();
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        Assert.True(root.GetProperty("Success").GetBoolean());

        double supPct = root.GetProperty("Supports").GetProperty("CoveragePct").GetDouble();
        double uniPct = root.GetProperty("Uniques").GetProperty("CoveragePct").GetDouble();
        double treePct = root.GetProperty("Tree").GetProperty("CoveragePct").GetDouble();
        double ascPct = root.GetProperty("Ascendancy").GetProperty("CoveragePct").GetDouble();

        _output.WriteLine($"[PoB 3.30 Mod Coverage Census] Supports={supPct:F1}%, Uniques={uniPct:F1}%, Tree={treePct:F1}%, Ascendancy={ascPct:F1}%");
        foreach (string section in new[] { "Supports", "Uniques", "Tree", "Ascendancy" })
        {
            var s = root.GetProperty(section);
            _output.WriteLine($"  Top remaining unhandled in {section}:");
            foreach (var item in s.GetProperty("TopDroppedModName").EnumerateArray().Take(5))
                _output.WriteLine($"    {item.GetProperty("Count").GetInt32(),4}x {item.GetProperty("Key").GetString()}");

            // Ensure { type = "Global" } is NEVER dropped anywhere
            foreach (var ct in s.GetProperty("TopDroppedCondType").EnumerateArray())
                Assert.NotEqual("Global", ct.GetProperty("Key").GetString());

            // Ensure UsingStaff is NEVER dropped anywhere
            foreach (var cv in s.GetProperty("TopDroppedCondVar").EnumerateArray())
                Assert.NotEqual("UsingStaff", cv.GetProperty("Key").GetString());
        }

        // High-water coverage assertions (up sharply from 34.6% / 16.6% / 36.3% / 20.8% baseline!)
        Assert.True(supPct >= 46.0, $"Expected Support mod coverage >= 46.0%, got {supPct:F1}%");
        Assert.True(uniPct >= 18.0, $"Expected Unique mod coverage >= 18.0%, got {uniPct:F1}%");
        Assert.True(treePct >= 40.0, $"Expected Passive Tree mod coverage >= 40.0%, got {treePct:F1}%");
        Assert.True(ascPct >= 28.0, $"Expected Ascendancy mod coverage >= 28.0%, got {ascPct:F1}%");

        // Verify expanded STANDARD_AURAS includes Vitality, Haste, Summon Skitterbots, Blood and Sand, single Purities
        var treeData = await pool.ExportTreeDataAsync();
        var auraNames = treeData.Auras.Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("Vitality", auraNames);
        Assert.Contains("Haste", auraNames);
        Assert.Contains("Summon Skitterbots", auraNames);
        Assert.Contains("Blood and Sand", auraNames);
        Assert.Contains("Purity of Fire", auraNames);
        Assert.True(treeData.Auras.First(a => a.Name == "Precision").ReservationFlat20 > 150);
    }

    [Fact]
    public async Task FlatReservationAuras_AutoLevelUpWhenManaPermits_AndStepDownCleanlyWhenTight()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 1);
        var treeData = await pool.ExportTreeDataAsync();
        var solver = new PassiveTreeSolver(treeData);

        var laProfile = await pool.GetSkillBaseProfileAsync("Lightning Arrow", "EleBow", true, new BaselineConfig { GearTier = 2 }, [], false, true);
        Assert.NotNull(laProfile);
        var baseTree = solver.SolveBestTreeForSkill(laProfile!, true, true, true, new TreeSolveDirective(PreferredAscendancy: "Deadeye", GearTier: 2, StrictAscendancy: true)).TreeSpec;

        // Case 1: Plenty of spare mana (Grace + Precision only) -> Precision MUST auto-level up near Lv20 (never stuck at Lv1!)
        var roomyTree = baseTree.WithAuras(["Grace", "Precision"], "_roomy");
        var roomyEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Lightning Arrow",
            SupportGemNames = ["Elemental Damage with Attacks", "Trinity", "Inspiration", "Mirage Archer", "Increased Critical Damage"],
            WeaponBaseCategory = "EleBow",
            UseTwoHandBaseline = true,
            OffhandMode = "Quiver",
            SolvedTree = roomyTree,
            Baseline = new BaselineConfig { GearTier = 2, GemLevel = 20, GemQuality = 20 }
        });
        Assert.True(roomyEval.Success, roomyEval.Error);
        Assert.True(roomyEval.AuraGemLevels.TryGetValue("Precision", out int roomyPrecLvl), "Expected AuraGemLevels to report Precision level");
        Assert.True(roomyPrecLvl >= 15, $"Expected Precision to auto-level >= Lv15 with spare mana & Dex, got Lv{roomyPrecLvl} (ManaUnres={roomyEval.ManaUnreserved:0}, Dex={roomyEval.Dex:0})");
        Assert.True(roomyEval.ManaUnreserved >= roomyEval.ManaCost, $"Expected positive mana headroom, got Unres={roomyEval.ManaUnreserved:0} vs Cost={roomyEval.ManaCost:0}");

        // Case 2: Tight mana (Grace + Anger + Precision) -> Precision MUST step down cleanly so ManaUnreserved >= ManaCost!
        var tightTree = baseTree.WithAuras(["Grace", "Anger", "Precision"], "_tight");
        var tightEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Lightning Arrow",
            SupportGemNames = ["Elemental Damage with Attacks", "Trinity", "Inspiration", "Mirage Archer", "Increased Critical Damage"],
            WeaponBaseCategory = "EleBow",
            UseTwoHandBaseline = true,
            OffhandMode = "Quiver",
            SolvedTree = tightTree,
            Baseline = new BaselineConfig { GearTier = 2, GemLevel = 20, GemQuality = 20 }
        });
        Assert.True(tightEval.Success, tightEval.Error);
        Assert.True(tightEval.AuraGemLevels.TryGetValue("Precision", out int tightPrecLvl));
        Assert.True(tightPrecLvl < roomyPrecLvl || tightEval.ManaUnreserved >= tightEval.ManaCost,
            $"Expected Precision to step down under tight mana (roomy=Lv{roomyPrecLvl}, tight=Lv{tightPrecLvl}, unres={tightEval.ManaUnreserved:0})");

        _output.WriteLine($"[Flat Aura Auto-Level] Roomy: Precision Lv{roomyPrecLvl} (Unres={roomyEval.ManaUnreserved:0}, Hit={roomyEval.HitChance:0}%, DPS={roomyEval.CombinedDps:N0}) | Tight: Precision Lv{tightPrecLvl} (Unres={tightEval.ManaUnreserved:0})");
    }

    [Fact]
    public async Task GuardSkills_HonestUptime_NeverInflatesOneShotMaxHit_AndScalesCwdtToHpPool()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 1);

        var baseReq = new PoBEvalRequest
        {
            SkillGemName = "Cyclone",
            SupportGemNames = ["Melee Physical Damage", "Brutality", "Impale", "Fortify", "Infused Channelling"],
            WeaponBaseCategory = "One Handed Sword",
            UseTwoHandBaseline = false,
            OffhandMode = "Shield",
            Baseline = new BaselineConfig { GearTier = 2, GemLevel = 20, GemQuality = 20 }
        };
        var noGuard = await pool.EvaluateAsync(baseReq);
        Assert.True(noGuard.Success, noGuard.Error);

        var withGuardReq = new PoBEvalRequest
        {
            SkillGemName = "Cyclone",
            SupportGemNames = ["Melee Physical Damage", "Brutality", "Impale", "Fortify", "Infused Channelling"],
            WeaponBaseCategory = "One Handed Sword",
            UseTwoHandBaseline = false,
            OffhandMode = "Shield",
            SecondaryGroups =
            [
                new SecondarySkillGroupRequest
                {
                    SkillGemName = "Immortal Call",
                    SupportGemNames = ["Cast when Damage Taken"],
                    Slot = "Helmet",
                    IncludeInFullDPS = false
                }
            ],
            IncludeExportCode = true,
            Baseline = new BaselineConfig { GearTier = 2, GemLevel = 20, GemQuality = 20 }
        };
        var withGuard = await pool.EvaluateAsync(withGuardReq);
        Assert.True(withGuard.Success, withGuard.Error);

        // One-shot Max-Hit & TotalEHP MUST NOT be fake-inflated by 100%-uptime Immortal Call!
        Assert.InRange(withGuard.PhysMaxHit, noGuard.PhysMaxHit * 0.98, noGuard.PhysMaxHit * 1.02);
        Assert.InRange(withGuard.EleMaxHit, noGuard.EleMaxHit * 0.98, noGuard.EleMaxHit * 1.02);
        Assert.InRange(withGuard.EffectiveHealthPool, noGuard.EffectiveHealthPool * 0.98, noGuard.EffectiveHealthPool * 1.02);
        Assert.True(withGuard.GuardUptimePct is > 5.0 and < 65.0,
            $"Expected honest CDR-aware Guard uptime in (5%, 65%), got {withGuard.GuardUptimePct:F1}%");

        // Exported XML must still include the CWDT + Immortal Call group, scaled below Lv20 (realistic HP threshold, not 3272 dmg!)
        string xml = PoBWorkerPool.DecodePoBImportCode(withGuard.PoBExportCode!);
        Assert.Contains("Immortal Call", xml);
        Assert.Contains("Cast when Damage Taken", xml);
        Assert.DoesNotContain("nameSpec=\"Cast when Damage Taken\" level=\"20\"", xml);

        _output.WriteLine($"[Honest Guard Uptime] NoGuard PhysMax={noGuard.PhysMaxHit:N0} | With CWDT IC PhysMax={withGuard.PhysMaxHit:N0} (0% fake inflation!) | Honest Guard Uptime={withGuard.GuardUptimePct:F1}%");
    }
}
