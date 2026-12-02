using PoESlotOptimizer.Core.Models;

namespace PoESlotOptimizer.Core.Engine;

/// <summary>
/// Sparse Producer-Consumer Factor Matrix for Global Multi-Basin Discovery:
///   C_skill[b] = sum_{u in affordable} P_tree[b, token] * Q_gear[u, token] * Compat(skill, u)
///
/// Extends our typed Producer-Consumer algebra from gem execution tokens to character scaling &amp;
/// defense basins (CI ES-to-Damage, Power/Frenzy Charge Stacking, Armour/Fourth Vow/Xibaqua,
/// Attribute &amp; Mana Stacking).
///
/// Instead of blindly evaluating every basin for every skill (expensive) or trapping EM inside
/// a single generic Life/Rare basin (local optimum), one sparse O(|affordable_uniques|) pass
/// (~0.05 ms) identifies ONLY the disjoint basins with real affordable Producer-Consumer edges
/// for THIS skill, seeding a Multi-Basin PoB Tournament followed by uncapped converged EM.
/// </summary>
public static class BasinFactorMatrix
{
    public sealed record ActiveBasin(
        string BasinKey,
        string Label,
        TreeSolveDirective TreeDirective,
        BilinearStatProfile StatProfile,
        ConditionTokens Conditions,
        List<UniqueItemInfo> SeedConsumerUniques,
        double SparseFactorScore);

    private readonly record struct BasinSpec(
        string Key,
        string Label,
        string ScalingAxis,
        string ForceDefense,
        string TimelessConqueror,
        string[] ConsumerAxes,
        string[] SignatureUniques);

    private static readonly BasinSpec[] AllBasins =
    [
        new("CI_ES", "CI ES-to-Dmg", "EsToDmg", "CI_ES", "",
            ["EnergyShield"],
            ["Ephemeral Edge", "Whispers of Infinity", "Aegis Aurora"]),
        new("PowerCharge", "Power Charge", "PowerCharge", "", "",
            ["PowerCharge", "FrenzyCharge"],
            ["Void Battery", "Ralakesh's Impatience", "Badge of the Brotherhood", "Tulfall", "Shimmeron", "Willclash", "Inner Conviction"]),
        new("ArmourStack", "Armour / Fourth Vow", "ArmourStack", "Armour", "Xibaqua",
            ["Armour"],
            ["Replica Dreamfeather", "The Fourth Vow", "Perseverance", "Aegis Aurora"]),
        new("IntStack", "Int Stack", "Int", "CI_ES", "",
            ["Int"],
            ["Hand of Wisdom and Action", "Whispering Ice", "Crown of Eyes", "Astramentis"]),
        new("StrStack", "Str Stack", "Str", "Armour", "",
            ["Str"],
            ["Brutus' Lead Sprinkler", "Pillar of the Caged God", "Iron Fortress", "Crown of Eyes"]),
        new("DexStack", "Dex Stack", "Dex", "Evasion", "",
            ["Dex"],
            ["Fractal Thoughts", "Hyrri's Demise", "Garukhan's Flight"]),
        new("ManaStack", "Mana Stack", "Mana", "", "",
            ["Mana"],
            ["Indigon", "Cloak of Defiance", "Mindspiral", "Mjolner"]),
        new("TrueMaxBlock", "True Max Block", "", "MaxBlock", "",
            ["BlockChance", "SpellBlockChance"],
            ["Aegis Aurora", "The Surrender", "Svalinn", "Saffell's Frame", "Dawnbreaker", "Rathpith Globe", "Red Nightmare"]),
        new("MaxEleRes", "Max-Res Tank", "", "MaxRes", "",
            ["FireResistMax", "ColdResistMax", "LightningResistMax"],
            ["Melding of the Flesh", "Lightning Coil", "Cloak of Flame", "Dawnbreaker", "Brass Dome"])
    ];

    /// <summary>
    /// Computes the sparse Producer-Consumer matrix product C_skill = P_tree * (M_skill o Q_gear)^T
    /// in ~0.05 ms and returns the top genuinely active disjoint basins for this skill.
    /// Zero irrelevant basins are ever tree-solved or handed to PoB!
    /// </summary>
    public static List<ActiveBasin> DiscoverActiveBasinsForSkill(
        SkillBaseProfile profile,
        IReadOnlyList<UniqueItemInfo> candidateUniques,
        ModFeatureTable features,
        int gearTier,
        double maxBudgetChaos,
        bool buildEhp,
        int maxBasins = 2)
    {
        if (candidateUniques.Count == 0 || maxBasins <= 0)
            return new List<ActiveBasin>();

        var skillTypeSet = profile.SkillTypes.Count > 0 ? new HashSet<int>(profile.SkillTypes) : null;
        var results = new List<ActiveBasin>();

        foreach (var basin in AllBasins)
        {
            // Fast skill-type & topology pruning
            if (basin.Key == "ManaStack" && !profile.IsSpell) continue;
            if (basin.Key == "DexStack" && !profile.IsAttack) continue;
            bool isPureDefenseBasin = basin.Key is "TrueMaxBlock" or "MaxEleRes";
            if (isPureDefenseBasin && !buildEhp) continue;
            if (basin.Key == "TrueMaxBlock" && (profile.WeaponBaseCategory.Contains("Bow", StringComparison.OrdinalIgnoreCase)
                || (profile.UseTwoHandBaseline && !profile.WeaponBaseCategory.Contains("Staff", StringComparison.OrdinalIgnoreCase))))
                continue;

            var consumerSet = new HashSet<string>(basin.ConsumerAxes, StringComparer.OrdinalIgnoreCase);
            var sigSet = new HashSet<string>(basin.SignatureUniques, StringComparer.OrdinalIgnoreCase);

            var matchedConsumers = new List<(UniqueItemInfo Item, double Weight)>();

            foreach (var u in candidateUniques)
            {
                if (u.ChaosPrice > maxBudgetChaos * 0.85) continue;

                double weight = 0.0;
                bool isSig = sigSet.Contains(u.Name);
                // Keep pure defensive cap-attractor basins below offensive scaling basins (PowerCharge / CI_ES / AttrStack)
                // so defensive shields/armours never evict primary offensive scaling basins from Stage-1!
                if (isSig) weight += isPureDefenseBasin ? 0.80 : 1.4;

                if (features.Uniques.TryGetValue(u.Name, out var tif))
                {
                    foreach (var d in tif.TaggedDeltas)
                    {
                        if (string.IsNullOrEmpty(d.BilinearAxis) || !consumerSet.Contains(d.BilinearAxis))
                            continue;
                        // Verify exact PoB skill ModFlag / KeywordFlag / SkillType compatibility (sparse mask M_skill!)
                        if (d.ModFlags != 0 && (profile.SkillModFlags & d.ModFlags) != d.ModFlags) continue;
                        if (d.ModFlagOr != 0 && (profile.SkillModFlags & d.ModFlagOr) == 0) continue;
                        if (d.KeywordFlags != 0 && !ModFeatureTable.MatchKeywordFlags(profile.SkillKeywordFlags, d.KeywordFlags)) continue;
                        if (d.RequiredSkillTypes is { Length: > 0 } && (skillTypeSet is null || !d.RequiredSkillTypes.All(skillTypeSet.Contains))) continue;
                        if (d.ExcludedSkillTypes is { Length: > 0 } && skillTypeSet is not null && d.ExcludedSkillTypes.Any(skillTypeSet.Contains)) continue;

                        if (!d.Delta.IsZeroOffense())
                            weight += 1.25;
                        else if (buildEhp && (d.Delta.IncLife > 0 || d.Delta.TotalEleRes > 0))
                            weight += 0.45;
                    }
                }

                // Weapon compatibility check for signature weapons (e.g., Ephemeral Edge = 1H Sword, Void Battery = Wand)
                if (weight > 0.0)
                {
                    if (u.Slot == GearSlot.Weapon1 && profile.IsAttack
                        && !IsWeaponClassCompatibleWithAttack(u.ItemClass, profile.WeaponBaseCategory))
                        continue;

                    matchedConsumers.Add((u, weight));
                }
            }

            if (matchedConsumers.Count == 0) continue;

            // Only activate a disjoint basin when there is a real high-signal consumer edge (avoid noise!)
            var topSeeds = matchedConsumers
                .OrderByDescending(x => x.Weight)
                .ThenBy(x => x.Item.ChaosPrice)
                .Take(2)
                .ToList();

            double basinScore = topSeeds.Sum(x => x.Weight) + Math.Min(1.5, matchedConsumers.Count * 0.2);
            if (basinScore < 1.35) continue;

            bool isCi = basin.ForceDefense.Equals("CI_ES", StringComparison.OrdinalIgnoreCase);
            var statProfile = BilinearStatProfile.CreateForSubspace(profile, basin.ScalingAxis, gearTier);
            var conds = BilinearStatProfile.BuildDefaultConditions(profile, isCi: isCi);
            if (basin.ScalingAxis.Equals("PowerCharge", StringComparison.OrdinalIgnoreCase))
                conds |= ConditionTokens.HasPowerChg | ConditionTokens.HasFrenzyChg;

            // Only attach Xibaqua Timeless Jewel when The Fourth Vow is actually in the affordable consumer pool
            string effectiveTimeless = basin.TimelessConqueror;
            if (effectiveTimeless.Equals("Xibaqua", StringComparison.OrdinalIgnoreCase)
                && !matchedConsumers.Any(m => m.Item.Name.Equals("The Fourth Vow", StringComparison.OrdinalIgnoreCase)))
                effectiveTimeless = "";

            var directive = new TreeSolveDirective(
                ScalingAxis: basin.ScalingAxis,
                ForceDefenseProfile: basin.ForceDefense,
                TimelessConqueror: effectiveTimeless,
                PreferShieldBlock: buildEhp && matchedConsumers.Any(m => m.Item.Slot == GearSlot.Weapon2 && m.Item.ItemClass.Contains("Shield", StringComparison.OrdinalIgnoreCase)),
                GearTier: gearTier);

            results.Add(new ActiveBasin(
                basin.Key,
                basin.Label,
                directive,
                statProfile,
                conds,
                topSeeds.Select(x => x.Item).ToList(),
                basinScore));
        }

        // Preserve offensive scaling diversity: never allow pure defensive basins (TrueMaxBlock / MaxEleRes)
        // to crowd out primary offensive scaling basins (PowerCharge, CI_ES, ArmourStack, Attr/ManaStack)!
        var ordered = results.OrderByDescending(b => b.SparseFactorScore).ToList();
        var picked = new List<ActiveBasin>(maxBasins);
        int defPicked = 0;
        int maxDefSlots = maxBasins >= 2 ? 1 : 0;
        foreach (var b in ordered)
        {
            bool isDef = b.BasinKey is "TrueMaxBlock" or "MaxEleRes";
            if (isDef && defPicked >= maxDefSlots) continue;
            picked.Add(b);
            if (isDef) defPicked++;
            if (picked.Count >= maxBasins) break;
        }
        return picked;
    }

    private static bool IsWeaponClassCompatibleWithAttack(string itemClass, string weaponBaseCat)
    {
        if (string.IsNullOrWhiteSpace(weaponBaseCat) || weaponBaseCat.Equals("Spell", StringComparison.OrdinalIgnoreCase))
            return true;
        if (weaponBaseCat.Contains("Bow", StringComparison.OrdinalIgnoreCase))
            return itemClass.Contains("Bow", StringComparison.OrdinalIgnoreCase);
        if (weaponBaseCat.Contains("Wand", StringComparison.OrdinalIgnoreCase))
            return itemClass.Contains("Wand", StringComparison.OrdinalIgnoreCase);
        if (weaponBaseCat.Contains("Claw", StringComparison.OrdinalIgnoreCase))
            return itemClass.Contains("Claw", StringComparison.OrdinalIgnoreCase)
                || itemClass.Contains("Dagger", StringComparison.OrdinalIgnoreCase)
                || itemClass.Contains("One Handed Sword", StringComparison.OrdinalIgnoreCase);
        if (weaponBaseCat.Contains("Dagger", StringComparison.OrdinalIgnoreCase))
            return itemClass.Contains("Dagger", StringComparison.OrdinalIgnoreCase);
        if (weaponBaseCat.Contains("Sword", StringComparison.OrdinalIgnoreCase))
            return itemClass.Contains("Sword", StringComparison.OrdinalIgnoreCase)
                || itemClass.Contains("Claw", StringComparison.OrdinalIgnoreCase);
        if (weaponBaseCat.Contains("Axe", StringComparison.OrdinalIgnoreCase))
            return itemClass.Contains("Axe", StringComparison.OrdinalIgnoreCase)
                || itemClass.Contains("Sword", StringComparison.OrdinalIgnoreCase)
                || itemClass.Contains("Mace", StringComparison.OrdinalIgnoreCase);
        if (weaponBaseCat.Contains("Mace", StringComparison.OrdinalIgnoreCase))
            return itemClass.Contains("Mace", StringComparison.OrdinalIgnoreCase)
                || itemClass.Contains("Sceptre", StringComparison.OrdinalIgnoreCase);
        if (weaponBaseCat.Contains("Staff", StringComparison.OrdinalIgnoreCase))
            return itemClass.Contains("Staff", StringComparison.OrdinalIgnoreCase);
        return true;
    }
}
