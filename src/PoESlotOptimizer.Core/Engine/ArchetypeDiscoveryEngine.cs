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
        ("ArcanistBrand", "Arcanist Brand + Auto Recall", "3-hop Automation → Brand Recall → Arcanist Brand trigger loop (high burst, mobile)."),
        ("SpellTotem", "Spell Totem Proxy", "Offloads stationary/channelling spells onto multiple totems for safe clear & bossing."),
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
    /// </summary>
    public static List<ArchetypeSearchOption> BuildAutoCompleteCatalog(PoBCatalog? catalog)
    {
        var list = new List<ArchetypeSearchOption>();

        foreach (var s in StandardScalingAxes)
            list.Add(new ArchetypeSearchOption { Chip = CreateScalingChip(s.Key), SearchDisplay = $"[Scaling] {s.Label}" });
        foreach (var d in StandardDefenseShells)
            list.Add(new ArchetypeSearchOption { Chip = CreateDefenseChip(d.Key), SearchDisplay = $"[Defense] {d.Label}" });
        foreach (var dl in StandardDeliveryLoops)
            list.Add(new ArchetypeSearchOption { Chip = CreateDeliveryChip(dl.Key), SearchDisplay = $"[Delivery] {dl.Label}" });
        foreach (var asc in StandardAscendancies)
            list.Add(new ArchetypeSearchOption { Chip = CreateAscendancyChip(asc), SearchDisplay = $"[Ascendancy] {asc}" });
        foreach (var ks in StandardKeystones)
            list.Add(new ArchetypeSearchOption { Chip = CreateKeystoneChip(ks.Key), SearchDisplay = $"[Keystone] {ks.Label}" });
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
        double divRate = 150.0)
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
        // B. MINE LIVE PoB CATALOG BILINEAR SYNERGY CLUSTERS
        // ------------------------------------------------------------------
        if (catalog is not null)
        {
            var catalogTemplates = BuildCatalogBilinearClusters(catalog, uniqueByName, divRate);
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
        double divRate = 150.0)
    {
        var bundle = new ArchetypeCompanionBundle
        {
            EstimatedCoreCostChaos = seed.PinnedUniques.Sum(u => u.ChaosPrice)
        };
        if (catalog is null) return bundle;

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
            ? "Pick a discovered cluster on the left — or type any Unique, Keystone, Ascendancy, Scaling Axis, or Skill above to assemble your own archetype seed."
            : $"Seed locks {seed.Chips.Count} constraint{(seed.Chips.Count == 1 ? "" : "s")} ({seed.SummaryLine}). "
              + (string.IsNullOrWhiteSpace(seed.PinnedSkillName)
                  ? $"Optimizer will evaluate the top compatible skills ({compatibleSkills.Count} matched) and fill open gear, supports, and passive tree around your core."
                  : $"Optimizer will dedicate its full PoB budget to drafting {seed.PinnedSkillName} around this exact archetype.");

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

        // Guided Archetype sweep focuses deeply on the top compatible skills (up to 36 unless user explicitly lowered MaxSkills)
        int cap = Math.Min(Math.Max(1, maxSkills), 36);
        return catalog.ActiveSkills
            .Where(s => !s.IsMinion && IsSkillCompatibleWithSeed(s, seed, uniqueByName))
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
            seed.Name = "Spell Totem Proxy Caster";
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
            seed.Name = $"{topAsc} {topDef} Core".Trim();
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

    private static List<DiscoveredArchetypeCluster> BuildCatalogBilinearClusters(
        PoBCatalog catalog,
        IReadOnlyDictionary<string, UniqueItemInfo> uniqueByName,
        double divRate)
    {
        var result = new List<DiscoveredArchetypeCluster>();

        UniqueItemInfo? FindBestUnique(string? exactName, string? synergyTag = null)
        {
            if (!string.IsNullOrWhiteSpace(exactName) && uniqueByName.TryGetValue(exactName, out var exact))
                return exact;
            if (!string.IsNullOrWhiteSpace(synergyTag))
            {
                return uniqueByName.Values
                    .Where(u => u.SynergyTags.Contains(synergyTag, StringComparer.OrdinalIgnoreCase) && u.ListingCount >= 3)
                    .OrderByDescending(u => Math.Log10(Math.Max(10, u.ChaosPrice)) + (u.ListingCount >= 10 ? 0.5 : 0))
                    .FirstOrDefault();
            }
            return null;
        }

        void AddTemplate(
            string id,
            string name,
            string category,
            string why,
            Action<ArchetypeSeed> configure)
        {
            var seed = new ArchetypeSeed { Name = name };
            configure(seed);
            if (seed.Chips.Count == 0) return;

            double coreChaos = seed.PinnedUniques.Sum(u => u.ChaosPrice);
            var topSkills = SelectSkillsForSeed(catalog, seed, 6).Select(s => s.Name).ToList();

            result.Add(new DiscoveredArchetypeCluster
            {
                Id = id,
                Name = name,
                Category = category,
                SourceBadge = "PoB Synergy Core",
                WhyItWorks = why,
                Chips = seed.Chips,
                CoreCostChaos = coreChaos,
                CoreCostDivines = coreChaos / Math.Max(1.0, divRate),
                TopSkills = topSkills
            });
        }

        // 1. Power Charge Stacker
        AddTemplate("axis:PowerCharge", "Power Charge Stacker", "Bilinear Scaling",
            "Stacks Max Power Charges via Ralakesh + Badge + Void Battery/Inner Conviction — turning every charge into multiplicative Spell, Crit, and Frenzy scaling.",
            s =>
            {
                s.TryAddChip(CreateScalingChip("PowerCharge"));
                if (FindBestUnique("Ralakesh's Impatience", "PowerCharge") is { } u1) s.TryAddChip(CreateUniqueChip(u1));
                if (FindBestUnique("Badge of the Brotherhood") is { } u2) s.TryAddChip(CreateUniqueChip(u2));
                if (FindBestUnique("Void Battery") is { } u3) s.TryAddChip(CreateUniqueChip(u3));
                s.TryAddChip(CreateTimelessChip("Dominus"));
                s.TryAddChip(CreateAscendancyChip("Occultist"));
            });

        // 2. CI Energy Shield-to-Damage Trickster
        AddTemplate("axis:EsToDmg", "CI Energy Shield-to-Damage", "Bilinear Scaling",
            "Chaos Inoculation + Trickster Polymath/Escape Artist scales Energy Shield into both 10k+ EHP immunity and huge flat Lightning attack damage via Ephemeral Edge.",
            s =>
            {
                s.TryAddChip(CreateScalingChip("EsToDmg"));
                s.TryAddChip(CreateDefenseChip("CI_ES"));
                s.TryAddChip(CreateKeystoneChip("Chaos Inoculation"));
                if (FindBestUnique("Ephemeral Edge", "EsToDmg") is { } u1) s.TryAddChip(CreateUniqueChip(u1));
                if (FindBestUnique("Aegis Aurora") is { } u2) s.TryAddChip(CreateUniqueChip(u2));
                s.TryAddChip(CreateAscendancyChip("Trickster"));
            });

        // 3. Cold Conversion + Heatshiver
        AddTemplate("axis:ColdConv", "Cold Conversion & Heatshiver", "Elemental Scaling",
            "100% Physical-to-Cold conversion unlocks Hatred, Hypothermia, Freeze safety, and Heatshiver's massive Extra Fire damage against Frozen/Chilled bosses.",
            s =>
            {
                s.TryAddChip(CreateScalingChip("ColdConv"));
                if (FindBestUnique("Heatshiver") is { } u1) s.TryAddChip(CreateUniqueChip(u1));
                if (FindBestUnique("Hrimsorrow") is { } u2) s.TryAddChip(CreateUniqueChip(u2));
                s.TryAddChip(CreateDefenseChip("EvasionES"));
                s.TryAddChip(CreateAscendancyChip("Occultist"));
            });

        // 4. Tri-Elemental Trinity & Yoke
        AddTemplate("axis:TriEleTrinity", "Tri-Elemental Trinity & Ailments", "Elemental Scaling",
            "Tri-elemental hit profiles sustain 50 Resonance on Trinity Support while stacking Shock, Chill, Ignite, Poison, and Bleed into Yoke of Suffering's enemy damage taken.",
            s =>
            {
                s.TryAddChip(CreateScalingChip("Omni"));
                if (FindBestUnique("Yoke of Suffering") is { } u1) s.TryAddChip(CreateUniqueChip(u1));
                if (FindBestUnique("The Taming") is { } u2) s.TryAddChip(CreateUniqueChip(u2));
                s.TryAddChip(CreateDefenseChip("EvasionES"));
                s.TryAddChip(CreateAscendancyChip("Deadeye"));
            });

        // 5. Armour Stacker
        AddTemplate("axis:ArmourStack", "Armour Stacker (Iron Reflexes)", "Bilinear Scaling",
            "Grace + Determination + Iron Reflexes multiplies Armour into both massive physical tankiness and huge % Increased Attack Damage via Replica Dreamfeather.",
            s =>
            {
                s.TryAddChip(CreateScalingChip("ArmourStack"));
                s.TryAddChip(CreateDefenseChip("Armour"));
                s.TryAddChip(CreateKeystoneChip("Iron Reflexes"));
                if (FindBestUnique("Replica Dreamfeather", "ArmourStack") is { } u1) s.TryAddChip(CreateUniqueChip(u1));
                s.TryAddChip(CreateAscendancyChip("Champion"));
            });

        // 6. Cyclone Cast-on-Crit Trigger
        AddTemplate("delivery:CoC", "Cyclone Cast-on-Crit Trigger", "Trigger / Proxy",
            "High-crit Cyclone continuously triggers your linked Spell at PoB's exact attack/cooldown breakpoint for smooth 1-button spinning clear.",
            s =>
            {
                s.TryAddChip(CreateDeliveryChip("CoC"));
                if (FindBestUnique("Cospri's Malice") is { } u1) s.TryAddChip(CreateUniqueChip(u1));
                if (FindBestUnique("Ungil's Harmony") is { } u2) s.TryAddChip(CreateUniqueChip(u2));
                s.TryAddChip(CreateDefenseChip("EvasionES"));
                s.TryAddChip(CreateAscendancyChip("Assassin"));
            });

        // 7. Arcanist Brand + Automation Brand Recall
        AddTemplate("delivery:ArcanistBrand", "Arcanist Brand + Automation Recall", "Trigger / Proxy",
            "3-hop Automation → Brand Recall → Arcanist Brand loop fires all attached brands simultaneously while keeping you moving.",
            s =>
            {
                s.TryAddChip(CreateDeliveryChip("ArcanistBrand"));
                s.TryAddChip(CreateDefenseChip("ArmourES"));
                s.TryAddChip(CreateAscendancyChip("Hierophant"));
            });

        // 8. Spell Totem Proxy Caster
        AddTemplate("delivery:SpellTotem", "Spell Totem Proxy Caster", "Trigger / Proxy",
            "Converts stationary or channelling spells into multi-totem proxies (Hierophant + Soul Mantle) for effortless boss uptime and screen-wide safety.",
            s =>
            {
                s.TryAddChip(CreateDeliveryChip("SpellTotem"));
                if (FindBestUnique("Soul Mantle") is { } u1) s.TryAddChip(CreateUniqueChip(u1));
                if (FindBestUnique("Kikazaru") is { } u2) s.TryAddChip(CreateUniqueChip(u2));
                s.TryAddChip(CreateAscendancyChip("Hierophant"));
            });

        // 9. Poison / Chaos DoT Pathfinder
        AddTemplate("axis:Poison", "Poison & Chaos DoT", "Ailment Scaling",
            "High hit-rate attacks/spells stack Withered + Poison + Chaos DoT multiplier with Ming's Heart / Dendrobate and Pathfinder flask sustain.",
            s =>
            {
                s.TryAddChip(CreateScalingChip("Poison"));
                if (FindBestUnique("Ming's Heart") is { } u1) s.TryAddChip(CreateUniqueChip(u1));
                if (FindBestUnique("Dendrobate") is { } u2) s.TryAddChip(CreateUniqueChip(u2));
                s.TryAddChip(CreateDefenseChip("EvasionES"));
                s.TryAddChip(CreateAscendancyChip("Pathfinder"));
            });

        // 10. Pure Phys Impale Double-Damage Melee
        AddTemplate("axis:Impale", "Pure Physical Impale (Double Damage)", "Physical Scaling",
            "Paradoxica's 100% Double Damage + 100% Impale + Pride scales flat physical added damage twice over on fast melee attacks.",
            s =>
            {
                s.TryAddChip(CreateScalingChip("Impale"));
                if (FindBestUnique("Paradoxica") is { } u1) s.TryAddChip(CreateUniqueChip(u1));
                s.TryAddChip(CreateDefenseChip("Armour"));
                s.TryAddChip(CreateAscendancyChip("Slayer"));
            });

        // 11. Mana / Archmage Hierophant
        AddTemplate("axis:Mana", "Mana / MoM Hierophant", "Bilinear Scaling",
            "Stacks Maximum Mana + Sanctuary of Thought + Mind Over Matter for dual offense (Arcane Cloak / flat Mana scaling) and massive effective hit pool.",
            s =>
            {
                s.TryAddChip(CreateScalingChip("Mana"));
                s.TryAddChip(CreateKeystoneChip("Mind Over Matter"));
                if (FindBestUnique("Cloak of Defiance", "ManaStack") is { } u1) s.TryAddChip(CreateUniqueChip(u1));
                s.TryAddChip(CreateAscendancyChip("Hierophant"));
            });

        // 12. Intelligence Stacker
        AddTemplate("axis:Int", "Intelligence Stacker", "Bilinear Scaling",
            "Stacks Intelligence for dual flat Lightning scaling and huge % Energy Shield on a Chaos Inoculation shell.",
            s =>
            {
                s.TryAddChip(CreateScalingChip("Int"));
                s.TryAddChip(CreateDefenseChip("CI_ES"));
                s.TryAddChip(CreateKeystoneChip("Chaos Inoculation"));
                if (FindBestUnique("Hand of Wisdom and Action", "IntStack") is { } u1) s.TryAddChip(CreateUniqueChip(u1));
                s.TryAddChip(CreateAscendancyChip("Trickster"));
            });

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
        if (!string.IsNullOrWhiteSpace(seed.DeliveryLoop)) return "Trigger / Proxy";
        if (!string.IsNullOrWhiteSpace(seed.ScalingAxis)) return "Bilinear Scaling";
        if (seed.ForceDefenseProfile == "CI_ES") return "Defense Shell";
        return "Sweep Winner";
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
