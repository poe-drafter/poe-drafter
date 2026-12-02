namespace PoESlotOptimizer.Core.Algebra;

/// <summary>
/// A typed morphism f : SourceObject -> TargetObject discovered purely from PoB's ModList
/// or SkillType schema without a single hardcoded PoE unique, gem, or keystone name.
/// </summary>
public sealed record TypedMorphism(
    AlgebraicEntity Entity,
    string SourceObject,
    string TargetObject,
    CouplingKind Kind,
    ModOp Op,
    float Coefficient,
    float Divisor,
    uint ModFlags,
    uint KeywordFlags);

/// <summary>
/// A composed 2-hop bilinear synergy cluster discovered automatically by composing:
///   Producer(1 -> X)  ;  Scaler(X -> Y)
/// inside C_PoB (e.g., EnergyShield -> LightningMax, PowerCharge -> SpellDamage/Crit,
/// Armour -> Damage, Int -> EnergyShield/Damage, Physical -> Cold -> Fire).
/// </summary>
public sealed record EmergentCouplingCluster(
    string BridgeObject,
    string TargetObject,
    IReadOnlyList<TypedMorphism> Scalers,
    IReadOnlyList<AlgebraicEntity> TopProducers,
    double CouplingStrength);

/// <summary>
/// A typed multi-skill execution bridge discovered purely from PoB's SkillType algebra:
///   ProducerGem (provides SkillType / resource)  -->  ConsumerSkill (requires / transforms SkillType).
/// </summary>
public sealed record EmergentSkillMorphism(
    string RelationKind,
    AlgebraicEntity HelperGem,
    IReadOnlyList<AlgebraicEntity> TargetSkills,
    string Signature);

/// <summary>
/// Symmetric Monoidal Category C_PoB over PoB's exported AlgebraicUniverse:
///   - Objects:   Interned PoB Stat / Resource / Condition / SkillType tokens
///   - Morphisms: Typed scaling couplings (PerStat, Multiplier, Condition, ConvertTo, ExtraAs)
///                and SkillType transforms (requireSkillTypes / excludeSkillTypes / addSkillTypes)
///
/// Automatically discovers cross-stat scaling archetypes, conversion chains, proxy/trigger
/// execution graphs, Eldritch implicits, and Watcher's Eye mods purely from PoB's IR.
/// Contains ZERO hardcoded PoE item, gem, skill, keystone, or ascendancy names.
/// </summary>
public sealed class StatCouplingCategory
{
    public AlgebraicUniverse Universe { get; }

    // Morphisms indexed by source object (e.g. "EnergyShield", "PowerCharge", "Armour", "Int", "Physical")
    private readonly Dictionary<string, List<TypedMorphism>> _morphismsBySource = new(StringComparer.OrdinalIgnoreCase);
    // Morphisms indexed by target object
    private readonly Dictionary<string, List<TypedMorphism>> _morphismsByTarget = new(StringComparer.OrdinalIgnoreCase);
    // Producer entities that strongly generate an object X (BASE / INC / FLAG / Max / Condition provider)
    private readonly Dictionary<string, List<(AlgebraicEntity Entity, double Weight)>> _producersByObject = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, List<TypedMorphism>> MorphismsBySource => _morphismsBySource;
    public IReadOnlyDictionary<string, List<TypedMorphism>> MorphismsByTarget => _morphismsByTarget;

    public StatCouplingCategory(AlgebraicUniverse universe)
    {
        Universe = universe;
        BuildCategoryGraph();
    }

    /// <summary>
    /// Normalizes closely related PoB ModDB object aliases (e.g., "PowerChargesMax" / "PowerCharge" -> "PowerCharge",
    /// "PhysicalMin" / "PhysicalMax" -> "Physical") using purely generic suffix rules (zero entity names).
    /// </summary>
    public static string CanonicalizeObject(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string s = raw.Trim();
        if (s.StartsWith("Condition:", StringComparison.OrdinalIgnoreCase)) s = s[10..];
        if (s.StartsWith("Multiplier:", StringComparison.OrdinalIgnoreCase)) s = s[11..];
        if (s.StartsWith("CountAsMax", StringComparison.OrdinalIgnoreCase)) s = s[10..];
        if (s.EndsWith("ChargesMax", StringComparison.OrdinalIgnoreCase)) s = s[..^4]; // PowerChargesMax -> PowerCharge... wait keep singular
        if (s.EndsWith("Charges", StringComparison.OrdinalIgnoreCase)) s = s[..^1];    // PowerCharges -> PowerCharge
        if (s.EndsWith("Max", StringComparison.OrdinalIgnoreCase) && s.Length > 5
            && !s.EndsWith("ResistMax", StringComparison.OrdinalIgnoreCase))
            s = s[..^3];
        if (s.EndsWith("Min", StringComparison.OrdinalIgnoreCase) && s.Length > 5)
            s = s[..^3];
        if (s.Equals("Int", StringComparison.OrdinalIgnoreCase)) return "Intelligence";
        if (s.Equals("Str", StringComparison.OrdinalIgnoreCase)) return "Strength";
        if (s.Equals("Dex", StringComparison.OrdinalIgnoreCase)) return "Dexterity";
        return s;
    }

    private void BuildCategoryGraph()
    {
        foreach (var entity in Universe.Entities)
        {
            // Track entity's max direct contribution to each canonical object (1 -> X producer morphisms)
            Dictionary<string, double>? entityProduced = null;

            foreach (var atom in entity.Atoms)
            {
                string targetRaw = Universe.GetStatName(atom.StatId);
                if (string.IsNullOrEmpty(targetRaw)) continue;
                string targetObj = CanonicalizeObject(targetRaw);

                if (atom.Coupling is CouplingKind.PerStat or CouplingKind.Multiplier or CouplingKind.StatThreshold)
                {
                    string srcRaw = Universe.GetTagName(atom.SourceTagId);
                    if (string.IsNullOrEmpty(srcRaw)) continue;
                    string srcObj = CanonicalizeObject(srcRaw);
                    if (srcObj.Equals(targetObj, StringComparison.OrdinalIgnoreCase)) continue;

                    float div = Math.Max(0.0001f, atom.Divisor);
                    var morph = new TypedMorphism(
                        entity, srcObj, targetObj, atom.Coupling, atom.Op,
                        atom.Value, div, atom.ModFlags, atom.KeywordFlags);
                    AddMorphism(morph);
                }
                else if (atom.Coupling is CouplingKind.ConvertTo or CouplingKind.ExtraAs)
                {
                    string tag = Universe.GetTagName(atom.SourceTagId);
                    int arrow = tag.IndexOf("->", StringComparison.Ordinal);
                    if (arrow > 0 && arrow + 2 < tag.Length)
                    {
                        string srcObj = CanonicalizeObject(tag[..arrow]);
                        string dstObj = CanonicalizeObject(tag[(arrow + 2)..]);
                        var morph = new TypedMorphism(
                            entity, srcObj, dstObj, atom.Coupling, atom.Op,
                            atom.Value, 100f, atom.ModFlags, atom.KeywordFlags);
                        AddMorphism(morph);
                    }
                }
                else if (atom.Coupling == CouplingKind.Condition && atom.SourceTagId >= 0)
                {
                    string condRaw = Universe.GetTagName(atom.SourceTagId);
                    if (!string.IsNullOrEmpty(condRaw) && !atom.Negated)
                    {
                        string srcObj = CanonicalizeObject(condRaw);
                        var morph = new TypedMorphism(
                            entity, srcObj, targetObj, CouplingKind.Condition, atom.Op,
                            atom.Value, 1f, atom.ModFlags, atom.KeywordFlags);
                        AddMorphism(morph);
                    }
                }
                else
                {
                    // Unconditional producer morphism 1 -> targetObj
                    double w = atom.Op switch
                    {
                        ModOp.Flag => atom.Value >= 0.5f ? 10.0 : 0.0,
                        ModOp.More => Math.Abs(atom.Value) * 0.5,
                        ModOp.Inc => Math.Abs(atom.Value) * 0.15,
                        ModOp.Base => Math.Min(25.0, Math.Abs(atom.Value) * (targetRaw.EndsWith("Max", StringComparison.OrdinalIgnoreCase) ? 6.0 : 0.05)),
                        _ => 0.0
                    };
                    if (w > 0.5 && atom.Value > 0)
                    {
                        entityProduced ??= new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                        entityProduced[targetObj] = entityProduced.GetValueOrDefault(targetObj) + w;
                    }
                }
            }

            if (entityProduced is not null)
            {
                foreach (var (obj, weight) in entityProduced)
                {
                    if (!_producersByObject.TryGetValue(obj, out var list))
                    {
                        list = new List<(AlgebraicEntity, double)>();
                        _producersByObject[obj] = list;
                    }
                    list.Add((entity, weight));
                }
            }
        }

        foreach (var list in _producersByObject.Values)
            list.Sort((a, b) => b.Weight.CompareTo(a.Weight));
    }

    private void AddMorphism(TypedMorphism morph)
    {
        if (!_morphismsBySource.TryGetValue(morph.SourceObject, out var srcList))
        {
            srcList = new List<TypedMorphism>();
            _morphismsBySource[morph.SourceObject] = srcList;
        }
        srcList.Add(morph);

        if (!_morphismsByTarget.TryGetValue(morph.TargetObject, out var tgtList))
        {
            tgtList = new List<TypedMorphism>();
            _morphismsByTarget[morph.TargetObject] = tgtList;
        }
        tgtList.Add(morph);
    }

    /// <summary>
    /// Automatically discovers cross-stat scaling clusters by composing Producer(1 -> X) with Scaler(X -> Y)
    /// across UniqueItems, Keystones, AscendancyNodes, and SupportGems — zero hardcoded archetype names!
    /// </summary>
    public List<EmergentCouplingCluster> DiscoverScalingClusters(int maxClusters = 24)
    {
        var results = new List<EmergentCouplingCluster>();

        foreach (var (bridgeObj, morphs) in _morphismsBySource)
        {
            // Focus on genuine scaling couplings (PerStat / Multiplier) with positive scaling coefficients
            var scalers = morphs
                .Where(m => m.Kind is CouplingKind.PerStat or CouplingKind.Multiplier
                    && m.Coefficient > 0
                    && m.Entity.Kind is "UniqueItem" or "Keystone" or "AscendancyNode" or "SupportGem")
                .GroupBy(m => m.Entity.Id)
                .Select(g => g.OrderByDescending(x => Math.Abs(x.Coefficient) / Math.Max(1f, x.Divisor)).First())
                .ToList();

            if (scalers.Count < 2) continue;

            // Group by dominant target object or cluster all scalers sharing bridgeObj
            var producers = _producersByObject.TryGetValue(bridgeObj, out var pList)
                ? pList.Where(p => p.Entity.Kind is "UniqueItem" or "Keystone" or "AscendancyNode")
                       .Take(12)
                       .Select(p => p.Entity)
                       .ToList()
                : new List<AlgebraicEntity>();

            string topTarget = scalers
                .GroupBy(s => s.TargetObject, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count())
                .First().Key;

            double strength = scalers.Count * (1.0 + Math.Log(1.0 + producers.Count));
            results.Add(new EmergentCouplingCluster(bridgeObj, topTarget, scalers, producers, strength));
        }

        return results
            .OrderByDescending(c => c.CouplingStrength)
            .Take(maxClusters)
            .ToList();
    }

    /// <summary>
    /// Composes 2-hop entity pairings for a specific entity (e.g. given a UniqueItem or ActiveSkill,
    /// returns companion entities that either feed its PerStat/Multiplier/Condition inputs or consume its outputs).
    /// </summary>
    public List<(AlgebraicEntity Companion, string SharedBridge, double Affinity)> FindComplementaryEntities(
        AlgebraicEntity seed,
        int topN = 16)
    {
        var scores = new Dictionary<string, (AlgebraicEntity Entity, string Bridge, double Score)>(StringComparer.OrdinalIgnoreCase);

        void Accumulate(AlgebraicEntity other, string bridge, double delta)
        {
            if (other.Id == seed.Id) return;
            if (scores.TryGetValue(other.Id, out var cur))
                scores[other.Id] = (other, cur.Bridge, cur.Score + delta);
            else
                scores[other.Id] = (other, bridge, delta);
        }

        foreach (var atom in seed.Atoms)
        {
            // Forward composition: seed scales off X (PerStat/Multiplier/Condition) -> find strong producers of X!
            if (atom.Coupling is CouplingKind.PerStat or CouplingKind.Multiplier or CouplingKind.Condition
                && atom.SourceTagId >= 0 && !atom.Negated)
            {
                string srcObj = CanonicalizeObject(Universe.GetTagName(atom.SourceTagId));
                if (_producersByObject.TryGetValue(srcObj, out var producers))
                {
                    foreach (var (prod, w) in producers.Take(20))
                        Accumulate(prod, srcObj, Math.Min(15.0, w));
                }
                // Co-scalers sharing the exact same scaling resource X (e.g. two PowerCharge items!)
                if (_morphismsBySource.TryGetValue(srcObj, out var peers))
                {
                    foreach (var p in peers.Take(20))
                        if (p.Kind is CouplingKind.PerStat or CouplingKind.Multiplier)
                            Accumulate(p.Entity, srcObj, 8.0);
                }
            }
            // Backward composition: seed produces X -> find entities that scale PerStat/Multiplier off X!
            else if (atom.Coupling == CouplingKind.None && atom.Value > 0)
            {
                string prodObj = CanonicalizeObject(Universe.GetStatName(atom.StatId));
                if (_morphismsBySource.TryGetValue(prodObj, out var consumers))
                {
                    foreach (var c in consumers.Take(25))
                    {
                        if (c.Kind is CouplingKind.PerStat or CouplingKind.Multiplier && c.Coefficient > 0)
                            Accumulate(c.Entity, prodObj, 9.0);
                    }
                }
            }
        }

        return scores.Values
            .OrderByDescending(x => x.Score)
            .Take(topN)
            .Select(x => (x.Entity, x.Bridge, x.Score))
            .ToList();
    }

    /// <summary>
    /// Automatically discovers multi-skill execution &amp; producer-consumer bridges purely from PoB's
    /// SkillType bitmasks (CreatesCorpse -> DestroysCorpse, Warcry/AutoExert -> Slam, Instant+Cooldown -> Automation,
    /// Triggerable -> Trigger Supports/Brands, Totemable/Mineable/Trappable -> Proxy Supports, Hex/Mark -> Curses).
    /// Zero hardcoded gem names!
    /// </summary>
    public List<EmergentSkillMorphism> DiscoverSkillExecutionMorphisms()
    {
        int orId = Universe.FindSkillTypeId("OR");
        int andId = Universe.FindSkillTypeId("AND");
        int notId = Universe.FindSkillTypeId("NOT");

        int stCreatesCorpse = Universe.FindSkillTypeId("CreatesCorpse");
        int stDestroysCorpse = Universe.FindSkillTypeId("DestroysCorpse");
        int stTriggerable = Universe.FindSkillTypeId("Triggerable");
        int stTriggered = Universe.FindSkillTypeId("Triggered");
        int stInstant = Universe.FindSkillTypeId("Instant");
        int stCooldown = Universe.FindSkillTypeId("Cooldown");
        int stWarcry = Universe.FindSkillTypeId("Warcry");
        int stSlam = Universe.FindSkillTypeId("Slam");
        int stNeverExertable = Universe.FindSkillTypeId("NeverExertable");
        int stTotemable = Universe.FindSkillTypeId("Totemable");
        int stMineable = Universe.FindSkillTypeId("Mineable");
        int stTrappable = Universe.FindSkillTypeId("Trappable");
        int stSummonsTotem = Universe.FindSkillTypeId("SummonsTotem");
        int stRemoteMined = Universe.FindSkillTypeId("RemoteMined");
        int stTrapped = Universe.FindSkillTypeId("Trapped");
        int stBrand = Universe.FindSkillTypeId("Brand");

        var activeSkills = Universe.GetEntitiesByKind("ActiveSkill");
        var supportGems = Universe.GetEntitiesByKind("SupportGem")
            .Concat(Universe.GetEntitiesByKind("TransformSupport"))
            .ToList();
        var utilityGems = Universe.GetEntitiesByKind("UtilityGem");
        var allNonSupport = activeSkills.Concat(utilityGems).ToList();

        var results = new List<EmergentSkillMorphism>();

        // 1. Corpse Producer -> Corpse Consumer (purely SkillType.CreatesCorpse -> SkillType.DestroysCorpse)
        if (stCreatesCorpse > 0 && stDestroysCorpse > 0)
        {
            var corpseConsumers = activeSkills.Where(s => s.SkillTypes.Contains(stDestroysCorpse)).ToList();
            if (corpseConsumers.Count > 0)
            {
                foreach (var prod in allNonSupport.Where(g => g.SkillTypes.Contains(stCreatesCorpse)))
                    results.Add(new EmergentSkillMorphism("CorpseProducer", prod, corpseConsumers, "CreatesCorpse -> DestroysCorpse"));
            }
        }

        // 2. Trigger & Automation Supports (any SupportGem that adds SkillType.Triggered!)
        if (stTriggered > 0)
        {
            foreach (var sup in supportGems.Where(s => s.AddSkillTypes.Contains(stTriggered)))
            {
                var targets = allNonSupport
                    .Where(t => ModMonoid.MatchesSkillTypes(t.SkillTypes, sup.RequireSkillTypes, sup.ExcludeSkillTypes, orId, andId, notId))
                    .ToList();
                if (targets.Count > 0)
                {
                    string rel = sup.RequireSkillTypes.Contains(stInstant) || sup.RequireSkillTypes.Contains(stCooldown)
                        ? "InstantCooldownAutomation"
                        : (sup.RequireSkillTypes.Contains(stWarcry) ? "WarcryAutomation" : "TriggerSupport");
                    results.Add(new EmergentSkillMorphism(rel, sup, targets, $"{sup.Name} (+Triggered)"));
                }
            }
        }

        // 3. Proxy Host Supports (any SupportGem that adds SummonsTotem / RemoteMined / Trapped / Brand)
        foreach (var sup in supportGems)
        {
            string? proxyRel =
                (stSummonsTotem > 0 && sup.AddSkillTypes.Contains(stSummonsTotem)) ? "TotemProxy" :
                (stRemoteMined > 0 && sup.AddSkillTypes.Contains(stRemoteMined)) ? "MineProxy" :
                (stTrapped > 0 && sup.AddSkillTypes.Contains(stTrapped)) ? "TrapProxy" :
                (stBrand > 0 && sup.AddSkillTypes.Contains(stBrand)) ? "BrandProxy" :
                null;
            if (proxyRel is null) continue;

            var targets = activeSkills
                .Where(t => ModMonoid.MatchesSkillTypes(t.SkillTypes, sup.RequireSkillTypes, sup.ExcludeSkillTypes, orId, andId, notId))
                .ToList();
            if (targets.Count > 0)
                results.Add(new EmergentSkillMorphism(proxyRel, sup, targets, $"{sup.Name} ({proxyRel})"));
        }

        // 4. Warcry -> Exertable Slam/Melee Skills (purely SkillType.Warcry -> SkillType.Slam & !NeverExertable)
        if (stWarcry > 0 && stSlam > 0)
        {
            var exertable = activeSkills
                .Where(s => s.SkillTypes.Contains(stSlam) && (stNeverExertable <= 0 || !s.SkillTypes.Contains(stNeverExertable)))
                .ToList();
            if (exertable.Count > 0)
            {
                foreach (var wc in utilityGems.Where(g => g.SkillTypes.Contains(stWarcry)))
                    results.Add(new EmergentSkillMorphism("WarcryExertion", wc, exertable, "Warcry -> ExertableSlam"));
            }
        }

        // 5. Brand Trigger Host (any Utility/Active gem with SkillType.Brand + Triggerable targets)
        if (stBrand > 0 && stTriggerable > 0)
        {
            foreach (var g in allNonSupport.Where(x => x.SkillTypes.Contains(stBrand) && x.AddSkillTypes.Contains(stTriggered)))
            {
                var targets = activeSkills
                    .Where(t => ModMonoid.MatchesSkillTypes(t.SkillTypes, g.RequireSkillTypes, g.ExcludeSkillTypes, orId, andId, notId))
                    .ToList();
                if (targets.Count > 0)
                    results.Add(new EmergentSkillMorphism("BrandTriggerHost", g, targets, $"{g.Name} (Brand -> Triggerable)"));
            }
        }

        return results;
    }

    /// <summary>
    /// Selects legal, PoB-native Eldritch Implicits (1 Exarch + 1 Eater per slot) purely by scoring
    /// PoB's ModEldritch.lua entities against the build's SensitivityJacobian — ZERO hardcoded mod strings!
    /// </summary>
    public Dictionary<string, List<string>> SelectBestEldritchImplicits(
        SensitivityJacobian jacobian,
        int targetTier,
        uint skillModFlags,
        uint skillKwFlags,
        IReadOnlySet<int>? activeConditionTags = null,
        double dpsWeight = 1.0,
        double ehpWeight = 0.55)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var eldritch = Universe.GetEntitiesByKind("EldritchImplicit");
        if (eldritch.Count == 0) return result;

        int clampedTier = Math.Clamp(targetTier, 3, 4);

        foreach (var slotGroup in eldritch.Where(e => e.Tier == clampedTier).GroupBy(e => e.Slot, StringComparer.OrdinalIgnoreCase))
        {
            var chosen = new List<string>(2);
            foreach (string influence in new[] { "Exarch", "Eater" })
            {
                AlgebraicEntity? best = null;
                double bestScore = 1e-6;
                foreach (var cand in slotGroup.Where(e => e.SubKind.Equals(influence, StringComparison.OrdinalIgnoreCase)))
                {
                    var (dDps, dEhp, dMh) = ModMonoid.ScoreEntityAgainstJacobian(
                        cand, Universe, jacobian, skillModFlags, skillKwFlags, activeConditionTags);
                    double score = dDps * dpsWeight + (dEhp * 0.5 + dMh * 0.5) * ehpWeight;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = cand;
                    }
                }
                if (best is not null && !string.IsNullOrWhiteSpace(best.RawLine))
                    chosen.Add(best.RawLine);
            }
            if (chosen.Count > 0)
                result[slotGroup.Key] = chosen;
        }

        return result;
    }

    /// <summary>
    /// Selects realistic 1-mod or 2-mod (different auras) Watcher's Eye lines directly from PoB's
    /// WatchersEye.lua entities scored against the build's SensitivityJacobian — ZERO hardcoded strings or aura tables!
    /// </summary>
    public List<string> SelectBestWatchersEyeMods(
        SensitivityJacobian jacobian,
        IReadOnlyCollection<string> activeAuraNames,
        int maxMods,
        uint skillModFlags,
        uint skillKwFlags)
    {
        if (maxMods <= 0 || activeAuraNames.Count == 0) return new List<string>();

        // Build exact PoB Condition tag set ("AffectedBy" + aura name without spaces, e.g. "AffectedByHatred")
        var activeAuraTags = new HashSet<int>();
        var activeAuraKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var aura in activeAuraNames)
        {
            string compact = aura.Replace(" ", "", StringComparison.Ordinal).Replace("'", "", StringComparison.Ordinal);
            activeAuraKeys.Add(compact);
            int tid = Universe.FindTagId("AffectedBy" + compact);
            if (tid >= 0) activeAuraTags.Add(tid);
        }

        var scored = new List<(AlgebraicEntity Entity, double DpsScore, double DefScore)>();
        foreach (var cand in Universe.GetEntitiesByKind("WatchersEyeMod"))
        {
            if (string.IsNullOrWhiteSpace(cand.SubKind) || !activeAuraKeys.Contains(cand.SubKind))
                continue;
            var (dDps, dEhp, dMh) = ModMonoid.ScoreEntityAgainstJacobian(
                cand, Universe, jacobian, skillModFlags, skillKwFlags, activeAuraTags);
            double defScore = dEhp * 0.5 + dMh * 0.5;
            if (dDps > 1e-5 || defScore > 1e-5)
                scored.Add((cand, dDps, defScore));
        }

        if (scored.Count == 0) return new List<string>();

        var picks = new List<string>();
        // Mod 1: highest offensive lift (or best overall if pure defense auras)
        var bestOff = scored.OrderByDescending(x => x.DpsScore * 1.2 + x.DefScore * 0.4).First();
        picks.Add(bestOff.Entity.RawLine);

        // Mod 2 (High Endgame): highest defensive/utility lift on a DIFFERENT aura (realistic trade pricing!)
        if (maxMods >= 2)
        {
            var bestDef = scored
                .Where(x => !x.Entity.SubKind.Equals(bestOff.Entity.SubKind, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.DefScore * 1.2 + x.DpsScore * 0.5)
                .FirstOrDefault();
            if (bestDef.Entity is not null)
                picks.Add(bestDef.Entity.RawLine);
        }

        return picks;
    }
}
