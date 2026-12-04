using System.Xml.Linq;
using PoESlotOptimizer.Core.Engine;
using PoESlotOptimizer.Core.Models;
using PoESlotOptimizer.Core.PoB;
using Xunit;
using Xunit.Abstractions;

namespace PoESlotOptimizer.Tests;

/// <summary>
/// Permanent live-PoB 3.30 regression gate for v0.33.0 Pre-Share & Whole-Mechanic Coverage:
///   1. Exported PoB XML legality (zero Boots 5-6 socket overflow, zero unmet Str/Dex/Int reqs, attack mana sustain)
///   2. Unlocked primary damage skills (Righteous Fire, Smite, Mines) & native Trap/Mine/Totem/Slam supports
///   3. First-class item-granted skills (Death's Oath -> Death Aura, The Whispering Ice -> Icestorm) + View B pure import
///   4. Whole defensive engines (Ward pool + Runic bases, LowLife_ES, Damage-Taken-As, Recoup)
/// </summary>
public sealed class PreShareAndMechanicsTests
{
    private readonly ITestOutputHelper _output;

    public PreShareAndMechanicsTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task ExportedPoBXml_HasZeroSocketOverflow_ZeroRedAttributes_AndHonestAttackSustain()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 2);
        var catalog = await pool.LoadCatalogAsync();
        foreach (var u in catalog.Uniques)
        {
            u.HasLivePrice = true;
            u.ChaosPrice = u.Name is "Mageblood" or "Headhunter" or "Original Sin" ? 30_000 : 35;
            u.ListingCount = 50;
        }

        var engine = new SlotOptimizerEngine(pool, null);
        var cases = new[] { ("Cyclone", 1500.0), ("Lightning Arrow", 1500.0), ("Lightning Strike", 1500.0) };

        foreach (var (skillName, budget) in cases)
        {
            var builds = await engine.RunOptimizationAsync(catalog, null, new OptimizerSettings
            {
                SkillFilter = skillName,
                UseMaxBudget = true,
                MaxBudgetChaos = budget,
                MaxUniqueSlots = 2,
                AutoSolvePassiveTree = true,
                RequireLivePrices = false,
                HideScarceItems = false
            });
            Assert.True(builds.Count > 0, $"Empty builds for {skillName}: LastSkillError='{engine.LastSkillError}'");
            var b = builds.First(x => x.SkillName.Equals(skillName, StringComparison.OrdinalIgnoreCase));

            var exp = await pool.EvaluateAsync(new PoBEvalRequest
            {
                SkillGemName = b.SkillName,
                SupportGemNames = b.SupportGemNames,
                EquippedUniqueRawBySlot = b.EquippedUniqueRawBySlot,
                WeaponBaseCategory = b.WeaponBaseCategory,
                UseTwoHandBaseline = b.UseTwoHandBaseline,
                OffhandMode = b.OffhandMode,
                MainSkillSlot = b.MainSkillSlot,
                SecondaryGroups = b.SecondaryGroups,
                UseFullDps = b.SecondaryGroups.Count > 0,
                SolvedTree = b.SolvedTree,
                Baseline = new BaselineConfig { GearTier = b.GearTier },
                IncludeExportCode = true
            });

            Assert.True(exp.Success, exp.Error);
            Assert.False(string.IsNullOrWhiteSpace(exp.PoBExportCode));

            // 1. Zero red attribute requirements!
            Assert.True(exp.Str + 1 >= exp.ReqStr, $"{skillName}: Str {exp.Str} < ReqStr {exp.ReqStr}");
            Assert.True(exp.Dex + 1 >= exp.ReqDex, $"{skillName}: Dex {exp.Dex} < ReqDex {exp.ReqDex}");
            Assert.True(exp.Int + 1 >= exp.ReqInt, $"{skillName}: Int {exp.Int} < ReqInt {exp.ReqInt}");

            // 2. Honest Attack Mana sustain (either mana leech or regen covers cost/sec, or EB/Life cost)
            double manaSustainPerSec = exp.NetManaRegen + exp.ManaLeechGainRate;
            double manaDrainPerSec = exp.ManaCost * exp.Speed;
            if (exp.ManaCost > 0.5 && exp.EsCost < 0.5 && exp.LifeCost < 0.5)
            {
                Assert.True(exp.ManaLeechGainRate > 0.1 || manaSustainPerSec >= manaDrainPerSec * 0.85,
                    $"{skillName}: Attack OOM! cost={exp.ManaCost:F1}@{exp.Speed:F2}/s ({manaDrainPerSec:F1}/s) vs regen={exp.NetManaRegen:F1} + leech={exp.ManaLeechGainRate:F1}");
            }

            // 3. Zero per-slot socket overflows in exported PoB XML (e.g. NEVER > 4 gems in Boots/Helmet/Gloves!)
            string xml = PoBWorkerPool.DecodePoBImportCode(exp.PoBExportCode!);
            var doc = XDocument.Parse(xml);
            foreach (var sk in doc.Descendants("Skill"))
            {
                string slot = sk.Attribute("slot")?.Value ?? "";
                int gemCount = sk.Elements("Gem").Count();
                int slotCap = slot switch
                {
                    "Helmet" or "Gloves" or "Boots" => 4,
                    "Body Armour" => 6,
                    "Weapon 2" => 3,
                    _ => 6
                };
                Assert.True(gemCount <= slotCap,
                    $"{skillName}: Socket overflow in exported PoB XML! Slot '{slot}' has {gemCount} gems (cap {slotCap})");
            }

            _output.WriteLine($"[Export Legality OK] {skillName}: Attr={exp.Str:0}/{exp.Dex:0}/{exp.Int:0} (req {exp.ReqStr:0}/{exp.ReqDex:0}/{exp.ReqInt:0}), ManaSustain={manaSustainPerSec:F1}/s (leech={exp.ManaLeechGainRate:F1})");
        }
    }

    [Fact]
    public async Task UnlockedGemsAndSupports_RighteousFire_Smite_Mines_AndNativeSupports_WorkInPoB()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 1);
        var catalog = await pool.LoadCatalogAsync();

        var skillNames = new HashSet<string>(catalog.ActiveSkills.Select(s => s.Name), StringComparer.OrdinalIgnoreCase);
        Assert.Contains("Righteous Fire", skillNames);
        Assert.Contains("Smite", skillNames);
        Assert.Contains("Icicle Mine", skillNames);
        Assert.Contains("Pyroclast Mine", skillNames);
        Assert.Contains("Stormblast Mine", skillNames);

        var supNames = new HashSet<string>(catalog.SupportGems.Select(s => s.Name), StringComparer.OrdinalIgnoreCase);
        Assert.Contains("Trap and Mine Damage", supNames);
        Assert.Contains("Charged Traps", supNames);
        Assert.Contains("Cluster Traps", supNames);
        Assert.Contains("Swift Assembly", supNames);
        Assert.Contains("Multiple Totems", supNames);
        Assert.Contains("Focused Ballista", supNames);
        Assert.Contains("Overexertion", supNames);

        // Delivery-converting proxy supports MUST remain excluded from naive 6L slot filling
        Assert.DoesNotContain("Spell Totem", supNames);
        Assert.DoesNotContain("Trap", supNames);
        Assert.DoesNotContain("High-Impact Mine", supNames);
        Assert.DoesNotContain("Cast On Critical Strike", supNames);
        Assert.DoesNotContain("Blasphemy", supNames);

        // Live PoB evaluation of Righteous Fire & Smite
        var rfEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Righteous Fire",
            SupportGemNames = ["Burning Damage", "Elemental Focus", "Efficacy", "Swift Affliction", "Concentrated Effect"],
            WeaponBaseCategory = "Spell",
            UseTwoHandBaseline = false,
            Baseline = new BaselineConfig { GearTier = 1 }
        });
        Assert.True(rfEval.Success, rfEval.Error);
        Assert.True(rfEval.CombinedDps >= 10_000, $"Expected Righteous Fire DPS >= 10k, got {rfEval.CombinedDps:N0}");

        var smiteEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Smite",
            SupportGemNames = ["Elemental Damage with Attacks", "Multistrike", "Lightning Penetration", "Ruthless", "Fortify"],
            WeaponBaseCategory = "EleSword",
            UseTwoHandBaseline = false,
            Baseline = new BaselineConfig { GearTier = 1 }
        });
        Assert.True(smiteEval.Success, smiteEval.Error);
        Assert.True(smiteEval.CombinedDps >= 10_000, $"Expected Smite DPS >= 10k, got {smiteEval.CombinedDps:N0}");

        _output.WriteLine($"[Unlocked Gems OK] Righteous Fire DPS={rfEval.CombinedDps:N0}, Smite DPS={smiteEval.CombinedDps:N0}");
    }

    [Fact]
    public async Task ItemGrantedSkills_DeathsOathAndWhisperingIce_DiscoverEvaluateAndImportInViewB()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 1);
        var catalog = await pool.LoadCatalogAsync();

        var itemSkills = catalog.ActiveSkills.Where(s => s.IsItemGranted).ToList();
        _output.WriteLine($"Discovered {itemSkills.Count} first-class item-granted skills: {string.Join(", ", itemSkills.Take(12).Select(s => s.Name))}");
        Assert.True(itemSkills.Count >= 10, $"Expected >= 10 item-granted skills, got {itemSkills.Count}");

        var deathAura = itemSkills.FirstOrDefault(s => s.GrantedByUniqueName.Equals("Death's Oath", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(deathAura);
        Assert.Equal("Body Armour", deathAura!.GrantedBySlot);

        var icestorm = itemSkills.FirstOrDefault(s => s.GrantedByUniqueName.Equals("The Whispering Ice", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(icestorm);
        Assert.Equal("Weapon 1", icestorm!.GrantedBySlot);

        // 1. Live PoB profile & 6-support evaluation of Death's Oath (Death Aura)
        var doProf = await pool.GetSkillBaseProfileAsync(
            deathAura.Name, "Spell", false, new BaselineConfig { GearTier = 1 }, [], false, true,
            grantedByUniqueName: deathAura.GrantedByUniqueName,
            grantedSkillId: deathAura.GrantedSkillId,
            grantedSkillLevel: deathAura.GrantedSkillLevel);
        Assert.NotNull(doProf);
        Assert.True(doProf!.BaseCombinedDps > 1_000, $"Expected Death Aura base DPS > 1,000, got {doProf.BaseCombinedDps:N0}");
        Assert.NotEmpty(doProf.CompatibleSupports);

        var doEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = deathAura.Name,
            GrantedByUniqueName = deathAura.GrantedByUniqueName,
            GrantedSkillId = deathAura.GrantedSkillId,
            GrantedSkillLevel = deathAura.GrantedSkillLevel,
            MainSkillSlot = "Body Armour",
            SupportGemNames = ["Void Manipulation", "Swift Affliction", "Efficacy", "Lifetap", "Concentrated Effect", "Less Duration"],
            WeaponBaseCategory = "Spell",
            UseTwoHandBaseline = false,
            Baseline = new BaselineConfig { GearTier = 2 },
            IncludeExportCode = true
        });
        Assert.True(doEval.Success, doEval.Error);
        Assert.True(doEval.CombinedDps >= 10_000, $"Expected 6-support Death Aura DPS >= 10k (bare 0-tree baseline), got {doEval.CombinedDps:N0}");
        Assert.False(string.IsNullOrWhiteSpace(doEval.PoBExportCode));

        // 2. Live PoB evaluation of The Whispering Ice (Icestorm)
        var wiEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = icestorm.Name,
            GrantedByUniqueName = icestorm.GrantedByUniqueName,
            GrantedSkillId = icestorm.GrantedSkillId,
            GrantedSkillLevel = icestorm.GrantedSkillLevel,
            MainSkillSlot = "Weapon 1",
            SupportGemNames = ["Spell Cascade", "Hypothermia", "Cold Penetration", "Elemental Focus", "Controlled Destruction", "Concentrated Effect"],
            WeaponBaseCategory = "Staff",
            UseTwoHandBaseline = true,
            Baseline = new BaselineConfig { GearTier = 2 }
        });
        Assert.True(wiEval.Success, wiEval.Error);
        Assert.True(wiEval.CombinedDps >= 1_000, $"Expected Whispering Ice Icestorm DPS >= 1k (bare 0-tree baseline), got {wiEval.CombinedDps:N0}");

        // 3. View B import of a pure Death's Oath PoB XML (zero active skill gems, only Body Armour supports!)
        string doXml = PoBWorkerPool.DecodePoBImportCode(doEval.PoBExportCode!);
        var importedDo = await pool.SetImportedBuildOnAllWorkersAsync(doXml);
        Assert.Equal("Death Aura", importedDo.MainSkillName);
        Assert.True(importedDo.MainSupportNames.Count >= 4, $"Expected >= 4 imported Death Aura supports, got {importedDo.MainSupportNames.Count}");

        _output.WriteLine($"[Item-Granted Skills OK] Death Aura DPS={doEval.CombinedDps:N0} (View B import='{importedDo.MainSkillName}', {importedDo.MainSupportNames.Count} supports) | Icestorm DPS={wiEval.CombinedDps:N0}");
    }

    [Fact]
    public async Task WholeDefensiveEngines_Ward_TakenAs_AndRecoup_CompileAndEvaluateInPoB()
    {
        using var pool = await PoBWorkerPool.CreateAsync(workerCount: 1);
        var features = await pool.ExportModFeaturesAsync();

        // Verify Ward, Taken-As, and Recoup defensive ModFeatureVec lanes compile directly from PoB ModList
        Assert.True(features.Uniques.TryGetValue("Lightning Coil", out var lc));
        Assert.True(lc!.BaseVec.PhysTakenAsEle >= 0.45f, $"Expected Lightning Coil PhysTakenAsEle >= 0.45, got {lc.BaseVec.PhysTakenAsEle:F2}");

        Assert.True(features.Uniques.TryGetValue("Cloak of Flame", out var cof));
        Assert.True(cof!.BaseVec.PhysTakenAsEle >= 0.35f, $"Expected Cloak of Flame PhysTakenAsEle >= 0.35, got {cof.BaseVec.PhysTakenAsEle:F2}");

        Assert.True(features.Uniques.TryGetValue("Faithguard", out var fg));
        Assert.True(fg!.BaseVec.IncWard > 0f || fg.BaseVec.FlatWard > 0f,
            $"Expected Faithguard Ward features > 0, got Flat={fg.BaseVec.FlatWard}, Inc={fg.BaseVec.IncWard}");

        // Verify Ward defense profile generates Runic bases & real PoB out.Ward > 0!
        var wardEval = await pool.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = "Arc",
            SupportGemNames = ["Spell Echo", "Controlled Destruction"],
            WeaponBaseCategory = "Spell",
            SolvedTree = new SolvedTreeSpec { DefenseProfile = "Ward", ClassId = 3, AscendClassId = 1 },
            Baseline = new BaselineConfig { GearTier = 2 }
        });
        Assert.True(wardEval.Success, wardEval.Error);
        Assert.True(wardEval.Ward >= 400, $"Expected Runic Ward profile Ward >= 400 in PoB, got {wardEval.Ward:N0}");

        _output.WriteLine($"[Defensive Engines OK] Ward={wardEval.Ward:N0} | LightningCoil TakenAs={lc.BaseVec.PhysTakenAsEle:P0} | CloakOfFlame TakenAs={cof.BaseVec.PhysTakenAsEle:P0}");
    }
}
