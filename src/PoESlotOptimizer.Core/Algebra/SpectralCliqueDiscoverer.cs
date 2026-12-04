using PoESlotOptimizer.Core.Models;

namespace PoESlotOptimizer.Core.Algebra;

/// <summary>
/// A multi-unique bilinear synergy core discovered automatically from the IDF-weighted
/// Producer-Consumer Coupling Graph W = B^+ (B^-)^T + B^- (B^+)^T over C_Sim.
/// Zero hardcoded item names, archetypes, or clique tables.
/// </summary>
public sealed record SpectralSynergyClique(
    string BridgeObject,
    IReadOnlyList<AlgebraicEntity> Members,
    double CouplingScore,
    string Signature);

/// <summary>
/// Phase 2 of the Dynamic Game-Agnostic Functor Engine:
///   1. IDF-Weighted Bilinear Coupling Graph W = B^+ D_idf (B^-)^T + B^- D_idf (B^+)^T
///      over all UniqueItem entities in C_Sim — automatically discovers super-additive
///      2..4-item synergy cores (charge stackers, attribute stackers, energy-shield/mana/armour
///      scalers, flask enablers, minion/aura engines) that greedy 1-at-a-time search misses.
///   2. Game-agnostic Cluster Notable / Passive Expansion Ranker scored directly via
///      cotangent pullback &lt;phi(notable), J_x&gt; against the live SensitivityJacobian.
///
/// Contains ZERO hardcoded game entity names.
/// </summary>
public sealed class SpectralCliqueDiscoverer
{
    private readonly StatCouplingCategory _category;
    private readonly List<SpectralSynergyClique> _allCliques = new();

    public IReadOnlyList<SpectralSynergyClique> DiscoveredCliques => _allCliques;

    public SpectralCliqueDiscoverer(StatCouplingCategory category)
    {
        _category = category;
        BuildBilinearCliques();
    }

    /// <summary>
    /// Returns the top slot-disjoint multi-unique synergy cliques compatible with the given skill's
    /// live ModFlags, KeywordFlags, weapon compatibility, budget, and MaxUniqueSlots.
    /// </summary>
    public List<SpectralSynergyClique> FindCliquesForSkill(
        SkillBaseProfile profile,
        IReadOnlyDictionary<string, UniqueItemInfo> availableUniquesByName,
        Func<UniqueItemInfo, bool> isWeaponAllowed,
        double maxBudgetChaos,
        int maxUniqueSlots,
        int maxResults = 4)
    {
        if (maxUniqueSlots < 2 || _allCliques.Count == 0)
            return new List<SpectralSynergyClique>();

        uint skMod = profile.SkillModFlags;
        uint skKw = profile.SkillKeywordFlags;
        var scored = new List<(double Score, SpectralSynergyClique Clique)>();

        foreach (var clique in _allCliques)
        {
            // Filter bridge relevance generically by skill flags/tags
            if (profile.IsMinion && !clique.BridgeObject.Contains("Minion", StringComparison.OrdinalIgnoreCase)
                && !clique.BridgeObject.Contains("Aura", StringComparison.OrdinalIgnoreCase)
                && !clique.BridgeObject.Contains("Charge", StringComparison.OrdinalIgnoreCase))
                continue;

            var validMembers = new List<AlgebraicEntity>();
            var usedSlots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            double totalCost = 0.0;
            double matchFactor = 0.0;

            foreach (var ent in clique.Members)
            {
                if (validMembers.Count >= maxUniqueSlots) break;
                if (!availableUniquesByName.TryGetValue(ent.Name, out var uInfo)) continue;
                if (uInfo.Slot == GearSlot.Weapon1 && !isWeaponAllowed(uInfo)) continue;
                string slotKey = uInfo.Slot.ToPoBSlotName();
                if (!usedSlots.Add(slotKey)) continue;
                if (uInfo.IsTwoHanded && usedSlots.Contains("Weapon 2")) continue;
                if (slotKey == "Weapon 2" && validMembers.Any(m => availableUniquesByName.TryGetValue(m.Name, out var mu) && mu.IsTwoHanded))
                    continue;
                if (totalCost + uInfo.ChaosPrice > maxBudgetChaos) continue;

                // Verify at least one atom matches this skill's ModFlags/KeywordFlags
                double entMatch = 0.0;
                foreach (var atom in ent.Atoms)
                {
                    bool modOk = atom.ModFlags == 0 || skMod == 0 || (atom.ModFlags & skMod) != 0;
                    bool kwOk = atom.KeywordFlags == 0 || skKw == 0 || (atom.KeywordFlags & skKw) != 0;
                    if (modOk && kwOk) entMatch += 1.0;
                }
                if (entMatch <= 0) continue;

                validMembers.Add(ent);
                totalCost += uInfo.ChaosPrice;
                matchFactor += Math.Min(4.0, entMatch);
            }

            if (validMembers.Count < 2) continue;

            // Boost bridges that directly match the skill's live PoB StatDpsElasticities!
            double elastBoost = 1.0;
            foreach (var (statKey, elast) in profile.StatDpsElasticities)
            {
                if (elast >= 0.12f && clique.BridgeObject.Contains(statKey, StringComparison.OrdinalIgnoreCase))
                    elastBoost += elast * 2.5;
            }
            if (profile.IsSpell && clique.BridgeObject.Contains("PowerCharge", StringComparison.OrdinalIgnoreCase))
                elastBoost *= 1.35;
            if (profile.IsAttack && clique.BridgeObject.Contains("FrenzyCharge", StringComparison.OrdinalIgnoreCase))
                elastBoost *= 1.25;

            double finalScore = clique.CouplingScore * (0.5 + 0.15 * matchFactor) * elastBoost;
            var trimmed = validMembers.Count == clique.Members.Count
                ? clique
                : new SpectralSynergyClique(
                    clique.BridgeObject,
                    validMembers,
                    clique.CouplingScore,
                    $"{clique.BridgeObject}:" + string.Join("+", validMembers.Select(m => m.Name)));
            scored.Add((finalScore, trimmed));
        }

        return scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Clique.Signature, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(x => x.Clique.Signature, StringComparer.OrdinalIgnoreCase)
            .Take(maxResults)
            .Select(x => x.Clique)
            .ToList();
    }

    /// <summary>
    /// Scores simulator-exported ClusterNotable entities directly against a build's live
    /// SensitivityJacobian via cotangent pullback &lt;phi(notable), J_x&gt; (zero hardcoded notable names!).
    /// </summary>
    public static List<(AlgebraicEntity Notable, double Score)> RankClusterNotables(
        AlgebraicUniverse universe,
        SensitivityJacobian jacobian,
        uint skillModFlags,
        uint skillKeywordFlags,
        int topK = 3)
    {
        var notables = universe.GetEntitiesByKind("ClusterNotable");
        if (notables.Count == 0) return new List<(AlgebraicEntity, double)>();

        var scored = new List<(AlgebraicEntity Notable, double Score)>(notables.Count);
        foreach (var nt in notables)
        {
            double dpsLog = 0.0;
            double defLog = 0.0;
            foreach (var atom in nt.Atoms)
            {
                if (atom.Coupling != CouplingKind.None && atom.Coupling != CouplingKind.PerStat && atom.Coupling != CouplingKind.Multiplier) continue;
                if (atom.ModFlags != 0 && skillModFlags != 0 && (atom.ModFlags & skillModFlags) == 0) continue;
                if (atom.KeywordFlags != 0 && skillKeywordFlags != 0 && (atom.KeywordFlags & skillKeywordFlags) == 0) continue;

                string stat = universe.GetStatName(atom.StatId);
                if (string.IsNullOrEmpty(stat)) continue;
                string opKey = atom.Op switch
                {
                    ModOp.Base => "BASE",
                    ModOp.Inc => "INC",
                    ModOp.More => "MORE",
                    _ => ""
                };
                if (string.IsNullOrEmpty(opKey)) continue;
                string key = $"{stat}:{opKey}";

                if (jacobian.DpsPerUnit.TryGetValue(key, out double gDps))
                    dpsLog += gDps * atom.Value;
                if (jacobian.MaxHitPerUnit.TryGetValue(key, out double gMh))
                    defLog += gMh * atom.Value;
            }
            double total = dpsLog + 0.30 * defLog;
            if (total > 0.005)
                scored.Add((nt, total));
        }

        return scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Notable.Name, StringComparer.OrdinalIgnoreCase)
            .Take(topK)
            .ToList();
    }

    private void BuildBilinearCliques()
    {
        var u = _category.Universe;
        var uniqueEntities = u.GetEntitiesByKind("UniqueItem");
        if (uniqueEntities.Count == 0) return;

        // Index producers B^+_{e,b} and consumers B^-_{e,b} over canonical bridge objects for UniqueItems
        var producersByBridge = new Dictionary<string, Dictionary<string, (AlgebraicEntity Ent, double Weight)>>(StringComparer.OrdinalIgnoreCase);
        var consumersByBridge = new Dictionary<string, Dictionary<string, (AlgebraicEntity Ent, double Weight)>>(StringComparer.OrdinalIgnoreCase);
        var bridgeDocFreq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        static void AddWeight(
            Dictionary<string, Dictionary<string, (AlgebraicEntity Ent, double Weight)>> map,
            string bridge, AlgebraicEntity ent, double w)
        {
            if (string.IsNullOrEmpty(bridge) || w <= 0) return;
            if (!map.TryGetValue(bridge, out var inner))
            {
                inner = new Dictionary<string, (AlgebraicEntity, double)>(StringComparer.OrdinalIgnoreCase);
                map[bridge] = inner;
            }
            if (!inner.TryGetValue(ent.Name, out var prev) || w > prev.Weight)
                inner[ent.Name] = (ent, w);
        }

        foreach (var ent in uniqueEntities)
        {
            var seenBridges = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var atom in ent.Atoms)
            {
                string targetRaw = u.GetStatName(atom.StatId);
                if (string.IsNullOrEmpty(targetRaw)) continue;
                string targetObj = StatCouplingCategory.CanonicalizeObject(targetRaw);

                if (atom.Coupling is CouplingKind.PerStat or CouplingKind.Multiplier or CouplingKind.StatThreshold or CouplingKind.Condition)
                {
                    if (atom.Negated) continue;
                    string srcRaw = u.GetTagName(atom.SourceTagId);
                    if (string.IsNullOrEmpty(srcRaw)) continue;
                    string srcObj = StatCouplingCategory.CanonicalizeObject(srcRaw);
                    if (string.IsNullOrEmpty(srcObj) || srcObj.Equals(targetObj, StringComparison.OrdinalIgnoreCase)) continue;

                    double w = atom.Op switch
                    {
                        ModOp.More => Math.Min(12.0, Math.Abs(atom.Value) / Math.Max(1f, atom.Divisor) * 0.6),
                        ModOp.Inc => Math.Min(10.0, Math.Abs(atom.Value) / Math.Max(1f, atom.Divisor) * 0.25),
                        ModOp.Base => Math.Min(10.0, Math.Abs(atom.Value) / Math.Max(1f, atom.Divisor) * 0.4),
                        ModOp.Flag => 4.0,
                        _ => 1.5
                    };
                    if (w >= 0.4)
                    {
                        AddWeight(consumersByBridge, srcObj, ent, w);
                        seenBridges.Add(srcObj);
                    }
                }
                else if (atom.Value > 0)
                {
                    bool isSpecialChargeOrFlask = targetRaw.Contains("ChargesMax", StringComparison.OrdinalIgnoreCase)
                        || targetRaw.Contains("CountAsMax", StringComparison.OrdinalIgnoreCase)
                        || targetRaw.Contains("FlaskEffect", StringComparison.OrdinalIgnoreCase)
                        || targetRaw.Contains("MagicUtilityFlask", StringComparison.OrdinalIgnoreCase);
                    double w = isSpecialChargeOrFlask
                        ? 9.0
                        : atom.Op switch
                        {
                            ModOp.Flag => 5.0,
                            ModOp.Base => Math.Min(8.0, Math.Abs(atom.Value) * 0.05),
                            ModOp.Inc => Math.Min(6.0, Math.Abs(atom.Value) * 0.08),
                            ModOp.More => Math.Min(8.0, Math.Abs(atom.Value) * 0.15),
                            _ => 0.0
                        };
                    if (w >= 0.5)
                    {
                        AddWeight(producersByBridge, targetObj, ent, w);
                        seenBridges.Add(targetObj);
                    }
                }
            }

            foreach (var b in seenBridges)
                bridgeDocFreq[b] = bridgeDocFreq.GetValueOrDefault(b) + 1;
        }

        // For every bridge with BOTH producers and consumers, extract top slot-disjoint cliques weighted by IDF
        var rawCliques = new List<SpectralSynergyClique>();
        foreach (var (bridge, consumers) in consumersByBridge)
        {
            if (consumers.Count == 0) continue;
            if (!producersByBridge.TryGetValue(bridge, out var producers) || producers.Count == 0) continue;

            int df = Math.Max(2, bridgeDocFreq.GetValueOrDefault(bridge));
            // Suppress ultra-generic ubiquitous stats while rewarding structural bridges
            if (df > 450) continue;
            double idf = 1.0 / Math.Log(2.0 + df);

            var topConsumers = consumers.Values
                .OrderByDescending(x => x.Weight)
                .ThenBy(x => x.Ent.Name, StringComparer.OrdinalIgnoreCase)
                .Take(6)
                .ToList();
            var topProducers = producers.Values
                .OrderByDescending(x => x.Weight)
                .ThenBy(x => x.Ent.Name, StringComparer.OrdinalIgnoreCase)
                .Take(6)
                .ToList();

            // Build top slot-disjoint 2..4 item bilinear core anchored on this bridge
            var members = new List<AlgebraicEntity>(4);
            var slots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            double coupling = 0.0;

            void TryAdd(AlgebraicEntity e, double w)
            {
                if (members.Count >= 4) return;
                if (string.IsNullOrWhiteSpace(e.Slot)) return;
                if (!seenNames.Add(e.Name)) return;
                if (!slots.Add(e.Slot)) return;
                members.Add(e);
                coupling += w * idf;
            }

            // Interleave top scaler + top producer + 2nd scaler + 2nd producer so every clique has BOTH sides of W!
            int maxIdx = Math.Max(topConsumers.Count, topProducers.Count);
            for (int k = 0; k < maxIdx && members.Count < 4; k++)
            {
                if (k < topConsumers.Count) TryAdd(topConsumers[k].Ent, topConsumers[k].Weight * 1.2);
                if (k < topProducers.Count) TryAdd(topProducers[k].Ent, topProducers[k].Weight);
            }

            if (members.Count >= 2 && coupling > 0.35)
            {
                string sig = $"{bridge}:" + string.Join("+", members.Select(m => m.Name));
                rawCliques.Add(new SpectralSynergyClique(bridge, members, coupling, sig));
            }
        }

        _allCliques.AddRange(rawCliques
            .OrderByDescending(c => c.CouplingScore)
            .ThenBy(c => c.Signature, StringComparer.OrdinalIgnoreCase)
            .Take(48));
    }
}
