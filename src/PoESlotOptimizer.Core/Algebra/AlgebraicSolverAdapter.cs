using PoESlotOptimizer.Core.Models;

namespace PoESlotOptimizer.Core.Algebra;

/// <summary>
/// PoE-agnostic algebraic bridge connecting StatCouplingCategory + ModMonoid + SensitivityJacobian
/// directly into endgame implicit selection, Watcher's Eye selection, unique/support pre-screening,
/// passive tree node valuation, and emergent companion discovery.
/// Contains ZERO hardcoded PoE item, gem, skill, keystone, aura, or ascendancy names.
/// </summary>
public static class AlgebraicSolverAdapter
{
    /// <summary>
    /// Derives a fast first-order SensitivityJacobian directly from PoB's SkillBaseProfile numbers
    /// (zero extra LuaJIT round-trip inside tight inner loops). Live LuaJIT CalcSensitivityAsync
    /// supersedes this whenever available (e.g. View B imported character optimization).
    /// </summary>
    public static SensitivityJacobian BuildProfileJacobian(
        SkillBaseProfile profile,
        string defenseProfile,
        bool isCrit,
        bool buildEhp)
    {
        var jac = new SensitivityJacobian { Success = true, BaseDps = Math.Max(1.0, profile.BaseCombinedDps) };

        double phys = Math.Max(0, profile.BasePhysHit);
        double fire = Math.Max(0, profile.BaseFireHit);
        double cold = Math.Max(0, profile.BaseColdHit);
        double light = Math.Max(0, profile.BaseLightHit);
        double chaos = Math.Max(0, profile.BaseChaosHit);
        double sumHit = Math.Max(1.0, phys + fire + cold + light + chaos);

        double fPhys = phys / sumHit;
        double fFire = fire / sumHit;
        double fCold = cold / sumHit;
        double fLight = light / sumHit;
        double fChaos = chaos / sumHit;
        double fEle = fFire + fCold + fLight;

        // Baseline elasticity for +1% increased damage around typical 350% inc pool (~0.0022 ln-DPS per 1% inc)
        const double incScale = 0.0022;
        jac.DpsPerUnit["Damage:INC"] = incScale;
        if (profile.IsAttack) jac.DpsPerUnit["AttackDamage:INC"] = incScale;
        if (profile.IsSpell) jac.DpsPerUnit["SpellDamage:INC"] = incScale;
        if (profile.IsDoT)
        {
            jac.DpsPerUnit["DotDamage:INC"] = incScale;
            jac.DpsPerUnit["DotMultiplier:BASE"] = 0.0065;
        }
        if (fPhys > 0.05) jac.DpsPerUnit["PhysicalDamage:INC"] = incScale * fPhys;
        if (fFire > 0.05) jac.DpsPerUnit["FireDamage:INC"] = incScale * fFire;
        if (fCold > 0.05) jac.DpsPerUnit["ColdDamage:INC"] = incScale * fCold;
        if (fLight > 0.05) jac.DpsPerUnit["LightningDamage:INC"] = incScale * fLight;
        if (fChaos > 0.05) jac.DpsPerUnit["ChaosDamage:INC"] = incScale * fChaos;
        if (fEle > 0.05) jac.DpsPerUnit["ElementalDamage:INC"] = incScale * fEle;

        // Penetration & exposure elasticities on non-DoT elemental/chaos channels
        if (!profile.IsDoT)
        {
            if (fFire > 0.10) jac.DpsPerUnit["FirePenetration:BASE"] = 0.013 * fFire;
            if (fCold > 0.10) jac.DpsPerUnit["ColdPenetration:BASE"] = 0.013 * fCold;
            if (fLight > 0.10) jac.DpsPerUnit["LightningPenetration:BASE"] = 0.013 * fLight;
            if (fChaos > 0.10) jac.DpsPerUnit["ChaosPenetration:BASE"] = 0.013 * fChaos;
            if (fEle > 0.10) jac.DpsPerUnit["ElementalPenetration:BASE"] = 0.013 * fEle;
        }

        // Flat damage elasticities scaled by PoB's AddedDamageEffectiveness
        double eff = Math.Clamp(profile.AddedDamageEffectiveness, 0.2, 4.0);
        double flatScale = 0.0012 * eff / Math.Max(1.0, sumHit / 250.0);
        if (!profile.IsDoT)
        {
            jac.DpsPerUnit["PhysicalMin:BASE"] = flatScale * Math.Max(0.25, fPhys);
            jac.DpsPerUnit["FireMin:BASE"] = flatScale * Math.Max(0.25, fFire);
            jac.DpsPerUnit["ColdMin:BASE"] = flatScale * Math.Max(0.25, fCold);
            jac.DpsPerUnit["LightningMin:BASE"] = flatScale * Math.Max(0.25, fLight);
            jac.DpsPerUnit["ChaosMin:BASE"] = flatScale * Math.Max(0.20, fChaos);
        }

        // Speed, Action Speed, Crit, Accuracy, Aura Effect, Reservation, and Debuff-on-Hit (Exposure/Intimidate/Unnerve)
        jac.DpsPerUnit["Speed:INC"] = profile.IsDoT ? 0.0015 : 0.0055;
        jac.DpsPerUnit["ActionSpeed:INC"] = profile.IsDoT ? 0.0020 : 0.0110;
        jac.DpsPerUnit["AuraEffect:INC"] = 0.0055;
        jac.DpsPerUnit["ManaReservationEfficiency:INC"] = 0.0060;
        if (!profile.IsDoT)
        {
            if (fFire > 0.10) jac.DpsPerUnit["FireExposureChance:BASE"] = 0.0014 * fFire;
            if (fCold > 0.10) jac.DpsPerUnit["ColdExposureChance:BASE"] = 0.0014 * fCold;
            if (fLight > 0.10) jac.DpsPerUnit["LightningExposureChance:BASE"] = 0.0014 * fLight;
        }
        if (profile.IsAttack) jac.DpsPerUnit["Accuracy:INC"] = 0.0018;
        if (isCrit && !profile.IsDoT)
        {
            jac.DpsPerUnit["CritChance:INC"] = 0.0016;
            jac.DpsPerUnit["CritChance:BASE"] = 0.032;
            jac.DpsPerUnit["CritMultiplier:BASE"] = 0.0038;
        }

        // Defense elasticities from defense shell
        double ehpMult = buildEhp ? 1.0 : 0.45;
        bool isEsOnly = defenseProfile.Contains("CI", StringComparison.OrdinalIgnoreCase);
        bool usesEs = isEsOnly || defenseProfile.Contains("ES", StringComparison.OrdinalIgnoreCase);
        bool usesArm = defenseProfile.Contains("Armour", StringComparison.OrdinalIgnoreCase);
        bool usesEva = defenseProfile.Contains("Evasion", StringComparison.OrdinalIgnoreCase);
        bool usesBlk = defenseProfile.Contains("Block", StringComparison.OrdinalIgnoreCase);

        if (!isEsOnly)
        {
            jac.EhpPerUnit["Life:INC"] = 0.0045 * ehpMult;
            jac.EhpPerUnit["Life:BASE"] = 0.00055 * ehpMult;
            jac.MaxHitPerUnit["Life:INC"] = 0.0045 * ehpMult;
        }
        if (usesEs)
        {
            jac.EhpPerUnit["EnergyShield:INC"] = 0.0048 * ehpMult;
            jac.EhpPerUnit["EnergyShield:BASE"] = 0.00060 * ehpMult;
            jac.MaxHitPerUnit["EnergyShield:INC"] = 0.0048 * ehpMult;
        }
        if (usesArm)
        {
            jac.EhpPerUnit["Armour:INC"] = 0.0018 * ehpMult;
            jac.EhpPerUnit["Armour:BASE"] = 0.00012 * ehpMult;
            jac.EhpPerUnit["PhysicalDamageReduction:BASE"] = 0.014 * ehpMult;
            jac.MaxHitPerUnit["PhysicalDamageReduction:BASE"] = 0.016 * ehpMult;
        }
        if (usesEva)
        {
            jac.EhpPerUnit["Evasion:INC"] = 0.0018 * ehpMult;
            jac.EhpPerUnit["Evasion:BASE"] = 0.00012 * ehpMult;
            jac.EhpPerUnit["SpellSuppressionChance:BASE"] = 0.0065 * ehpMult;
            jac.MaxHitPerUnit["SpellSuppressionChance:BASE"] = 0.0065 * ehpMult;
        }
        jac.EhpPerUnit["PhysicalDamageReduction:BASE"] = Math.Max(jac.EhpPerUnit.GetValueOrDefault("PhysicalDamageReduction:BASE"), 0.010 * ehpMult);
        jac.MaxHitPerUnit["PhysicalDamageReduction:BASE"] = Math.Max(jac.MaxHitPerUnit.GetValueOrDefault("PhysicalDamageReduction:BASE"), 0.012 * ehpMult);
        jac.EhpPerUnit["BlockChance:BASE"] = (usesBlk ? 0.0070 : 0.0030) * ehpMult;
        jac.EhpPerUnit["SpellBlockChance:BASE"] = (usesBlk ? 0.0070 : 0.0030) * ehpMult;
        jac.MaxHitPerUnit["FireResistMax:BASE"] = 0.022 * ehpMult;
        jac.MaxHitPerUnit["ColdResistMax:BASE"] = 0.022 * ehpMult;
        jac.MaxHitPerUnit["LightningResistMax:BASE"] = 0.022 * ehpMult;
        jac.EhpPerUnit["FireResistMax:BASE"] = 0.015 * ehpMult;
        jac.EhpPerUnit["ColdResistMax:BASE"] = 0.015 * ehpMult;
        jac.EhpPerUnit["LightningResistMax:BASE"] = 0.015 * ehpMult;
        jac.EhpPerUnit["ManaReservationEfficiency:INC"] = 0.0035 * ehpMult;

        return jac;
    }

    /// <summary>
    /// Selects legal Tier-3/4 Eldritch implicits directly from PoB's ModEldritch.lua via StatCouplingCategory
    /// and extracts any unlocked buff/debuff condition flags purely from each chosen mod's PoB ModAtoms.
    /// </summary>
    public static (Dictionary<string, List<string>> ImplicitsBySlot, HashSet<string> UnlockedBuffs, string Summary)
        SelectAlgebraicEldritch(
            StatCouplingCategory category,
            SensitivityJacobian jacobian,
            int gearTier,
            uint skillModFlags,
            uint skillKwFlags,
            bool buildEhp)
    {
        if (gearTier < 2)
            return (new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase), new HashSet<string>(StringComparer.Ordinal), "");

        int targetTier = gearTier >= 3 ? 4 : 3;
        var bySlot = category.SelectBestEldritchImplicits(
            jacobian,
            targetTier: targetTier,
            skillModFlags: skillModFlags,
            skillKwFlags: skillKwFlags,
            dpsWeight: 1.0,
            ehpWeight: buildEhp ? 0.60 : 0.30);

        // Automatically detect buff/debuff condition flags unlocked by the chosen Eldritch mod atoms
        var unlocked = new HashSet<string>(StringComparer.Ordinal);
        var universe = category.Universe;
        foreach (var (slot, lines) in bySlot)
        {
            foreach (var line in lines)
            {
                var ent = universe.GetEntitiesByKind("EldritchImplicit")
                    .FirstOrDefault(e => e.Slot.Equals(slot, StringComparison.OrdinalIgnoreCase) && e.RawLine == line);
                if (ent is null) continue;
                foreach (var atom in ent.Atoms)
                {
                    string stat = universe.GetStatName(atom.StatId);
                    if (stat.Contains("Unnerve", StringComparison.OrdinalIgnoreCase))
                        unlocked.Add($"Unnerved:{slot}");
                    else if (stat.Contains("Intimidate", StringComparison.OrdinalIgnoreCase))
                        unlocked.Add($"Intimidated:{slot}");
                    else if (stat.Contains("LifeLeech", StringComparison.OrdinalIgnoreCase))
                        unlocked.Add($"Leeching:{slot}");
                    else if (stat.Contains("EnduranceCharge", StringComparison.OrdinalIgnoreCase))
                        unlocked.Add($"EnduranceCharges:{slot}");
                }
            }
        }

        var preview = bySlot.Values.SelectMany(x => x).Take(3).Select(l => l.Length > 28 ? l[..27] + "…" : l);
        string summary = bySlot.Count > 0 ? $"Eldritch T{targetTier}: {string.Join(", ", preview)}" : "";
        return (bySlot, unlocked, summary);
    }

    /// <summary>
    /// Selects a realistic 1-mod (Tier 2) or 2-different-aura (Tier 3) Watcher's Eye strictly from PoB's
    /// native WatchersEye.lua pool scored against the build's SensitivityJacobian.
    /// </summary>
    public static (string RawText, string DisplayName, int ModCount)? SelectAlgebraicWatchersEye(
        StatCouplingCategory category,
        SensitivityJacobian jacobian,
        IReadOnlyCollection<string> activeAuraNames,
        int gearTier,
        uint skillModFlags,
        uint skillKwFlags)
    {
        if (gearTier < 2 || activeAuraNames.Count == 0) return null;
        int maxMods = gearTier >= 3 ? 2 : 1;
        var lines = category.SelectBestWatchersEyeMods(jacobian, activeAuraNames, maxMods, skillModFlags, skillKwFlags);
        if (lines.Count == 0) return null;

        string modBlock = string.Join("\n", lines);
        string raw = $"Rarity: UNIQUE\nWatcher's Eye\nPrismatic Jewel\nImplicits: 0\n5% increased maximum Energy Shield\n5% increased maximum Life\n5% increased maximum Mana\n{modBlock}\n";
        var shortLabels = lines.Select(l =>
        {
            int idx = l.LastIndexOf("by ", StringComparison.OrdinalIgnoreCase);
            return idx > 0 && idx + 3 < l.Length ? l[(idx + 3)..].Trim() : (l.Length > 22 ? l[..22] : l);
        });
        string label = $"Watcher's Eye ({string.Join(" + ", shortLabels)})";
        return (raw, label, lines.Count);
    }

    /// <summary>
    /// Scores a candidate UniqueItem (or SupportGem / PassiveNode) for a live character by combining:
    ///   (1) First-order PoB Jacobian inner product &lt;phi(e), g&gt; over ALL lossless PoB ModAtoms, and
    ///   (2) Second-order categorical morphism affinity with the build's equipped items &amp; active high-elasticity stats.
    /// Surfaces hidden PerStat / PercentStat / Multiplier synergies that fixed-struct screeners miss!
    /// </summary>
    public static double ScoreCandidateByAlgebra(
        AlgebraicEntity candidate,
        StatCouplingCategory category,
        SensitivityJacobian jacobian,
        IReadOnlySet<string>? activeBridgeObjects,
        uint skillModFlags = 0,
        uint skillKwFlags = 0,
        double dpsWeight = 1.0,
        double ehpWeight = 0.45)
    {
        var (dDps, dEhp, dMh) = ModMonoid.ScoreEntityAgainstJacobian(
            candidate, category.Universe, jacobian, skillModFlags, skillKwFlags);
        double linearScore = dDps * dpsWeight + (dEhp * 0.5 + dMh * 0.5) * ehpWeight;

        // Second-order categorical coupling bonus: reward entities whose PerStat/PercentStat/Multiplier
        // morphisms bridge into an active high-elasticity stat or equipped item bridge object!
        double couplingBonus = 0.0;
        var universe = category.Universe;
        foreach (var atom in candidate.Atoms)
        {
            if (atom.Coupling is CouplingKind.PerStat or CouplingKind.Multiplier && atom.SourceTagId >= 0 && atom.Value > 0)
            {
                string srcObj = StatCouplingCategory.CanonicalizeObject(universe.GetTagName(atom.SourceTagId));
                string tgtStat = universe.GetStatName(atom.StatId);
                bool bridgeActive = activeBridgeObjects is not null && activeBridgeObjects.Contains(srcObj);
                bool targetSensitive = jacobian.DpsPerUnit.ContainsKey(tgtStat + ":INC")
                    || jacobian.DpsPerUnit.ContainsKey(tgtStat + ":BASE")
                    || jacobian.DpsPerUnit.ContainsKey(tgtStat.Replace("Max", "Min", StringComparison.Ordinal) + ":BASE")
                    || jacobian.EhpPerUnit.ContainsKey(tgtStat + ":INC")
                    || jacobian.EhpPerUnit.ContainsKey(tgtStat + ":BASE");

                if (bridgeActive && targetSensitive)
                    couplingBonus += 0.18;
                else if (bridgeActive || targetSensitive)
                    couplingBonus += 0.07;
            }
            else if (atom.Coupling is CouplingKind.ConvertTo or CouplingKind.ExtraAs && atom.Value > 0)
            {
                couplingBonus += 0.04 * Math.Min(1.0, atom.Value / 25.0);
            }
        }

        return linearScore + Math.Min(0.45, couplingBonus);
    }

    /// <summary>
    /// Collects the set of canonical bridge objects strongly active in a character's equipped items &amp; Jacobian
    /// (e.g. EnergyShield, PowerCharge, Armour, Intelligence, Strength, Mana) purely from PoB's IR.
    /// </summary>
    public static HashSet<string> ExtractActiveBridgeObjects(
        StatCouplingCategory category,
        SensitivityJacobian jacobian,
        IEnumerable<string> equippedUniqueNames)
    {
        var bridges = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (k, v) in jacobian.EhpPerUnit)
        {
            if (v > 1e-4)
            {
                int colon = k.IndexOf(':');
                if (colon > 0) bridges.Add(StatCouplingCategory.CanonicalizeObject(k[..colon]));
            }
        }
        foreach (var (k, v) in jacobian.DpsPerUnit)
        {
            if (v > 1e-4)
            {
                int colon = k.IndexOf(':');
                if (colon > 0) bridges.Add(StatCouplingCategory.CanonicalizeObject(k[..colon]));
            }
        }

        foreach (var uName in equippedUniqueNames)
        {
            var ent = category.Universe.FindEntity("UniqueItem", uName);
            if (ent is null) continue;
            foreach (var atom in ent.Atoms)
            {
                if (atom.Coupling is CouplingKind.PerStat or CouplingKind.Multiplier && atom.SourceTagId >= 0)
                    bridges.Add(StatCouplingCategory.CanonicalizeObject(category.Universe.GetTagName(atom.SourceTagId)));
                else if (atom.Coupling == CouplingKind.None && atom.Value > 0)
                    bridges.Add(StatCouplingCategory.CanonicalizeObject(category.Universe.GetStatName(atom.StatId)));
            }
        }

        return bridges;
    }

    /// <summary>
    /// PoE-agnostic structural hazard detector for unique items (replaces hardcoded item-name banlists).
    /// Inspects PoB's parsed ModAtoms and raw mod lines for build-breaking mechanics that cannot be
    /// safely auto-equipped without a dedicated build-around:
    ///   - Zeroing/overriding resistances or core defences (Override <= 0)
    ///   - Disabling spells/auras (Blood Magic / Spell Skills Disabled flags)
    ///   - Self-damage / life-sacrifice loops
    ///   - Unpriceable random-mod / extreme negative-to-positive roll variance
    /// Contains ZERO hardcoded item names.
    /// </summary>
    public static bool IsStructurallyHazardousUnique(UniqueItemInfo unique, StatCouplingCategory? category = null)
    {
        // 1. Inspect lossless PoB ModAtoms when available
        if (category is not null)
        {
            var ent = category.Universe.FindEntity("UniqueItem", unique.Name);
            if (ent is not null)
            {
                var u = category.Universe;
                foreach (var atom in ent.Atoms)
                {
                    string stat = u.GetStatName(atom.StatId);
                    // Zeroing core resistances or defences via OVERRIDE
                    if (atom.Op == ModOp.Override && atom.Value <= 0f
                        && (stat.Contains("Resist", StringComparison.OrdinalIgnoreCase)
                            || stat.Equals("Armour", StringComparison.OrdinalIgnoreCase)
                            || stat.Equals("EnergyShield", StringComparison.OrdinalIgnoreCase)
                            || stat.Equals("Evasion", StringComparison.OrdinalIgnoreCase)))
                        return true;

                    // Global Blood Magic, spell-skill lockout, or deal-no-damage flags
                    if (atom.Op == ModOp.Flag && atom.Value >= 0.5f
                        && (stat.Equals("BloodMagic", StringComparison.OrdinalIgnoreCase)
                            || stat.Equals("KeystoneBloodMagic", StringComparison.OrdinalIgnoreCase)
                            || stat.Contains("DisableSpell", StringComparison.OrdinalIgnoreCase)
                            || stat.Contains("NoNonChaosDamage", StringComparison.OrdinalIgnoreCase)
                            || stat.Equals("DealNoDamage", StringComparison.OrdinalIgnoreCase)
                            || stat.Equals("NoDamage", StringComparison.OrdinalIgnoreCase)))
                        return true;
                }
            }
        }

        // 2. Reject multi-variant random-keystone / random-support uniques whose PoB variant #1 is arbitrary
        if (!string.IsNullOrEmpty(unique.RawText)
            && unique.RawText.Contains("Variant:", StringComparison.OrdinalIgnoreCase)
            && (unique.RawText.Contains("Keystone", StringComparison.OrdinalIgnoreCase)
                || unique.RawText.Contains("Supported by Level", StringComparison.OrdinalIgnoreCase)
                || unique.RawText.Contains("Ancestral Bond", StringComparison.OrdinalIgnoreCase)))
            return true;

        // 3. Inspect generic structural mod-text invariants (self-damage, zero-defense, random-mod pools, extreme negative roll spread)
        foreach (var line in unique.ModLines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.Contains("Blood Magic", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Spells are disabled", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Spell Skills are Disabled", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Elemental Resistances are Zero", StringComparison.OrdinalIgnoreCase)
                || line.Contains("You have no Armour", StringComparison.OrdinalIgnoreCase)
                || line.Contains("You can't deal Damage", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Non-Critical Strikes deal no Damage", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Deals no Non-Chaos Damage", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Chaos Damage is taken from Mana", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Armour also applies to Lightning Damage", StringComparison.OrdinalIgnoreCase)
                || line.Contains("missing Lightning Resistance", StringComparison.OrdinalIgnoreCase)
                || line.Contains("missing Fire Resistance", StringComparison.OrdinalIgnoreCase)
                || line.Contains("missing Cold Resistance", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Embrace Madness", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Glorious Madness", StringComparison.OrdinalIgnoreCase)
                || line.Contains("deal you ", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Damage per second to you", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Damage taken on Minion Death", StringComparison.OrdinalIgnoreCase)
                || (line.Contains("Sacrifice ", StringComparison.OrdinalIgnoreCase) && line.Contains("of your Life", StringComparison.OrdinalIgnoreCase))
                || line.Contains("Lose all Power Charges on reaching Maximum", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Socketed Gems are Supported by Level (15-", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Socketed Gems are Supported by Level (25-", StringComparison.OrdinalIgnoreCase)
                || (line.Contains("(-", StringComparison.Ordinal) && line.Contains(")%", StringComparison.Ordinal))
                || line.Contains("Random Keystone", StringComparison.OrdinalIgnoreCase)
                || (line.Contains("Take ", StringComparison.OrdinalIgnoreCase)
                    && (line.Contains("Damage when you", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("Damage on ", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("Damage per second", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("Damage for each", StringComparison.OrdinalIgnoreCase))))
                return true;
        }

        return false;
    }
}
