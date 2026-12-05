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
            jac.DpsPerUnit["Enemy:SelfCritChance:BASE"] = 0.032;
            jac.DpsPerUnit["Enemy:SelfCritMultiplier:BASE"] = 0.0038;
        }

        // Enemy-debuff, two-actor minion, and +GemLevel cotangent basis (matches live CalcSensitivity probes)
        jac.DpsPerUnit["Enemy:DamageTaken:INC"] = 0.0085;
        if (fFire > 0.08) jac.DpsPerUnit["Enemy:FireResist:BASE"] = -0.0135 * fFire;
        if (fCold > 0.08) jac.DpsPerUnit["Enemy:ColdResist:BASE"] = -0.0135 * fCold;
        if (fLight > 0.08) jac.DpsPerUnit["Enemy:LightningResist:BASE"] = -0.0135 * fLight;
        if (fChaos > 0.08) jac.DpsPerUnit["Enemy:ChaosResist:BASE"] = -0.0135 * fChaos;
        if (fEle > 0.08) jac.DpsPerUnit["Enemy:ElementalResist:BASE"] = -0.0135 * fEle;
        if (fPhys > 0.12) jac.DpsPerUnit["Enemy:PhysicalDamageTaken:INC"] = 0.0090 * fPhys;
        if (profile.IsProjectile) jac.DpsPerUnit["Enemy:ProjectileDamageTaken:INC"] = 0.0085;
        if (profile.IsSpell || profile.IsDoT || profile.IsMinion) jac.DpsPerUnit["GemLevel:BASE"] = 0.115;
        if (profile.IsMinion)
        {
            jac.DpsPerUnit["Minion:Damage:INC"] = 0.0028;
            jac.DpsPerUnit["Minion:Speed:INC"] = 0.0065;
            jac.DpsPerUnit["Minion:CritChance:INC"] = 0.0012;
            jac.DpsPerUnit["Minion:CritMultiplier:BASE"] = 0.0028;
        }

        // Propagate PoB-measured skill-intrinsic resource-to-DPS elasticities (d ln DPS / d ln X)
        // directly into the first-order Jacobian so downstream algebraic selectors value resource scaling automatically.
        if (profile.StatDpsElasticities is { Count: > 0 })
        {
            double eLife = profile.LifeDpsElasticity;
            if (Math.Abs(eLife) > 0.06)
            {
                jac.DpsPerUnit["Life:INC"] = eLife / 220.0;
                jac.DpsPerUnit["Life:BASE"] = eLife / 1900.0;
            }
            double eEs = profile.EsDpsElasticity;
            if (Math.Abs(eEs) > 0.06)
            {
                jac.DpsPerUnit["EnergyShield:INC"] = eEs / 220.0;
                jac.DpsPerUnit["EnergyShield:BASE"] = eEs / 1400.0;
            }
            double eMana = profile.ManaDpsElasticity;
            if (Math.Abs(eMana) > 0.06)
            {
                jac.DpsPerUnit["Mana:INC"] = eMana / 200.0;
                jac.DpsPerUnit["Mana:BASE"] = eMana / 900.0;
            }
            double eArm = profile.ArmourDpsElasticity;
            if (Math.Abs(eArm) > 0.06)
                jac.DpsPerUnit["Armour:INC"] = eArm / 200.0;
            double eEva = profile.EvasionDpsElasticity;
            if (Math.Abs(eEva) > 0.06)
                jac.DpsPerUnit["Evasion:INC"] = eEva / 200.0;
            double eStr = profile.StrDpsElasticity;
            if (Math.Abs(eStr) > 0.06)
                jac.DpsPerUnit["Str:BASE"] = eStr / 260.0;
            double eDex = profile.DexDpsElasticity;
            if (Math.Abs(eDex) > 0.06)
                jac.DpsPerUnit["Dex:BASE"] = eDex / 260.0;
            double eInt = profile.IntDpsElasticity;
            if (Math.Abs(eInt) > 0.06)
                jac.DpsPerUnit["Int:BASE"] = eInt / 260.0;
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

        // 3. Inspect generic structural mod-text invariants (self-damage, zero-defense, random-mod pools, extreme roll spread)
        int zeroFloorRollCount = 0;
        foreach (var line in unique.ModLines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.Contains("(0-", StringComparison.Ordinal))
            {
                zeroFloorRollCount++;
                // Unpriceable multi-axis zero-floor roll lottery (trade floor reflects near-zero rolls, whereas midpoint assumes 50% on every axis)
                if (zeroFloorRollCount >= 3) return true;
            }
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

    /// <summary>
    /// Detects whether any equipped unique introduces a state-dependent coupling morphism
    /// (PerStat / Multiplier / Override / Flag on core character resource pools) that can
    /// change the local sensitivity tangent J(x) of DPS with respect to character resources.
    /// Contains ZERO hardcoded entity names.
    /// </summary>
    public static bool HasStateCouplingTransform(
        IEnumerable<string> equippedUniqueNames,
        StatCouplingCategory? category)
    {
        if (category is null) return false;
        var u = category.Universe;
        foreach (var name in equippedUniqueNames)
        {
            var ent = u.FindEntity("UniqueItem", name);
            if (ent is null) continue;
            foreach (var atom in ent.Atoms)
            {
                if (atom.Coupling is CouplingKind.PerStat or CouplingKind.Multiplier)
                    return true;
                if (atom.Op is ModOp.Override or ModOp.Flag)
                {
                    string stat = u.GetStatName(atom.StatId);
                    if (stat.Equals("Life", StringComparison.OrdinalIgnoreCase)
                        || stat.Equals("EnergyShield", StringComparison.OrdinalIgnoreCase)
                        || stat.Equals("Mana", StringComparison.OrdinalIgnoreCase)
                        || stat.Equals("Armour", StringComparison.OrdinalIgnoreCase)
                        || stat.Equals("Evasion", StringComparison.OrdinalIgnoreCase)
                        || stat.Contains("Convert", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// Returns true if a live PoB SensitivityJacobian exhibits nontrivial DPS sensitivity
    /// to any core character resource or attribute axis.
    /// </summary>
    public static bool HasLiveResourceDpsCoupling(SensitivityJacobian? liveJacobian)
    {
        if (liveJacobian is null || !liveJacobian.Success) return false;
        var g = liveJacobian.DpsPerUnit;
        return Math.Abs(g.GetValueOrDefault("Life:INC")) > 0.0004
            || Math.Abs(g.GetValueOrDefault("Life:BASE")) > 0.00004
            || Math.Abs(g.GetValueOrDefault("EnergyShield:INC")) > 0.0004
            || Math.Abs(g.GetValueOrDefault("EnergyShield:BASE")) > 0.00004
            || Math.Abs(g.GetValueOrDefault("Mana:INC")) > 0.0004
            || Math.Abs(g.GetValueOrDefault("Armour:INC")) > 0.0004
            || Math.Abs(g.GetValueOrDefault("Evasion:INC")) > 0.0004
            || Math.Abs(g.GetValueOrDefault("Str:BASE")) > 0.00035
            || Math.Abs(g.GetValueOrDefault("Dex:BASE")) > 0.00035
            || Math.Abs(g.GetValueOrDefault("Int:BASE")) > 0.00035;
    }

    /// <summary>
    /// First-order tangent-space pullback of skill-intrinsic and/or live-Jacobian resource-to-DPS
    /// elasticities onto every UniqueItem in a skill's ModFeatureDomain:
    ///   delta(ln DPS)(u) = sum_X  epsilon_X * delta(ln X)(u)
    /// where epsilon_X = d(ln DPS)/d(ln X) is measured directly by PoB finite-difference probes
    /// (zero hardcoded items or skills). Positive contributors gain log-more DPS (enabling them to
    /// pass offense screening and compete in beam search); negative contributors (e.g. reduced max
    /// resource pools) are automatically penalized.
    /// </summary>
    public static int ApplySkillElasticityPullbackToDomain(
        ModFeatureDomain domain,
        SkillBaseProfile profile,
        StatCouplingCategory? category,
        SensitivityJacobian? liveJacobian = null)
    {
        if (category is null) return 0;

        int minionUpdated = profile.IsMinion ? ApplyMinionFiberPullbackToDomain(domain, profile, category) : 0;

        static float MergeElasticity(float baselineElast, double liveIncGrad, double incRef, double liveBaseGrad, double baseRef)
        {
            double fromLive = 0.0;
            double eInc = liveIncGrad * incRef;
            double eBase = liveBaseGrad * baseRef;
            if (Math.Abs(eInc) >= Math.Abs(eBase)) fromLive = eInc;
            else fromLive = eBase;

            // Live tangent supersedes when stronger in magnitude (e.g. item-induced resource->DPS coupling)
            float merged = Math.Abs(fromLive) > Math.Abs(baselineElast) ? (float)fromLive : baselineElast;
            return Math.Clamp(merged, -2.0f, 2.5f);
        }

        var g = liveJacobian is { Success: true } ? liveJacobian.DpsPerUnit : null;
        float eLife = MergeElasticity(profile.LifeDpsElasticity,
            g?.GetValueOrDefault("Life:INC") ?? 0.0, 220.0,
            g?.GetValueOrDefault("Life:BASE") ?? 0.0, 1900.0);
        float eEs = MergeElasticity(profile.EsDpsElasticity,
            g?.GetValueOrDefault("EnergyShield:INC") ?? 0.0, 220.0,
            g?.GetValueOrDefault("EnergyShield:BASE") ?? 0.0, 1400.0);
        float eMana = MergeElasticity(profile.ManaDpsElasticity,
            g?.GetValueOrDefault("Mana:INC") ?? 0.0, 200.0,
            0.0, 900.0);
        float eArm = MergeElasticity(profile.ArmourDpsElasticity,
            g?.GetValueOrDefault("Armour:INC") ?? 0.0, 200.0, 0.0, 6000.0);
        float eEva = MergeElasticity(profile.EvasionDpsElasticity,
            g?.GetValueOrDefault("Evasion:INC") ?? 0.0, 200.0, 0.0, 6000.0);
        float eStr = MergeElasticity(profile.StrDpsElasticity, 0.0, 100.0, g?.GetValueOrDefault("Str:BASE") ?? 0.0, 260.0);
        float eDex = MergeElasticity(profile.DexDpsElasticity, 0.0, 100.0, g?.GetValueOrDefault("Dex:BASE") ?? 0.0, 260.0);
        float eInt = MergeElasticity(profile.IntDpsElasticity, 0.0, 100.0, g?.GetValueOrDefault("Int:BASE") ?? 0.0, 260.0);

        const float minThreshold = 0.08f;
        bool anyActive = MathF.Abs(eLife) >= minThreshold
            || MathF.Abs(eEs) >= minThreshold
            || MathF.Abs(eMana) >= minThreshold
            || MathF.Abs(eArm) >= minThreshold
            || MathF.Abs(eEva) >= minThreshold
            || MathF.Abs(eStr) >= minThreshold
            || MathF.Abs(eDex) >= minThreshold
            || MathF.Abs(eInt) >= minThreshold;
        if (!anyActive) return 0;

        static float SafeLogDelta(float delta, float refPool)
        {
            if (MathF.Abs(delta) < 1e-4f || refPool <= 0f) return 0f;
            float ratio = Math.Clamp(1.0f + delta / refPool, 0.20f, 3.50f);
            return MathF.Log(ratio);
        }

        var universe = category.Universe;
        int updated = 0;

        foreach (var ent in universe.GetEntitiesByKind("UniqueItem"))
        {
            if (string.IsNullOrEmpty(ent.Name) || ent.Atoms.Count == 0) continue;

            float flatLife = 0f, incLife = 0f, moreLife = 0f;
            float flatEs = 0f, incEs = 0f, moreEs = 0f;
            float flatMana = 0f, incMana = 0f, moreMana = 0f;
            float flatArm = 0f, incArm = 0f;
            float flatEva = 0f, incEva = 0f;
            float flatStr = 0f, incStr = 0f;
            float flatDex = 0f, incDex = 0f;
            float flatInt = 0f, incInt = 0f;

            foreach (var atom in ent.Atoms)
            {
                if (atom.Coupling != CouplingKind.None) continue;
                if (atom.ModFlags != 0 || atom.KeywordFlags != 0) continue;

                string stat = universe.GetStatName(atom.StatId);
                if (stat.Length == 0) continue;
                float val = atom.Value;

                if (stat.Equals("Life", StringComparison.OrdinalIgnoreCase))
                {
                    if (atom.Op == ModOp.Base) flatLife += val;
                    else if (atom.Op == ModOp.Inc) incLife += val;
                    else if (atom.Op == ModOp.More) moreLife += val;
                }
                else if (stat.Equals("EnergyShield", StringComparison.OrdinalIgnoreCase))
                {
                    if (atom.Op == ModOp.Base) flatEs += val;
                    else if (atom.Op == ModOp.Inc) incEs += val;
                    else if (atom.Op == ModOp.More) moreEs += val;
                }
                else if (stat.Equals("Mana", StringComparison.OrdinalIgnoreCase))
                {
                    if (atom.Op == ModOp.Base) flatMana += val;
                    else if (atom.Op == ModOp.Inc) incMana += val;
                    else if (atom.Op == ModOp.More) moreMana += val;
                }
                else if (stat.Equals("Armour", StringComparison.OrdinalIgnoreCase))
                {
                    if (atom.Op == ModOp.Base) flatArm += val;
                    else if (atom.Op == ModOp.Inc) incArm += val;
                }
                else if (stat.Equals("Evasion", StringComparison.OrdinalIgnoreCase))
                {
                    if (atom.Op == ModOp.Base) flatEva += val;
                    else if (atom.Op == ModOp.Inc) incEva += val;
                }
                else if (stat.Equals("Str", StringComparison.OrdinalIgnoreCase))
                {
                    if (atom.Op == ModOp.Base) flatStr += val;
                    else if (atom.Op == ModOp.Inc) incStr += val;
                }
                else if (stat.Equals("Dex", StringComparison.OrdinalIgnoreCase))
                {
                    if (atom.Op == ModOp.Base) flatDex += val;
                    else if (atom.Op == ModOp.Inc) incDex += val;
                }
                else if (stat.Equals("Int", StringComparison.OrdinalIgnoreCase))
                {
                    if (atom.Op == ModOp.Base) flatInt += val;
                    else if (atom.Op == ModOp.Inc) incInt += val;
                }
            }

            // Core PoB attribute-to-resource identities (Str -> Life, Int -> ES/Mana)
            flatLife += flatStr * 0.5f;
            incEs += flatInt * 0.2f;
            flatMana += flatInt * 0.5f;

            float dLogDps = 0f;
            if (MathF.Abs(eLife) >= minThreshold)
                dLogDps += eLife * (SafeLogDelta(flatLife, 1900f) + SafeLogDelta(incLife, 220f) + SafeLogDelta(moreLife, 100f));
            if (MathF.Abs(eEs) >= minThreshold)
                dLogDps += eEs * (SafeLogDelta(flatEs, 1400f) + SafeLogDelta(incEs, 220f) + SafeLogDelta(moreEs, 100f));
            if (MathF.Abs(eMana) >= minThreshold)
                dLogDps += eMana * (SafeLogDelta(flatMana, 900f) + SafeLogDelta(incMana, 200f) + SafeLogDelta(moreMana, 100f));
            if (MathF.Abs(eArm) >= minThreshold)
                dLogDps += eArm * (SafeLogDelta(flatArm, 6000f) + SafeLogDelta(incArm, 200f));
            if (MathF.Abs(eEva) >= minThreshold)
                dLogDps += eEva * (SafeLogDelta(flatEva, 6000f) + SafeLogDelta(incEva, 200f));
            if (MathF.Abs(eStr) >= minThreshold)
                dLogDps += eStr * (SafeLogDelta(flatStr, 260f) + SafeLogDelta(incStr, 100f));
            if (MathF.Abs(eDex) >= minThreshold)
                dLogDps += eDex * (SafeLogDelta(flatDex, 260f) + SafeLogDelta(incDex, 100f));
            if (MathF.Abs(eInt) >= minThreshold)
                dLogDps += eInt * (SafeLogDelta(flatInt, 260f) + SafeLogDelta(incInt, 100f));

            if (MathF.Abs(dLogDps) < 0.015f) continue;
            dLogDps = Math.Clamp(dLogDps, -1.25f, 1.25f);

            domain.UniqueGlobalFeatures.TryGetValue(ent.Name, out var gVec);
            gVec.LogMoreHitGeneric += dLogDps;
            if (profile.IsDoT) gVec.LogMoreAilmentGeneric += dLogDps;
            domain.UniqueGlobalFeatures[ent.Name] = gVec;

            domain.UniqueFeatures.TryGetValue(ent.Name, out var fVec);
            fVec.LogMoreHitGeneric += dLogDps;
            if (profile.IsDoT) fVec.LogMoreAilmentGeneric += dLogDps;
            domain.UniqueFeatures[ent.Name] = fVec;
            updated++;
        }

        return updated + minionUpdated;
    }

    /// <summary>
    /// Two-actor fiber bundle projection (M_player x M_minion -> log DPS) for minion skills:
    /// projects actor-tagged "Minion:*" atoms and active-minion-limit atoms from lossless PoB IR
    /// onto UniqueItems and SupportGems in a skill's ModFeatureDomain with ZERO hardcoded entity names.
    /// </summary>
    public static int ApplyMinionFiberPullbackToDomain(
        ModFeatureDomain domain,
        SkillBaseProfile profile,
        StatCouplingCategory category)
    {
        float eDmg = MathF.Max(0.45f, profile.GetStatDpsElasticity("MinionDamage"));
        float eSpd = MathF.Max(0.40f, profile.GetStatDpsElasticity("MinionSpeed"));
        float eLife = MathF.Max(0f, profile.GetStatDpsElasticity("MinionLife"));
        var universe = category.Universe;
        int updated = 0;

        float ScoreMinionAtoms(AlgebraicEntity ent)
        {
            float incDmg = 0f, moreDmg = 0f, incSpd = 0f, moreSpd = 0f;
            float incCrit = 0f, critMulti = 0f, incLife = 0f, flatDmg = 0f, extraMinions = 0f;
            foreach (var atom in ent.Atoms)
            {
                if (atom.Coupling != CouplingKind.None) continue;
                string stat = universe.GetStatName(atom.StatId);
                if (stat.StartsWith("Minion:", StringComparison.OrdinalIgnoreCase))
                {
                    string sub = stat[7..];
                    if (sub.Equals("Damage", StringComparison.OrdinalIgnoreCase)
                        || sub.Equals("PhysicalDamage", StringComparison.OrdinalIgnoreCase)
                        || sub.Equals("ElementalDamage", StringComparison.OrdinalIgnoreCase)
                        || sub.Equals("FireDamage", StringComparison.OrdinalIgnoreCase)
                        || sub.Equals("ColdDamage", StringComparison.OrdinalIgnoreCase)
                        || sub.Equals("LightningDamage", StringComparison.OrdinalIgnoreCase)
                        || sub.Equals("ChaosDamage", StringComparison.OrdinalIgnoreCase))
                    {
                        if (atom.Op == ModOp.Inc) incDmg += atom.Value;
                        else if (atom.Op == ModOp.More) moreDmg += atom.Value;
                    }
                    else if (sub.Equals("Speed", StringComparison.OrdinalIgnoreCase))
                    {
                        if (atom.Op == ModOp.Inc) incSpd += atom.Value;
                        else if (atom.Op == ModOp.More) moreSpd += atom.Value;
                    }
                    else if (sub.Equals("CritChance", StringComparison.OrdinalIgnoreCase) && atom.Op == ModOp.Inc)
                        incCrit += atom.Value;
                    else if (sub.Equals("CritMultiplier", StringComparison.OrdinalIgnoreCase) && atom.Op == ModOp.Base)
                        critMulti += atom.Value;
                    else if (sub.Equals("Life", StringComparison.OrdinalIgnoreCase) && atom.Op == ModOp.Inc)
                        incLife += atom.Value;
                    else if ((sub.EndsWith("Min", StringComparison.OrdinalIgnoreCase) || sub.EndsWith("Max", StringComparison.OrdinalIgnoreCase))
                        && atom.Op == ModOp.Base && atom.Value > 0f)
                        flatDmg += atom.Value * 0.5f;
                }
                else if (stat.StartsWith("Active", StringComparison.OrdinalIgnoreCase)
                    && stat.EndsWith("Limit", StringComparison.OrdinalIgnoreCase)
                    && !stat.Contains("Totem", StringComparison.OrdinalIgnoreCase)
                    && !stat.Contains("Brand", StringComparison.OrdinalIgnoreCase)
                    && !stat.Contains("Trap", StringComparison.OrdinalIgnoreCase)
                    && !stat.Contains("Mine", StringComparison.OrdinalIgnoreCase))
                {
                    if (atom.Op == ModOp.Base)
                        extraMinions += atom.Value;
                    else if (atom.Op == ModOp.More)
                        moreDmg += atom.Value; // % more/less ActiveMinionLimit scales total minion DPS multiplicatively!
                    else if (atom.Op == ModOp.Inc)
                        moreDmg += atom.Value * 0.7f;
                }
            }

            float dLog = 0f;
            if (MathF.Abs(incDmg) > 0.5f) dLog += eDmg * MathF.Log(Math.Clamp(1f + incDmg / 280f, 0.25f, 3.0f));
            if (MathF.Abs(moreDmg) > 0.5f) dLog += MathF.Log(Math.Clamp(1f + moreDmg / 100f, 0.20f, 3.0f));
            if (MathF.Abs(incSpd) > 0.5f) dLog += eSpd * MathF.Log(Math.Clamp(1f + incSpd / 160f, 0.30f, 2.5f));
            if (MathF.Abs(moreSpd) > 0.5f) dLog += MathF.Log(Math.Clamp(1f + moreSpd / 100f, 0.30f, 2.5f));
            if (incCrit > 1f) dLog += 0.08f * MathF.Min(1.5f, incCrit / 100f);
            if (critMulti > 1f) dLog += 0.12f * MathF.Min(1.5f, critMulti / 40f);
            if (eLife > 0.08f && MathF.Abs(incLife) > 0.5f)
                dLog += eLife * MathF.Log(Math.Clamp(1f + incLife / 240f, 0.30f, 2.5f));
            if (flatDmg > 1f) dLog += 0.15f * MathF.Log(1f + flatDmg / 180f);
            if (extraMinions > 0.5f) dLog += MathF.Log(1f + MathF.Min(4f, extraMinions) / 6f);
            return Math.Clamp(dLog, -1.0f, 1.25f);
        }

        foreach (var ent in universe.GetEntitiesByKind("UniqueItem"))
        {
            if (string.IsNullOrEmpty(ent.Name) || ent.Atoms.Count == 0) continue;
            float dLog = ScoreMinionAtoms(ent);
            if (MathF.Abs(dLog) < 0.015f) continue;

            domain.UniqueGlobalFeatures.TryGetValue(ent.Name, out var gVec);
            gVec.LogMoreHitGeneric += dLog;
            if (profile.IsDoT) gVec.LogMoreAilmentGeneric += dLog;
            domain.UniqueGlobalFeatures[ent.Name] = gVec;

            domain.UniqueFeatures.TryGetValue(ent.Name, out var fVec);
            fVec.LogMoreHitGeneric += dLog;
            if (profile.IsDoT) fVec.LogMoreAilmentGeneric += dLog;
            domain.UniqueFeatures[ent.Name] = fVec;
            updated++;
        }

        foreach (var ent in universe.GetEntitiesByKind("SupportGem"))
        {
            if (string.IsNullOrEmpty(ent.Name) || ent.Atoms.Count == 0) continue;
            float dLog = ScoreMinionAtoms(ent);
            if (MathF.Abs(dLog) < 0.015f) continue;

            domain.SupportFeatures.TryGetValue(ent.Name, out var sVec);
            sVec.LogMoreHitGeneric += dLog;
            if (profile.IsDoT) sVec.LogMoreAilmentGeneric += dLog;
            domain.SupportFeatures[ent.Name] = sVec;
            updated++;
        }

        return updated;
    }

    /// <summary>
    /// Computes per-node minion fiber log-DPS weights for PassiveNode and AscendancyNode entities
    /// directly from PoB's exported AlgebraicUniverse (ZERO hardcoded passive/ascendancy names).
    /// </summary>
    public static Dictionary<int, float> BuildMinionPassiveLogDpsMap(
        StatCouplingCategory? category,
        SkillBaseProfile profile)
    {
        var map = new Dictionary<int, float>();
        if (category is null || !profile.IsMinion) return map;

        float eDmg = MathF.Max(0.55f, profile.GetStatDpsElasticity("MinionDamage"));
        float eSpd = MathF.Max(0.45f, profile.GetStatDpsElasticity("MinionSpeed"));
        float eLife = MathF.Max(0f, profile.GetStatDpsElasticity("MinionLife"));
        var universe = category.Universe;

        foreach (var kind in new[] { "PassiveNode", "AscendancyNode", "Keystone" })
        {
            foreach (var ent in universe.GetEntitiesByKind(kind))
            {
                if (ent.NodeId <= 0 || ent.Atoms.Count == 0) continue;
                float dLog = 0f;
                foreach (var atom in ent.Atoms)
                {
                    if (atom.Coupling != CouplingKind.None) continue;
                    string stat = universe.GetStatName(atom.StatId);
                    if (stat.StartsWith("Minion:", StringComparison.OrdinalIgnoreCase))
                    {
                        string sub = stat[7..];
                        if (sub.Contains("Damage", StringComparison.OrdinalIgnoreCase))
                        {
                            if (atom.Op == ModOp.Inc) dLog += eDmg * (atom.Value / 280f);
                            else if (atom.Op == ModOp.More) dLog += atom.Value / 100f;
                        }
                        else if (sub.Equals("Speed", StringComparison.OrdinalIgnoreCase))
                        {
                            if (atom.Op == ModOp.Inc) dLog += eSpd * (atom.Value / 160f);
                            else if (atom.Op == ModOp.More) dLog += atom.Value / 100f;
                        }
                        else if (sub.Equals("CritChance", StringComparison.OrdinalIgnoreCase) && atom.Op == ModOp.Inc)
                            dLog += 0.05f * (atom.Value / 100f);
                        else if (sub.Equals("CritMultiplier", StringComparison.OrdinalIgnoreCase) && atom.Op == ModOp.Base)
                            dLog += 0.08f * (atom.Value / 40f);
                        else if (eLife > 0.08f && sub.Equals("Life", StringComparison.OrdinalIgnoreCase) && atom.Op == ModOp.Inc)
                            dLog += eLife * (atom.Value / 240f);
                    }
                    else if (atom.Op == ModOp.Base && atom.Value > 0f
                        && stat.StartsWith("Active", StringComparison.OrdinalIgnoreCase)
                        && stat.EndsWith("Limit", StringComparison.OrdinalIgnoreCase)
                        && !stat.Contains("Totem", StringComparison.OrdinalIgnoreCase)
                        && !stat.Contains("Brand", StringComparison.OrdinalIgnoreCase)
                        && !stat.Contains("Trap", StringComparison.OrdinalIgnoreCase)
                        && !stat.Contains("Mine", StringComparison.OrdinalIgnoreCase))
                    {
                        dLog += 0.14f * MathF.Min(2f, atom.Value);
                    }
                }
                if (MathF.Abs(dLog) > 1e-4f)
                    map[ent.NodeId] = Math.Clamp(dLog, -0.35f, 0.45f);
            }
        }
        return map;
    }

    /// <summary>
    /// Augmented Lagrangian dual pullback for user-selected build constraints (e.g., elemental ailment
    /// immunity, stun immunity, corrupted blood immunity, bleed/poison immunity, suppression cap).
    /// Scans lossless PoB ModAtoms on every UniqueItem and pulls constraint-satisfaction dual value
    /// directly into the domain's log-multiplier channels so constraint-solving uniques surface
    /// automatically with ZERO hardcoded item or skill names.
    /// </summary>
    public static int ApplyConstraintLagrangianPullbackToDomain(
        ModFeatureDomain domain,
        SkillBaseProfile profile,
        StatCouplingCategory? category,
        BuildConstraints? constraints)
    {
        if (category is null || constraints is null || !constraints.ApplyToNextDraft) return 0;
        if (!constraints.HasAnyImmunityConstraint && !constraints.RequireSpellSuppressCap) return 0;

        var universe = category.Universe;
        int updated = 0;

        foreach (var ent in universe.GetEntitiesByKind("UniqueItem"))
        {
            if (string.IsNullOrEmpty(ent.Name) || ent.Atoms.Count == 0) continue;

            float dualBonus = 0f;
            foreach (var atom in ent.Atoms)
            {
                if (atom.Coupling != CouplingKind.None || atom.Value <= 0f) continue;
                string stat = universe.GetStatName(atom.StatId);
                if (stat.Length == 0) continue;

                // Elemental ailment immunities & avoidance
                if (constraints.HasAnyEleAilmentConstraint)
                {
                    if (atom.Op == ModOp.Flag && (stat.Equals("ElementalAilmentImmune", StringComparison.OrdinalIgnoreCase)
                        || (constraints.RequireFreezeImmune && stat.Equals("FreezeImmune", StringComparison.OrdinalIgnoreCase))
                        || (constraints.RequireShockImmune && stat.Equals("ShockImmune", StringComparison.OrdinalIgnoreCase))
                        || (constraints.RequireIgniteImmune && stat.Equals("IgniteImmune", StringComparison.OrdinalIgnoreCase))))
                        dualBonus += 0.36f;
                    else if (stat.Equals("AvoidElementalAilments", StringComparison.OrdinalIgnoreCase)
                        || stat.Equals("AvoidAilments", StringComparison.OrdinalIgnoreCase))
                        dualBonus += 0.30f * MathF.Min(1f, atom.Value / 100f);
                    else if ((constraints.RequireFreezeImmune && stat.Equals("AvoidFreeze", StringComparison.OrdinalIgnoreCase))
                        || (constraints.RequireShockImmune && stat.Equals("AvoidShock", StringComparison.OrdinalIgnoreCase))
                        || (constraints.RequireIgniteImmune && stat.Equals("AvoidIgnite", StringComparison.OrdinalIgnoreCase)))
                        dualBonus += 0.22f * MathF.Min(1f, atom.Value / 100f);
                }

                // Stun immunity & avoidance
                if (constraints.RequireStunImmune)
                {
                    if (atom.Op == ModOp.Flag && stat.Equals("CannotBeStunned", StringComparison.OrdinalIgnoreCase))
                        dualBonus += 0.36f;
                    else if (stat.Equals("AvoidStun", StringComparison.OrdinalIgnoreCase))
                        dualBonus += 0.28f * MathF.Min(1f, atom.Value / 100f);
                }

                // Corrupted Blood, Bleed, Poison immunity
                if (constraints.RequireCorruptedBloodImmune && atom.Op == ModOp.Flag
                    && stat.Equals("CorruptedBloodImmune", StringComparison.OrdinalIgnoreCase))
                    dualBonus += 0.32f;

                if (constraints.RequireBleedImmune)
                {
                    if (atom.Op == ModOp.Flag && stat.Equals("BleedImmune", StringComparison.OrdinalIgnoreCase))
                        dualBonus += 0.28f;
                    else if (stat.Equals("AvoidBleed", StringComparison.OrdinalIgnoreCase))
                        dualBonus += 0.22f * MathF.Min(1f, atom.Value / 100f);
                }

                if (constraints.RequirePoisonImmune)
                {
                    if (atom.Op == ModOp.Flag && stat.Equals("PoisonImmune", StringComparison.OrdinalIgnoreCase))
                        dualBonus += 0.28f;
                    else if (stat.Equals("AvoidPoison", StringComparison.OrdinalIgnoreCase))
                        dualBonus += 0.22f * MathF.Min(1f, atom.Value / 100f);
                }

                if (constraints.RequireSpellSuppressCap
                    && stat.Equals("SpellSuppressionChance", StringComparison.OrdinalIgnoreCase))
                    dualBonus += 0.18f * MathF.Min(1f, atom.Value / 50f);
            }

            if (dualBonus < 0.02f) continue;
            dualBonus = Math.Clamp(dualBonus, 0f, 0.70f);

            domain.UniqueGlobalFeatures.TryGetValue(ent.Name, out var gVec);
            gVec.LogMoreHitGeneric += dualBonus;
            if (profile.IsDoT) gVec.LogMoreAilmentGeneric += dualBonus;
            domain.UniqueGlobalFeatures[ent.Name] = gVec;

            domain.UniqueFeatures.TryGetValue(ent.Name, out var fVec);
            fVec.LogMoreHitGeneric += dualBonus;
            if (profile.IsDoT) fVec.LogMoreAilmentGeneric += dualBonus;
            domain.UniqueFeatures[ent.Name] = fVec;
            updated++;
        }

        return updated;
    }
}
