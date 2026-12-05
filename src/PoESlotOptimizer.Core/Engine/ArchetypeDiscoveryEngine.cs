using PoESlotOptimizer.Core.Algebra;
using PoESlotOptimizer.Core.Models;

namespace PoESlotOptimizer.Core.Engine;

/// <summary>
/// Data-driven Archetype Cluster Discovery &amp; Companion Suggestion Engine.
///
/// Combines two live sources:
///   1. Proven Optimization Clusters: mines real co-occurring builds from completed PoB sweeps
///      (coupling Uniques + Defense Shell + Scaling Axis + Delivery Loop + Keystones + Ascendancy)
///      with actual PoB-proven Peak DPS, Best-Value DPS/c, EHP, and Top Proven Skills.
///   2. Live PoB Bilinear Synergy Clusters: scans PoB's exported Unique SynergyTags, ModLines,
///      and ProducerConsumerGraph delivery loops with live poe.ninja prices so players can explore
///      meaningful archetypes immediately on launch even before running a full sweep.
/// </summary>
public static class ArchetypeDiscoveryEngine
{
    public static readonly (string Key, string Label, string Detail)[] StandardDefenseShells =
    [
        ("CI_ES", "Chaos Inoculation (Pure ES)", "1 Max Life, Chaos immunity, high Energy Shield pool + 5 utility flasks."),
        ("EvasionES", "Evasion / ES + Suppression", "Hybrid Evasion + Energy Shield with Ghost Dance and capped Spell Suppression."),
        ("Armour", "Armour + Fortify / Max Res", "High physical mitigation, Determination, and Endurance Charge / Molten Shell scaling."),
        ("Block", "Shield Block + Life", "Attack & Spell Block shell (Aegis Aurora / Glancing Blows / Tempest Shield)."),
        ("Evasion", "Pure Evasion + Suppression", "Grace + capped Spell Suppression + Wind Dancer / high mobility."),
        ("ArmourES", "Armour / ES Hybrid", "Hybrid Armour + Energy Shield (Inquisitor / Aegis / Divine Shield synergy)."),
        ("Ward", "Ward (Runic Bases / Ynda's / Olroth)", "Runic Crown/Gauntlets/Sabatons Ward hit-absorption layer (Ynda's Stand, Faithguard, Olroth's Resolve)."),
        ("LowLife_ES", "Low-Life Energy Shield", "High ES pool on Low Life for Pain Attunement + extra aura reservation (Shavronne's / Ivory Tower / Petrified Blood).")
    ];

    public static readonly (string Key, string Label, string Detail)[] StandardScalingAxes =
    [
        ("PowerCharge", "Power Charge Stacking", "Scales Max Power Charges into huge Spell/Crit/More Damage (Ralakesh, Badge, Void Battery, Inner Conviction)."),
        ("EsToDmg", "ES-to-Damage Scaling", "Converts huge Energy Shield pool directly into flat attack/spell damage (Ephemeral Edge, Energy Blade)."),
        ("ColdConv", "Cold Conversion / Freeze", "Converts Physical/Lightning to Cold for Freeze, Hatred, Hypothermia, and Heatshiver extra Fire."),
        ("Omni", "Omniscience Penetration", "Stacks Attributes into Crystallised Omniscience for massive Elemental Penetration & All-Res."),
        ("ArmourStack", "Armour Stacking", "Scales Armour into Attack Damage via Iron Reflexes + Replica Dreamfeather / Smite."),
        ("Int", "Intelligence Stacking", "Scales Intelligence for flat Lightning damage + massive % Energy Shield (Whispering Ice, HoWA, CI)."),
        ("Str", "Strength Stacking", "Scales Strength for flat Fire/Chaos damage, Iron Will, and huge Life pool (Brutus' Lead Sprinkler, Crown of Eyes)."),
        ("Dex", "Dexterity Stacking", "Scales Dexterity for flat Cold damage, Accuracy, and Evasion (Hyrri's, Hollow Palm, Cold Bow)."),
        ("Mana", "Mana / Archmage Scaling", "Stacks Max Mana + Mana Regen for Archmage / Mind Over Matter / Arcane Cloak (Hierophant)."),
        ("Poison", "Poison / Chaos DoT", "Stacks high hit rate + Poison chance + Chaos DoT multi + Withered stacks."),
        ("Impale", "Pure Phys / Impale", "Scales 100% Impale chance + Impale effect + Brutality + Pride on pure Physical hits.")
    ];

    public static readonly (string Key, string Label, string Detail)[] StandardDeliveryLoops =
    [
        ("CoC", "Cast on Critical Strike (CoC)", "Cyclone / Lancing Steel triggers linked Spells at high crit-rate breakpoints."),
        ("ArcanistBrand", "Arcanist Brand + Auto Recall", "Automation + Brand Recall + Arcanist Brand trigger setup."),
        ("SpellTotem", "Spell Totems", "Offloads stationary or channelling spells onto multiple totems for safe clear & bossing."),
        ("OneButton", "1-Button Comfy Mapper", "Strict single-button playstyle with automated curses/marks/guards — zero piano flasks or 2-button setup.")
    ];

    public static readonly (string Key, string Label, string Detail)[] StandardKeystones =
    [
        ("Chaos Inoculation", "Chaos Inoculation", "Maximum Life becomes 1; Immune to Chaos Damage."),
        ("Ghost Dance", "Ghost Dance", "Recover ES equal to 3% of Evasion Rating when hit."),
        ("Iron Reflexes", "Iron Reflexes", "Converts all Evasion Rating to Armour."),
        ("Mind Over Matter", "Mind Over Matter", "40% of Damage is taken from Mana before Life."),
        ("Eldritch Battery", "Eldritch Battery", "Spend Energy Shield before Mana for Skill Costs."),
        ("Glancing Blows", "Glancing Blows", "Doubles Attack & Spell Block chance (take 65% of blocked hit)."),
        ("Point Blank", "Point Blank", "30% more Projectile Attack Damage at close range."),
        ("Resolute Technique", "Resolute Technique", "Hits can't be Evaded; never deal Critical Strikes."),
        ("Elemental Overload", "Elemental Overload", "40% more Elemental Damage for 8s after a crit (non-crit multi)."),
        ("Acrobatics", "Acrobatics", "Spell Suppression chance applies to Spell Dodge instead."),
        ("Pain Attunement", "Pain Attunement", "30% more Spell Damage when on Low Life."),
        ("Zealot's Oath", "Zealot's Oath", "Life Regeneration applies to Energy Shield instead."),
        ("Precise Technique", "Precise Technique", "40% more Attack Damage if Accuracy > Max Life; no crits."),
        ("Magebane", "Magebane", "Dexterity grants Spell Suppression instead of Evasion.")
    ];

    public static readonly (string Key, string Label, string Detail)[] StandardTimeless =
    [
        ("Dominus", "Militant Faith (Dominus → Inner Conviction)", "3% more Spell Damage per Power Charge; gain Power Charges instead of Frenzy."),
        ("Xibaqua", "Glorious Vanity (Xibaqua → Divine Flesh)", "50% of Elemental Damage taken as Chaos Damage; +5% max Chaos Res."),
        ("Doryani", "Glorious Vanity (Doryani → Corrupted Soul)", "Gain 15% of Max Life as Extra Max ES; 50% of non-chaos bypasses ES."),
        ("Balbala", "Brutal Restraint (Balbala → The Traitor)", "Permanent utility flask charges per empty flask slot."),
        ("Rakiata", "Lethal Pride (Rakiata → Tempered by War)", "50% of Cold & Lightning Damage taken as Fire Damage.")
    ];

    public static readonly string[] StandardAscendancies =
    [
        "Trickster", "Assassin", "Saboteur",
        "Deadeye", "Pathfinder", "Warden",
        "Occultist", "Elementalist", "Necromancer",
        "Inquisitor", "Hierophant", "Guardian",
        "Slayer", "Gladiator", "Champion",
        "Juggernaut", "Berserker", "Chieftain"
    ];

    /// <summary>
    /// Creates an ArchetypeChip for a PoB unique item with exact slot &amp; topology metadata.
    /// </summary>
    public static ArchetypeChip CreateUniqueChip(UniqueItemInfo u)
    {
        string slot = u.Slot.ToPoBSlotName();
        bool isBow = u.ItemClass.Contains("Bow", StringComparison.OrdinalIgnoreCase);
        bool isQuiver = u.ItemClass.Contains("Quiver", StringComparison.OrdinalIgnoreCase);
        bool disablesBody = u.ModLines.Any(m => m.Contains("Can't use Chest armour", StringComparison.OrdinalIgnoreCase));
        string tags = u.SynergyTags.Count > 0 ? $"Synergy: {string.Join(", ", u.SynergyTags.Take(4))}" : u.ItemClass;
        string modsPreview = string.Join("\n", u.ModLines.Take(4));
        return new ArchetypeChip(
            ArchetypeChipKind.Unique,
            u.Name,
            u.Name,
            SlotOrGroup: slot,
            Detail: $"{slot} ({u.ItemClass}) • {tags}" + (string.IsNullOrWhiteSpace(modsPreview) ? "" : $"\n{modsPreview}"),
            ChaosPrice: u.ChaosPrice,
            IsTwoHanded: u.IsTwoHanded,
            IsBow: isBow,
            IsQuiver: isQuiver,
            DisablesBodyArmour: disablesBody);
    }

    public static ArchetypeChip CreateSkillChip(ActiveSkillInfo s) =>
        new(ArchetypeChipKind.Skill, s.Name, s.Name, SlotOrGroup: s.Archetype, Detail: $"{s.Archetype} • Tags: {string.Join(", ", s.Tags.Take(6))}");

    public static ArchetypeChip CreateAscendancyChip(string asc) =>
        new(ArchetypeChipKind.Ascendancy, asc, asc, SlotOrGroup: "Ascendancy", Detail: $"Lock passive tree solver to {asc} (8 ascendancy pts).");

    public static ArchetypeChip CreateDefenseChip(string key)
    {
        var found = StandardDefenseShells.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        return new(ArchetypeChipKind.DefenseShell, found.Key ?? key, found.Label ?? key, SlotOrGroup: "Defense", Detail: found.Detail ?? "");
    }

    public static ArchetypeChip CreateScalingChip(string key)
    {
        var found = StandardScalingAxes.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        return new(ArchetypeChipKind.ScalingAxis, found.Key ?? key, found.Label ?? key, SlotOrGroup: "Scaling", Detail: found.Detail ?? "");
    }

    public static ArchetypeChip CreateDeliveryChip(string key)
    {
        var found = StandardDeliveryLoops.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        return new(ArchetypeChipKind.DeliveryLoop, found.Key ?? key, found.Label ?? key, SlotOrGroup: "Delivery", Detail: found.Detail ?? "");
    }

    public static ArchetypeChip CreateKeystoneChip(string key)
    {
        var found = StandardKeystones.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        return new(ArchetypeChipKind.Keystone, found.Key ?? key, found.Label ?? key, SlotOrGroup: "Keystone", Detail: found.Detail ?? $"Anchor passive tree to {key}.");
    }

    public static ArchetypeChip CreateTimelessChip(string key)
    {
        var found = StandardTimeless.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        return new(ArchetypeChipKind.Timeless, found.Key ?? key, found.Label ?? key, SlotOrGroup: "Timeless", Detail: found.Detail ?? "");
    }

    /// <summary>
    /// Builds the unified searchable catalog for the Archetype Workbench AutoCompleteBox.
    /// When StatCouplingCategory is attached, populates ALL live PoB Ascendancies and Keystones
    /// directly from PoB's passive tree IR (zero static lists!).
    /// </summary>
    public static List<ArchetypeSearchOption> BuildAutoCompleteCatalog(PoBCatalog? catalog, StatCouplingCategory? algebraicCategory = null)
    {
        var list = new List<ArchetypeSearchOption>();

        foreach (var s in StandardScalingAxes)
            list.Add(new ArchetypeSearchOption { Chip = CreateScalingChip(s.Key), SearchDisplay = $"[Scaling] {s.Label}" });
        foreach (var d in StandardDefenseShells)
            list.Add(new ArchetypeSearchOption { Chip = CreateDefenseChip(d.Key), SearchDisplay = $"[Defense] {d.Label}" });
        foreach (var dl in StandardDeliveryLoops)
            list.Add(new ArchetypeSearchOption { Chip = CreateDeliveryChip(dl.Key), SearchDisplay = $"[Delivery] {dl.Label}" });

        if (algebraicCategory is not null)
        {
            var u = algebraicCategory.Universe;
            foreach (var asc in u.GetEntitiesByKind("AscendancyNode")
                .Select(n => n.Group)
                .Where(g => !string.IsNullOrWhiteSpace(g))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(new ArchetypeSearchOption { Chip = CreateAscendancyChip(asc), SearchDisplay = $"[Ascendancy] {asc}" });
            }

            foreach (var ks in u.GetEntitiesByKind("Keystone")
                .GroupBy(k => k.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(k => k.Name, StringComparer.OrdinalIgnoreCase))
            {
                var chip = new ArchetypeChip(ArchetypeChipKind.Keystone, ks.Name, ks.Name, SlotOrGroup: "Keystone",
                    Detail: string.IsNullOrWhiteSpace(ks.RawLine) ? $"Anchor passive tree to {ks.Name}." : ks.RawLine);
                list.Add(new ArchetypeSearchOption { Chip = chip, SearchDisplay = $"[Keystone] {ks.Name}" });
            }
        }
        else
        {
            foreach (var asc in StandardAscendancies)
                list.Add(new ArchetypeSearchOption { Chip = CreateAscendancyChip(asc), SearchDisplay = $"[Ascendancy] {asc}" });
            foreach (var ks in StandardKeystones)
                list.Add(new ArchetypeSearchOption { Chip = CreateKeystoneChip(ks.Key), SearchDisplay = $"[Keystone] {ks.Label}" });
        }

        foreach (var tl in StandardTimeless)
            list.Add(new ArchetypeSearchOption { Chip = CreateTimelessChip(tl.Key), SearchDisplay = $"[Timeless] {tl.Label}" });

        if (catalog is not null)
        {
            foreach (var u in catalog.Uniques
                .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderByDescending(x => x.ListingCount).First())
                .OrderByDescending(x => x.ListingCount)
                .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                var chip = CreateUniqueChip(u);
                string priceTag = u.ChaosPrice > 0 ? $" ({chip.PriceLabel})" : "";
                list.Add(new ArchetypeSearchOption
                {
                    Chip = chip,
                    SearchDisplay = $"[Unique • {chip.SlotOrGroup}] {u.Name}{priceTag}"
                });
            }

            foreach (var sk in catalog.ActiveSkills
                .Where(s => !s.IsMinion)
                .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(new ArchetypeSearchOption
                {
                    Chip = CreateSkillChip(sk),
                    SearchDisplay = $"[Skill • {sk.Archetype}] {sk.Name}"
                });
            }
        }

        return list;
    }

    /// <summary>
    /// Discovers meaningful Archetype Clusters by combining:
    ///   (A) Real proven clusters mined from completed PoB optimization builds, and
    ///   (B) Live PoB catalog bilinear synergy clusters (always populated even before a sweep).
    /// Proven sweep clusters rank first and automatically enrich matching catalog clusters!
    /// </summary>
    public static List<DiscoveredArchetypeCluster> DiscoverClusters(
        PoBCatalog? catalog,
        IReadOnlyList<EvaluatedBuild> provenBuilds,
        double divRate = 150.0,
        StatCouplingCategory? algebraicCategory = null)
    {
        var uniqueByName = catalog?.Uniques
            .GroupBy(u => u.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.ListingCount).First(), StringComparer.OrdinalIgnoreCase)
            ?? new Dictionary<string, UniqueItemInfo>(StringComparer.OrdinalIgnoreCase);

        var clustersById = new Dictionary<string, DiscoveredArchetypeCluster>(StringComparer.OrdinalIgnoreCase);

        // ------------------------------------------------------------------
        // A. MINE REAL PROVEN ARCHETYPE CLUSTERS FROM OPTIMIZATION BUILDS
        // ------------------------------------------------------------------
        if (provenBuilds.Count > 0)
        {
            var groups = new Dictionary<string, List<EvaluatedBuild>>(StringComparer.OrdinalIgnoreCase);

            foreach (var b in provenBuilds.Where(x => x.PoBDps > 10_000))
            {
                string sigKey = ClassifyBuildArchetypeKey(b, uniqueByName);
                if (!groups.TryGetValue(sigKey, out var list))
                {
                    list = new List<EvaluatedBuild>();
                    groups[sigKey] = list;
                }
                list.Add(b);
            }

            foreach (var (sigKey, builds) in groups)
            {
                var ordered = builds.OrderByDescending(b => b.AllRounderScore).ThenByDescending(b => b.PoBDps).ToList();
                var top = ordered[0];
                var seed = BuildSeedFromProvenGroup(sigKey, ordered, uniqueByName);
                if (seed.Chips.Count == 0) continue;

                double coreChaos = seed.PinnedUniques.Sum(u => u.ChaosPrice);
                var cluster = new DiscoveredArchetypeCluster
                {
                    Id = sigKey,
                    Name = seed.Name,
                    Category = InferClusterCategory(seed),
                    SourceBadge = "Proven in Sweep",
                    WhyItWorks = DescribeClusterSynergy(seed, ordered),
                    Chips = seed.Chips,
                    ProvenBuildCount = ordered.Count,
                    BestPoBDps = ordered.Max(b => b.PoBDps),
                    BestValueDpsPerChaos = ordered.Max(b => b.DpsPerChaos),
                    BestEhp = ordered.Max(b => b.EffectiveHealthPool),
                    CoreCostChaos = coreChaos,
                    CoreCostDivines = coreChaos / Math.Max(1.0, divRate),
                    TopSkills = ordered.Select(b => b.SkillName).Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToList()
                };
                clustersById[sigKey] = cluster;
            }
        }

        // ------------------------------------------------------------------
        // B. EMERGENT ALGEBRAIC SYNERGY CLUSTERS (Zero Hardcoded Templates!)
        // ------------------------------------------------------------------
        if (catalog is not null)
        {
            var catalogTemplates = BuildAlgebraicSynergyClusters(catalog, uniqueByName, divRate, algebraicCategory);
            foreach (var catCluster in catalogTemplates)
            {
                if (clustersById.TryGetValue(catCluster.Id, out var existing))
                {
                    // Merge: keep proven sweep numbers & proven top skills, mark as Proven + Synergy!
                    existing.SourceBadge = "Proven + Synergy";
                    if (string.IsNullOrWhiteSpace(existing.WhyItWorks))
                        existing.WhyItWorks = catCluster.WhyItWorks;
                    foreach (var sk in catCluster.TopSkills)
                    {
                        if (existing.TopSkills.Count >= 6) break;
                        if (!existing.TopSkills.Contains(sk, StringComparer.OrdinalIgnoreCase))
                            existing.TopSkills.Add(sk);
                    }
                }
                else
                {
                    clustersById[catCluster.Id] = catCluster;
                }
            }
        }

        return clustersById.Values
            .OrderByDescending(c => c.HasProvenBuilds)
            .ThenByDescending(c => c.BestPoBDps)
            .ThenByDescending(c => c.ProvenBuildCount)
            .ThenBy(c => c.CoreCostChaos)
            .ToList();
    }

    /// <summary>
    /// Computes live companion suggestions (synergistic uniques, companion mechanics, and compatible skills)
    /// for whatever chips the user currently pinned in the Archetype Workbench.
    /// </summary>
    public static ArchetypeCompanionBundle SuggestCompanions(
        ArchetypeSeed seed,
        PoBCatalog? catalog,
        IReadOnlyList<EvaluatedBuild> provenBuilds,
        double divRate = 150.0,
        StatCouplingCategory? algebraicCategory = null)
    {
        var bundle = new ArchetypeCompanionBundle
        {
            EstimatedCoreCostChaos = seed.PinnedUniques.Sum(u => u.ChaosPrice)
        };
        if (catalog is null) return bundle;

        // Emergent categorical companion scores from StatCouplingCategory (zero hardcoded item pairs!)
        var categoricalAffinity = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (algebraicCategory is not null)
        {
            foreach (var pu in seed.PinnedUniques)
            {
                var ent = algebraicCategory.Universe.FindEntity("UniqueItem", pu.Key);
                if (ent is null) continue;
                foreach (var (comp, _, aff) in algebraicCategory.FindComplementaryEntities(ent, topN: 24))
                {
                    if (comp.Kind == "UniqueItem")
                        categoricalAffinity[comp.Name] = categoricalAffinity.GetValueOrDefault(comp.Name) + aff;
                }
            }
            foreach (var ks in seed.AnchorKeystones)
            {
                var ent = algebraicCategory.Universe.FindEntity("Keystone", ks);
                if (ent is null) continue;
                foreach (var (comp, _, aff) in algebraicCategory.FindComplementaryEntities(ent, topN: 24))
                {
                    if (comp.Kind == "UniqueItem")
                        categoricalAffinity[comp.Name] = categoricalAffinity.GetValueOrDefault(comp.Name) + aff;
                }
            }
        }

        var pinnedUniqueNames = new HashSet<string>(seed.PinnedUniques.Select(u => u.Key), StringComparer.OrdinalIgnoreCase);
        var occupiedSlots = new HashSet<string>(seed.PinnedUniques.Select(u => u.SlotOrGroup), StringComparer.OrdinalIgnoreCase);
        bool hasTwoHand = seed.PinnedUniques.Any(u => u.SlotOrGroup.Equals("Weapon 1", StringComparison.OrdinalIgnoreCase) && u.IsTwoHanded);
        bool hasBow = seed.PinnedUniques.Any(u => u.SlotOrGroup.Equals("Weapon 1", StringComparison.OrdinalIgnoreCase) && u.IsBow);

        // 1. Collect active synergy tags from pinned uniques + scaling axes + defense shell + delivery
        var activeTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var uniqueByName = catalog.Uniques
            .GroupBy(u => u.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.ListingCount).First(), StringComparer.OrdinalIgnoreCase);

        foreach (var pu in seed.PinnedUniques)
        {
            if (uniqueByName.TryGetValue(pu.Key, out var uInfo))
                foreach (var t in uInfo.SynergyTags) activeTags.Add(t);
        }

        foreach (var axis in seed.AllScalingAxes)
        {
            foreach (var t in MapAxisToSynergyTags(axis)) activeTags.Add(t);
        }
        if (seed.ForceDefenseProfile.Equals("CI_ES", StringComparison.OrdinalIgnoreCase) || seed.AnchorKeystones.Contains("Chaos Inoculation", StringComparer.OrdinalIgnoreCase))
        {
            activeTags.Add("EsToDmg");
            activeTags.Add("IntStack");
            activeTags.Add("EnergyShield");
        }
        if (seed.DeliveryLoop.Equals("CoC", StringComparison.OrdinalIgnoreCase))
            activeTags.Add("Crit");

        // Co-occurrence counts in proven sweep builds that match any pinned chip!
        var matchingProven = provenBuilds.Where(b => MatchesSeedLoosely(b, seed)).ToList();
        var coOccurUniqueCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var coOccurAscCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var coOccurSkillDps = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        foreach (var b in matchingProven)
        {
            if (!coOccurSkillDps.TryGetValue(b.SkillName, out var prevDps) || b.PoBDps > prevDps)
                coOccurSkillDps[b.SkillName] = b.PoBDps;

            if (b.SolvedTree is not null && !string.IsNullOrWhiteSpace(b.SolvedTree.AscendancyName))
                coOccurAscCount[b.SolvedTree.AscendancyName] = coOccurAscCount.GetValueOrDefault(b.SolvedTree.AscendancyName) + 1;

            foreach (var sl in b.Slots.Where(s => s.Kind == "Unique"))
                coOccurUniqueCount[sl.Name] = coOccurUniqueCount.GetValueOrDefault(sl.Name) + 1;
        }

        // 2. Score companion Uniques (compatible open slots, shared synergy tags, proven co-occurrence, liquid market)
        var scoredUniques = new List<(UniqueItemInfo Item, double Score)>();
        foreach (var u in uniqueByName.Values)
        {
            if (pinnedUniqueNames.Contains(u.Name)) continue;
            if (u.ChaosPrice <= 0 && !u.HasLivePrice) continue;

            string slot = u.Slot.ToPoBSlotName();
            if (slot == "Ring 1" && occupiedSlots.Contains("Ring 1") && occupiedSlots.Contains("Ring 2")) continue;
            if (slot != "Ring 1" && slot != "Weapon 1" && occupiedSlots.Contains(slot)) continue;
            if (slot == "Weapon 1" && occupiedSlots.Contains("Weapon 1") && (u.IsTwoHanded || hasTwoHand || occupiedSlots.Contains("Weapon 2"))) continue;
            if (slot == "Weapon 2" && hasTwoHand && !(hasBow && u.ItemClass.Contains("Quiver", StringComparison.OrdinalIgnoreCase))) continue;

            double score = 0;
            int sharedTags = u.SynergyTags.Count(t => activeTags.Contains(t));
            score += sharedTags * 12.0;

            if (coOccurUniqueCount.TryGetValue(u.Name, out int coCnt))
                score += Math.Min(25.0, coCnt * 6.0);
            if (categoricalAffinity.TryGetValue(u.Name, out double catAff))
                score += Math.Min(32.0, catAff * 1.1);

            // Mod-line lexical synergy for special mechanics (ColdConv, Poison, Impale, CoC, Totem, Brand)
            score += ScoreModLineSynergy(u, seed);

            if (score <= 0.1) continue;

            // Liquidity & value tie-breaker
            if (u.ListingCount >= 10) score += 2.5;
            else if (u.ListingCount >= 3) score += 1.0;
            if (u.ChaosPrice is >= 5 and <= 1500) score += 1.5;

            scoredUniques.Add((u, score));
        }

        bundle.CompanionUniques = scoredUniques
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Item.ChaosPrice)
            .Take(10)
            .Select(x => CreateUniqueChip(x.Item))
            .ToList();

        // 3. Companion Mechanics (Ascendancy, Defense Shell, Keystone, Delivery, Timeless)
        var mech = new List<ArchetypeChip>();
        void AddMech(ArchetypeChip chip)
        {
            if (seed.Chips.Any(c => c.Kind == chip.Kind && c.Key.Equals(chip.Key, StringComparison.OrdinalIgnoreCase)))
                return;
            if (mech.Any(c => c.Kind == chip.Kind && c.Key.Equals(chip.Key, StringComparison.OrdinalIgnoreCase)))
                return;
            mech.Add(chip);
        }

        // Suggest best Ascendancies for the current seed
        foreach (var asc in SuggestAscendanciesForSeed(seed, coOccurAscCount).Take(2))
            AddMech(CreateAscendancyChip(asc));

        // Suggest Defense Shell / Keystone / Timeless based on scaling axis & uniques
        if (activeTags.Contains("EsToDmg") || seed.ScalingAxis.Equals("EsToDmg", StringComparison.OrdinalIgnoreCase)
            || seed.ScalingAxis.Equals("Int", StringComparison.OrdinalIgnoreCase))
        {
            AddMech(CreateDefenseChip("CI_ES"));
            AddMech(CreateKeystoneChip("Chaos Inoculation"));
        }
        else if (seed.ScalingAxis.Equals("ArmourStack", StringComparison.OrdinalIgnoreCase))
        {
            AddMech(CreateDefenseChip("Armour"));
            AddMech(CreateKeystoneChip("Iron Reflexes"));
        }
        else if (seed.ScalingAxis.Equals("PowerCharge", StringComparison.OrdinalIgnoreCase) || activeTags.Contains("PowerCharge"))
        {
            AddMech(CreateTimelessChip("Dominus"));
            AddMech(CreateDefenseChip("EvasionES"));
        }
        else if (seed.ScalingAxis.Equals("Mana", StringComparison.OrdinalIgnoreCase))
        {
            AddMech(CreateKeystoneChip("Mind Over Matter"));
            AddMech(CreateDefenseChip("ArmourES"));
        }
        else
        {
            if (string.IsNullOrWhiteSpace(seed.ForceDefenseProfile))
                AddMech(CreateDefenseChip("EvasionES"));
            AddMech(CreateTimelessChip("Xibaqua"));
        }

        if (string.IsNullOrWhiteSpace(seed.DeliveryLoop))
            AddMech(CreateDeliveryChip("OneButton"));

        bundle.CompanionMechanics = mech.Take(6).ToList();

        // 4. Compatible Skills ranked by seed synergy + proven PoB DPS!
        var compatibleSkills = catalog.ActiveSkills
            .Where(s => !s.IsMinion && IsSkillCompatibleWithSeed(s, seed, uniqueByName))
            .Select(s =>
            {
                double sc = ScoreSkillForSeed(s, seed, uniqueByName);
                if (coOccurSkillDps.TryGetValue(s.Name, out double pDps) && pDps > 0)
                    sc += Math.Log10(Math.Max(10_000.0, pDps)) * 4.5;
                return (Skill: s, Score: sc);
            })
            .OrderByDescending(x => x.Score)
            .Take(12)
            .Select(x => CreateSkillChip(x.Skill))
            .ToList();

        bundle.CompatibleSkills = compatibleSkills;

        bundle.SynergyNarrative = seed.IsEmpty
            ? "Pick a build core on the left, or pin any Unique, Keystone, Ascendancy, or Skill above."
            : $"Plan pins {seed.Chips.Count} piece{(seed.Chips.Count == 1 ? "" : "s")} ({seed.SummaryLine}). "
              + (string.IsNullOrWhiteSpace(seed.PinnedSkillName)
                  ? $"Drafter will evaluate the top compatible skills ({compatibleSkills.Count} matched) and fill open gear, supports, and passive tree around your core."
                  : $"Drafter will focus on building {seed.PinnedSkillName} around these pinned pieces.");

        return bundle;
    }

    /// <summary>
    /// Filters &amp; prioritizes active skills for guided ArchetypeSeed optimization inside SlotOptimizerEngine.
    /// </summary>
    public static List<ActiveSkillInfo> SelectSkillsForSeed(
        PoBCatalog catalog,
        ArchetypeSeed seed,
        int maxSkills)
    {
        if (!string.IsNullOrWhiteSpace(seed.PinnedSkillName))
        {
            var exact = catalog.ActiveSkills
                .Where(s => s.Name.Equals(seed.PinnedSkillName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (exact.Count > 0) return exact;
        }

        var uniqueByName = catalog.Uniques
            .GroupBy(u => u.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.ListingCount).First(), StringComparer.OrdinalIgnoreCase);

        // Guided Archetype sweep focuses deeply on the top compatible skills (including Minions!)
        int cap = Math.Min(Math.Max(1, maxSkills), 36);
        return catalog.ActiveSkills
            .Where(s => IsSkillCompatibleWithSeed(s, seed, uniqueByName))
            .OrderByDescending(s => ScoreSkillForSeed(s, seed, uniqueByName))
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .Take(cap)
            .ToList();
    }

    public static bool IsSkillCompatibleWithSeed(
        ActiveSkillInfo skill,
        ArchetypeSeed seed,
        IReadOnlyDictionary<string, UniqueItemInfo> uniqueByName)
    {
        if (!string.IsNullOrWhiteSpace(seed.PinnedSkillName))
            return skill.Name.Equals(seed.PinnedSkillName, StringComparison.OrdinalIgnoreCase);

        // Delivery loop compatibility
        if (seed.DeliveryLoop.Equals("CoC", StringComparison.OrdinalIgnoreCase) && (!skill.IsSpell || skill.IsDoT))
            return false;
        if (seed.DeliveryLoop.Equals("ArcanistBrand", StringComparison.OrdinalIgnoreCase) && !skill.IsSpell)
            return false;
        if (seed.DeliveryLoop.Equals("SpellTotem", StringComparison.OrdinalIgnoreCase) && !skill.IsSpell)
            return false;

        // Scaling axis compatibility
        if (seed.ScalingAxis.Equals("EsToDmg", StringComparison.OrdinalIgnoreCase) && !skill.IsAttack)
            return false;
        if (seed.ScalingAxis.Equals("ArmourStack", StringComparison.OrdinalIgnoreCase) && !skill.IsAttack)
            return false;
        if (seed.ScalingAxis.Equals("Mana", StringComparison.OrdinalIgnoreCase) && !skill.IsSpell)
            return false;
        if (seed.ScalingAxis.Equals("Impale", StringComparison.OrdinalIgnoreCase) && !skill.IsAttack)
            return false;
        if (seed.ScalingAxis.Equals("PowerCharge", StringComparison.OrdinalIgnoreCase) && skill.IsDoT)
            return false;

        // Pinned Weapon 1 compatibility for Attacks!
        var pinnedW1 = seed.PinnedUniques.FirstOrDefault(u => u.SlotOrGroup.Equals("Weapon 1", StringComparison.OrdinalIgnoreCase));
        if (pinnedW1 is not null && uniqueByName.TryGetValue(pinnedW1.Key, out var w1Info))
        {
            if (skill.IsAttack && skill.AllowedWeaponTypes.Count > 0)
            {
                bool ok = skill.AllowedWeaponTypes.Any(wt =>
                    w1Info.ItemClass.Contains(wt, StringComparison.OrdinalIgnoreCase)
                    || wt.Contains(w1Info.ItemClass, StringComparison.OrdinalIgnoreCase));
                if (!ok) return false;
            }
            // Bow unique in Weapon 1 should strongly prefer Bow attacks (not random melee skills)
            if (w1Info.ItemClass.Contains("Bow", StringComparison.OrdinalIgnoreCase) && skill.IsAttack && !skill.AllowedWeaponTypes.Any(w => w.Contains("Bow", StringComparison.OrdinalIgnoreCase)))
                return false;
        }

        // Pinned Quiver requires Bow attack
        if (seed.PinnedUniques.Any(u => u.IsQuiver) && (!skill.IsAttack || !skill.AllowedWeaponTypes.Any(w => w.Contains("Bow", StringComparison.OrdinalIgnoreCase))))
            return false;

        return true;
    }

    private static double ScoreSkillForSeed(
        ActiveSkillInfo skill,
        ArchetypeSeed seed,
        IReadOnlyDictionary<string, UniqueItemInfo> uniqueByName)
    {
        double score = 10.0;
        var tags = new HashSet<string>(skill.Tags, StringComparer.OrdinalIgnoreCase);

        // Scaling axis affinity
        switch (seed.ScalingAxis)
        {
            case "PowerCharge":
                if (skill.IsSpell && !skill.IsDoT) score += 18;
                else if (skill.IsAttack && !skill.IsDoT) score += 12;
                if (tags.Contains("Lightning") || tags.Contains("Cold")) score += 5;
                break;
            case "EsToDmg":
                if (skill.IsAttack && !skill.IsDoT) score += 22;
                if (tags.Contains("Projectile") || tags.Contains("Strike") || tags.Contains("Slam")) score += 8;
                break;
            case "ColdConv":
                if (tags.Contains("Physical") || tags.Contains("Cold")) score += 18;
                if (!skill.IsDoT) score += 6;
                break;
            case "Omni":
                if (tags.Contains("Fire") || tags.Contains("Cold") || tags.Contains("Lightning")) score += 20;
                if (skill.IsProjectile) score += 6;
                break;
            case "ArmourStack":
                if (skill.IsAttack && skill.IsMelee) score += 22;
                if (tags.Contains("Lightning")) score += 8;
                break;
            case "Int":
                if (tags.Contains("Lightning") || skill.IsSpell) score += 14;
                if (skill.IsAttack && skill.IsProjectile) score += 8;
                break;
            case "Str":
                if (skill.IsAttack && skill.IsMelee) score += 18;
                if (tags.Contains("Fire") || tags.Contains("Slam")) score += 6;
                break;
            case "Dex":
                if (skill.IsAttack && skill.IsProjectile) score += 20;
                if (tags.Contains("Cold") || tags.Contains("Bow")) score += 6;
                break;
            case "Mana":
                if (skill.IsSpell && !skill.IsDoT) score += 20;
                if (tags.Contains("Lightning") || tags.Contains("Area")) score += 6;
                break;
            case "Poison":
                if (tags.Contains("Chaos") || tags.Contains("Physical")) score += 16;
                if (skill.IsProjectile || skill.IsAttack) score += 8;
                break;
            case "Impale":
                if (skill.IsAttack && tags.Contains("Physical") && !skill.IsDoT) score += 22;
                break;
        }

        // Delivery loop affinity
        if (seed.DeliveryLoop == "CoC" && skill.IsSpell && !skill.IsDoT && (skill.IsProjectile || skill.IsArea))
            score += 18;
        else if (seed.DeliveryLoop == "ArcanistBrand" && skill.IsSpell && !skill.IsDoT)
            score += 16;
        else if (seed.DeliveryLoop == "SpellTotem" && skill.IsSpell)
            score += 14;

        // Pinned unique weapon/mod affinity
        foreach (var pu in seed.PinnedUniques)
        {
            if (!uniqueByName.TryGetValue(pu.Key, out var u)) continue;
            if (u.Slot == GearSlot.Weapon1 && skill.IsAttack && skill.AllowedWeaponTypes.Any(wt => u.ItemClass.Contains(wt, StringComparison.OrdinalIgnoreCase)))
                score += 16;
            if (u.ModLines.Any(m => m.Contains("Spell Damage", StringComparison.OrdinalIgnoreCase)) && skill.IsSpell)
                score += 10;
            if (u.ModLines.Any(m => m.Contains("Attack", StringComparison.OrdinalIgnoreCase)) && skill.IsAttack)
                score += 10;
            if (u.ModLines.Any(m => m.Contains("Cold", StringComparison.OrdinalIgnoreCase)) && (tags.Contains("Cold") || tags.Contains("Physical")))
                score += 6;
            if (u.ModLines.Any(m => m.Contains("Lightning", StringComparison.OrdinalIgnoreCase)) && tags.Contains("Lightning"))
                score += 6;
            if (u.ModLines.Any(m => m.Contains("Fire", StringComparison.OrdinalIgnoreCase)) && tags.Contains("Fire"))
                score += 6;
            if (u.ModLines.Any(m => m.Contains("Poison", StringComparison.OrdinalIgnoreCase) || m.Contains("Chaos", StringComparison.OrdinalIgnoreCase)) && (tags.Contains("Chaos") || tags.Contains("Physical")))
                score += 6;
        }

        // Prefer clear-friendly hit/proj/area skills over obscure utility skills
        if (skill.IsProjectile || skill.IsArea) score += 4;
        if (skill.Name.Contains("Vaal ", StringComparison.OrdinalIgnoreCase)) score -= 8;
        return score;
    }

    private static string ClassifyBuildArchetypeKey(EvaluatedBuild b, IReadOnlyDictionary<string, UniqueItemInfo> uniqueByName)
    {
        string axis = b.SolvedTree?.ScalingAxis ?? "";
        string def = b.SolvedTree?.DefenseProfile ?? "";
        string combo = b.ComboLabel ?? "";

        if (combo.Contains("CoC", StringComparison.OrdinalIgnoreCase)) return "delivery:CoC";
        if (combo.Contains("Arcanist Brand", StringComparison.OrdinalIgnoreCase)) return "delivery:ArcanistBrand";
        if (combo.Contains("Totem", StringComparison.OrdinalIgnoreCase)) return "delivery:SpellTotem";
        if (axis.Equals("EsToDmg", StringComparison.OrdinalIgnoreCase) || (def == "CI_ES" && b.Slots.Any(s => s.Name.Equals("Ephemeral Edge", StringComparison.OrdinalIgnoreCase))))
            return "axis:EsToDmg";
        if (axis.Equals("PowerCharge", StringComparison.OrdinalIgnoreCase)
            || b.Slots.Any(s => s.Kind == "Unique" && uniqueByName.TryGetValue(s.Name, out var u) && u.SynergyTags.Contains("PowerCharge", StringComparer.OrdinalIgnoreCase)))
            return "axis:PowerCharge";
        if (axis.Equals("ArmourStack", StringComparison.OrdinalIgnoreCase)) return "axis:ArmourStack";
        if (axis.Equals("Omni", StringComparison.OrdinalIgnoreCase)) return "axis:Omni";
        if (axis.Equals("Int", StringComparison.OrdinalIgnoreCase)) return "axis:Int";
        if (axis.Equals("Str", StringComparison.OrdinalIgnoreCase)) return "axis:Str";
        if (axis.Equals("Dex", StringComparison.OrdinalIgnoreCase)) return "axis:Dex";
        if (axis.Equals("Mana", StringComparison.OrdinalIgnoreCase)) return "axis:Mana";
        if (def.Equals("CI_ES", StringComparison.OrdinalIgnoreCase)) return "def:CI_ES";

        // Group by signature build-around unique if present across builds!
        var topUnique = b.Slots
            .Where(s => s.Kind == "Unique")
            .OrderByDescending(s => s.MarginalDpsGainPct)
            .FirstOrDefault();
        if (topUnique is not null && uniqueByName.TryGetValue(topUnique.Name, out var uInfo))
        {
            if (uInfo.Name.Equals("Hrimsorrow", StringComparison.OrdinalIgnoreCase) || uInfo.Name.Equals("Heatshiver", StringComparison.OrdinalIgnoreCase))
                return "axis:ColdConv";
            if (uInfo.Name.Equals("Yoke of Suffering", StringComparison.OrdinalIgnoreCase) || uInfo.Name.Equals("Rakiata's Dance", StringComparison.OrdinalIgnoreCase))
                return "axis:TriEleTrinity";
            if (uInfo.Name.Equals("Paradoxica", StringComparison.OrdinalIgnoreCase))
                return "axis:Impale";
            if (uInfo.SynergyTags.Contains("Poison", StringComparer.OrdinalIgnoreCase) || uInfo.Name.Equals("Ming's Heart", StringComparison.OrdinalIgnoreCase))
                return "axis:Poison";
            return $"unique:{uInfo.Name}";
        }

        string asc = b.SolvedTree?.AscendancyName ?? b.Archetype;
        return $"shell:{def}:{asc}";
    }

    private static ArchetypeSeed BuildSeedFromProvenGroup(
        string sigKey,
        List<EvaluatedBuild> orderedBuilds,
        IReadOnlyDictionary<string, UniqueItemInfo> uniqueByName)
    {
        var seed = new ArchetypeSeed();
        var top = orderedBuilds[0];

        // Most common ascendancy & defense shell in this proven cluster
        string topAsc = orderedBuilds
            .Select(b => b.SolvedTree?.AscendancyName ?? "")
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .GroupBy(s => s, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault() ?? "";

        string topDef = orderedBuilds
            .Select(b => b.SolvedTree?.DefenseProfile ?? "")
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .GroupBy(s => s, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault() ?? "";

        // Top 1-2 co-occurring uniques across this cluster
        var frequentUniques = orderedBuilds
            .SelectMany(b => b.Slots.Where(s => s.Kind == "Unique").Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase))
            .GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .ThenByDescending(g => orderedBuilds.Where(b => b.Slots.Any(s => s.Name.Equals(g.Key, StringComparison.OrdinalIgnoreCase))).Max(b => b.PoBDps))
            .Select(g => g.Key)
            .Where(n => uniqueByName.ContainsKey(n))
            .Take(2)
            .ToList();

        if (sigKey == "delivery:CoC")
        {
            seed.Name = "Cyclone Cast-on-Crit Trigger";
            seed.TryAddChip(CreateDeliveryChip("CoC"));
        }
        else if (sigKey == "delivery:ArcanistBrand")
        {
            seed.Name = "Arcanist Brand + Automation Recall";
            seed.TryAddChip(CreateDeliveryChip("ArcanistBrand"));
        }
        else if (sigKey == "delivery:SpellTotem")
        {
            seed.Name = "Spell Totem Caster";
            seed.TryAddChip(CreateDeliveryChip("SpellTotem"));
        }
        else if (sigKey == "axis:EsToDmg")
        {
            seed.Name = "CI Energy Shield-to-Damage";
            seed.TryAddChip(CreateScalingChip("EsToDmg"));
            seed.TryAddChip(CreateDefenseChip("CI_ES"));
            seed.TryAddChip(CreateKeystoneChip("Chaos Inoculation"));
        }
        else if (sigKey == "axis:PowerCharge")
        {
            seed.Name = "Power Charge Stacker";
            seed.TryAddChip(CreateScalingChip("PowerCharge"));
        }
        else if (sigKey == "axis:ArmourStack")
        {
            seed.Name = "Armour Stacker";
            seed.TryAddChip(CreateScalingChip("ArmourStack"));
            seed.TryAddChip(CreateDefenseChip("Armour"));
            seed.TryAddChip(CreateKeystoneChip("Iron Reflexes"));
        }
        else if (sigKey == "axis:Omni")
        {
            seed.Name = "Crystallised Omniscience";
            seed.TryAddChip(CreateScalingChip("Omni"));
        }
        else if (sigKey == "axis:ColdConv")
        {
            seed.Name = "Cold Conversion & Freeze/Heatshiver";
            seed.TryAddChip(CreateScalingChip("ColdConv"));
        }
        else if (sigKey == "axis:TriEleTrinity")
        {
            seed.Name = "Tri-Elemental Trinity & Ailments";
            seed.TryAddChip(CreateScalingChip("Omni"));
        }
        else if (sigKey == "axis:Poison")
        {
            seed.Name = "Poison & Chaos DoT";
            seed.TryAddChip(CreateScalingChip("Poison"));
        }
        else if (sigKey == "axis:Impale")
        {
            seed.Name = "Pure Physical Impale";
            seed.TryAddChip(CreateScalingChip("Impale"));
        }
        else if (sigKey == "def:CI_ES")
        {
            seed.Name = $"Chaos Inoculation {topAsc}";
            seed.TryAddChip(CreateDefenseChip("CI_ES"));
            seed.TryAddChip(CreateKeystoneChip("Chaos Inoculation"));
        }
        else if (sigKey.StartsWith("unique:", StringComparison.OrdinalIgnoreCase))
        {
            string uName = sigKey["unique:".Length..];
            seed.Name = $"{uName} Core";
            if (uniqueByName.TryGetValue(uName, out var uObj))
                seed.TryAddChip(CreateUniqueChip(uObj));
        }
        else
        {
            string niceDef = FormatDefenseDisplayName(topDef);
            seed.Name = $"{topAsc} {niceDef}".Trim();
        }

        foreach (var uName in frequentUniques)
        {
            if (uniqueByName.TryGetValue(uName, out var uObj))
                seed.TryAddChip(CreateUniqueChip(uObj));
        }

        if (!string.IsNullOrWhiteSpace(topDef) && string.IsNullOrWhiteSpace(seed.ForceDefenseProfile))
            seed.TryAddChip(CreateDefenseChip(topDef));

        if (!string.IsNullOrWhiteSpace(topAsc))
            seed.TryAddChip(CreateAscendancyChip(topAsc));

        // Carry over dominant keystone if not already present
        var topKs = orderedBuilds
            .Where(b => b.SolvedTree is not null)
            .SelectMany(b => b.SolvedTree!.AllocatedKeystones)
            .GroupBy(k => k, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .FirstOrDefault();
        if (topKs is not null && topKs.Count() >= Math.Max(1, orderedBuilds.Count / 2))
            seed.TryAddChip(CreateKeystoneChip(topKs.Key));

        return seed;
    }

    /// <summary>
    /// Discovers build synergy clusters purely from PoB's StatCouplingCategory (or live catalog SynergyTags
    /// when offline) — ZERO hardcoded unique item names, ascendancy names, or build templates!
    /// </summary>
    private static List<DiscoveredArchetypeCluster> BuildAlgebraicSynergyClusters(
        PoBCatalog catalog,
        IReadOnlyDictionary<string, UniqueItemInfo> uniqueByName,
        double divRate,
        StatCouplingCategory? algebraicCategory)
    {
        var result = new List<DiscoveredArchetypeCluster>();

        if (algebraicCategory is not null)
        {
            foreach (var cl in algebraicCategory.DiscoverScalingClusters(maxClusters: 16))
            {
                string bridgeLabel = HumanizeStatName(cl.BridgeObject);
                string targetLabel = HumanizeStatName(cl.TargetObject);
                var seed = new ArchetypeSeed { Name = $"{bridgeLabel} Scaling" };
                int addedUniques = 0;
                foreach (var sc in cl.Scalers)
                {
                    if (addedUniques >= 2) break;
                    if (sc.Entity.Kind == "UniqueItem" && uniqueByName.TryGetValue(sc.Entity.Name, out var u))
                    {
                        if (seed.TryAddChip(CreateUniqueChip(u)).Changed)
                            addedUniques++;
                    }
                }
                foreach (var prod in cl.TopProducers)
                {
                    if (addedUniques >= 3) break;
                    if (prod.Kind == "UniqueItem" && uniqueByName.TryGetValue(prod.Name, out var u))
                    {
                        if (seed.TryAddChip(CreateUniqueChip(u)).Changed)
                            addedUniques++;
                    }
                }
                if (seed.Chips.Count == 0) continue;

                double coreChaos = seed.PinnedUniques.Sum(u => u.ChaosPrice);
                var topSkills = SelectSkillsForSeed(catalog, seed, 6).Select(s => s.Name).ToList();
                string id = cl.BridgeObject.Equals("EnergyShield", StringComparison.OrdinalIgnoreCase)
                    ? "axis:EsToDmg"
                    : $"axis:{cl.BridgeObject}";
                result.Add(new DiscoveredArchetypeCluster
                {
                    Id = id,
                    Name = seed.Name,
                    Category = "Item Synergy",
                    SourceBadge = "Synergy Core",
                    WhyItWorks = $"Scales {targetLabel} from {bridgeLabel} across {cl.Scalers.Count} uniques and passives.",
                    Chips = seed.Chips,
                    CoreCostChaos = coreChaos,
                    CoreCostDivines = coreChaos / Math.Max(1.0, divRate),
                    TopSkills = topSkills
                });
            }
            return result;
        }

        // Offline fallback when no StatCouplingCategory is provided: group strictly by catalog SynergyTags (zero hardcoded item names!)
        var byTag = uniqueByName.Values
            .SelectMany(u => u.SynergyTags.Select(t => (Tag: t, Unique: u)))
            .GroupBy(x => x.Tag, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() >= 2)
            .OrderByDescending(g => g.Count())
            .Take(32);

        foreach (var grp in byTag)
        {
            string niceTag = HumanizeStatName(grp.Key);
            var seed = new ArchetypeSeed { Name = $"{niceTag} Core" };
            int added = 0;
            foreach (var u in grp.Select(x => x.Unique)
                .OrderByDescending(u => u.ListingCount)
                .ThenBy(u => u.ChaosPrice))
            {
                if (added >= 2) break;
                if (seed.TryAddChip(CreateUniqueChip(u)).Changed)
                    added++;
            }
            if (seed.Chips.Count == 0) continue;
            double coreChaos = seed.PinnedUniques.Sum(u => u.ChaosPrice);
            result.Add(new DiscoveredArchetypeCluster
            {
                Id = $"axis:{grp.Key}",
                Name = seed.Name,
                Category = "Item Synergy",
                SourceBadge = "Synergy Core",
                WhyItWorks = $"Shared {niceTag} synergy across {grp.Count()} uniques.",
                Chips = seed.Chips,
                CoreCostChaos = coreChaos,
                CoreCostDivines = coreChaos / Math.Max(1.0, divRate),
                TopSkills = SelectSkillsForSeed(catalog, seed, 6).Select(s => s.Name).ToList()
            });
        }

        return result;
    }

    private static IEnumerable<string> MapAxisToSynergyTags(string axis) => axis switch
    {
        "PowerCharge" => ["PowerCharge", "Crit"],
        "EsToDmg" => ["EsToDmg", "IntStack"],
        "ArmourStack" => ["ArmourStack"],
        "Omni" => ["OmniStack"],
        "Int" => ["IntStack", "EsToDmg"],
        "Str" => ["StrStack"],
        "Dex" => ["DexStack"],
        "Mana" => ["ManaStack"],
        "Poison" => ["Poison", "Chaos"],
        "ColdConv" => ["Cold", "Conversion"],
        "Impale" => ["Impale", "Phys"],
        _ => []
    };

    private static double ScoreModLineSynergy(UniqueItemInfo u, ArchetypeSeed seed)
    {
        double sc = 0;
        if (seed.ScalingAxis.Equals("ColdConv", StringComparison.OrdinalIgnoreCase))
        {
            if (u.ModLines.Any(m => m.Contains("Converted to Cold", StringComparison.OrdinalIgnoreCase)
                || m.Contains("Cold Damage", StringComparison.OrdinalIgnoreCase)
                || m.Contains("Frozen", StringComparison.OrdinalIgnoreCase)))
                sc += 8.0;
        }
        else if (seed.ScalingAxis.Equals("Poison", StringComparison.OrdinalIgnoreCase))
        {
            if (u.ModLines.Any(m => m.Contains("Poison", StringComparison.OrdinalIgnoreCase)
                || m.Contains("Chaos Damage", StringComparison.OrdinalIgnoreCase)
                || m.Contains("Withered", StringComparison.OrdinalIgnoreCase)))
                sc += 8.0;
        }
        else if (seed.ScalingAxis.Equals("Impale", StringComparison.OrdinalIgnoreCase))
        {
            if (u.ModLines.Any(m => m.Contains("Impale", StringComparison.OrdinalIgnoreCase)
                || m.Contains("Double Damage", StringComparison.OrdinalIgnoreCase)
                || m.Contains("Physical Damage", StringComparison.OrdinalIgnoreCase)))
                sc += 8.0;
        }
        else if (seed.ForceDefenseProfile.Equals("CI_ES", StringComparison.OrdinalIgnoreCase))
        {
            if (u.ModLines.Any(m => m.Contains("Energy Shield", StringComparison.OrdinalIgnoreCase)))
                sc += 6.0;
        }
        else if (seed.DeliveryLoop.Equals("CoC", StringComparison.OrdinalIgnoreCase))
        {
            if (u.ModLines.Any(m => m.Contains("Critical Strike", StringComparison.OrdinalIgnoreCase)
                || m.Contains("Cooldown Recovery", StringComparison.OrdinalIgnoreCase)))
                sc += 7.0;
        }
        else if (seed.DeliveryLoop.Equals("SpellTotem", StringComparison.OrdinalIgnoreCase))
        {
            if (u.ModLines.Any(m => m.Contains("Totem", StringComparison.OrdinalIgnoreCase)))
                sc += 10.0;
        }
        return sc;
    }

    private static IEnumerable<string> SuggestAscendanciesForSeed(ArchetypeSeed seed, Dictionary<string, int> provenCounts)
    {
        var list = new List<string>();
        foreach (var kv in provenCounts.OrderByDescending(x => x.Value))
            list.Add(kv.Key);

        if (seed.ForceDefenseProfile == "CI_ES" || seed.ScalingAxis is "EsToDmg" or "Int")
            list.AddRange(["Trickster", "Occultist"]);
        if (seed.ScalingAxis == "PowerCharge")
            list.AddRange(["Occultist", "Assassin", "Hierophant"]);
        if (seed.ScalingAxis == "ArmourStack")
            list.AddRange(["Champion", "Juggernaut"]);
        if (seed.ScalingAxis == "Mana" || seed.DeliveryLoop is "SpellTotem" or "ArcanistBrand")
            list.AddRange(["Hierophant", "Inquisitor"]);
        if (seed.ScalingAxis == "Poison")
            list.AddRange(["Pathfinder", "Assassin", "Occultist"]);
        if (seed.ScalingAxis == "Impale")
            list.AddRange(["Slayer", "Champion"]);
        if (seed.DeliveryLoop == "CoC")
            list.AddRange(["Assassin", "Occultist", "Inquisitor"]);
        list.AddRange(["Deadeye", "Trickster", "Elementalist"]);

        return list.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static bool MatchesSeedLoosely(EvaluatedBuild b, ArchetypeSeed seed)
    {
        if (seed.IsEmpty) return true;
        if (!string.IsNullOrWhiteSpace(seed.PinnedSkillName) && b.SkillName.Equals(seed.PinnedSkillName, StringComparison.OrdinalIgnoreCase))
            return true;
        if (!string.IsNullOrWhiteSpace(seed.PreferredAscendancy)
            && b.SolvedTree?.AscendancyName.Equals(seed.PreferredAscendancy, StringComparison.OrdinalIgnoreCase) == true)
            return true;
        if (!string.IsNullOrWhiteSpace(seed.ScalingAxis)
            && b.SolvedTree?.ScalingAxis.Equals(seed.ScalingAxis, StringComparison.OrdinalIgnoreCase) == true)
            return true;
        if (!string.IsNullOrWhiteSpace(seed.ForceDefenseProfile)
            && b.SolvedTree?.DefenseProfile.Equals(seed.ForceDefenseProfile, StringComparison.OrdinalIgnoreCase) == true)
            return true;
        foreach (var pu in seed.PinnedUniques)
        {
            if (b.Slots.Any(s => s.Kind == "Unique" && s.Name.Equals(pu.Key, StringComparison.OrdinalIgnoreCase)))
                return true;
        }
        return false;
    }

    private static string InferClusterCategory(ArchetypeSeed seed)
    {
        if (!string.IsNullOrWhiteSpace(seed.DeliveryLoop)) return "Trigger / Totem";
        if (!string.IsNullOrWhiteSpace(seed.ScalingAxis)) return "Stat Scaling";
        if (seed.ForceDefenseProfile == "CI_ES") return "Defense";
        return "Top Build";
    }

    private static string FormatDefenseDisplayName(string def) => def switch
    {
        "EvasionES" => "Eva/ES",
        "ArmourES" => "Armour/ES",
        "CI_ES" => "CI",
        "MaxBlock" => "Max Block",
        _ => def
    };

    private static string HumanizeStatName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string s = raw.StartsWith("Have", StringComparison.Ordinal) && raw.Length > 4 && char.IsUpper(raw[4])
            ? raw[4..]
            : raw;
        var sb = new System.Text.StringBuilder(s.Length + 6);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (i > 0 && char.IsUpper(c) && char.IsLower(s[i - 1]))
                sb.Append(' ');
            sb.Append(c == '_' ? ' ' : c);
        }
        return sb.ToString().Trim();
    }

    private static string DescribeClusterSynergy(ArchetypeSeed seed, List<EvaluatedBuild> builds)
    {
        var top = builds[0];
        var parts = new List<string>();
        if (seed.PinnedUniques.Count > 0)
            parts.Add($"Core uniques: {string.Join(" + ", seed.PinnedUniques.Select(u => u.DisplayLabel))}");
        if (!string.IsNullOrWhiteSpace(seed.ScalingAxis))
            parts.Add($"scales via {seed.ScalingAxis}");
        if (!string.IsNullOrWhiteSpace(seed.ForceDefenseProfile))
            parts.Add($"{seed.ForceDefenseProfile} defense shell");
        if (!string.IsNullOrWhiteSpace(seed.DeliveryLoop))
            parts.Add($"{seed.DeliveryLoop} execution loop");
        parts.Add($"led by {top.SkillDisplayName} ({top.DpsCompact} PoB DPS)");
        return string.Join(" • ", parts);
    }
}
