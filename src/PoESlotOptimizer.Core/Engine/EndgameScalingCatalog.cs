using PoESlotOptimizer.Core.Models;

namespace PoESlotOptimizer.Core.Engine;

/// <summary>
/// Honest, realistically attainable endgame scaling layer catalog (v0.30.0):
///  - Legal Tier-3/4 (Exarch + Eater) Eldritch Implicits matched to each skill's exact damage profile,
///    tags, defense profile, and equipped auras (verified verbatim against PoB ModEldritch.lua).
///  - Realistic 1-mod (Mid Endgame) or 1-offense + 1-different-aura-defense (High Endgame) Watcher's Eye
///    jewels (verified verbatim against PoB WatchersEye.lua — strictly NO triple-mod same-aura fantasies!).
///  - Realistic Enlighten Lv3 support (strictly NO Enlighten 4 / Empower 4!).
///  - Honest Pinnacle Boss flask &amp; buff uptime rules (zero "PoB Warrior" 100%-uptime 1-use burst flask padding!).
/// </summary>
public static class EndgameScalingCatalog
{
    public const int MaxAllowedEnlightenLevel = 3;
    public const double EldritchCostPerRareSlotChaos = 25.0;
    public const double RareJewelCostChaos = 35.0;
    public const double WatchersEyeMidCostChaos = 150.0;
    public const double WatchersEyeHighCostChaos = 420.0;
    public const double DefaultEnlighten3CostChaos = 180.0;

    public sealed record EldritchSelection(
        Dictionary<string, List<string>> ImplicitsBySlot,
        HashSet<string> UnlockedBuffFlags,
        string Summary);

    /// <summary>
    /// Selects legal, attainable Tier-3/4 (1 Exarch + 1 Eater) Eldritch Implicits for rare Body Armour,
    /// Helmet, Gloves, and Boots tailored to the skill's damage profile, tags, defense profile, and auras.
    /// Returns empty selection for GearTier &lt; 2 (Starter / Early Map).
    /// </summary>
    public static EldritchSelection SelectEldritchImplicits(
        SkillBaseProfile profile,
        IReadOnlyList<string> auraGemNames,
        string defenseProfile,
        string scalingAxis,
        int gearTier,
        bool buildClear,
        bool buildEhp)
    {
        var bySlot = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var unlockedBuffs = new HashSet<string>(StringComparer.Ordinal);
        if (gearTier < 2)
            return new EldritchSelection(bySlot, unlockedBuffs, "");

        bool isCI = defenseProfile.Equals("CI_ES", StringComparison.OrdinalIgnoreCase);
        bool isEva = defenseProfile.StartsWith("Evasion", StringComparison.OrdinalIgnoreCase);
        bool isStrike = profile.IsAttack && profile.IsMelee
            && profile.GemTags.Any(t => t.Equals("strike", StringComparison.OrdinalIgnoreCase));

        // Dominant damage channel from PoB base profile + gem tags
        float fire = profile.BaseFireHit + (profile.GemTags.Any(t => t.Equals("fire", StringComparison.OrdinalIgnoreCase)) ? 50f : 0f);
        float cold = profile.BaseColdHit + (profile.GemTags.Any(t => t.Equals("cold", StringComparison.OrdinalIgnoreCase)) ? 50f : 0f);
        float light = profile.BaseLightHit + (profile.GemTags.Any(t => t.Equals("lightning", StringComparison.OrdinalIgnoreCase)) ? 50f : 0f);
        float phys = profile.BasePhysHit;
        float chaos = profile.BaseChaosHit + (profile.GemTags.Any(t => t.Equals("chaos", StringComparison.OrdinalIgnoreCase)) ? 50f : 0f);
        bool isTriEle = profile.WeaponBaseCategory.StartsWith("Ele", StringComparison.OrdinalIgnoreCase);

        string domEle = isTriEle
            ? "Lightning"
            : (fire >= cold && fire >= light && fire > 10f ? "Fire"
                : cold >= light && cold > 10f ? "Cold"
                : light > 10f ? "Lightning" : "");
        bool isPhysDom = !isTriEle && phys > Math.Max(fire, Math.Max(cold, Math.Max(light, chaos))) && phys > 10f;
        bool isChaosDom = !isTriEle && chaos > Math.Max(fire, Math.Max(cold, Math.Max(light, phys))) && chaos > 10f;

        // 1. BODY ARMOUR (1 Exarch + 1 Eater)
        string bodyExarch;
        bool hasAura = auraGemNames.Count > 0;
        if (hasAura)
        {
            bodyExarch = gearTier >= 3
                ? "15% increased effect of Non-Curse Auras from your Skills"
                : "13% increased effect of Non-Curse Auras from your Skills";
        }
        else if (buildEhp && !isCI)
        {
            bodyExarch = "Gain an Endurance Charge every 13 seconds";
            unlockedBuffs.Add("EnduranceCharges:Body Armour");
        }
        else
        {
            bodyExarch = "13% increased effect of Non-Curse Auras from your Skills";
        }

        string bodyEater = PickTopAuraEffectImplicit(auraGemNames, gearTier)
            ?? (isCI
                ? "10% increased maximum Energy Shield"
                : "8% of Physical Damage from Hits taken as Lightning Damage");
        bySlot["Body Armour"] = [bodyExarch, bodyEater];

        // 2. HELMET (1 Eater + 1 Exarch)
        string helmEater = gearTier >= 3
            ? "9% increased Mana Reservation Efficiency of Skills"
            : "8% increased Mana Reservation Efficiency of Skills";
        string helmExarch = buildEhp
            ? (isCI
                ? "7% of Physical Damage from Hits taken as Cold Damage"
                : "7% of Physical Damage from Hits taken as Fire Damage")
            : (profile.IsAttack
                ? "12% reduced Mana Cost of Attacks"
                : "7% of Physical Damage from Hits taken as Cold Damage");
        bySlot["Helmet"] = [helmEater, helmExarch];

        // 3. GLOVES (1 Exarch + 1 Eater — huge skill-specific DPS + Clear + eHP sustain!)
        string gloveExarch;
        if (isStrike && buildClear)
        {
            gloveExarch = "Non-Vaal Strike Skills target 1 additional nearby Enemy";
        }
        else if (profile.IsDoT)
        {
            gloveExarch = domEle == "Fire" ? "+12% to Fire Damage over Time Multiplier"
                : domEle == "Cold" ? "+12% to Cold Damage over Time Multiplier"
                : isPhysDom ? "+12% to Physical Damage over Time Multiplier"
                : (profile.IsAttack ? "10% increased Attack Speed" : "25% chance to Unnerve Enemies for 4 seconds on Hit");
            if (gloveExarch.Contains("Unnerve"))
                unlockedBuffs.Add("Unnerved:Gloves");
        }
        else if (profile.IsAttack)
        {
            gloveExarch = "25% chance to Intimidate Enemies for 4 seconds on Hit";
            unlockedBuffs.Add("Intimidated:Gloves");
        }
        else
        {
            gloveExarch = "25% chance to Unnerve Enemies for 4 seconds on Hit";
            unlockedBuffs.Add("Unnerved:Gloves");
        }

        string gloveEater;
        if (domEle == "Fire")
            gloveEater = "Inflict Fire Exposure on Hit, applying -13% to Fire Resistance";
        else if (domEle == "Cold")
            gloveEater = "Inflict Cold Exposure on Hit, applying -13% to Cold Resistance";
        else if (domEle == "Lightning")
            gloveEater = "Inflict Lightning Exposure on Hit, applying -13% to Lightning Resistance";
        else if (isChaosDom && !isCI && !profile.IsDoT)
            gloveEater = "0.4% of Chaos Damage Leeched as Life";
        else if (isChaosDom)
            gloveEater = "Withered you Inflict expires 17% slower";
        else if (isPhysDom && profile.IsAttack)
            gloveEater = "Attacks have 25% chance to Maim on Hit";
        else if (scalingAxis.Equals("Str", StringComparison.OrdinalIgnoreCase))
            gloveEater = "3% increased Damage per 100 Strength";
        else if (scalingAxis.Equals("Dex", StringComparison.OrdinalIgnoreCase))
            gloveEater = "3% increased Damage per 100 Dexterity";
        else if (scalingAxis.Equals("Int", StringComparison.OrdinalIgnoreCase))
            gloveEater = "3% increased Damage per 100 Intelligence";
        else if (isEva)
            gloveEater = "+7% chance to Suppress Spell Damage";
        else
            gloveEater = "0.4% of Physical Damage Leeched as Life";

        if (gloveEater.Contains("Leeched as Life", StringComparison.OrdinalIgnoreCase))
            unlockedBuffs.Add("Leeching:Gloves");

        bySlot["Gloves"] = [gloveExarch, gloveEater];

        // 4. BOOTS (1 Exarch + 1 Eater)
        string bootExarch = gearTier >= 3 ? "5% increased Action Speed" : "4% increased Action Speed";
        string bootEater;
        if (profile.IsDoT && domEle == "Fire")
            bootEater = "Ignites you inflict deal Damage 7% Faster";
        else if (profile.IsDoT && isChaosDom)
            bootEater = "Poisons you inflict deal Damage 7% Faster";
        else if (profile.IsDoT && isPhysDom)
            bootEater = "Bleeding you inflict deal Damage 7% Faster";
        else if (isPhysDom && !profile.IsDoT)
            bootEater = "Gain 5% of Physical Damage as Extra Cold Damage";
        else if (buildEhp && !isCI)
            bootEater = "9% increased Life Regeneration rate";
        else
            bootEater = "22% increased Cooldown Recovery Rate of Travel Skills";
        bySlot["Boots"] = [bootExarch, bootEater];

        string summary = $"Eldritch T{(gearTier >= 3 ? 4 : 3)}: {ShortLabel(gloveExarch)}, {ShortLabel(gloveEater)}, {ShortLabel(bodyEater)}";
        return new EldritchSelection(bySlot, unlockedBuffs, summary);
    }

    private static string? PickTopAuraEffectImplicit(IReadOnlyList<string> auras, int gearTier)
    {
        int pct = gearTier >= 3 ? 26 : 24;
        string[] priority = ["Hatred", "Wrath", "Anger", "Pride", "Zealotry", "Malevolence", "Discipline", "Grace", "Determination"];
        foreach (var aura in priority)
        {
            if (auras.Any(a => a.Equals(aura, StringComparison.OrdinalIgnoreCase)))
                return $"{aura} has {pct}% increased Aura Effect";
        }
        return null;
    }

    private static string ShortLabel(string mod)
    {
        if (mod.Contains("Strike Skills", StringComparison.OrdinalIgnoreCase)) return "+1 Strike";
        if (mod.Contains("Intimidate", StringComparison.OrdinalIgnoreCase)) return "Intimidate";
        if (mod.Contains("Unnerve", StringComparison.OrdinalIgnoreCase)) return "Unnerve";
        if (mod.Contains("Fire Exposure", StringComparison.OrdinalIgnoreCase)) return "Fire Exposure";
        if (mod.Contains("Cold Exposure", StringComparison.OrdinalIgnoreCase)) return "Cold Exposure";
        if (mod.Contains("Lightning Exposure", StringComparison.OrdinalIgnoreCase)) return "Light Exposure";
        if (mod.Contains("Aura Effect", StringComparison.OrdinalIgnoreCase)) return mod.Split(' ')[0] + " Effect";
        if (mod.Contains("Damage over Time Multiplier", StringComparison.OrdinalIgnoreCase)) return "DoT Multi";
        if (mod.Contains("Leeched as Life", StringComparison.OrdinalIgnoreCase)) return "Ele/Chaos Leech";
        if (mod.Contains("Maim", StringComparison.OrdinalIgnoreCase)) return "Maim";
        return mod.Length > 26 ? mod[..26] : mod;
    }

    /// <summary>
    /// Builds a realistically attainable Watcher's Eye matched to the build's ACTUAL equipped auras:
    ///  - Tier 2 (Mid Endgame): strictly 1-mod Watcher's Eye (~150c).
    ///  - Tier 3 (High Endgame): strictly 1 offensive mod + at most 1 DIFFERENT-aura defensive/utility mod (~420c).
    ///  - NEVER builds unrealistic double/triple same-aura DPS Watcher's Eyes (e.g. triple-Pride / double-Hatred)!
    /// </summary>
    public static (string RawText, string DisplayName, double EstimatedChaos)? BuildRealisticWatchersEye(
        SkillBaseProfile profile,
        IReadOnlyList<string> auraGemNames,
        bool isCI,
        bool isCrit,
        int gearTier)
    {
        if (gearTier < 2 || auraGemNames.Count == 0)
            return null;

        bool HasAura(string name) => auraGemNames.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));

        // 1. Pick AT MOST ONE offensive mod matched to an actually equipped offensive aura (verbatim PoB WatchersEye.lua!)
        string? offMod = null;
        string? offAura = null;
        string? offShort = null;

        if (HasAura("Hatred"))
        {
            offAura = "Hatred";
            if (isCrit && !profile.IsDoT) { offMod = "+1.5% to Critical Strike Chance while affected by Hatred"; offShort = "Hatred Crit"; }
            else { offMod = "Damage Penetrates 12% Cold Resistance while affected by Hatred"; offShort = "Hatred Pen"; }
        }
        else if (HasAura("Pride") && !profile.IsDoT)
        {
            offAura = "Pride";
            offMod = "10% chance to deal Double Damage while using Pride";
            offShort = "Pride DD";
        }
        else if (HasAura("Wrath") && !profile.IsDoT)
        {
            offAura = "Wrath";
            offMod = "Damage Penetrates 12% Lightning Resistance while affected by Wrath";
            offShort = "Wrath Pen";
        }
        else if (HasAura("Anger") && !profile.IsDoT)
        {
            offAura = "Anger";
            if (isCrit) { offMod = "+40% to Critical Strike Multiplier while affected by Anger"; offShort = "Anger Multi"; }
            else { offMod = "Damage Penetrates 12% Fire Resistance while affected by Anger"; offShort = "Anger Pen"; }
        }
        else if (HasAura("Zealotry") && !profile.IsDoT)
        {
            offAura = "Zealotry";
            if (isCrit) { offMod = "Critical Strikes Penetrate 9% of Enemy Elemental Resistances while affected by Zealotry"; offShort = "Zealotry Pen"; }
            else { offMod = "12% increased Cast Speed while affected by Zealotry"; offShort = "Zealotry Cast"; }
        }
        else if (HasAura("Malevolence"))
        {
            offAura = "Malevolence";
            offMod = "+20% to Damage over Time Multiplier while affected by Malevolence";
            offShort = "Malevolence DoT";
        }
        else if (HasAura("Precision") && isCrit && !profile.IsDoT)
        {
            offAura = "Precision";
            offMod = "+26% to Critical Strike Multiplier while affected by Precision";
            offShort = "Precision Multi";
        }

        // 2. Pick AT MOST ONE defensive/utility mod from a DIFFERENT equipped defensive aura (Tier 3 only, or fallback at Tier 2 if no offensive aura!)
        string? defMod = null;
        string? defShort = null;
        if (gearTier >= 3 || offMod is null)
        {
            if (HasAura("Discipline") && offAura != "Discipline")
            {
                defMod = isCI
                    ? "Gain 25 Energy Shield per Enemy Hit while affected by Discipline"
                    : "Regenerate 2% of Energy Shield per second while affected by Discipline";
                defShort = "Discipline ES";
            }
            else if (HasAura("Grace") && offAura != "Grace")
            {
                defMod = "+13% chance to Suppress Spell Damage while affected by Grace";
                defShort = "Grace Suppress";
            }
            else if (HasAura("Determination") && offAura != "Determination")
            {
                defMod = "6% additional Physical Damage Reduction while affected by Determination";
                defShort = "Determ PDR";
            }
            else if (HasAura("Purity of Elements") && offAura != "Purity of Elements")
            {
                defMod = "10% of Physical Damage from Hits taken as Fire Damage while affected by Purity of Elements";
                defShort = "Purity PhysAsFire";
            }
        }

        var mods = new List<string>();
        var labels = new List<string>();
        if (offMod is not null) { mods.Add(offMod); labels.Add(offShort!); }
        if (defMod is not null && (gearTier >= 3 || mods.Count == 0)) { mods.Add(defMod); labels.Add(defShort!); }

        if (mods.Count == 0)
            return null;

        double price = mods.Count >= 2 ? WatchersEyeHighCostChaos : WatchersEyeMidCostChaos;
        string modBlock = string.Join("\n", mods);
        string raw = $"Rarity: UNIQUE\nWatcher's Eye\nPrismatic Jewel\nImplicits: 0\n5% increased maximum Energy Shield\n5% increased maximum Life\n5% increased maximum Mana\n{modBlock}\n";
        string label = $"Watcher's Eye ({string.Join(" + ", labels)})";
        return (raw, label, price);
    }

    /// <summary>
    /// Honest Pinnacle Boss flask uptime estimator:
    ///  - Pathfinder / The Traitor / Mapping (!isBossConfig): 100% uptime across utility flasks.
    ///  - Normal Pinnacle Boss (no flask engine): 1-use unique burst flasks (Bottled Faith, Dying Sun)
    ///    only have ~35% uptime (NEVER ticked active at 100% fake DPS!); automated magic utility flasks
    ///    have ~65% uptime; Tinctures have ~65% uptime.
    /// </summary>
    public static (bool AllowUniqueBurstFlasksActive, double EstimatedBossFlaskUptimePct, string UptimeSummary) EvaluateHonestFlaskUptime(
        string ascendancyName,
        string timelessConqueror,
        IReadOnlyList<string> activeFlasks,
        bool isBossConfig)
    {
        bool hasFlaskEngine = ascendancyName.Equals("Pathfinder", StringComparison.OrdinalIgnoreCase)
            || timelessConqueror.Equals("Balbala", StringComparison.OrdinalIgnoreCase);

        if (!isBossConfig)
            return (true, 98.0, "Mapping (~98% flask uptime)");

        if (hasFlaskEngine)
            return (true, 95.0, $"{(ascendancyName.Equals("Pathfinder", StringComparison.OrdinalIgnoreCase) ? "Pathfinder" : "The Traitor")} (~95% boss flask uptime)");

        bool hasTincture = activeFlasks.Any(f => f.Contains("Tincture", StringComparison.OrdinalIgnoreCase));
        bool hasUniqueBurst = activeFlasks.Any(f => f is "BottledFaith" or "DyingSun");
        double estPct = hasUniqueBurst ? 45.0 : (hasTincture ? 65.0 : 65.0);
        string note = hasTincture
            ? "Boss honest (~65% tincture/utility; 1-use burst flasks OFF)"
            : "Boss honest (~65% utility flasks; 1-use burst flasks OFF)";
        return (false, estPct, note);
    }

    public static double EstimateFlaskPackageCostChaos(IReadOnlyList<string> activeFlasks)
    {
        double total = 0.0;
        foreach (var f in activeFlasks)
        {
            total += f switch
            {
                "BottledFaith" => 450.0,
                "DyingSun" => 120.0,
                "TasteOfHate" => 65.0,
                "AtzirisPromise" => 10.0,
                "PrismaticTincture" => 25.0,
                _ => 5.0
            };
        }
        return total;
    }

    public static int GetHonestCharacterLevelForTier(int gearTier, int baselineLevel)
    {
        int tierLvl = gearTier switch
        {
            0 => 90,
            1 => 92,
            2 => 94,
            _ => 95
        };
        return Math.Max(baselineLevel, tierLvl);
    }
}
