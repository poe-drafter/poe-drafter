using PoESlotOptimizer.Core.Models;

namespace PoESlotOptimizer.Core.Engine;

/// <summary>
/// Multi-Factor Matrix evaluator for Screen Clear (0..100) and Ease-of-Use / Click Minimization (0..100).
/// Computed from real Path of Building telemetry (AreaOfEffectRadius, ProjectileCount, ChainCount,
/// PierceCount, ForkCount, SplitCount, StrikeTargets, Speed, SustainUptimePct) + gem tags +
/// equipped supports, uniques, ascendancy, auras, and execution-graph topology.
/// </summary>
public static class BuildFeelEvaluator
{
    public sealed record FeelResult(
        double ClearScore,
        double EaseScore,
        string ClearBreakdown,
        string EaseBreakdown);

    // Narrow directional channeling beams / cones that have small frontal coverage despite raw PoB AoE radius
    private static readonly HashSet<string> StationaryChannelSkills = new(StringComparer.OrdinalIgnoreCase)
    {
        "Lightning Tendrils", "Lightning Tendrils of Escalation", "Lightning Tendrils of Eccentricity",
        "Incinerate", "Incinerate of Expanse", "Incinerate of Venting",
        "Divine Ire", "Divine Ire of Disintegration", "Divine Ire of Holy Lightning",
        "Scorching Ray", "Blight", "Blight of Contagion", "Blight of Atrophy",
        "Blade Flurry", "Blade Flurry of Incision", "Flameblast", "Flameblast of Celerity",
        "Storm Burst", "Charged Dash", "Snipe", "Scourge Arrow"
    };

    private static readonly HashSet<string> NarrowConeOrBeamSkills = new(StringComparer.OrdinalIgnoreCase)
    {
        "Lightning Tendrils", "Lightning Tendrils of Escalation", "Lightning Tendrils of Eccentricity",
        "Incinerate", "Scorching Ray", "Blade Flurry", "Blade Flurry of Incision",
        "Viper Strike", "Double Strike", "Dual Strike", "Heavy Strike", "Glacial Hammer",
        "Elemental Hit", "Wild Strike", "Boneshatter", "Frenzy", "Puncture", "Molten Strike"
    };

    private static readonly HashSet<string> MovingOrAutoDamageSkills = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cyclone", "Cyclone of Tumult", "Righteous Fire", "Righteous Fire of Arcane Devotion",
        "Death's Oath", "Blade Vortex", "Winter Orb", "Flicker Strike", "Consecrated Path",
        "Static Strike", "Vortex", "Brand Recall", "Penance Brand", "Penance Brand of Dissipation",
        "Storm Brand", "Storm Brand of Indecision", "Armageddon Brand", "Wintertide Brand",
        "Arcanist Brand", "Summon Raging Spirit", "Raise Zombie", "Raise Spectre", "Summon Skeletons",
        "Animate Weapon", "Blink Arrow", "Mirror Arrow"
    };

    private static readonly HashSet<string> WalkingSimSkills = new(StringComparer.OrdinalIgnoreCase)
    {
        "Righteous Fire", "Righteous Fire of Arcane Devotion", "Death's Oath",
        "Raise Zombie", "Raise Spectre", "Summon Carrion Golem", "Summon Stone Golem",
        "Summon Flame Golem", "Summon Ice Golem", "Summon Lightning Golem", "Herald of Agony"
    };

    private static readonly HashSet<string> AutoAimOr360Skills = new(StringComparer.OrdinalIgnoreCase)
    {
        "Arc", "Vaal Arc", "Spark", "Spark of the Nova", "Ice Nova", "Ice Nova of Frostbolts",
        "Shock Nova", "Dark Pact", "Righteous Fire", "Blade Vortex", "Cyclone", "Cyclone of Tumult",
        "Volatile Dead", "Summon Raging Spirit", "Storm Brand", "Penance Brand", "Armageddon Brand",
        "Lightning Arrow", "Tornado Shot", "Kinetic Blast", "Kinetic Bolt", "Rain of Arrows",
        "Toxic Rain", "Caustic Arrow", "Galvanic Arrow", "Split Arrow", "Exsanguinate",
        "Reap", "Contagion", "Bane", "Discharge", "Blade Blast", "Blade Blast of Unloading"
    };

    private static readonly HashSet<string> RetaliationOrConditionalSkills = new(StringComparer.OrdinalIgnoreCase)
    {
        "Eviscerate", "Crushing Fist", "Swordstorm", "Vengeful Cry", "Glacial Shield Swipe",
        "Divine Retribution", "Reckoning", "Vengeance", "Riposte"
    };

    private static readonly Dictionary<string, (double ClearBonus, string Label)> ClearUniqueLoadings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Inpulsa's Broken Heart"] = (22.0, "Inpulsa pops"),
        ["Berek's Respite"] = (24.0, "Berek prolif"),
        ["Asenath's Gentle Touch"] = (18.0, "Asenath pops"),
        ["Obliteration"] = (18.0, "Obliteration pops"),
        ["Oriath's End"] = (16.0, "Oriath pops"),
        ["Nimis"] = (18.0, "Nimis return"),
        ["Headhunter"] = (20.0, "Headhunter"),
        ["Call of the Void"] = (10.0, "Shatter"),
        ["Carcass Jack"] = (12.0, "+AoE"),
        ["Haemophilia"] = (16.0, "Bleed pops"),
        ["Profane Proxy"] = (10.0, "Skitter curse"),
        ["Dying Sun"] = (12.0, "+2 Proj"),
        ["Gloomfang"] = (10.0, "+Chain"),
        ["Snakepit"] = (12.0, "Fork/Chain"),
        ["Touch of Anguish"] = (10.0, "+Chain"),
        ["Bino's Kitchen Knife"] = (18.0, "Poison prolif"),
        ["The Gull"] = (10.0, "Shrines")
    };

    private static readonly Dictionary<string, (double ClearBonus, double EaseBonus, string Label)> ClearSupportLoadings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Greater Multiple Projectiles Support"] = (18.0, 6.0, "GMP"),
        ["Awakened Greater Multiple Projectiles Support"] = (20.0, 6.0, "Awak GMP"),
        ["Lesser Multiple Projectiles Support"] = (12.0, 4.0, "LMP"),
        ["Greater Volley Support"] = (16.0, 4.0, "Volley"),
        ["Chain Support"] = (20.0, 8.0, "Chain"),
        ["Awakened Chain Support"] = (22.0, 8.0, "Awak Chain"),
        ["Fork Support"] = (16.0, 5.0, "Fork"),
        ["Awakened Fork Support"] = (18.0, 5.0, "Awak Fork"),
        ["Pierce Support"] = (10.0, 3.0, "Pierce"),
        ["Returning Projectiles Support"] = (15.0, 4.0, "Return Proj"),
        ["Mirage Archer Support"] = (16.0, 14.0, "Mirage Archer"),
        ["Melee Splash Support"] = (18.0, 6.0, "Melee Splash"),
        ["Ancestral Call Support"] = (14.0, 6.0, "+2 Strikes"),
        ["Awakened Ancestral Call Support"] = (18.0, 8.0, "+3 Strikes"),
        ["Increased Area of Effect Support"] = (14.0, 3.0, "Inc AoE"),
        ["Awakened Increased Area of Effect Support"] = (16.0, 3.0, "Awak AoE"),
        ["Spell Cascade Support"] = (15.0, 4.0, "Spell Cascade"),
        ["Awakened Spell Cascade Support"] = (18.0, 5.0, "Awak Cascade"),
        ["Ignite Proliferation Support"] = (20.0, 6.0, "Ignite Prolif"),
        ["Shockwave Support"] = (12.0, 2.0, "Shockwave"),
        ["Spell Totem Support"] = (8.0, 22.0, "Spell Totem"),
        ["Ballista Totem Support"] = (8.0, 18.0, "Ballista"),
        ["High-Impact Mine Support"] = (6.0, 14.0, "Mine Proxy"),
        ["Blastchain Mine Support"] = (6.0, 14.0, "Mine Proxy"),
        ["Trap Support"] = (5.0, 12.0, "Trap Proxy"),
        ["Cast On Critical Strike Support"] = (14.0, 18.0, "CoC"),
        ["Awakened Cast On Critical Strike Support"] = (16.0, 18.0, "Awak CoC"),
        ["Cast while Channelling Support"] = (10.0, 14.0, "CwC"),
        ["Arcanist Brand Support"] = (12.0, 18.0, "Arcanist Brand"),
        ["Manaforged Arrows Support"] = (14.0, 12.0, "Manaforged"),
        ["Automation Support"] = (4.0, 18.0, "Automation"),
        ["Autoexertion"] = (6.0, 14.0, "Autoexertion"),
        ["Concentrated Effect Support"] = (-12.0, -2.0, "Conc Effect (-AoE)")
    };

    private static string NormalizeSupportKey(string supportName)
    {
        if (string.IsNullOrWhiteSpace(supportName)) return "";
        return supportName.EndsWith(" Support", StringComparison.OrdinalIgnoreCase)
            ? supportName
            : supportName + " Support";
    }

    private static bool TryGetSupportLoading(string supportName, out (double ClearBonus, double EaseBonus, string Label) loading)
    {
        if (ClearSupportLoadings.TryGetValue(supportName, out loading)) return true;
        return ClearSupportLoadings.TryGetValue(NormalizeSupportKey(supportName), out loading);
    }

    /// <summary>
    /// Fast Stage-1 matrix clear-loading lookup for a support gem or unique item,
    /// enabling Stage-1 to draft Clear-oriented shells alongside Boss-oriented shells.
    /// </summary>
    public static double GetSupportClearLoading(string supportName) =>
        TryGetSupportLoading(supportName, out var v) ? v.ClearBonus : 0.0;

    /// <summary>
    /// Calibrated PoE Clear Ceiling: 100/100 literally equals 1.5 screens (~120-150 units,
    /// PoE's server active monster simulation &amp; projectile despawn cap).
    /// Marginal value strictly hits 0 at 100 so the optimizer NEVER wastes DPS/slots over-building off-screen clear.
    /// </summary>
    public const double ClearSaturationCap = 100.0;
    public const double RawClearForOnePointFiveScreens = 82.0;
    public const double EhpSaturationSoftCap = 65_000.0;

    public static double ClearUtility(double clearScore)
    {
        double c = Math.Clamp(clearScore, 8.0, ClearSaturationCap);
        // Smooth concave return up to 100 (= 1.5 screens); strictly flat 1.0 at/above 100!
        return Math.Pow(c / ClearSaturationCap, 0.70);
    }

    public static double ClearScoreToScreens(double clearScore) =>
        Math.Round(Math.Clamp(clearScore, 0.0, 100.0) / 100.0 * 1.5, 2);

    /// <summary>
    /// Attack Hit Chance saturation: strictly capped at 100% (marginal value above 100% is 0).
    /// Guaranteed 1.0 no-op for non-Attack (Spell / Minion) builds.
    /// </summary>
    public static double AccuracyUtility(double hitChancePct, bool isAttack)
    {
        if (!isAttack || hitChancePct <= 0) return 1.0;
        double h = Math.Clamp(hitChancePct, 50.0, 100.0);
        return Math.Pow(h / 100.0, 1.35);
    }

    /// <summary>
    /// Principled Multi-Axis Survivability Functional S(ev):
    ///   1. One-Shot Floor H_floor: differentiable smooth-min (p = 3.5) across normalized
    ///      PhysMaxHit / 15k, EleMaxHit / 38k, ChaosMaxHit / 18k (CI = Chaos immune).
    ///      Prevents high block/evasion or high Ele Max Hit from hiding a 1-tap Phys/Chaos weakness!
    ///   2. Bounded Concave Avoidance Multiplier A_attr(rho) in [1.0, 1.85]:
    ///      compresses rho = TotalEHP / HarmonicMean(MaxHits) via Michaelis-Menten saturation
    ///      (alpha_max = 0.85, rho_50 = 3.0) so even 1M+ PoB block/Aegis EHP can NEVER mask a paper max-hit!
    ///   3. Steady-State Recovery Factor R_rec = sqrt(EhpSustainScore).
    /// </summary>
    public readonly record struct SurvivabilityBreakdown(
        double OneShotFloor,
        double AvoidanceMultiplier,
        double RecoveryFactor,
        double SurvivabilityScore,
        double MinRawMaxHit);

    public const double RefPhysMaxHit = 15_000.0;
    public const double RefEleMaxHit = 38_000.0;
    public const double RefChaosMaxHit = 10_000.0;
    private const double SmoothMinExponent = 3.0;
    private const double AvoidanceCapBonus = 0.85;
    private const double AvoidanceHalfSat = 3.0;

    public static SurvivabilityBreakdown ComputeSurvivability(
        double physMaxHit,
        double eleMaxHit,
        double chaosMaxHit,
        double totalEhp,
        double ehpRecoveryScore = 0.90,
        bool isCi = false)
    {
        // Graceful fallback when only TotalEHP is supplied (e.g. lightweight synthetic unit tests)
        if (physMaxHit <= 0 && eleMaxHit <= 0 && chaosMaxHit <= 0)
        {
            double fallbackScore = totalEhp > 0 ? Math.Max(0.15, totalEhp / 36_000.0) : 0.40;
            return new SurvivabilityBreakdown(fallbackScore, 1.0, 1.0, fallbackScore, 0.0);
        }

        double pHit = Math.Max(500.0, physMaxHit > 0 ? physMaxHit : eleMaxHit * 0.4);
        double eHit = Math.Max(500.0, eleMaxHit > 0 ? eleMaxHit : physMaxHit * 2.5);
        double cHit = isCi ? double.PositiveInfinity : Math.Max(500.0, chaosMaxHit > 0 ? chaosMaxHit : pHit * 0.85);

        double hPhys = pHit / RefPhysMaxHit;
        double hEle = eHit / RefEleMaxHit;
        double floor;
        double harmonicMeanMaxHit;
        double minRawMaxHit;

        if (isCi)
        {
            floor = Math.Pow(0.5 * (Math.Pow(hPhys, -SmoothMinExponent) + Math.Pow(hEle, -SmoothMinExponent)), -1.0 / SmoothMinExponent);
            harmonicMeanMaxHit = 2.0 / (1.0 / pHit + 1.0 / eHit);
            minRawMaxHit = Math.Min(pHit, eHit);
        }
        else
        {
            double hChaos = cHit / RefChaosMaxHit;
            floor = Math.Pow((Math.Pow(hPhys, -SmoothMinExponent) + Math.Pow(hEle, -SmoothMinExponent) + Math.Pow(hChaos, -SmoothMinExponent)) / 3.0, -1.0 / SmoothMinExponent);
            harmonicMeanMaxHit = 3.0 / (1.0 / pHit + 1.0 / eHit + 1.0 / cHit);
            minRawMaxHit = Math.Min(pHit, Math.Min(eHit, cHit));
        }

        // Dimensionless multi-hit avoidance/attrition ratio rho = TotalEHP / HarmonicMean(MaxHits)
        double rho = totalEhp > 0 ? Math.Max(1.0, totalEhp / Math.Max(1.0, harmonicMeanMaxHit)) : 1.0;
        double excessRho = Math.Max(0.0, rho - 1.0);
        double avoidMult = 1.0 + AvoidanceCapBonus * (excessRho / (excessRho + AvoidanceHalfSat));

        double recFactor = Math.Sqrt(Math.Clamp(ehpRecoveryScore, 0.35, 1.0));
        double score = floor * avoidMult * recFactor;
        return new SurvivabilityBreakdown(floor, avoidMult, recFactor, score, minRawMaxHit);
    }

    public static SurvivabilityBreakdown ComputeSurvivability(PoBEvalResult ev, double? ehpRecoveryScore = null)
    {
        bool isCi = ev.Life <= 1.5 && ev.EnergyShield >= 500.0;
        double recScore = ehpRecoveryScore ?? SlotOptimizerEngine.ComputeEhpRecoverySustain(ev).EhpSustainScore;
        return ComputeSurvivability(ev.PhysMaxHit, ev.EleMaxHit, ev.ChaosMaxHit, ev.EffectiveHealthPool, recScore, isCi);
    }

    /// <summary>
    /// Scale-invariant survivability utility mapping SurvScore -> concave multiplier.
    /// Rewards reaching comfortable Pinnacle multi-axis survival (~1.35 SurvScore),
    /// then tapers smoothly so zdps pure-tank shells never displace high-DPS balanced builds.
    /// </summary>
    public static double SurvivabilityUtility(double survScore)
    {
        const double softCap = 1.45;
        if (survScore <= 0) return 0.72;
        if (survScore <= softCap)
            return Math.Pow(Math.Max(0.20, survScore) / softCap, 0.42);
        return 1.0 + 0.08 * Math.Log(survScore / softCap);
    }

    /// <summary>
    /// Survivability saturation (legacy scalar overload kept for unit tests and EHP-only callers).
    /// </summary>
    public static double EhpUtility(double ehp)
    {
        if (ehp <= 0) return 0.75;
        if (ehp <= EhpSaturationSoftCap)
            return Math.Pow(Math.Max(8_000.0, ehp) / EhpSaturationSoftCap, 0.36);
        return 1.0 + 0.07 * Math.Log(ehp / EhpSaturationSoftCap);
    }

    /// <summary>
    /// Unified multi-factor optimization objective combining PoB DPS with Accuracy,
    /// Clear (capped at 1.5 screens), Ease-of-Use, and Multi-Axis Survivability (SurvScore).
    /// </summary>
    public static double ComputeMultiFactorObjective(
        double effectiveDps,
        double ehp,
        double clearScore,
        double easeScore,
        double hitChancePct,
        bool isAttack,
        bool buildAccuracy,
        bool buildClear,
        bool buildEhp,
        double? survivabilityScore = null)
    {
        if (effectiveDps <= 0) return 0;
        double score = effectiveDps;
        if (buildAccuracy && isAttack)
            score *= AccuracyUtility(hitChancePct, isAttack: true);
        if (buildClear)
            score *= ClearUtility(clearScore) * Math.Pow(Math.Clamp(easeScore, 15.0, 100.0) / 70.0, 0.30);
        if (buildEhp)
            score *= survivabilityScore.HasValue
                ? SurvivabilityUtility(survivabilityScore.Value)
                : EhpUtility(ehp);
        return score;
    }

    public static double GetUniqueClearLoading(string uniqueName) =>
        ClearUniqueLoadings.TryGetValue(uniqueName, out var v) ? v.ClearBonus : 0.0;

    /// <summary>
    /// Evaluates the full 2-factor (Screen Clear, Ease-of-Use) profile of a PoB-verified build.
    /// </summary>
    public static FeelResult Evaluate(
        ActiveSkillInfo skill,
        PoBEvalResult ev,
        IReadOnlyList<string> mainSupports,
        IReadOnlyList<SecondarySkillGroupRequest> secondaryGroups,
        IEnumerable<UniqueItemInfo> equippedUniques,
        SolvedTreeSpec? solvedTree,
        bool isOneButton,
        double sustainUptime,
        string comboLabel = "")
    {
        var clearNotes = new List<string>();
        var easeNotes = new List<string>();

        bool hasProxySupport = mainSupports.Any(s =>
            s.Contains("Totem", StringComparison.OrdinalIgnoreCase)
            || s.Contains("Mine", StringComparison.OrdinalIgnoreCase)
            || s.Contains("Trap", StringComparison.OrdinalIgnoreCase));
        bool hasCoCOrBrand = mainSupports.Any(s =>
            s.Contains("Cast On Critical", StringComparison.OrdinalIgnoreCase)
            || s.Contains("Cast while Channelling", StringComparison.OrdinalIgnoreCase)
            || s.Contains("Arcanist Brand", StringComparison.OrdinalIgnoreCase));
        bool isBrandBuild = skill.Name.Contains("Brand", StringComparison.OrdinalIgnoreCase)
            || mainSupports.Any(s => s.Contains("Arcanist Brand", StringComparison.OrdinalIgnoreCase))
            || comboLabel.Contains("Brand", StringComparison.OrdinalIgnoreCase);
        bool hasBrandRecallAuto = secondaryGroups.Any(g =>
            g.SkillGemName.Contains("Brand Recall", StringComparison.OrdinalIgnoreCase))
            || comboLabel.Contains("Brand Recall", StringComparison.OrdinalIgnoreCase);
        bool hasRunebinder = solvedTree?.AllocatedKeystones.Any(k =>
            k.Equals("Runebinder", StringComparison.OrdinalIgnoreCase)) == true;
        bool hasAutomation = secondaryGroups.Any(g =>
            g.SkillGemName.Contains("Automation", StringComparison.OrdinalIgnoreCase)
            || g.SkillGemName.Contains("Brand Recall", StringComparison.OrdinalIgnoreCase)
            || g.SkillGemName.Contains("Autoexertion", StringComparison.OrdinalIgnoreCase)
            || g.SupportGemNames.Any(s =>
                s.Contains("Automation", StringComparison.OrdinalIgnoreCase)
                || s.Contains("Autoexertion", StringComparison.OrdinalIgnoreCase)));
        bool hasMirageOrManaforged = mainSupports.Any(s => s.Contains("Mirage Archer", StringComparison.OrdinalIgnoreCase))
            || secondaryGroups.Any(g => g.SupportGemNames.Any(s =>
                s.Contains("Manaforged", StringComparison.OrdinalIgnoreCase)
                || s.Contains("Mirage Archer", StringComparison.OrdinalIgnoreCase)));
        bool isCycloneHost = mainSupports.Any(s => s.StartsWith("Cyclone", StringComparison.OrdinalIgnoreCase))
            || skill.Name.StartsWith("Cyclone", StringComparison.OrdinalIgnoreCase);

        // =====================================================================
        // FACTOR 1: SCREEN CLEAR (0..100) — Reach/AoE + Brands + Spread + Propagation + Movement Speed
        // =====================================================================
        double reachScore = 18.0;
        bool isChannelCone = NarrowConeOrBeamSkills.Contains(skill.Name) && !hasCoCOrBrand;

        if (isBrandBuild)
        {
            // Brands clear via MULTIPLE active brands jumping autonomously across packs via Attachment Range
            // (NOT a single stationary AoE circle!), amplified dramatically by Runebinder + Auto Brand Recall!
            double activeBrands = ev.ActiveBrandLimit > 0 ? ev.ActiveBrandLimit : (hasRunebinder ? 5.0 : 3.0);
            double attachRangeM = ev.BrandAttachmentRange > 0.1 ? ev.BrandAttachmentRange : 2.8;
            double aoePart = ev.AreaOfEffectRadius > 0.1 ? Math.Clamp(ev.AreaOfEffectRadius * 2.5, 2.0, 9.0) : 4.0;
            reachScore = Math.Clamp(
                14.0 + attachRangeM * 3.6 + Math.Min(7.0, activeBrands) * 2.3 + aoePart + (hasBrandRecallAuto ? 9.0 : 0.0),
                24.0, 44.0);
            clearNotes.Add(hasBrandRecallAuto
                ? $"{activeBrands:0} brands ({attachRangeM:0.0}m jump) + Recall"
                : $"{activeBrands:0} brands ({attachRangeM:0.0}m jump)");
        }
        else if (skill.IsProjectile || skill.Tags.Any(t => t.Equals("Projectile", StringComparison.OrdinalIgnoreCase)))
        {
            reachScore = 30.0;
            clearNotes.Add("Projectile reach");
        }
        else if (ev.AreaOfEffectRadius > 0.1)
        {
            // Real PoB AreaOfEffectRadius in metres (e.g. 2.0m = small, 3.5m = solid, 5.0m+ = huge)
            reachScore = Math.Clamp((ev.AreaOfEffectRadius - 0.8) * 9.5, 10.0, 38.0);
            if (isChannelCone)
            {
                reachScore *= 0.58; // Narrow frontal cone/beam covers ~1/4 of a 360° circle
                clearNotes.Add($"Narrow {ev.AreaOfEffectRadius:0.0}m cone");
            }
            else
            {
                clearNotes.Add($"{ev.AreaOfEffectRadius:0.0}m AoE");
            }
        }
        else if (skill.IsArea)
        {
            reachScore = isChannelCone ? 14.0 : 24.0;
            clearNotes.Add(isChannelCone ? "Narrow AoE" : "AoE");
        }
        else if (skill.IsMinion)
        {
            reachScore = 28.0;
            clearNotes.Add("Minion coverage");
        }
        else if (skill.IsMelee)
        {
            reachScore = 14.0;
            clearNotes.Add("Short melee reach");
        }

        // Target multiplicity / spread directly from PoB telemetry!
        double spreadScore = 0.0;
        if (ev.ProjectileCount >= 2)
        {
            double pBonus = Math.Min(20.0, Math.Log2(ev.ProjectileCount) * 7.5);
            spreadScore += pBonus;
            clearNotes.Add($"{ev.ProjectileCount:0} proj");
        }
        if (ev.ChainCount >= 1)
        {
            double cBonus = Math.Min(22.0, 8.0 + ev.ChainCount * 3.5);
            spreadScore += cBonus;
            clearNotes.Add($"+{ev.ChainCount:0} chain");
        }
        if (ev.PierceCount >= 1)
        {
            spreadScore += Math.Min(12.0, 4.0 + ev.PierceCount * 2.0);
            clearNotes.Add("Pierce");
        }
        if (ev.ForkCount >= 1 || ev.SplitCount >= 1)
        {
            spreadScore += 10.0;
            clearNotes.Add("Fork/Split");
        }
        if (ev.StrikeTargets >= 1)
        {
            spreadScore += Math.Min(16.0, 6.0 + ev.StrikeTargets * 4.5);
            clearNotes.Add($"+{ev.StrikeTargets:0} strikes");
        }

        // Support clear loadings (avoid double-counting raw proj/chain if PoB already reported them, cap cleanly)
        double supportClear = 0.0;
        double supportEase = 0.0;
        foreach (var sup in mainSupports)
        {
            if (TryGetSupportLoading(sup, out var ld))
            {
                double addC = ld.ClearBonus;
                // Avoid double-counting GMP/Chain when PoB telemetry already credited them above
                if (ev.ProjectileCount >= 3 && sup.Contains("Multiple Projectiles", StringComparison.OrdinalIgnoreCase))
                    addC *= 0.35;
                if (ev.ChainCount >= 2 && sup.Contains("Chain", StringComparison.OrdinalIgnoreCase))
                    addC *= 0.35;
                supportClear += addC;
                supportEase += ld.EaseBonus;
                if (addC >= 10.0 || addC <= -8.0)
                    clearNotes.Add(ld.Label);
            }
        }
        foreach (var sg in secondaryGroups)
        {
            foreach (var sup in sg.SupportGemNames)
            {
                if (TryGetSupportLoading(sup, out var ld))
                {
                    supportClear += ld.ClearBonus * 0.5;
                    supportEase += ld.EaseBonus * 0.6;
                }
            }
        }

        // Propagation / Explosion loadings from Uniques, Ascendancy, and Auras/Heralds!
        double propScore = 0.0;
        foreach (var u in equippedUniques)
        {
            if (ClearUniqueLoadings.TryGetValue(u.Name, out var uld))
            {
                propScore += uld.ClearBonus;
                clearNotes.Add(uld.Label);
            }
        }
        if (solvedTree is not null)
        {
            string asc = solvedTree.AscendancyName ?? "";
            if (asc.Equals("Occultist", StringComparison.OrdinalIgnoreCase))
            {
                propScore += 16.0; clearNotes.Add("Profane Bloom");
            }
            else if (asc.Equals("Gladiator", StringComparison.OrdinalIgnoreCase) && skill.IsAttack)
            {
                propScore += 14.0; clearNotes.Add("Bleed pops");
            }
            else if (asc.Equals("Deadeye", StringComparison.OrdinalIgnoreCase) && skill.IsProjectile)
            {
                propScore += 14.0; clearNotes.Add("Deadeye proj/chain");
            }
            else if (asc.Equals("Pathfinder", StringComparison.OrdinalIgnoreCase))
            {
                propScore += 12.0; clearNotes.Add("Poison prolif");
            }
            else if (asc.Equals("Elementalist", StringComparison.OrdinalIgnoreCase) && skill.IsSpell)
            {
                propScore += 8.0; clearNotes.Add("Elementalist AoE");
            }

            foreach (var aura in solvedTree.AuraGemNames)
            {
                if (aura.Equals("Herald of Ice", StringComparison.OrdinalIgnoreCase))
                {
                    propScore += 11.0; clearNotes.Add("HoI shatter");
                }
                else if (aura.Equals("Herald of Ash", StringComparison.OrdinalIgnoreCase))
                {
                    propScore += 9.0; clearNotes.Add("HoA overkill");
                }
            }
            if (!string.IsNullOrWhiteSpace(solvedTree.AnointNotable)
                && solvedTree.AnointNotable.Equals("Tribal Fury", StringComparison.OrdinalIgnoreCase)
                && skill.IsMelee)
            {
                propScore += 14.0; clearNotes.Add("Tribal Fury splash");
            }
        }

        // Targeting forgiveness / 360° coverage + tempo + real PoB Movement Speed!
        double shapeTempo = 12.0;
        if (AutoAimOr360Skills.Contains(skill.Name) || isBrandBuild)
        {
            shapeTempo += 12.0;
            clearNotes.Add(isBrandBuild ? "Auto-attaching" : "360° / auto-target");
        }
        if (hasMirageOrManaforged)
        {
            shapeTempo += 8.0;
            clearNotes.Add("Auto-fire clear");
        }
        if (ev.Speed >= 3.0) shapeTempo += 4.0;
        else if (ev.Speed > 0 && ev.Speed < 1.2 && !skill.IsDoT && !hasCoCOrBrand && !isBrandBuild) shapeTempo -= 5.0;

        if (StationaryChannelSkills.Contains(skill.Name) && !hasProxySupport && !hasCoCOrBrand)
        {
            shapeTempo -= 10.0;
            clearNotes.Add("Stationary channel");
        }

        // Real PoB Movement Speed factor: +30% MS (standard boots) = neutral baseline;
        // fast builds (+60%..+120% MS via Silver/Onslaught/Tailwind/Ascendancy/Elusive) clear maps vastly faster!
        double msPct = ev.MovementSpeedMod > 0.05 ? (ev.MovementSpeedMod - 1.0) * 100.0 : 30.0;
        bool isMoveWhileClear = isBrandBuild || isCycloneHost || WalkingSimSkills.Contains(skill.Name) || MovingOrAutoDamageSkills.Contains(skill.Name);
        double msWeight = isMoveWhileClear ? 1.25 : 1.0;
        double msBonus = msPct >= 30.0
            ? Math.Min(13.0, (msPct - 30.0) * 0.16) * msWeight
            : Math.Max(-8.0, (msPct - 30.0) * 0.28);
        shapeTempo += msBonus;
        if (msPct >= 48.0 || msPct < 18.0)
            clearNotes.Add($"{msPct:+0;-0;0}% MS");

        // Calibrate raw clear onto PoE's true physical scale: 100/100 = 1.5 screens (server wake/despawn cap)
        double rawClear = reachScore + Math.Min(26.0, spreadScore) + Math.Min(28.0, propScore) + Math.Clamp(supportClear, -14.0, 22.0) + shapeTempo;
        double clearScore = Math.Clamp(rawClear / RawClearForOnePointFiveScreens * 100.0, 8.0, 100.0);

        // =====================================================================
        // FACTOR 2: EASE-OF-USE / CLICK MINIMIZATION (0..100)
        // =====================================================================
        double easeScore;
        if (WalkingSimSkills.Contains(skill.Name) || (hasAutomation && (hasCoCOrBrand || isBrandBuild)))
        {
            easeScore = 92.0;
            easeNotes.Add("0-button / auto loop");
        }
        else if (isCycloneHost && hasCoCOrBrand)
        {
            easeScore = 88.0;
            easeNotes.Add("Hold-to-spin CoC");
        }
        else if (hasProxySupport)
        {
            easeScore = 78.0;
            easeNotes.Add("Drop-and-move proxy");
        }
        else if (MovingOrAutoDamageSkills.Contains(skill.Name) || isBrandBuild)
        {
            easeScore = 84.0;
            easeNotes.Add("Damage while moving");
        }
        else if (RetaliationOrConditionalSkills.Contains(skill.Name))
        {
            easeScore = 34.0;
            easeNotes.Add("Block-gated retaliation");
        }
        else if (StationaryChannelSkills.Contains(skill.Name))
        {
            easeScore = 38.0;
            easeNotes.Add("Rooted channeling");
        }
        else if (!isOneButton)
        {
            easeScore = 54.0;
            easeNotes.Add("2-button combo");
        }
        else
        {
            easeScore = 70.0;
            easeNotes.Add("1-button active");
        }

        // Adjustments for automated companions, mobility, speed lock, and sustain smoothness
        if (hasMirageOrManaforged)
        {
            easeScore += 10.0;
            easeNotes.Add("Auto-triggered clears");
        }
        if (hasAutomation && !easeNotes.Any(n => n.Contains("auto", StringComparison.OrdinalIgnoreCase)))
        {
            easeScore += 10.0;
            easeNotes.Add("Automated utility");
        }
        if (AutoAimOr360Skills.Contains(skill.Name))
        {
            easeScore += 6.0;
            easeNotes.Add("Forgiving aim");
        }
        if (skill.IsMelee && !isCycloneHost && ev.StrikeTargets < 1 && !mainSupports.Any(s => s.Contains("Splash", StringComparison.OrdinalIgnoreCase)))
        {
            easeScore -= 10.0;
            easeNotes.Add("Melee namelock");
        }
        if (ev.Speed > 0 && ev.Speed < 1.25 && !skill.IsDoT && !hasProxySupport && !hasCoCOrBrand)
        {
            easeScore -= 9.0;
            easeNotes.Add($"Slow lock ({ev.Speed:0.0}/s)");
        }
        if (sustainUptime < 0.90)
        {
            easeScore -= (0.90 - sustainUptime) * 40.0;
            easeNotes.Add($"Tight sustain ({sustainUptime * 100:0}%)");
        }
        else
        {
            easeScore += 3.0;
        }
        easeScore += Math.Clamp(supportEase * 0.45, -8.0, 14.0);

        if (!string.IsNullOrWhiteSpace(comboLabel))
            easeNotes.Add(comboLabel);

        easeScore = Math.Clamp(easeScore, 10.0, 99.0);

        return new FeelResult(
            Math.Round(clearScore, 0),
            Math.Round(easeScore, 0),
            string.Join(" • ", clearNotes.Distinct().Take(5)),
            string.Join(" • ", easeNotes.Distinct().Take(4)));
    }
}
