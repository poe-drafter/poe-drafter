namespace PoESlotOptimizer.Core.Models;

/// <summary>
/// Semantic category of an Archetype Workbench chip, mapped to authentic Path of Exile color coding.
/// </summary>
public enum ArchetypeChipKind
{
    Unique = 0,       // PoE Unique Burnt-Orange
    Skill = 1,        // PoE Gem Teal
    Ascendancy = 2,   // PoE Royal Amber
    DefenseShell = 3, // Defense Azure
    Keystone = 4,     // PoE Passive Gold
    ScalingAxis = 5,  // Synergy Violet
    DeliveryLoop = 6, // Trigger / Delivery Indigo
    Timeless = 7      // Timeless Conqueror Gold
}

/// <summary>
/// A single pinned building block inside an Archetype Seed (unique, keystone, ascendancy, shell, axis, delivery, or skill).
/// </summary>
public sealed record ArchetypeChip(
    ArchetypeChipKind Kind,
    string Key,
    string DisplayLabel,
    string SlotOrGroup = "",
    string Detail = "",
    double ChaosPrice = 0.0,
    bool IsTwoHanded = false,
    bool IsBow = false,
    bool IsQuiver = false,
    bool DisablesBodyArmour = false)
{
    public string KindTag => Kind.ToString();

    public string KindBadge => Kind switch
    {
        ArchetypeChipKind.Unique => string.IsNullOrWhiteSpace(SlotOrGroup) ? "Unique" : SlotOrGroup,
        ArchetypeChipKind.Skill => "Skill",
        ArchetypeChipKind.Ascendancy => "Ascendancy",
        ArchetypeChipKind.DefenseShell => "Defense",
        ArchetypeChipKind.Keystone => "Keystone",
        ArchetypeChipKind.ScalingAxis => "Scaling",
        ArchetypeChipKind.DeliveryLoop => "Delivery",
        ArchetypeChipKind.Timeless => "Timeless",
        _ => "Tag"
    };

    public string PriceLabel =>
        Kind != ArchetypeChipKind.Unique || ChaosPrice <= 0
            ? ""
            : ChaosPrice >= 150.0 ? $"{ChaosPrice / 150.0:0.#}d" : $"{ChaosPrice:0}c";

    public string TooltipText =>
        string.IsNullOrWhiteSpace(Detail)
            ? $"{KindBadge}: {DisplayLabel}"
            : $"{KindBadge}: {DisplayLabel}\n{Detail}";
}

/// <summary>
/// Searchable suggestion item for the Archetype Finder unified AutoCompleteBox.
/// </summary>
public sealed class ArchetypeSearchOption
{
    public ArchetypeChip Chip { get; init; } = new(ArchetypeChipKind.ScalingAxis, "", "");
    public string SearchDisplay { get; init; } = "";

    public override string ToString() => SearchDisplay;
}

/// <summary>
/// A user-assembled or auto-discovered Archetype Seed that guides the PoB optimizer to draft builds
/// within a specific coupled synergy subspace instead of an open-ended full-catalog sweep.
/// Enforces smart mutual exclusion so contradictory pieces swap cleanly instead of bricking builds.
/// </summary>
public sealed class ArchetypeSeed
{
    public string Name { get; set; } = "Custom Archetype";
    public List<ArchetypeChip> Chips { get; set; } = new();

    public bool IsEmpty => Chips.Count == 0;

    public string PinnedSkillName =>
        Chips.FirstOrDefault(c => c.Kind == ArchetypeChipKind.Skill)?.Key ?? "";

    public List<string> PinnedSkillNames =>
        Chips.Where(c => c.Kind == ArchetypeChipKind.Skill)
            .Select(c => c.Key)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    public string PreferredAscendancy =>
        Chips.FirstOrDefault(c => c.Kind == ArchetypeChipKind.Ascendancy)?.Key ?? "";

    public string ForceDefenseProfile =>
        Chips.FirstOrDefault(c => c.Kind == ArchetypeChipKind.DefenseShell)?.Key ?? "";

    public string ScalingAxis =>
        Chips.FirstOrDefault(c => c.Kind == ArchetypeChipKind.ScalingAxis)?.Key ?? "";

    public List<string> AllScalingAxes =>
        Chips.Where(c => c.Kind == ArchetypeChipKind.ScalingAxis).Select(c => c.Key).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public List<string> AnchorKeystones =>
        Chips.Where(c => c.Kind == ArchetypeChipKind.Keystone).Select(c => c.Key).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public string TimelessConqueror =>
        Chips.FirstOrDefault(c => c.Kind == ArchetypeChipKind.Timeless)?.Key ?? "";

    public string DeliveryLoop =>
        Chips.FirstOrDefault(c => c.Kind == ArchetypeChipKind.DeliveryLoop)?.Key ?? "";

    public List<ArchetypeChip> PinnedUniques =>
        Chips.Where(c => c.Kind == ArchetypeChipKind.Unique).ToList();

    public string SummaryLine =>
        Chips.Count == 0
            ? "Open-ended sweep (no archetype constraints)"
            : string.Join(" + ", Chips.Select(c => c.DisplayLabel));

    public ArchetypeSeed Clone() => new()
    {
        Name = Name,
        Chips = Chips.ToList()
    };

    /// <summary>
    /// Smart mutual-exclusion insertion:
    /// - Single-select categories (Skill, Ascendancy, DefenseShell, DeliveryLoop, Timeless) swap cleanly.
    /// - Uniques exclude by GearSlot (supporting dual Rings and 1H Dual-Wield; 2H weapons exclude Weapon 2 except Bow + Quiver;
    ///   The Bringer of Rain excludes Body Armour).
    /// - Cross-category contradictions auto-resolve (e.g., Chaos Inoculation ↔ Life Defense Shells / MoM;
    ///   Resolute Technique ↔ CoC / PowerCharge; Iron Reflexes ↔ Evasion shells; Omni ↔ single-attribute stacking).
    /// Returns the replacement note (if any chip was swapped out) and whether the chip list changed.
    /// </summary>
    public (bool Changed, string? ReplacedNote) TryAddChip(ArchetypeChip incoming)
    {
        if (string.IsNullOrWhiteSpace(incoming.Key))
            return (false, null);

        // Exact duplicate check
        if (Chips.Any(c => c.Kind == incoming.Kind && c.Key.Equals(incoming.Key, StringComparison.OrdinalIgnoreCase)))
            return (false, null);

        var replaced = new List<string>();
        var chipToAdd = incoming;

        switch (incoming.Kind)
        {
            case ArchetypeChipKind.Skill:
                // Support Multi-Active-Skill FullDPS builds (up to 3 pinned active skills: 1st = Main, 2nd/3rd = FullDPS companions!)
                var existingSkills = Chips.Where(c => c.Kind == ArchetypeChipKind.Skill).ToList();
                if (existingSkills.Count >= 3)
                {
                    Chips.Remove(existingSkills[0]);
                    replaced.Add(existingSkills[0].DisplayLabel);
                }
                break;

            case ArchetypeChipKind.Ascendancy:
            case ArchetypeChipKind.Timeless:
                RemoveWhere(c => c.Kind == incoming.Kind, replaced);
                break;

            case ArchetypeChipKind.DefenseShell:
                RemoveWhere(c => c.Kind == ArchetypeChipKind.DefenseShell, replaced);
                if (incoming.Key.Equals("CI_ES", StringComparison.OrdinalIgnoreCase))
                {
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.Keystone
                        && c.Key is "Mind Over Matter" or "Blood Magic" or "Eldritch Battery", replaced);
                }
                else
                {
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.Keystone
                        && c.Key.Equals("Chaos Inoculation", StringComparison.OrdinalIgnoreCase), replaced);
                }
                if (incoming.Key is "Evasion" or "EvasionES")
                {
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.Keystone
                        && c.Key.Equals("Iron Reflexes", StringComparison.OrdinalIgnoreCase), replaced);
                }
                break;

            case ArchetypeChipKind.DeliveryLoop:
                RemoveWhere(c => c.Kind == ArchetypeChipKind.DeliveryLoop, replaced);
                if (incoming.Key.Equals("CoC", StringComparison.OrdinalIgnoreCase))
                {
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.Keystone
                        && c.Key.Equals("Resolute Technique", StringComparison.OrdinalIgnoreCase), replaced);
                }
                break;

            case ArchetypeChipKind.Keystone:
                if (incoming.Key.Equals("Chaos Inoculation", StringComparison.OrdinalIgnoreCase))
                {
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.DefenseShell
                        && !c.Key.Equals("CI_ES", StringComparison.OrdinalIgnoreCase), replaced);
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.Keystone
                        && c.Key is "Mind Over Matter" or "Blood Magic" or "Eldritch Battery", replaced);
                }
                else if (incoming.Key.Equals("Resolute Technique", StringComparison.OrdinalIgnoreCase))
                {
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.DeliveryLoop
                        && c.Key.Equals("CoC", StringComparison.OrdinalIgnoreCase), replaced);
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.ScalingAxis
                        && c.Key.Equals("PowerCharge", StringComparison.OrdinalIgnoreCase), replaced);
                }
                else if (incoming.Key.Equals("Iron Reflexes", StringComparison.OrdinalIgnoreCase))
                {
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.DefenseShell
                        && c.Key is "Evasion" or "EvasionES", replaced);
                }
                else if (incoming.Key is "Mind Over Matter" or "Eldritch Battery")
                {
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.Keystone
                        && c.Key.Equals("Chaos Inoculation", StringComparison.OrdinalIgnoreCase), replaced);
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.DefenseShell
                        && c.Key.Equals("CI_ES", StringComparison.OrdinalIgnoreCase), replaced);
                }
                // Keep at most 3 keystones so tree pathing stays coherent
                var existingKeystones = Chips.Where(c => c.Kind == ArchetypeChipKind.Keystone).ToList();
                if (existingKeystones.Count >= 3)
                    RemoveChip(existingKeystones[0], replaced);
                break;

            case ArchetypeChipKind.ScalingAxis:
                if (incoming.Key.Equals("Omni", StringComparison.OrdinalIgnoreCase))
                {
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.ScalingAxis
                        && c.Key is "Str" or "Dex" or "Int", replaced);
                }
                else if (incoming.Key is "Str" or "Dex" or "Int")
                {
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.ScalingAxis
                        && c.Key.Equals("Omni", StringComparison.OrdinalIgnoreCase), replaced);
                }
                else if (incoming.Key.Equals("EsToDmg", StringComparison.OrdinalIgnoreCase))
                {
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.ScalingAxis
                        && c.Key.Equals("ArmourStack", StringComparison.OrdinalIgnoreCase), replaced);
                }
                else if (incoming.Key.Equals("ArmourStack", StringComparison.OrdinalIgnoreCase))
                {
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.ScalingAxis
                        && c.Key.Equals("EsToDmg", StringComparison.OrdinalIgnoreCase), replaced);
                }
                else if (incoming.Key.Equals("PowerCharge", StringComparison.OrdinalIgnoreCase))
                {
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.Keystone
                        && c.Key.Equals("Resolute Technique", StringComparison.OrdinalIgnoreCase), replaced);
                }
                else if (incoming.Key.Equals("Impale", StringComparison.OrdinalIgnoreCase))
                {
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.ScalingAxis
                        && c.Key is "ColdConv" or "Omni" or "Poison", replaced);
                }
                var existingAxes = Chips.Where(c => c.Kind == ArchetypeChipKind.ScalingAxis).ToList();
                if (existingAxes.Count >= 2)
                    RemoveChip(existingAxes[0], replaced);
                break;

            case ArchetypeChipKind.Unique:
                string slot = string.IsNullOrWhiteSpace(incoming.SlotOrGroup) ? "Weapon 1" : incoming.SlotOrGroup;
                var pinnedUniques = Chips.Where(c => c.Kind == ArchetypeChipKind.Unique).ToList();

                // Ring slot: allow Ring 1 + Ring 2
                if (slot is "Ring 1" or "Ring 2" or "Ring")
                {
                    bool hasR1 = pinnedUniques.Any(u => u.SlotOrGroup.Equals("Ring 1", StringComparison.OrdinalIgnoreCase));
                    bool hasR2 = pinnedUniques.Any(u => u.SlotOrGroup.Equals("Ring 2", StringComparison.OrdinalIgnoreCase));
                    if (!hasR1) slot = "Ring 1";
                    else if (!hasR2) slot = "Ring 2";
                    else
                    {
                        slot = "Ring 2";
                        RemoveWhere(c => c.Kind == ArchetypeChipKind.Unique && c.SlotOrGroup.Equals("Ring 2", StringComparison.OrdinalIgnoreCase), replaced);
                    }
                    chipToAdd = incoming with { SlotOrGroup = slot };
                }
                // Weapon 1: 1H can dual-wield into Weapon 2 if Weapon 1 is already a 1H weapon!
                else if (slot.Equals("Weapon 1", StringComparison.OrdinalIgnoreCase))
                {
                    var curW1 = pinnedUniques.FirstOrDefault(u => u.SlotOrGroup.Equals("Weapon 1", StringComparison.OrdinalIgnoreCase));
                    var curW2 = pinnedUniques.FirstOrDefault(u => u.SlotOrGroup.Equals("Weapon 2", StringComparison.OrdinalIgnoreCase));
                    if (!incoming.IsTwoHanded && curW1 is not null && !curW1.IsTwoHanded && curW2 is null)
                    {
                        slot = "Weapon 2";
                        chipToAdd = incoming with { SlotOrGroup = slot };
                    }
                    else
                    {
                        RemoveWhere(c => c.Kind == ArchetypeChipKind.Unique && c.SlotOrGroup.Equals("Weapon 1", StringComparison.OrdinalIgnoreCase), replaced);
                        if (incoming.IsTwoHanded && curW2 is not null && !(incoming.IsBow && curW2.IsQuiver))
                            RemoveChip(curW2, replaced);
                    }
                }
                else if (slot.Equals("Weapon 2", StringComparison.OrdinalIgnoreCase))
                {
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.Unique && c.SlotOrGroup.Equals("Weapon 2", StringComparison.OrdinalIgnoreCase), replaced);
                    var curW1 = pinnedUniques.FirstOrDefault(u => u.SlotOrGroup.Equals("Weapon 1", StringComparison.OrdinalIgnoreCase));
                    if (curW1 is not null && curW1.IsTwoHanded && !(curW1.IsBow && incoming.IsQuiver))
                        RemoveChip(curW1, replaced);
                }
                else
                {
                    // Standard single-slot unique (Helmet, Body Armour, Gloves, Boots, Belt, Amulet)
                    RemoveWhere(c => c.Kind == ArchetypeChipKind.Unique && c.SlotOrGroup.Equals(slot, StringComparison.OrdinalIgnoreCase), replaced);
                    if (incoming.DisablesBodyArmour)
                        RemoveWhere(c => c.Kind == ArchetypeChipKind.Unique && c.SlotOrGroup.Equals("Body Armour", StringComparison.OrdinalIgnoreCase), replaced);
                    if (slot.Equals("Body Armour", StringComparison.OrdinalIgnoreCase))
                        RemoveWhere(c => c.Kind == ArchetypeChipKind.Unique && c.DisablesBodyArmour, replaced);
                }
                break;
        }

        Chips.Add(chipToAdd);
        string? note = replaced.Count > 0
            ? $"Replaced {string.Join(", ", replaced)} → {chipToAdd.DisplayLabel}"
            : null;
        return (true, note);
    }

    public bool RemoveChip(ArchetypeChip chip)
    {
        int idx = Chips.FindIndex(c => c.Kind == chip.Kind && c.Key.Equals(chip.Key, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return false;
        Chips.RemoveAt(idx);
        return true;
    }

    private void RemoveChip(ArchetypeChip chip, List<string> replacedLog)
    {
        if (Chips.Remove(chip))
            replacedLog.Add(chip.DisplayLabel);
    }

    private void RemoveWhere(Func<ArchetypeChip, bool> predicate, List<string> replacedLog)
    {
        var matches = Chips.Where(predicate).ToList();
        foreach (var m in matches)
            RemoveChip(m, replacedLog);
    }
}

/// <summary>
/// An auto-discovered Archetype Cluster mined from completed PoB optimization builds
/// and/or PoB's live bilinear synergy graph + poe.ninja economy prices.
/// </summary>
public sealed class DiscoveredArchetypeCluster
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";        // e.g. "Bilinear Scaling", "Defense Shell", "Trigger / Proxy", "Sweep Winner"
    public string SourceBadge { get; set; } = "";     // "Proven in Sweep" | "Proven + Synergy" | "PoB Synergy Core"
    public string WhyItWorks { get; set; } = "";
    public List<ArchetypeChip> Chips { get; set; } = new();
    public int ProvenBuildCount { get; set; }
    public double BestPoBDps { get; set; }
    public double BestValueDpsPerChaos { get; set; }
    public double BestEhp { get; set; }
    public double CoreCostChaos { get; set; }
    public double CoreCostDivines { get; set; }
    public List<string> TopSkills { get; set; } = new();

    public bool HasProvenBuilds => ProvenBuildCount > 0;

    public string CoreCostDisplay =>
        CoreCostChaos <= 1.0 ? "Rares / <5c" :
        CoreCostDivines >= 1.0 ? $"{CoreCostDivines:0.#}d" : $"{CoreCostChaos:0}c";

    public string ProvenDpsDisplay =>
        BestPoBDps <= 0 ? "Unrun" :
        BestPoBDps >= 1_000_000 ? $"{BestPoBDps / 1_000_000.0:0.##}M" :
        BestPoBDps >= 1_000 ? $"{BestPoBDps / 1_000.0:0.#}k" : $"{BestPoBDps:0}";

    public string ProvenEhpDisplay =>
        BestEhp <= 0 ? "—" :
        BestEhp >= 1_000 ? $"{BestEhp / 1_000.0:0.#}k" : $"{BestEhp:0}";

    public string ProvenMetaLine =>
        HasProvenBuilds
            ? $"{ProvenBuildCount} proven build{(ProvenBuildCount == 1 ? "" : "s")} • Peak {ProvenDpsDisplay} DPS • EHP {ProvenEhpDisplay} • Core {CoreCostDisplay}"
            : $"Core Cost: {CoreCostDisplay} • Click to load into workbench & draft in PoB";

    public string TopSkillsDisplay =>
        TopSkills.Count == 0 ? "Any compatible skill" : string.Join(", ", TopSkills.Take(5));
}

/// <summary>
/// Live companion suggestions computed for the user's currently pinned Archetype Seed.
/// </summary>
public sealed class ArchetypeCompanionBundle
{
    public List<ArchetypeChip> CompanionUniques { get; set; } = new();
    public List<ArchetypeChip> CompanionMechanics { get; set; } = new();
    public List<ArchetypeChip> CompatibleSkills { get; set; } = new();
    public double EstimatedCoreCostChaos { get; set; }
    public string SynergyNarrative { get; set; } = "";
}
