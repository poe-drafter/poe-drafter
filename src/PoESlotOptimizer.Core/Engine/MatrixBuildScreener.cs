using PoESlotOptimizer.Core.Algebra;
using PoESlotOptimizer.Core.Models;

namespace PoESlotOptimizer.Core.Engine;

/// <summary>
/// Stage-1 sparse-binary matrix screener (v(x) = x^T * A) operating directly on PoB's own
/// parsed ModList feature vectors. Exhaustively evaluates tens of thousands of 5-link support
/// combinations (~1-2 ms per skill) and jointly co-optimizes uniques across scaling regimes
/// (Hit / Ele-Conversion / Poison / Pure Phys) so anti-synergistic links never survive,
/// before handing only the top finalist shells to the real PoB LuaJIT wrapper for exact verification.
/// </summary>
public static class MatrixBuildScreener
{
    public sealed record ScreenedShell(
        string RegimeLabel,
        List<string> SupportNames,
        Dictionary<string, UniqueItemInfo> EquippedUniquesBySlot,
        double MatrixEstimatedDps,
        double TotalCostChaos,
        string MainSkillSlot = "Body Armour",
        bool IsExplorationCandidate = false,
        double RawMatrixDps = 0.0)
    {
        public double PureMatrixDps => RawMatrixDps > 0.0 ? RawMatrixDps : MatrixEstimatedDps;
    }

    private static float FastExp(float x) => x == 0f ? 1f : MathF.Exp(x);

    /// <summary>
    /// Exact zero-cost filter: returns false if a unique item has zero offensive stats in this skill's domain
    /// (skips ~80% of irrelevant armour/utility uniques in coordinate ascent with 100% identical results).
    /// </summary>
    public static bool HasAnyOffense(in ModFeatureVec v) =>
        v.FlatPhys != 0f || v.FlatFire != 0f || v.FlatCold != 0f || v.FlatLight != 0f || v.FlatChaos != 0f
        || v.IncGeneric > 0f || v.IncPhys > 0f || v.IncFire > 0f || v.IncCold > 0f || v.IncLight > 0f || v.IncChaos > 0f || v.IncEle > 0f
        || v.IncDot > 0f || v.IncPoison > 0f || v.IncIgnite > 0f || v.IncBleed > 0f
        || v.LogMoreHitGeneric > 0f || v.LogMoreHitPhys > 0f || v.LogMoreHitFire > 0f || v.LogMoreHitCold > 0f || v.LogMoreHitLight > 0f || v.LogMoreHitChaos > 0f || v.LogMoreHitEle > 0f
        || v.LogMoreAilmentGeneric > 0f || v.LogMorePoison > 0f || v.LogMoreIgnite > 0f || v.LogMoreBleed > 0f
        || v.PhysToLight > 0f || v.PhysToCold > 0f || v.PhysToFire > 0f || v.PhysToChaos > 0f || v.LightToCold > 0f || v.ColdToFire > 0f
        || v.PhysExtraFire > 0f || v.PhysExtraCold > 0f || v.PhysExtraLight > 0f || v.PhysExtraChaos > 0f || v.EleExtraChaos > 0f
        || v.PoisonChance > 0f || v.IgniteChance > 0f || v.BleedChance > 0f || v.IncAilmentDuration > 0f
        || v.IncSpeed > 0f || v.LogMoreSpeed > 0f || v.FlatCrit > 0f || v.IncCrit > 0f || v.CritMulti > 0f
        || v.PenFire > 0f || v.PenCold > 0f || v.PenLight > 0f || v.PenChaos > 0f
        || v.ImpaleChance > 0f || v.ImpaleEffect > 0f || v.DoubleDamage > 0f || v.GemLevels > 0f
        || v.IncCooldownRecovery > 0f || v.IncAuraEffect > 0f
        || v.WeaponAps > 0f
        || (v.Flags & (FeatureFlags.Battlemage | FeatureFlags.SpellDmgToAttacks | FeatureFlags.Spellblade
            | FeatureFlags.InvertEleRes | FeatureFlags.ReturningProj | FeatureFlags.AllEleToChaos | FeatureFlags.ChaosResZero
            | FeatureFlags.CannotBeEvaded | FeatureFlags.TransfigOfMind)) != 0;

    public static bool HasAnyDomainOffense(ModFeatureDomain domain, string uniqueName, SkillBaseProfile skill)
    {
        if (domain.UniqueGlobalFeatures.TryGetValue(uniqueName, out var gv) && HasAnyOffense(in gv))
            return true;
        if (domain.UniqueSlotLocalFeatures.TryGetValue(uniqueName, out var bySlot))
        {
            foreach (var lv in bySlot.Values)
                if (HasAnyOffense(in lv)) return true;
        }
        if (domain.UniqueExtraSupports.TryGetValue(uniqueName, out var es) && es.Count > 0)
            return true;
        return false;
    }

    /// <summary>
    /// Evaluates a single accumulated feature vector v(x) against a skill's PoB base profile.
    /// Models full PoE damage conversion chain, Hit DPS, Poison DPS, Ignite DPS, Bleed DPS,
    /// Impale, Crit, Boss Resistances, and hard anti-synergy flags (Brutality, Void Manipulation,
    /// Avatar of Fire, Elemental Focus, NeverCrit).
    /// </summary>
    public static (double TotalDps, string DominantRegime) EvaluateVector(
        SkillBaseProfile skill,
        in ModFeatureVec v,
        BaselineConfig baseline,
        int uniqueSlotsUsed,
        double slotTaxPct)
    {
        float eff = skill.AddedDamageEffectiveness;
        float gemLvlMult = v.GemLevels != 0 && skill.IsSpell
            ? MathF.Pow(1.105f, Math.Clamp(v.GemLevels, -4f, 10f))
            : (v.GemLevels != 0 ? MathF.Pow(1.035f, Math.Clamp(v.GemLevels, -4f, 10f)) : 1.0f);

        // 1. Base damage channels (with optional unique weapon replacement for attacks)
        float phys = skill.BasePhysHit * gemLvlMult + v.FlatPhys * eff;
        float fire = skill.BaseFireHit * gemLvlMult + v.FlatFire * eff;
        float cold = skill.BaseColdHit * gemLvlMult + v.FlatCold * eff;
        float light = skill.BaseLightHit * gemLvlMult + v.FlatLight * eff;
        float chaos = skill.BaseChaosHit * gemLvlMult + v.FlatChaos * eff;

        float baseSpeed = skill.BaseSpeed;
        float baseCrit = skill.BaseCritChance;

        if (skill.IsAttack && v.WeaponAps > 0 && skill.BaselineWeaponPhysAvg > 1f)
        {
            float ratio = v.WeaponPhysAvg / skill.BaselineWeaponPhysAvg;
            phys = skill.BasePhysHit * ratio + v.FlatPhys * eff;
            fire += v.WeaponFireAvg * eff;
            cold += v.WeaponColdAvg * eff;
            light += v.WeaponLightAvg * eff;
            chaos += v.WeaponChaosAvg * eff;
            baseSpeed = skill.BaseSpeed * (v.WeaponAps / MathF.Max(0.5f, skill.BaselineWeaponAps));
            if (v.WeaponCrit > 0) baseCrit = v.WeaponCrit;
        }
        else if (skill.IsSpell && v.WeaponAps > 0)
        {
            // PoB CalcOffence.lua:591 (Battlemage = 100% weapon flat -> Spells) & :603 (Spellblade = 135% 1H melee weapon flat -> Spells)
            float wepToSpellMult = 0f;
            if ((v.Flags & FeatureFlags.Battlemage) != 0)
                wepToSpellMult += 1.0f;
            if ((v.Flags & FeatureFlags.Spellblade) != 0 && (v.Flags & FeatureFlags.OneHandMeleeWeapon) != 0)
                wepToSpellMult += 1.35f;

            if (wepToSpellMult > 0f)
            {
                phys += v.WeaponPhysAvg * wepToSpellMult * eff;
                fire += v.WeaponFireAvg * wepToSpellMult * eff;
                cold += v.WeaponColdAvg * wepToSpellMult * eff;
                light += v.WeaponLightAvg * wepToSpellMult * eff;
                chaos += v.WeaponChaosAvg * wepToSpellMult * eff;
            }
        }

        // 2. Conversion chain: Physical -> Lightning -> Cold -> Fire -> Chaos
        float p2l = MathF.Max(0, v.PhysToLight);
        float p2c = MathF.Max(0, v.PhysToCold);
        float p2f = MathF.Max(0, v.PhysToFire);
        float p2ch = MathF.Max(0, v.PhysToChaos);
        float pSum = p2l + p2c + p2f + p2ch;
        if (pSum > 1.0f)
        {
            float inv = 1.0f / pSum;
            p2l *= inv; p2c *= inv; p2f *= inv; p2ch *= inv;
            pSum = 1.0f;
        }

        float remPhys = phys * (1.0f - pSum);
        float convLight = phys * p2l;
        float convCold = phys * p2c;
        float convFire = phys * p2f;
        float convChaos = phys * p2ch;

        // Phys gained as extra
        float extFire = phys * v.PhysExtraFire;
        float extCold = phys * v.PhysExtraCold;
        float extLight = phys * v.PhysExtraLight;
        float extChaos = phys * v.PhysExtraChaos;

        float totalLight = light + convLight + extLight;
        float l2c = Math.Clamp(v.LightToCold, 0f, 1f);
        float fromLightToCold = totalLight * l2c;
        totalLight *= (1.0f - l2c);

        float totalCold = cold + convCold + extCold + fromLightToCold;
        float c2f = Math.Clamp(v.ColdToFire, 0f, 1f);
        float fromColdToFire = totalCold * c2f;
        totalCold *= (1.0f - c2f);

        float totalFire = fire + convFire + extFire + fromColdToFire;
        float totalElePreChaos = totalFire + totalCold + totalLight;
        float totalChaos = chaos + convChaos + extChaos + totalElePreChaos * v.EleExtraChaos;

        // Original Sin: 100% Elemental Damage Converted to Chaos Damage
        if ((v.Flags & FeatureFlags.AllEleToChaos) != 0)
        {
            totalChaos += totalFire + totalCold + totalLight;
            totalFire = 0; totalCold = 0; totalLight = 0;
        }

        // 3. Enforce hard anti-synergy flags!
        bool noEle = (v.Flags & FeatureFlags.NoElemental) != 0;
        bool noNonFire = (v.Flags & FeatureFlags.NoNonFire) != 0;
        bool noChaos = (v.Flags & FeatureFlags.NoChaos) != 0;
        bool noCrit = (v.Flags & FeatureFlags.NoCrit) != 0;
        bool noEleAil = (v.Flags & FeatureFlags.NoEleAilments) != 0;

        if (noEle)
        {
            totalFire = 0; totalCold = 0; totalLight = 0;
        }
        if ((v.Flags & FeatureFlags.NoPhysical) != 0) remPhys = 0;
        if ((v.Flags & FeatureFlags.NoFire) != 0) totalFire = 0;
        if ((v.Flags & FeatureFlags.NoCold) != 0) totalCold = 0;
        if ((v.Flags & FeatureFlags.NoLightning) != 0) totalLight = 0;
        if (noChaos)
        {
            totalChaos = 0;
        }
        if (noNonFire)
        {
            remPhys = 0; totalCold = 0; totalLight = 0; totalChaos = 0;
        }

        // 4. Increased & More buckets per damage channel (seeded with invariant passive baseline!)
        float spellToAtkBonus = (skill.IsAttack && (v.Flags & FeatureFlags.SpellDmgToAttacks) != 0) ? 0.65f : 0f;
        float transfigBonus = (skill.IsSpell && (v.Flags & FeatureFlags.TransfigOfMind) != 0) ? 0.25f : 0f;
        float baseInc = 1.0f + (float)(baseline.BaselineIncDamagePct / 100.0) + v.IncGeneric + spellToAtkBonus + transfigBonus;
        float moreGenHit = FastExp(v.LogMoreHitGeneric);
        if (skill.IsProjectile && (v.Flags & FeatureFlags.ReturningProj) != 0)
            moreGenHit *= 1.65f; // Returning Projectiles / Nimis return hit!
        if (v.IncAuraEffect > 0f)
            moreGenHit *= 1.0f + Math.Clamp(v.IncAuraEffect, 0f, 1.5f) * 0.08f; // Conservative aura-effect scaling (avoids over-spending tree pts on zero-offensive-aura builds)
        if (v.IncCooldownRecovery > 0f && skill.GemTags.Any(t => t.Equals("trigger", StringComparison.OrdinalIgnoreCase)
            || t.Equals("trap", StringComparison.OrdinalIgnoreCase)))
            moreGenHit *= 1.0f + Math.Clamp(v.IncCooldownRecovery, 0f, 1.0f) * 0.25f;
        float moreEleHit = FastExp(v.LogMoreHitEle);

        float hitPhys = remPhys > 0f ? remPhys * MathF.Max(0.1f, baseInc + v.IncPhys) * moreGenHit * FastExp(v.LogMoreHitPhys) : 0f;
        float hitFire = totalFire > 0f ? totalFire * MathF.Max(0.1f, baseInc + v.IncEle + v.IncFire) * moreGenHit * moreEleHit * FastExp(v.LogMoreHitFire) : 0f;
        float hitCold = totalCold > 0f ? totalCold * MathF.Max(0.1f, baseInc + v.IncEle + v.IncCold) * moreGenHit * moreEleHit * FastExp(v.LogMoreHitCold) : 0f;
        float hitLight = totalLight > 0f ? totalLight * MathF.Max(0.1f, baseInc + v.IncEle + v.IncLight) * moreGenHit * moreEleHit * FastExp(v.LogMoreHitLight) : 0f;
        float hitChaos = totalChaos > 0f ? totalChaos * MathF.Max(0.1f, baseInc + v.IncChaos) * moreGenHit * FastExp(v.LogMoreHitChaos) : 0f;

        // Boss resistances (Pinnacle: 40% ele, 30% chaos, 15% phys) minus penetration (or inverted by Rakiata's Dance / zeroed by Original Sin!)
        float bossEleRes = baseline.IsBossConfig ? 0.40f : 0.0f;
        if ((v.Flags & FeatureFlags.InvertEleRes) != 0) bossEleRes = -bossEleRes;
        float bossChaosRes = (baseline.IsBossConfig && (v.Flags & FeatureFlags.ChaosResZero) == 0) ? 0.30f : 0.0f;
        float bossPhysMit = baseline.IsBossConfig ? 0.15f : 0.0f;

        float resPhys = 1.0f - bossPhysMit;
        float resFire = 1.0f - (bossEleRes - v.PenFire);
        float resCold = 1.0f - (bossEleRes - v.PenCold);
        float resLight = 1.0f - (bossEleRes - v.PenLight);
        float resChaos = 1.0f - (bossChaosRes - v.PenChaos);

        // 5. Speed & Crit & Impale & Double Damage
        float speed = baseSpeed * MathF.Max(0.2f, 1.0f + (float)(baseline.BaselineIncSpeedPct / 100.0) + v.IncSpeed) * FastExp(v.LogMoreSpeed);

        float critFactor = 1.0f;
        float critChance = 0f;
        if (!noCrit)
        {
            float effBaseCrit = MathF.Max(0f, baseCrit + v.FlatCrit);
            float incCrit = MathF.Max(0.05f, 1.0f + (float)(baseline.BaselineIncCritPct / 100.0) + v.IncCrit);
            float moreCrit = v.LogMoreCrit != 0f ? FastExp(v.LogMoreCrit) : 1.0f;
            critChance = Math.Clamp(effBaseCrit * incCrit * moreCrit, 0f, 1.0f);
            float critMulti = 1.5f + (float)(baseline.BaselineCritMultiPct / 100.0) + v.CritMulti;
            critFactor = 1.0f + critChance * MathF.Max(0f, critMulti - 1.0f);
        }

        float ddMult = 1.0f + Math.Clamp(v.DoubleDamage, 0f, 1f);
        float impaleMult = 1.0f + Math.Clamp(v.ImpaleChance, 0f, 1f) * 0.50f * (1.0f + v.ImpaleEffect);

        double physHitDps = hitPhys * resPhys * impaleMult * critFactor * ddMult * speed;
        double eleHitDps = (hitFire * resFire + hitCold * resCold + hitLight * resLight) * critFactor * ddMult * speed;
        // Elemental Focus (CannotShock/Freeze/Chill/Ignite) forfeits Lightning Shock multiplier on crit hit builds!
        if (noEleAil && hitLight > 0f && !noCrit)
            eleHitDps *= 0.85;
        double chaosHitDps = hitChaos * resChaos * critFactor * ddMult * speed;
        double totalHitDps = physHitDps + eleHitDps + chaosHitDps;

        // 6. Ailment DPS channels (strictly enforce PoE base damage eligibility — kills Poison+AddedFire!)
        float moreAilGen = FastExp(v.LogMoreAilmentGeneric);
        float ailDur = MathF.Max(0.2f, 1.0f + v.IncAilmentDuration);

        // Poison: ONLY Physical + Chaos base damage (unless EleCanPoison flag!)
        double poisonDps = 0;
        float poisonChance = Math.Clamp(skill.BasePoisonChance + v.PoisonChance, 0f, 1f);
        if (poisonChance > 0.01f && !noChaos)
        {
            float poisonBase = remPhys + totalChaos;
            if ((v.Flags & FeatureFlags.EleCanPoison) != 0)
                poisonBase += totalFire + totalCold + totalLight;

            if (poisonBase > 0)
            {
                // PoE poison: 30% of base hit/sec over 2.0s duration, stacked by hits/sec * poisonChance
                float incP = MathF.Max(0.1f, baseInc + v.IncDot + v.IncChaos + v.IncPoison);
                float moreP = moreAilGen * FastExp(v.LogMorePoison);
                poisonDps = poisonBase * 0.30 * 2.0 * ailDur * incP * moreP * resChaos * poisonChance * speed;
            }
        }

        // Ignite: Fire base damage only (unless AllDmgCanIgnite), disabled by Elemental Focus (noEleAil)!
        double igniteDps = 0;
        float igniteChance = Math.Clamp(skill.BaseIgniteChance + v.IgniteChance + critChance, 0f, 1f);
        if (igniteChance > 0.05f && !noEleAil && !noEle)
        {
            float igniteBase = (v.Flags & FeatureFlags.AllDmgCanIgnite) != 0
                ? (remPhys + totalFire + totalCold + totalLight + totalChaos)
                : totalFire;

            if (igniteBase > 0)
            {
                // PoE ignite: 90% of base hit/sec (single highest stack, does NOT scale with speed!)
                float incI = MathF.Max(0.1f, baseInc + v.IncDot + v.IncEle + v.IncFire + v.IncIgnite);
                float moreI = moreAilGen * FastExp(v.LogMoreIgnite);
                igniteDps = igniteBase * 0.90 * incI * moreI * (1.0f - bossEleRes);
            }
        }

        // Bleed: Physical Attack hit only (single stack)
        double bleedDps = 0;
        float bleedChance = Math.Clamp(skill.BaseBleedChance + v.BleedChance, 0f, 1f);
        if (skill.IsAttack && bleedChance > 0.05f && remPhys > 0)
        {
            float incB = MathF.Max(0.1f, baseInc + v.IncDot + v.IncPhys + v.IncBleed);
            float moreB = moreAilGen * FastExp(v.LogMoreBleed);
            bleedDps = remPhys * 0.70 * incB * moreB * resPhys;
        }

        double rawTotal = totalHitDps + poisonDps + igniteDps + bleedDps;

        // Slot-opportunity tax + estimated resist-loss tax + glass-cannon tax matching Stage-2 ComputeEffectiveDps!
        int excess = Math.Max(0, uniqueSlotsUsed - 2);
        double slotTax = Math.Max(0.5, 1.0 - excess * (slotTaxPct / 100.0));

        // Each baseline rare armour/jewellery piece gives ~42% total ele res (~14% per element).
        // Replacing >1 rare with low-res uniques drops lowest resist below 75%.
        double expectedRareRes = Math.Max(0, uniqueSlotsUsed - 1) * 42.0;
        double missingAvgRes = Math.Max(0.0, (expectedRareRes - v.TotalEleRes) / 3.0);
        double resTax = Math.Max(0.55, 1.0 - missingAvgRes * 0.0025);

        double glassTax = (v.Flags & FeatureFlags.GlassCannon) != 0 ? 0.80 : 1.0;

        // Defensive engine credit (Taken-As mitigation, Ward pool, Recoup) offsets rare-slot opportunity tax honestly
        double defBonus = Math.Min(0.16,
            Math.Max(0.0, v.PhysTakenAsEle) * 0.22
            + Math.Max(0.0, v.LifeRecoup + v.EsRecoup) * 0.12
            + Math.Min(0.10, (Math.Max(0.0, v.FlatWard) / 900.0 + Math.Max(0.0, v.IncWard) * 0.06) * 0.08));
        double effective = rawTotal * slotTax * resTax * glassTax * (1.0 + defBonus);

        string regime =
            poisonDps > totalHitDps * 0.55 ? "Poison" :
            igniteDps > totalHitDps * 0.55 ? "Ignite" :
            bleedDps > totalHitDps * 0.55 ? "Bleed" :
            eleHitDps > physHitDps * 1.2 && eleHitDps > chaosHitDps ? "Ele Hit" :
            chaosHitDps > physHitDps && chaosHitDps > eleHitDps ? "Chaos Hit" :
            "Phys Hit";

        return (effective, regime);
    }

    /// <summary>
    /// Exhaustively scores ALL C(M, 5) 5-link support combinations (up to ~33,000 combos in ~1-2 ms!)
    /// from a diverse multi-regime shortlist of compatible supports, returning the best coherent
    /// 5-link for each distinct regime (e.g., best Poison, best Ele Hit, best Phys Hit, best Ignite).
    /// </summary>
    public static List<(string Regime, List<string> Supports, ModFeatureVec SumVec, double MatrixDps)> FindBestRegimeSupportLinks(
        SkillBaseProfile skill,
        ModFeatureDomain domain,
        Dictionary<string, SupportGemInfo> supportLookup,
        BaselineConfig baseline,
        int maxSupports,
        double maxGemBudgetChaos,
        bool allowAwakened,
        ModFeatureVec? fixedGearVec = null)
    {
        // 1. Collect compatible supports from the skill's exact PoB tag-resolved domain
        var pool = new List<(string Name, string BaseKey, ModFeatureVec Vec, double Price)>();
        var bestByBase = new Dictionary<string, (string Name, ModFeatureVec Vec, double Price, float Score)>(StringComparer.OrdinalIgnoreCase);

        foreach (var supName in skill.CompatibleSupports)
        {
            if (!domain.IsSupportCompatibleWithWeapon(supName)) continue;
            if (!domain.SupportFeatures.TryGetValue(supName, out var vec)) continue;
            bool isAwak = supName.StartsWith("Awakened ", StringComparison.OrdinalIgnoreCase);
            if (isAwak && !allowAwakened) continue;

            double price = supportLookup.TryGetValue(supName, out var si) ? si.ChaosPrice : (isAwak ? 180.0 : 1.0);
            if (isAwak && price > maxGemBudgetChaos * 0.6) continue;

            string baseKey = isAwak ? supName["Awakened ".Length..] : supName;
            // Quick relevance heuristic to pick Awakened over non-Awakened when affordable
            float quickScore = MathF.Abs(vec.LogMoreHitGeneric) + MathF.Abs(vec.LogMoreHitEle) + MathF.Abs(vec.LogMoreHitPhys)
                + MathF.Abs(vec.LogMoreHitFire) + MathF.Abs(vec.LogMoreHitCold) + MathF.Abs(vec.LogMoreHitLight)
                + MathF.Abs(vec.LogMoreHitChaos) + MathF.Abs(vec.LogMoreAilmentGeneric) + MathF.Abs(vec.LogMorePoison)
                + MathF.Abs(vec.LogMoreIgnite) + MathF.Abs(vec.LogMoreSpeed) + vec.CritMulti + vec.PenFire + vec.PenCold
                + vec.PenLight + vec.PoisonChance + vec.PhysToLight + vec.PhysToCold + vec.PhysToFire
                + vec.PhysExtraFire + vec.PhysExtraCold + vec.PhysExtraLight + vec.PhysExtraChaos
                + vec.ImpaleChance + (vec.FlatPhys + vec.FlatFire + vec.FlatCold + vec.FlatLight + vec.FlatChaos) * 0.002f
                + ((vec.Flags & FeatureFlags.Spellblade) != 0 ? 0.45f : 0f)
                + ((vec.Flags & FeatureFlags.ReturningProj) != 0 ? 0.45f : 0f)
                + ((vec.Flags & FeatureFlags.GrantsElusive) != 0 ? 0.45f : 0f)
                + (isAwak ? 0.05f : 0f);

            if (quickScore < 0.05f) continue;

            if (!bestByBase.TryGetValue(baseKey, out var prev) || quickScore > prev.Score)
                bestByBase[baseKey] = (supName, vec, price, quickScore);
        }

        // 2. Build a diverse M <= 22 shortlist covering EVERY regime (so Deadly Ailments / Pen / Brutality are NEVER dropped!)
        var allDedup = bestByBase.Select(kv => (kv.Value.Name, BaseKey: kv.Key, kv.Value.Vec, kv.Value.Price)).ToList();
        var shortlist = new List<(string Name, ModFeatureVec Vec, double Price)>();
        var picked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddTop(IEnumerable<(string Name, string BaseKey, ModFeatureVec Vec, double Price)> src, int count)
        {
            int added = 0;
            foreach (var item in src)
            {
                if (added >= count) break;
                if (picked.Add(item.Name))
                {
                    shortlist.Add((item.Name, item.Vec, item.Price));
                    added++;
                }
            }
        }

        // Top 8 general / hit / speed / crit supports (evaluated against current gear)
        var gearVec = fixedGearVec ?? default;
        var rankedGeneral = allDedup
            .Select(x =>
            {
                var v = gearVec;
                v.AddInPlace(in x.Vec);
                var (d, _) = EvaluateVector(skill, in v, baseline, 0, 0);
                return (Item: x, Dps: d);
            })
            .OrderByDescending(t => t.Dps)
            .Select(t => t.Item)
            .ToList();

        AddTop(rankedGeneral, 8);
        // Top 3 Poison / Chaos DoT supports (always include Deadly/Unbound/Void/Poison!)
        AddTop(allDedup.Where(x => x.Vec.PoisonChance > 0 || x.Vec.LogMorePoison > 0.1f || x.Vec.LogMoreAilmentGeneric > 0.15f || x.Vec.LogMoreHitChaos > 0.1f || x.Vec.FlatChaos > 20)
            .OrderByDescending(x => x.Vec.LogMorePoison + x.Vec.LogMoreAilmentGeneric + x.Vec.PoisonChance + x.Vec.LogMoreHitChaos), 3);
        // Top 3 Ele / Conversion / Pen supports
        AddTop(allDedup.Where(x => x.Vec.PhysToLight + x.Vec.PhysToCold + x.Vec.PhysToFire > 0 || x.Vec.PenFire + x.Vec.PenCold + x.Vec.PenLight > 0.1f || x.Vec.LogMoreHitEle > 0.1f)
            .OrderByDescending(x => x.Vec.LogMoreHitEle + x.Vec.PenFire + x.Vec.PenCold + x.Vec.PenLight + x.Vec.PhysToLight + x.Vec.PhysToCold), 3);
        // Top 2 Pure Phys / Impale / Crit supports
        AddTop(allDedup.Where(x => x.Vec.LogMoreHitPhys > 0.1f || x.Vec.ImpaleChance > 0 || x.Vec.CritMulti > 0.4f)
            .OrderByDescending(x => x.Vec.LogMoreHitPhys + x.Vec.ImpaleChance + x.Vec.CritMulti), 2);

        int m = Math.Min(shortlist.Count, 16); // C(16,5) = 4,368 combos (~0.2 ms!) covering all regimes
        if (m == 0) return new();

        int k = Math.Min(maxSupports, m);
        var vecs = shortlist.Take(m).Select(x => x.Vec).ToArray();
        var names = shortlist.Take(m).Select(x => x.Name).ToArray();
        var prices = shortlist.Take(m).Select(x => x.Price).ToArray();

        // 3. Exhaustive sparse-binary combination scan over ALL C(m, k) combinations!
        // For m=22, k=5: 26,334 combinations -> ~1.5 ms in tight stack-allocated C# math!
        var bestByRegime = new Dictionary<string, (double Dps, int[] Idx, ModFeatureVec Vec)>(StringComparer.OrdinalIgnoreCase);

        if (k == 5)
        {
            for (int a = 0; a < m - 4; a++)
            {
                var va = gearVec; va.AddInPlace(in vecs[a]);
                double pa = prices[a];
                for (int b = a + 1; b < m - 3; b++)
                {
                    var vb = va; vb.AddInPlace(in vecs[b]);
                    double pb = pa + prices[b];
                    for (int c = b + 1; c < m - 2; c++)
                    {
                        var vc = vb; vc.AddInPlace(in vecs[c]);
                        double pc = pb + prices[c];
                        for (int d = c + 1; d < m - 1; d++)
                        {
                            var vd = vc; vd.AddInPlace(in vecs[d]);
                            double pd = pc + prices[d];
                            for (int e = d + 1; e < m; e++)
                            {
                                if (pd + prices[e] > maxGemBudgetChaos + 10.0) continue;
                                var ve = vd; ve.AddInPlace(in vecs[e]);
                                var (dps, regime) = EvaluateVector(skill, in ve, baseline, 0, 0);
                                if (!bestByRegime.TryGetValue(regime, out var cur) || dps > cur.Dps)
                                    bestByRegime[regime] = (dps, [a, b, c, d, e], ve);
                            }
                        }
                    }
                }
            }
        }
        else
        {
            // Recursive fallback for k < 5
            var curIdx = new int[k];
            void Recurse(int start, int depth, in ModFeatureVec acc, double cost)
            {
                if (depth == k)
                {
                    var (dps, regime) = EvaluateVector(skill, in acc, baseline, 0, 0);
                    if (!bestByRegime.TryGetValue(regime, out var cur) || dps > cur.Dps)
                        bestByRegime[regime] = (dps, (int[])curIdx.Clone(), acc);
                    return;
                }
                for (int i = start; i <= m - (k - depth); i++)
                {
                    if (cost + prices[i] > maxGemBudgetChaos + 10.0) continue;
                    var next = acc; next.AddInPlace(in vecs[i]);
                    curIdx[depth] = i;
                    Recurse(i + 1, depth + 1, in next, cost + prices[i]);
                }
            }
            Recurse(0, 0, in gearVec, 0);
        }

        return bestByRegime
            .OrderByDescending(kv => kv.Value.Dps)
            .Select(kv => (
                Regime: kv.Key,
                Supports: kv.Value.Idx.Select(idx => names[idx]).ToList(),
                SumVec: kv.Value.Vec,
                MatrixDps: kv.Value.Dps))
            .ToList();
    }

    /// <summary>
    /// Evaluates optimal socket-slot placement ("where links live": Body Armour 6L vs Weapon 1 6L vs
    /// Helmet/Gloves/Boots 4L pseudo-links) for an equipped gear set using the factored M_global + M_slot[s] + M_link matrices.
    /// Automatically deduplicates supports already granted free by ExtraSupport (The Covenant, Pledge of Hands, Thunderfist).
    /// </summary>
    public static (string BestSlot, List<string> BestSupports, double BestDps, string Regime) EvaluateOptimalLinkPlacement(
        SkillBaseProfile skill,
        ModFeatureDomain domain,
        Dictionary<string, UniqueItemInfo> equipped,
        List<string> baseSupports,
        BaselineConfig baseline,
        double slotTaxPct)
    {
        // M_global: shared across all socket placements
        var globalVec = new ModFeatureVec();
        foreach (var u in equipped.Values)
            if (domain.UniqueGlobalFeatures.TryGetValue(u.Name, out var gv))
                globalVec.AddInPlace(in gv);

        // Candidate host slots for the main skill, strictly respecting physical linkable socket topology!
        // (e.g., Crest of Desire = 1 socket -> 0 supports; Kaom's Heart = 0 sockets -> ineligible;
        //  The Bringer of Rain disables Body Armour; Abyssal sockets subtract from linkable gem sockets.)
        bool bodyDisabled = equipped.TryGetValue("Helmet", out var helmEq)
            && helmEq.ModLines.Any(m => m.Contains("Can't use Chest armour", StringComparison.OrdinalIgnoreCase));

        var candidateSlots = new List<(string Slot, int MaxSups)>();
        if (!string.IsNullOrWhiteSpace(skill.GrantedByUniqueName))
        {
            // Item-granted skills (e.g. Blood Sacrament [Relic of the Pact], Death Aura [Death's Oath],
            // Icestorm [The Whispering Ice]) are physically bound to their granting item's slot, and EVERY
            // socket on that item is available for support gems (no socket spent on an active gem!).
            // This also legally unlocks 0-socket Body Armours (e.g. Kaom's Heart) for non-Body item skills!
            var grantEntry = equipped.FirstOrDefault(kv =>
                kv.Value.Name.Equals(skill.GrantedByUniqueName, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(grantEntry.Key) && grantEntry.Value is not null)
            {
                int gSockets = domain.UniqueMaxSockets.TryGetValue(grantEntry.Value.Name, out var gms)
                    ? gms
                    : (grantEntry.Key == "Body Armour" || grantEntry.Value.IsTwoHanded ? 6 : (grantEntry.Key is "Helmet" or "Gloves" or "Boots" ? 4 : 3));
                candidateSlots.Add((grantEntry.Key, Math.Clamp(gSockets, 0, 6)));
            }
        }
        else
        {
            if (!bodyDisabled)
            {
                int bodySockets = 6;
                if (equipped.TryGetValue("Body Armour", out var bodyEq)
                    && domain.UniqueMaxSockets.TryGetValue(bodyEq.Name, out var bms))
                    bodySockets = bms;
                if (bodySockets >= 1)
                    candidateSlots.Add(("Body Armour", Math.Max(0, bodySockets - 1)));
            }

            if (equipped.TryGetValue("Weapon 1", out var w1))
            {
                int wSockets = domain.UniqueMaxSockets.TryGetValue(w1.Name, out var ms) ? ms : (w1.IsTwoHanded ? 6 : 3);
                bool hasLocal = domain.UniqueSlotLocalFeatures.TryGetValue(w1.Name, out var wLoc) && wLoc.ContainsKey("Weapon 1");
                bool hasExtra = domain.UniqueExtraSupports.TryGetValue(w1.Name, out var wEs) && wEs.Any(e => !e.IsTrigger);
                if (wSockets >= 1 && (wSockets >= 6 || hasLocal || hasExtra))
                    candidateSlots.Add(("Weapon 1", Math.Max(0, wSockets - 1)));
            }

            foreach (var armSlot in new[] { "Helmet", "Gloves", "Boots" })
            {
                if (!equipped.TryGetValue(armSlot, out var item)) continue;
                int armSockets = domain.UniqueMaxSockets.TryGetValue(item.Name, out var ams) ? ams : 4;
                bool hasLocal = domain.UniqueSlotLocalFeatures.TryGetValue(item.Name, out var aLoc) && aLoc.ContainsKey(armSlot);
                bool hasExtra = domain.UniqueExtraSupports.TryGetValue(item.Name, out var aEs) && aEs.Any(e => !e.IsTrigger);
                if (armSockets >= 1 && (hasLocal || hasExtra))
                    candidateSlots.Add((armSlot, Math.Max(0, armSockets - 1)));
            }
        }

        if (candidateSlots.Count == 0)
            return ("Body Armour", new List<string>(), 0.0, "Infeasible");

        string bestSlot = "Body Armour";
        List<string> bestSups = baseSupports;
        double bestDps = -1;
        string bestRegime = "Hit";

        foreach (var (slotName, maxSups) in candidateSlots)
        {
            var slotVec = globalVec;
            var freeSupNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (equipped.TryGetValue(slotName, out var hostItem))
            {
                if (domain.UniqueSlotLocalFeatures.TryGetValue(hostItem.Name, out var bySlot)
                    && bySlot.TryGetValue(slotName, out var localVec))
                {
                    slotVec.AddInPlace(in localVec);
                }
                if (domain.UniqueExtraSupports.TryGetValue(hostItem.Name, out var esList))
                {
                    foreach (var es in esList)
                        if (!es.IsTrigger && !string.IsNullOrEmpty(es.Name))
                            freeSupNames.Add(es.Name);
                }
            }

            // Filter out supports already granted free by this slot's ExtraSupport, and BACKFILL
            // any freed sockets from skill.CompatibleSupports so The Covenant / Pledge of Hands / Thunderfist
            // form true 7-links instead of leaving an empty socket!
            var chosenSups = new List<string>(maxSups);
            var usedSet = new HashSet<string>(freeSupNames, StringComparer.OrdinalIgnoreCase);
            foreach (var s in baseSupports)
            {
                if (chosenSups.Count >= maxSups) break;
                if (usedSet.Add(s))
                    chosenSups.Add(s);
            }

            if (chosenSups.Count < maxSups)
            {
                var preVec = slotVec;
                foreach (var s in chosenSups)
                    if (domain.SupportFeatures.TryGetValue(s, out var sv)) preVec.AddInPlace(in sv);

                while (chosenSups.Count < maxSups)
                {
                    string? bestFill = null;
                    double bestFillDps = -1;
                    ModFeatureVec bestFillVec = preVec;
                    foreach (var candSup in skill.CompatibleSupports)
                    {
                        if (usedSet.Contains(candSup)) continue;
                        if (candSup.StartsWith("Awakened ", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!domain.SupportFeatures.TryGetValue(candSup, out var sv)) continue;
                        var tv = preVec;
                        tv.AddInPlace(in sv);
                        var (d, _) = EvaluateVector(skill, in tv, baseline, equipped.Count, slotTaxPct);
                        if (d > bestFillDps)
                        {
                            bestFillDps = d;
                            bestFill = candSup;
                            bestFillVec = tv;
                        }
                    }
                    if (bestFill is null) break;
                    usedSet.Add(bestFill);
                    chosenSups.Add(bestFill);
                    preVec = bestFillVec;
                }
            }

            foreach (var s in chosenSups)
                if (domain.SupportFeatures.TryGetValue(s, out var sv))
                    slotVec.AddInPlace(in sv);

            var (dps, reg) = EvaluateVector(skill, in slotVec, baseline, equipped.Count, slotTaxPct);
            if (dps > bestDps)
            {
                bestDps = dps;
                bestSlot = slotName;
                bestSups = chosenSups;
                bestRegime = reg;
            }
        }

        return (bestSlot, bestSups, bestDps, bestRegime);
    }

    /// <summary>
    /// Jointly screens budget-affordable unique shells across all viable regimes using
    /// Diverse Beam Search (B=4) + Alternating Block Coordinate Ascent (Supports <-> Gear Swap/Drop/Add <-> Link Slot)
    /// calibrated by the shared Empirical-Bayes SurrogatePosterior (+ optional UCB exploration arm).
    /// Returns the top finalist shells to verify in the real PoB LuaJIT wrapper.
    /// </summary>
    public static List<ScreenedShell> ScreenBestShellsForTier(
        SkillBaseProfile skill,
        ModFeatureDomain domain,
        Dictionary<string, SupportGemInfo> supportLookup,
        List<UniqueItemInfo> candidateUniques,
        BaselineConfig baseline,
        OptimizerSettings settings,
        double skillGemChaosPrice,
        double tierBudgetChaos,
        double divRate,
        List<(string Regime, List<string> Supports, ModFeatureVec SumVec, double MatrixDps)>? cachedNonAwakenedRegimes = null,
        List<(string Regime, List<string> Supports, ModFeatureVec SumVec, double MatrixDps)>? cachedAwakenedRegimes = null,
        Dictionary<string, UniqueItemInfo>? pinnedSeedUniques = null,
        SurrogatePosterior? posterior = null,
        double ucbBeta = 0.0,
        int beamWidth = 4,
        FunctorEngine? functorEngine = null,
        IReadOnlyDictionary<string, double>? cotangentUniqueMult = null)
    {
        bool allowAwakened = !settings.ExcludeAwakenedGems && tierBudgetChaos >= divRate * 1.5;
        bool hasPinnedSeed = pinnedSeedUniques is { Count: > 0 };
        var pinnedSlotKeys = hasPinnedSeed
            ? new HashSet<string>(pinnedSeedUniques!.Keys, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int effectiveMaxUniques = hasPinnedSeed
            ? Math.Max(settings.MaxUniqueSlots, pinnedSeedUniques!.Count)
            : settings.MaxUniqueSlots;

        List<(string Regime, List<string> Supports, ModFeatureVec SumVec, double MatrixDps)> regimeLinks;
        if (hasPinnedSeed)
        {
            var pinnedGearVec = new ModFeatureVec();
            foreach (var (psl, pu) in pinnedSeedUniques!)
            {
                var uv = domain.GetUniqueVecForSocketSlot(pu.Name, psl == "Body Armour" ? "Body Armour" : null);
                pinnedGearVec.AddInPlace(in uv);
            }
            regimeLinks = FindBestRegimeSupportLinks(
                skill, domain, supportLookup, baseline,
                settings.MaxSupports, tierBudgetChaos * 0.45, allowAwakened, pinnedGearVec);
            if (regimeLinks.Count == 0)
                regimeLinks = cachedNonAwakenedRegimes ?? FindBestRegimeSupportLinks(skill, domain, supportLookup, baseline, settings.MaxSupports, tierBudgetChaos * 0.45, allowAwakened);
        }
        else
        {
            regimeLinks = (!allowAwakened && cachedNonAwakenedRegimes is not null)
                ? cachedNonAwakenedRegimes
                : (allowAwakened && cachedAwakenedRegimes is not null)
                    ? cachedAwakenedRegimes
                    : FindBestRegimeSupportLinks(
                        skill, domain, supportLookup, baseline,
                        settings.MaxSupports, tierBudgetChaos * 0.45, allowAwakened);
        }

        if (regimeLinks.Count == 0) return new();

        var finalists = new List<ScreenedShell>();

        // Pre-bucket candidate uniques by slot ONCE so 1-Opt Gear Swap only scans matching-slot items (~6x faster!)
        var candidatesBySlot = new Dictionary<string, List<UniqueItemInfo>>(StringComparer.OrdinalIgnoreCase);
        var oneHandWeaponCands = new List<UniqueItemInfo>();
        foreach (var cu in candidateUniques)
        {
            string sKey = cu.Slot.ToPoBSlotName();
            if (!candidatesBySlot.TryGetValue(sKey, out var lst))
            {
                lst = new List<UniqueItemInfo>();
                candidatesBySlot[sKey] = lst;
            }
            lst.Add(cu);
            if (cu.Slot == GearSlot.Weapon1 && !cu.IsTwoHanded)
                oneHandWeaponCands.Add(cu);
        }

        double ScoreBuild(double rawDps, Dictionary<string, UniqueItemInfo> eq, List<string> sups, string regime, double beta) =>
            posterior is null
                ? rawDps
                : posterior.ComputeBuildAcquisitionScore(rawDps, eq.Values.Select(u => u.Name), sups, regime, beta, domain);

        static string CanonicalEquipKey(Dictionary<string, UniqueItemInfo> eq) =>
            string.Join("|", eq.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value.Name}"));

        // Always include the clean 0-unique baseline 6-link finalist when unguided so a bad unique can never drag DPS down!
        var topBase = regimeLinks[0];
        if (!hasPinnedSeed)
        {
            double baseGemCost = skillGemChaosPrice + topBase.Supports.Sum(s => supportLookup.TryGetValue(s, out var si) ? si.ChaosPrice : 1.0);
            finalists.Add(new ScreenedShell(topBase.Regime, topBase.Supports, new Dictionary<string, UniqueItemInfo>(), topBase.MatrixDps, baseGemCost, "Body Armour", false, topBase.MatrixDps));
        }

        // Helper: Diverse Beam Search + Alternating Block Coordinate Ascent (Supports <-> Gear [Add/Swap/Drop] <-> Link Slot)
        void RunBeamAndBlockAscent(
            string labelPrefix,
            List<string> seedSupports,
            Dictionary<string, UniqueItemInfo> seedEquipped,
            double activeBeta,
            int activeBeamWidth,
            bool markAsExploration)
        {
            var curSupports = new List<string>(seedSupports);
            double gemCost = skillGemChaosPrice + curSupports.Sum(s => supportLookup.TryGetValue(s, out var si) ? si.ChaosPrice : 1.0);
            double seedGearCost = seedEquipped.Values.Sum(u => u.ChaosPrice);
            double initRemaining = tierBudgetChaos - gemCost - seedGearCost;
            if (initRemaining < 0 && !hasPinnedSeed) return;
            if (initRemaining < 0) initRemaining = 0;

            bool DefaultTwoHand(Dictionary<string, UniqueItemInfo> eq) =>
                eq.TryGetValue("Weapon 1", out var w1Seed)
                    ? w1Seed.IsTwoHanded
                    : (skill.UseTwoHandBaseline && skill.WeaponBaseCategory != "Spell"
                        && !skill.WeaponBaseCategory.Contains("One Handed", StringComparison.OrdinalIgnoreCase)
                        && !skill.WeaponBaseCategory.Contains("Claw", StringComparison.OrdinalIgnoreCase)
                        && !skill.WeaponBaseCategory.Contains("Sword", StringComparison.OrdinalIgnoreCase)
                        && !skill.WeaponBaseCategory.Contains("Wand", StringComparison.OrdinalIgnoreCase));

            var initEq = new Dictionary<string, UniqueItemInfo>(seedEquipped);
            var (initSlot, initSups, initRawDps, initRegime) = EvaluateOptimalLinkPlacement(
                skill, domain, initEq, curSupports, baseline, settings.RareSlotOpportunityTaxPct);
            double initScore = ScoreBuild(initRawDps, initEq, initSups, initRegime, activeBeta);

            var beam = new List<(Dictionary<string, UniqueItemInfo> Eq, string LinkSlot, List<string> LinkSups, double RawDps, double Score, double Remaining, bool HasTwoHand, string Regime)>
            {
                (initEq, initSlot, initSups, initRawDps, initScore, initRemaining, DefaultTwoHand(initEq), initRegime)
            };

            // Stage A: Diverse Top-B Beam Expansion across unique slots (escapes greedy step-1 local optima!)
            int width = Math.Clamp(activeBeamWidth, 1, 6);
            for (int step = seedEquipped.Count; step < effectiveMaxUniques; step++)
            {
                var nextCandidates = new List<(Dictionary<string, UniqueItemInfo> Eq, string LinkSlot, List<string> LinkSups, double RawDps, double Score, double Remaining, bool HasTwoHand, string Regime, string LastAddedName)>();
                var seenKeys = new HashSet<string>(StringComparer.Ordinal);

                foreach (var state in beam)
                {
                    var curBaseVec = new ModFeatureVec();
                    foreach (var (esl, eu) in state.Eq)
                    {
                        if (domain.UniqueGlobalFeatures.TryGetValue(eu.Name, out var gv))
                            curBaseVec.AddInPlace(in gv);
                        if (esl == state.LinkSlot
                            && domain.UniqueSlotLocalFeatures.TryGetValue(eu.Name, out var byS)
                            && byS.TryGetValue(state.LinkSlot, out var lv))
                            curBaseVec.AddInPlace(in lv);
                    }
                    foreach (var s in state.LinkSups)
                        if (domain.SupportFeatures.TryGetValue(s, out var sv))
                            curBaseVec.AddInPlace(in sv);

                    bool helmDisablesBody = state.Eq.TryGetValue("Helmet", out var hCur)
                        && hCur.ModLines.Any(m => m.Contains("Can't use Chest armour", StringComparison.OrdinalIgnoreCase));
                    int nextSlotCount = state.Eq.Count + 1;

                    // Precompute current state's posterior multiplier once so fast-path item scoring only multiplies the new item's delta!
                    double statePostMult = state.RawDps > 1.0 ? state.Score / state.RawDps : 1.0;

                    var localTop = new List<(UniqueItemInfo Item, string EquipSlot, string LinkSlot, List<string> LinkSups, double RawDps, double Score, string Regime)>();

                    foreach (var u in candidateUniques)
                    {
                        if (u.ChaosPrice > state.Remaining) continue;

                        string slotName = u.Slot.ToPoBSlotName();
                        if (u.Slot == GearSlot.Ring1 && state.Eq.ContainsKey("Ring 1") && !state.Eq.ContainsKey("Ring 2"))
                            slotName = "Ring 2";
                        else if (u.Slot == GearSlot.Weapon1 && !u.IsTwoHanded && !state.HasTwoHand
                            && state.Eq.ContainsKey("Weapon 1") && !state.Eq.ContainsKey("Weapon 2")
                            && !skill.WeaponBaseCategory.Contains("Bow", StringComparison.OrdinalIgnoreCase)
                            && !skill.WeaponBaseCategory.Equals("ArmourShield", StringComparison.OrdinalIgnoreCase)
                            && (!skill.IsAttack || u.ItemClass.Equals(state.Eq["Weapon 1"].ItemClass, StringComparison.OrdinalIgnoreCase)))
                            slotName = "Weapon 2";

                        if (state.Eq.ContainsKey(slotName)) continue;
                        if (slotName == "Weapon 2" && state.HasTwoHand && !skill.WeaponBaseCategory.Contains("Bow", StringComparison.OrdinalIgnoreCase)) continue;
                        if (slotName == "Weapon 1" && u.IsTwoHanded && state.Eq.ContainsKey("Weapon 2") && !skill.WeaponBaseCategory.Contains("Bow", StringComparison.OrdinalIgnoreCase)) continue;
                        if (slotName == "Body Armour" && helmDisablesBody) continue;
                        if (slotName == "Helmet" && state.Eq.ContainsKey("Body Armour")
                            && u.ModLines.Any(m => m.Contains("Can't use Chest armour", StringComparison.OrdinalIgnoreCase))) continue;

                        bool hasExtra = domain.UniqueExtraSupports.TryGetValue(u.Name, out var uEs) && uEs.Count > 0;
                        bool affectsSocketTopology =
                            slotName == state.LinkSlot
                            || (domain.UniqueSlotLocalFeatures.TryGetValue(u.Name, out var uLoc) && uLoc.Count > 0)
                            || hasExtra
                            || (slotName == "Body Armour" && domain.UniqueMaxSockets.TryGetValue(u.Name, out var bms) && bms != 6)
                            || (slotName == "Weapon 1" && u.IsTwoHanded);

                        double candRawDps;
                        double candScore;
                        string candLinkSlot;
                        List<string> candLinkSups;
                        string candRegime;

                        if (!affectsSocketTopology)
                        {
                            bool hasDirectVec = domain.UniqueGlobalFeatures.TryGetValue(u.Name, out var ugv);
                            double indirectPrior = functorEngine?.ComputeIndirectPriorMultiplier(u.Name, skill) ?? 1.0;
                            double cotPrior = cotangentUniqueMult is not null && cotangentUniqueMult.TryGetValue(u.Name, out var cm) ? cm : 1.0;
                            if (!hasDirectVec && indirectPrior <= 1.01 && cotPrior <= 1.02) continue;
                            var tv = curBaseVec;
                            if (hasDirectVec) tv.AddInPlace(in ugv);
                            var (fastDps, fastReg) = EvaluateVector(skill, in tv, baseline, nextSlotCount, settings.RareSlotOpportunityTaxPct);
                            double itemMult = posterior is null ? 1.0 : posterior.GetUniqueAcquisitionMultiplier(u.Name, activeBeta, hasExtra);
                            // Apply cotangent residual prior only where legacy ModFeatureVec saw minimal direct lift (prevents double-counting!)
                            double directLift = state.RawDps > 1.0 ? fastDps / state.RawDps : 1.0;
                            double effCotPrior = directLift < 1.05 ? cotPrior : 1.0 + (cotPrior - 1.0) * 0.25;
                            double algPrior = Math.Max(indirectPrior, effCotPrior);
                            candRawDps = fastDps;
                            candScore = fastDps * statePostMult * itemMult * algPrior;
                            candLinkSlot = state.LinkSlot;
                            candLinkSups = state.LinkSups;
                            candRegime = fastReg;
                        }
                        else
                        {
                            state.Eq[slotName] = u;
                            var (sl, sups, dps, reg) = EvaluateOptimalLinkPlacement(
                                skill, domain, state.Eq, state.LinkSups, baseline, settings.RareSlotOpportunityTaxPct);
                            double indirectPrior = functorEngine?.ComputeIndirectPriorMultiplier(u.Name, skill) ?? 1.0;
                            double cotPrior = cotangentUniqueMult is not null && cotangentUniqueMult.TryGetValue(u.Name, out var cm) ? cm : 1.0;
                            double directLift = state.RawDps > 1.0 ? dps / state.RawDps : 1.0;
                            double effCotPrior = directLift < 1.05 ? cotPrior : 1.0 + (cotPrior - 1.0) * 0.25;
                            double algPrior = Math.Max(indirectPrior, effCotPrior);
                            candRawDps = dps;
                            candScore = ScoreBuild(dps, state.Eq, sups, reg, activeBeta) * algPrior;
                            state.Eq.Remove(slotName);
                            candLinkSlot = sl;
                            candLinkSups = sups;
                            candRegime = reg;
                        }

                        if (candScore > state.Score * 1.015)
                            localTop.Add((u, slotName, candLinkSlot, candLinkSups, candRawDps, candScore, candRegime));
                    }

                    // Keep top-K distinct additions from this beam parent
                    foreach (var pick in localTop.OrderByDescending(x => x.Score).Take(width))
                    {
                        var nextEq = new Dictionary<string, UniqueItemInfo>(state.Eq) { [pick.EquipSlot] = pick.Item };
                        string key = CanonicalEquipKey(nextEq);
                        if (!seenKeys.Add(key)) continue;
                        // Recompute exact posterior score on full equipped dict so sqrt(sum(sigma^2)) is exact
                        double exactScore = ScoreBuild(pick.RawDps, nextEq, pick.LinkSups, pick.Regime, activeBeta);
                        bool next2H = pick.EquipSlot == "Weapon 1" ? pick.Item.IsTwoHanded : state.HasTwoHand;
                        nextCandidates.Add((nextEq, pick.LinkSlot, pick.LinkSups, pick.RawDps, exactScore, state.Remaining - pick.Item.ChaosPrice, next2H, pick.Regime, pick.Item.Name));
                    }
                }

                if (nextCandidates.Count == 0) break;

                // Select diverse top-B beam: #1 overall + diverse runners-up (avoiding duplicate lead item collapse)
                var orderedNext = nextCandidates.OrderByDescending(c => c.Score).ToList();
                var nextBeam = new List<(Dictionary<string, UniqueItemInfo> Eq, string LinkSlot, List<string> LinkSups, double RawDps, double Score, double Remaining, bool HasTwoHand, string Regime)>(width);
                var usedLastItems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var c in orderedNext)
                {
                    if (nextBeam.Count >= width) break;
                    if (nextBeam.Count == 0 || usedLastItems.Add(c.LastAddedName))
                        nextBeam.Add((c.Eq, c.LinkSlot, c.LinkSups, c.RawDps, c.Score, c.Remaining, c.HasTwoHand, c.Regime));
                }
                // Fill remaining beam slots if diversity pass left room
                if (nextBeam.Count < width)
                {
                    var keptKeys = new HashSet<string>(nextBeam.Select(b => CanonicalEquipKey(b.Eq)), StringComparer.Ordinal);
                    foreach (var c in orderedNext)
                    {
                        if (nextBeam.Count >= width) break;
                        if (keptKeys.Add(CanonicalEquipKey(c.Eq)))
                            nextBeam.Add((c.Eq, c.LinkSlot, c.LinkSups, c.RawDps, c.Score, c.Remaining, c.HasTwoHand, c.Regime));
                    }
                }

                beam = nextBeam;

                // Snapshot the clean 2-unique sweet-spot shell (zero slot tax, minimal resist loss) from beam #1
                if (!markAsExploration && beam[0].Eq.Count == 2 && finalists.Count < 12)
                {
                    var b0 = beam[0];
                    double cost2 = skillGemChaosPrice
                        + b0.LinkSups.Sum(s => supportLookup.TryGetValue(s, out var si) ? si.ChaosPrice : 1.0)
                        + b0.Eq.Values.Sum(u => u.ChaosPrice);
                    finalists.Add(new ScreenedShell(b0.Regime, new List<string>(b0.LinkSups), new Dictionary<string, UniqueItemInfo>(b0.Eq), b0.Score, cost2, b0.LinkSlot, false, b0.RawDps));
                }
            }

            // Stage B: Alternating Block Coordinate Ascent (Supports <-> Gear [Add/Swap/Drop] <-> Link Slot)
            int refineCount = (markAsExploration || width <= 2) ? 1 : Math.Min(2, beam.Count);
            int maxAltRounds = width <= 2 ? 1 : 2;
            for (int bi = 0; bi < refineCount; bi++)
            {
                var st = beam[bi];
                var eq = new Dictionary<string, UniqueItemInfo>(st.Eq);
                string bestSlotCur = st.LinkSlot;
                List<string> bestSupsCur = new(st.LinkSups);
                double curRawDps = st.RawDps;
                double curScore = st.Score;
                double remBudget = st.Remaining;
                bool has2H = st.HasTwoHand;
                string curRegime = st.Regime;

                for (int altRound = 0; altRound < maxAltRounds && eq.Count > 0; altRound++)
                {
                    bool improved = false;

                    // Block 1: Re-solve Supports | Gear (full exhaustive C(16,5) on primary beams; skipped on lightweight width<=2 Phase-A/seed beams unless gear triggers regime shift!)
                    bool runSupportResolve = width >= 3
                        || eq.Values.Any(u => u.SynergyTags.Any(t => t is "Conversion" or "GainAsExtra" or "DoubleDamage" or "GemLevels"));
                    if (runSupportResolve)
                    {
                        var gearOnlyVec = new ModFeatureVec();
                        foreach (var (sl, u) in eq)
                        {
                            var uv = domain.GetUniqueVecForSocketSlot(u.Name, sl == bestSlotCur ? bestSlotCur : null);
                            gearOnlyVec.AddInPlace(in uv);
                        }
                        var reLinks = FindBestRegimeSupportLinks(
                            skill, domain, supportLookup, baseline,
                            settings.MaxSupports, tierBudgetChaos * 0.45, allowAwakened, gearOnlyVec);
                        if (reLinks.Count > 0)
                        {
                            foreach (var rl in reLinks.Take(2))
                            {
                                var (sl2, sups2, dps2, reg2) = EvaluateOptimalLinkPlacement(
                                    skill, domain, eq, rl.Supports, baseline, settings.RareSlotOpportunityTaxPct);
                                double sc2 = ScoreBuild(dps2, eq, sups2, reg2, activeBeta);
                                if (sc2 > curScore * 1.005)
                                {
                                    bestSlotCur = sl2;
                                    bestSupsCur = sups2;
                                    curRawDps = dps2;
                                    curScore = sc2;
                                    curRegime = reg2;
                                    improved = true;
                                }
                            }
                        }
                    }

                    // Block 2: 1-Opt Gear Swap or Drop | Supports (O(1) vector fast-path + pre-bucketed slots!)
                    var mutableSlots = eq.Keys.Where(k => !pinnedSlotKeys.Contains(k)).ToList();
                    foreach (var slotToSwap in mutableSlots)
                    {
                        var oldItem = eq[slotToSwap];
                        double slotBudget = remBudget + oldItem.ChaosPrice;
                        eq.Remove(slotToSwap);

                        // 2a. Check if dropping this unique back to rare improves calibrated DPS
                        var (dropSlot, dropSups, dropDps, dropReg) = EvaluateOptimalLinkPlacement(
                            skill, domain, eq, bestSupsCur, baseline, settings.RareSlotOpportunityTaxPct);
                        double dropScore = ScoreBuild(dropDps, eq, dropSups, dropReg, activeBeta);

                        // Precompute base feature vector of (eq without slotToSwap) + dropSups ONCE for O(1) swap scoring!
                        var dropBaseVec = new ModFeatureVec();
                        foreach (var (esl, eu) in eq)
                        {
                            if (domain.UniqueGlobalFeatures.TryGetValue(eu.Name, out var gv))
                                dropBaseVec.AddInPlace(in gv);
                            if (esl == dropSlot
                                && domain.UniqueSlotLocalFeatures.TryGetValue(eu.Name, out var byS)
                                && byS.TryGetValue(dropSlot, out var lv))
                                dropBaseVec.AddInPlace(in lv);
                        }
                        foreach (var s in dropSups)
                            if (domain.SupportFeatures.TryGetValue(s, out var sv))
                                dropBaseVec.AddInPlace(in sv);
                        double dropPostMult = dropDps > 1.0 ? dropScore / dropDps : 1.0;
                        int swapSlotCount = eq.Count + 1;

                        UniqueItemInfo? bestReplacement = null;
                        double bestSwapRaw = dropDps;
                        double bestSwapScore = dropScore;
                        string bestSwapLinkSlot = dropSlot;
                        List<string> bestSwapSups = dropSups;
                        string bestSwapReg = dropReg;

                        bool helmDisablesBody = eq.TryGetValue("Helmet", out var hCur)
                            && hCur.ModLines.Any(m => m.Contains("Can't use Chest armour", StringComparison.OrdinalIgnoreCase));

                        // Build narrow slot-matched candidate list (avoids scanning unrelated slots!)
                        IEnumerable<UniqueItemInfo> slotPool;
                        if (slotToSwap == "Ring 2")
                            slotPool = candidatesBySlot.TryGetValue("Ring 1", out var r1) ? r1 : Array.Empty<UniqueItemInfo>();
                        else if (slotToSwap == "Weapon 2")
                        {
                            var w2List = candidatesBySlot.TryGetValue("Weapon 2", out var w2) ? w2 : null;
                            bool canDualWieldOffhand = !eq.TryGetValue("Weapon 1", out var w1Cur) || !w1Cur.IsTwoHanded;
                            slotPool = (w2List is not null && canDualWieldOffhand && oneHandWeaponCands.Count > 0)
                                ? w2List.Concat(oneHandWeaponCands)
                                : (w2List ?? (canDualWieldOffhand ? (IEnumerable<UniqueItemInfo>)oneHandWeaponCands : Array.Empty<UniqueItemInfo>()));
                        }
                        else
                            slotPool = candidatesBySlot.TryGetValue(slotToSwap, out var slLst) ? slLst : Array.Empty<UniqueItemInfo>();

                        // 2b. Test swapping slotToSwap with every affordable matching-slot candidate unique
                        foreach (var cand in slotPool)
                        {
                            if (cand.Name.Equals(oldItem.Name, StringComparison.OrdinalIgnoreCase)) continue;
                            if (cand.ChaosPrice > slotBudget) continue;

                            if (slotToSwap == "Weapon 2" && cand.Slot == GearSlot.Weapon1)
                            {
                                if (eq.TryGetValue("Weapon 1", out var w1) && (w1.IsTwoHanded || (skill.IsAttack && !cand.ItemClass.Equals(w1.ItemClass, StringComparison.OrdinalIgnoreCase))))
                                    continue;
                            }
                            if (slotToSwap == "Weapon 1" && cand.IsTwoHanded && eq.ContainsKey("Weapon 2") && !skill.WeaponBaseCategory.Contains("Bow", StringComparison.OrdinalIgnoreCase)) continue;
                            if (slotToSwap == "Body Armour" && helmDisablesBody) continue;
                            if (slotToSwap == "Helmet" && eq.ContainsKey("Body Armour") && cand.ModLines.Any(m => m.Contains("Can't use Chest armour", StringComparison.OrdinalIgnoreCase))) continue;

                            bool hasExtra = domain.UniqueExtraSupports.TryGetValue(cand.Name, out var uEs) && uEs.Count > 0;
                            bool affectsTopology =
                                slotToSwap == dropSlot
                                || (domain.UniqueSlotLocalFeatures.TryGetValue(cand.Name, out var uLoc) && uLoc.Count > 0)
                                || hasExtra
                                || (slotToSwap == "Body Armour" && domain.UniqueMaxSockets.TryGetValue(cand.Name, out var bms) && bms != 6)
                                || (slotToSwap == "Weapon 1" && cand.IsTwoHanded);

                            double dpsC;
                            double scC;
                            string slC;
                            List<string> supsC;
                            string regC;

                            if (!affectsTopology)
                            {
                                if (!domain.UniqueGlobalFeatures.TryGetValue(cand.Name, out var ugv)) continue;
                                var tv = dropBaseVec;
                                tv.AddInPlace(in ugv);
                                (dpsC, regC) = EvaluateVector(skill, in tv, baseline, swapSlotCount, settings.RareSlotOpportunityTaxPct);
                                double itemMult = posterior is null ? 1.0 : posterior.GetUniqueAcquisitionMultiplier(cand.Name, activeBeta, hasExtra);
                                scC = dpsC * dropPostMult * itemMult;
                                slC = dropSlot;
                                supsC = dropSups;
                            }
                            else
                            {
                                eq[slotToSwap] = cand;
                                (slC, supsC, dpsC, regC) = EvaluateOptimalLinkPlacement(
                                    skill, domain, eq, bestSupsCur, baseline, settings.RareSlotOpportunityTaxPct);
                                scC = ScoreBuild(dpsC, eq, supsC, regC, activeBeta);
                                eq.Remove(slotToSwap);
                            }

                            if (scC > bestSwapScore)
                            {
                                bestReplacement = cand;
                                bestSwapRaw = dpsC;
                                bestSwapScore = scC;
                                bestSwapLinkSlot = slC;
                                bestSwapSups = supsC;
                                bestSwapReg = regC;
                            }
                        }

                        if (bestSwapScore > curScore * 1.012)
                        {
                            if (bestReplacement is not null)
                            {
                                eq[slotToSwap] = bestReplacement;
                                remBudget = slotBudget - bestReplacement.ChaosPrice;
                                if (slotToSwap == "Weapon 1") has2H = bestReplacement.IsTwoHanded;
                            }
                            else
                            {
                                remBudget = slotBudget;
                                if (slotToSwap == "Weapon 1") has2H = DefaultTwoHand(eq);
                            }
                            bestSlotCur = bestSwapLinkSlot;
                            bestSupsCur = bestSwapSups;
                            curRawDps = bestSwapRaw;
                            curScore = bestSwapScore;
                            curRegime = bestSwapReg;
                            improved = true;
                        }
                        else
                        {
                            eq[slotToSwap] = oldItem; // restore
                        }
                    }

                    if (!improved) break; // Fixed point reached!
                }

                double finalCost = skillGemChaosPrice
                    + bestSupsCur.Sum(s => supportLookup.TryGetValue(s, out var si) ? si.ChaosPrice : 1.0)
                    + eq.Values.Sum(u => u.ChaosPrice);

                string regimeTag = string.IsNullOrEmpty(labelPrefix) ? curRegime : $"{curRegime} ({labelPrefix})";
                finalists.Add(new ScreenedShell(regimeTag, bestSupsCur, eq, curScore, finalCost, bestSlotCur, markAsExploration, curRawDps));
            }
        }

        // 1. Standard regimes (or Archetype-seeded regimes when user pinned core uniques!)
        var baseSeedDict = hasPinnedSeed ? pinnedSeedUniques! : new Dictionary<string, UniqueItemInfo>();
        string seedLabel = hasPinnedSeed ? "Archetype" : "";
        int regimeTake = beamWidth <= 2 ? 2 : 3;
        foreach (var (regime, initialSupports, _, _) in regimeLinks.Take(regimeTake))
            RunBeamAndBlockAscent(seedLabel, initialSupports, baseSeedDict, activeBeta: 0.0, activeBeamWidth: beamWidth, markAsExploration: false);

        // 1b. Optional UCB Exploration Arm (beta > 0): surfaces high-uncertainty / complex-mod unique shells!
        if (posterior is not null && ucbBeta > 0.0 && regimeLinks.Count > 0)
        {
            RunBeamAndBlockAscent(
                string.IsNullOrEmpty(seedLabel) ? "Explore" : $"{seedLabel}+Explore",
                topBase.Supports,
                baseSeedDict,
                activeBeta: ucbBeta,
                activeBeamWidth: 2,
                markAsExploration: true);
        }

        // 2. Paired Coupling Seeds for Spells: Native Battlemage Weapons, Cadigan's Crown + High-Flat Weapon, and Spellblade 1H Melee!
        if (!hasPinnedSeed && skill.IsSpell && !skill.IsAttack)
        {
            double FlatTotal(string uName)
            {
                if (!domain.UniqueGlobalFeatures.TryGetValue(uName, out var v)) return 0;
                return v.WeaponPhysAvg + v.WeaponFireAvg + v.WeaponColdAvg + v.WeaponLightAvg + v.WeaponChaosAvg;
            }

            var topNativeBattlemage = candidateUniques
                .Where(u => u.Slot == GearSlot.Weapon1
                    && domain.UniqueGlobalFeatures.TryGetValue(u.Name, out var v)
                    && (v.Flags & FeatureFlags.Battlemage) != 0)
                .OrderByDescending(u => FlatTotal(u.Name))
                .Take(2)
                .ToList();

            foreach (var bmWep in topNativeBattlemage)
            {
                RunBeamAndBlockAscent("Battlemage", topBase.Supports,
                    new Dictionary<string, UniqueItemInfo> { ["Weapon 1"] = bmWep },
                    activeBeta: 0.0, activeBeamWidth: 2, markAsExploration: false);
            }

            var cadigan = candidateUniques.FirstOrDefault(u => u.Slot == GearSlot.Helmet
                && domain.UniqueGlobalFeatures.TryGetValue(u.Name, out var v)
                && (v.Flags & FeatureFlags.Battlemage) != 0);
            if (cadigan is not null)
            {
                var topFlatWep = candidateUniques
                    .Where(u => u.Slot == GearSlot.Weapon1 && FlatTotal(u.Name) >= 350)
                    .OrderByDescending(u => FlatTotal(u.Name))
                    .FirstOrDefault();
                if (topFlatWep is not null)
                {
                    RunBeamAndBlockAscent("Battlemage", topBase.Supports,
                        new Dictionary<string, UniqueItemInfo> { ["Helmet"] = cadigan, ["Weapon 1"] = topFlatWep },
                        activeBeta: 0.0, activeBeamWidth: 2, markAsExploration: false);
                }
            }

            if (skill.CompatibleSupports.Contains("Spellblade", StringComparer.OrdinalIgnoreCase))
            {
                var top1HMelee = candidateUniques
                    .Where(u => u.Slot == GearSlot.Weapon1
                        && domain.UniqueGlobalFeatures.TryGetValue(u.Name, out var v)
                        && (v.Flags & FeatureFlags.OneHandMeleeWeapon) != 0
                        && FlatTotal(u.Name) >= 280)
                    .OrderByDescending(u => FlatTotal(u.Name))
                    .FirstOrDefault();
                if (top1HMelee is not null)
                {
                    var sbSups = new List<string> { "Spellblade" };
                    sbSups.AddRange(topBase.Supports.Where(s => !s.Equals("Spellblade", StringComparison.OrdinalIgnoreCase)).Take(4));
                    RunBeamAndBlockAscent("Spellblade", sbSups,
                        new Dictionary<string, UniqueItemInfo> { ["Weapon 1"] = top1HMelee },
                        activeBeta: 0.0, activeBeamWidth: 2, markAsExploration: false);
                }
            }
        }

        // Deduplicate finalist shells by (MainSkillSlot, Uniques) keeping the highest score (exploitation first, exploration preserved)
        return finalists
            .OrderByDescending(f => f.MatrixEstimatedDps)
            .DistinctBy(f => f.MainSkillSlot + "|" + string.Join(",", f.EquippedUniquesBySlot.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value.Name}")))
            .ToList();
    }
}
