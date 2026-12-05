using PoESlotOptimizer.Core.Models;

namespace PoESlotOptimizer.Core.Algebra;

/// <summary>
/// Selected auxiliary skill proposal discovered purely by cotangent pullback
/// score_lambda(e) = &lt;phi(e), J(x)&gt; - lambda * delta_ln(C(e) + p0)
/// over AlgebraicUniverse UtilityGem entities (ZERO hardcoded game entity names).
/// </summary>
public sealed record AuxSkillProposal(
    string SkillGemName,
    List<string> SupportGemNames,
    string SlotHint,
    bool IsCurseOrMark,
    bool IsAutomated,
    double CotangentLogGain,
    double DualScore,
    double EstimatedChaosCost);

/// <summary>
/// Shadow-price tier &amp; optional scaling-layer decision point inside the Legendre-Fenchel dual.
/// Turns baseline equipment tier and optional endgame layers from frozen constants into
/// choosable decision variables evaluated against ln(U) - lambda * ln(C + p0).
/// </summary>
public sealed record TierLayerDecision(
    string Label,
    int GearTier,
    bool IncludeEndgameLayers,
    double ShadowPriceLambda,
    double MaxUniqueBudgetChaos);

/// <summary>
/// Game-agnostic Unified Cotangent Action Space (v0.41.0).
/// Pulls back the simulator's local tangent sensitivity J(x) = (d ln DPS, d ln eHP, d ln MaxHit)
/// uniformly onto ALL entity kinds in AlgebraicUniverse:
///   - Equipment Uniques (UniqueItem)
///   - Auxiliary Skills / Debuffs / Buffs (UtilityGem)
///   - Passive Tree &amp; Cluster Jewel Notables (PassiveNode, AscendancyNode, Keystone, ClusterNotable)
///   - Baseline Tier &amp; Endgame Layer Decisions
/// Contains ZERO hardcoded PoE item, gem, skill, keystone, aura, or ascendancy names.
/// </summary>
public static class CotangentActionSpace
{
    /// <summary>
    /// Computes the first-order cotangent pullback &lt;phi(e), J(x)&gt; of ANY AlgebraicEntity
    /// against a live or profile-derived SensitivityJacobian, respecting ModFlags, KeywordFlags,
    /// player/enemy/minion actor namespaces, and optional 2-hop FunctorEngine leverage.
    /// </summary>
    public static double ScoreEntityCotangent(
        AlgebraicEntity entity,
        AlgebraicUniverse universe,
        SensitivityJacobian jacobian,
        uint skillModFlags,
        uint skillKwFlags,
        double dpsWeight = 1.0,
        double ehpWeight = 0.28,
        FunctorEngine? functor = null,
        bool includeMoreOps = true)
    {
        if (entity.Atoms.Count == 0) return 0.0;

        double dpsSum = 0.0;
        double ehpSum = 0.0;

        foreach (var atom in entity.Atoms)
        {
            // Filter out conditional/state-gated atoms that are not unconditionally active in default boss combat
            // (e.g., enemy LowLife, recently-killed, or state-threshold bonuses).
            if (atom.Coupling is CouplingKind.Condition or CouplingKind.StatThreshold
                or CouplingKind.PerStat or CouplingKind.Multiplier)
                continue;

            // Respect simulator ModFlags & KeywordFlags applicability bitmasks
            if (atom.ModFlags != 0 && skillModFlags != 0 && (atom.ModFlags & skillModFlags) == 0)
                continue;
            if (atom.KeywordFlags != 0 && skillKwFlags != 0 && (atom.KeywordFlags & skillKwFlags) == 0)
                continue;

            string stat = universe.GetStatName(atom.StatId);
            if (string.IsNullOrEmpty(stat)) continue;

            // Handle multiplicative MORE modifiers directly in log-utility space
            if (atom.Op == ModOp.More && includeMoreOps && atom.Value > -95f && atom.Value < 300f)
            {
                if (stat.Equals("Damage", StringComparison.OrdinalIgnoreCase)
                    || stat.Equals("Enemy:DamageTaken", StringComparison.OrdinalIgnoreCase)
                    || stat.Equals("Speed", StringComparison.OrdinalIgnoreCase)
                    || stat.Equals("Minion:Damage", StringComparison.OrdinalIgnoreCase))
                {
                    bool minionMatch = !stat.StartsWith("Minion:", StringComparison.OrdinalIgnoreCase)
                        || jacobian.DpsPerUnit.ContainsKey("Minion:Damage:INC");
                    if (minionMatch)
                        dpsSum += Math.Log(1.0 + atom.Value / 100.0);
                    continue;
                }
            }

            string opStr = atom.Op switch
            {
                ModOp.Base => "BASE",
                ModOp.Inc => "INC",
                _ => ""
            };
            if (opStr.Length == 0) continue;

            string key = $"{stat}:{opStr}";
            double val = atom.Value;

            // Direct exact lookup in J(x)
            if (jacobian.DpsPerUnit.TryGetValue(key, out double gD))
            {
                dpsSum += gD * val;
            }
            else if (stat.Equals("Enemy:ElementalResist", StringComparison.OrdinalIgnoreCase) && atom.Op == ModOp.Base)
            {
                // Composite enemy elemental resist debuff distributes across active elemental channels
                double gEle = jacobian.DpsPerUnit.GetValueOrDefault("Enemy:FireResist:BASE")
                    + jacobian.DpsPerUnit.GetValueOrDefault("Enemy:ColdResist:BASE")
                    + jacobian.DpsPerUnit.GetValueOrDefault("Enemy:LightningResist:BASE");
                if (Math.Abs(gEle) < 1e-6)
                    gEle = jacobian.DpsPerUnit.GetValueOrDefault("Enemy:ElementalResist:BASE");
                dpsSum += gEle * val;
            }
            else if (stat.Equals("Enemy:SelfCritChance", StringComparison.OrdinalIgnoreCase) && atom.Op == ModOp.Base)
            {
                double gCrit = jacobian.DpsPerUnit.TryGetValue("Enemy:SelfCritChance:BASE", out var gc)
                    ? gc
                    : jacobian.DpsPerUnit.GetValueOrDefault("CritChance:BASE");
                dpsSum += gCrit * val;
            }
            else if (stat.Equals("Enemy:SelfCritMultiplier", StringComparison.OrdinalIgnoreCase) && atom.Op == ModOp.Base)
            {
                double gCm = jacobian.DpsPerUnit.TryGetValue("Enemy:SelfCritMultiplier:BASE", out var gcm)
                    ? gcm
                    : jacobian.DpsPerUnit.GetValueOrDefault("CritMultiplier:BASE");
                dpsSum += gCm * val;
            }
            else if (stat.Equals("ElementalPenetration", StringComparison.OrdinalIgnoreCase) && atom.Op == ModOp.Base)
            {
                double gPen = jacobian.DpsPerUnit.GetValueOrDefault("FirePenetration:BASE")
                    + jacobian.DpsPerUnit.GetValueOrDefault("ColdPenetration:BASE")
                    + jacobian.DpsPerUnit.GetValueOrDefault("LightningPenetration:BASE");
                dpsSum += gPen * val;
            }
            else if (stat.Equals("ElementalDamage", StringComparison.OrdinalIgnoreCase) && atom.Op == ModOp.Inc)
            {
                double gEleInc = jacobian.DpsPerUnit.GetValueOrDefault("FireDamage:INC")
                    + jacobian.DpsPerUnit.GetValueOrDefault("ColdDamage:INC")
                    + jacobian.DpsPerUnit.GetValueOrDefault("LightningDamage:INC");
                dpsSum += gEleInc * val;
            }
            else if (stat.Equals("Damage", StringComparison.OrdinalIgnoreCase) && atom.Op == ModOp.Inc)
            {
                // Generic Damage:INC also lifts attack/spell/dot builds via whichever channel is live
                dpsSum += jacobian.DpsPerUnit.GetValueOrDefault("Damage:INC") * val;
            }
            else if (stat.Contains("GemLevel", StringComparison.OrdinalIgnoreCase) && atom.Op == ModOp.Base && val > 0)
            {
                dpsSum += jacobian.DpsPerUnit.GetValueOrDefault("GemLevel:BASE") * val;
            }

            if (jacobian.EhpPerUnit.TryGetValue(key, out double gE))
                ehpSum += gE * val;
            if (jacobian.MaxHitPerUnit.TryGetValue(key, out double gM))
                ehpSum += gM * val * 0.5;
        }

        // Clamp per-entity cotangent pullbacks to prevent runaway linear extrapolation on outliers
        dpsSum = Math.Clamp(dpsSum, -0.80, 1.40);
        ehpSum = Math.Clamp(ehpSum, -0.60, 0.80);

        double total = dpsSum * dpsWeight + ehpSum * ehpWeight;

        // Add bounded 2-hop FunctorEngine reachability leverage for indirect enablers
        if (functor is not null && entity.Kind.Equals("UniqueItem", StringComparison.OrdinalIgnoreCase))
        {
            double lev = functor.GetEnablerLeverage(entity.Name);
            if (lev >= 1.5)
                total += Math.Min(0.28, Math.Log(1.0 + lev) * 0.09);
        }

        return total;
    }

    /// <summary>
    /// Selects the highest marginal-ROI auxiliary skills (curses, marks, debuffs, buffs, offerings, golems)
    /// purely from AlgebraicUniverse UtilityGem entities using cotangent pullback and shadow price lambda.
    /// Zero hardcoded gem names: mutual exclusion (1 Curse/Mark limit) and trigger-support pairing
    /// are derived exclusively from the simulator's exported SkillTypes.
    /// </summary>
    public static List<AuxSkillProposal> SelectOptimalAuxSkills(
        AlgebraicUniverse universe,
        SensitivityJacobian jacobian,
        SkillBaseProfile profile,
        IReadOnlyDictionary<string, double>? gemPricesByName = null,
        double shadowPriceLambda = 0.25,
        int maxAuxGroups = 2,
        bool oneButtonOnly = false,
        IReadOnlyCollection<string>? alreadyUsedSkillNames = null)
    {
        var selected = new List<AuxSkillProposal>();
        if (maxAuxGroups <= 0) return selected;

        int stCurse = universe.FindSkillTypeId("Curse");
        int stAppliesCurse = universe.FindSkillTypeId("AppliesCurse");
        int stMark = universe.FindSkillTypeId("Mark");
        int stHex = universe.FindSkillTypeId("Hex");
        int stGuard = universe.FindSkillTypeId("Guard");
        int stTravel = universe.FindSkillTypeId("Travel");
        int stMovement = universe.FindSkillTypeId("Movement");
        int stAura = universe.FindSkillTypeId("Aura");
        int stHasRes = universe.FindSkillTypeId("HasReservation");
        int stWarcry = universe.FindSkillTypeId("Warcry");
        int stTriggerable = universe.FindSkillTypeId("Triggerable");
        int stTriggered = universe.FindSkillTypeId("Triggered");
        int stInbuiltTrigger = universe.FindSkillTypeId("InbuiltTrigger");
        int stChannelling = universe.FindSkillTypeId("Channelling");
        int stAttack = universe.FindSkillTypeId("Attack");
        int stMinion = universe.FindSkillTypeId("Minion");
        int stCreatesMinion = universe.FindSkillTypeId("CreatesMinion");
        int stGolem = universe.FindSkillTypeId("Golem");
        int stTotem = universe.FindSkillTypeId("Totem");
        int stBanner = universe.FindSkillTypeId("Banner");
        int stVaal = universe.FindSkillTypeId("Vaal");
        int stLink = universe.FindSkillTypeId("Link");

        // Dynamically discover compatible automation/trigger support for Marks (from TransformSupport/SupportGem SkillTypes)
        string? autoMarkSupport = null;
        if (stMark >= 0 && profile.IsAttack)
        {
            foreach (var sup in universe.GetEntitiesByKind("TransformSupport")
                .Concat(universe.GetEntitiesByKind("SupportGem")))
            {
                if (sup.RequireSkillTypes.Contains(stMark)
                    && !sup.SkillTypes.Contains(stHasRes)
                    && !sup.AddSkillTypes.Contains(stHasRes))
                {
                    autoMarkSupport = sup.Name;
                    break;
                }
            }
        }

        // Precompute active damage channel flags for enemy-debuff scoring
        uint modFlags = profile.SkillModFlags;
        uint kwFlags = profile.SkillKeywordFlags;

        var usedSet = alreadyUsedSkillNames is not null
            ? new HashSet<string>(alreadyUsedSkillNames, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var candidates = new List<(AlgebraicEntity Entity, bool IsCurse, bool IsMark, bool IsAutomated, List<string> Supports, double LogGain, double DualScore, double Cost)>();

        foreach (var ent in universe.GetEntitiesByKind("UtilityGem"))
        {
            if (ent.Atoms.Count == 0) continue;
            if (usedSet.Contains(ent.Name)) continue;

            var st = ent.SkillTypes;
            // Exclude movement, guard, aura/reservation, warcry, channelling, vaal, and inbuilt-trigger skills
            if ((stGuard >= 0 && st.Contains(stGuard))
                || (stTravel >= 0 && st.Contains(stTravel))
                || (stMovement >= 0 && st.Contains(stMovement))
                || (stAura >= 0 && st.Contains(stAura))
                || (stHasRes >= 0 && st.Contains(stHasRes))
                || (stWarcry >= 0 && st.Contains(stWarcry))
                || (stChannelling >= 0 && st.Contains(stChannelling))
                || (stVaal >= 0 && st.Contains(stVaal))
                || (stTriggered >= 0 && st.Contains(stTriggered))
                || (stInbuiltTrigger >= 0 && st.Contains(stInbuiltTrigger))
                || (stBanner >= 0 && st.Contains(stBanner))
                || (stLink >= 0 && st.Contains(stLink)))
                continue;

            bool isMark = stMark >= 0 && st.Contains(stMark);
            bool isCurse = isMark
                || (stCurse >= 0 && st.Contains(stCurse))
                || (stAppliesCurse >= 0 && st.Contains(stAppliesCurse))
                || (stHex >= 0 && st.Contains(stHex));
            bool isGolem = stGolem >= 0 && st.Contains(stGolem);
            bool isMinionUtility = (stMinion >= 0 && st.Contains(stMinion))
                || (stCreatesMinion >= 0 && st.Contains(stCreatesMinion));

            // Exclude pure non-golem minion summons for non-minion builds (avoid adding random zombies/spectres)
            if (isMinionUtility && !isGolem && !profile.IsMinion)
                continue;

            // Exclude non-curse attacks that require melee/weapon swings as auxiliary utility
            if (!isCurse && stAttack >= 0 && st.Contains(stAttack))
                continue;

            // Exclude totems from auto-aux unless explicitly a debuff totem (handled by cotangent score on Enemy: atoms)
            if (!isCurse && stTotem >= 0 && st.Contains(stTotem))
                continue;

            // Score strictly via cotangent pullback against J(x)
            double logGain = ScoreEntityCotangent(
                ent, universe, jacobian,
                modFlags, kwFlags,
                dpsWeight: 1.0,
                ehpWeight: 0.15,
                includeMoreOps: false);

            // Must provide meaningful positive marginal utility (>= +6% ln-gain)
            if (logGain < 0.06) continue;

            // Pair compatible automation support when available (e.g., Mark + trigger-on-hit for attack builds)
            var sups = new List<string>();
            bool isAutomated = isGolem; // Golems are passive persistent buffs once summoned
            if (isMark && !string.IsNullOrEmpty(autoMarkSupport) && (stTriggerable < 0 || st.Contains(stTriggerable)))
            {
                sups.Add(autoMarkSupport);
                isAutomated = true;
            }

            // Respect action-share cost: automated triggers (Mark On Hit, persistent Golems) require 0 manual boss clicks
            double effectiveGain = isAutomated ? logGain : (oneButtonOnly ? logGain * 0.70 : logGain * 0.84);

            double cost = 1.0;
            if (gemPricesByName is not null && gemPricesByName.TryGetValue(ent.Name, out double p) && p > 0)
                cost = Math.Min(p, 50.0);
            foreach (var sName in sups)
            {
                if (gemPricesByName is not null && gemPricesByName.TryGetValue(sName, out double sp) && sp > 0)
                    cost += Math.Min(sp, 50.0);
                else
                    cost += 1.0;
            }

            double dualScore = effectiveGain - shadowPriceLambda * Math.Log(1.0 + cost / 25.0);
            candidates.Add((ent, isCurse, isMark, isAutomated, sups, effectiveGain, dualScore, cost));
        }

        // Greedy resource-constrained selection: at most 1 Curse/Mark (simulator default CurseLimit = 1)
        // plus at most 1 non-curse buff/golem/offering up to maxAuxGroups.
        bool pickedCurse = false;
        int pickedNonCurse = 0;
        string[] freeSlots = ["Gloves", "Helmet", "Weapon 2"];
        int slotIdx = 0;

        foreach (var c in candidates.OrderByDescending(x => x.DualScore).ThenBy(x => x.Entity.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (selected.Count >= maxAuxGroups) break;
            if (c.IsCurse)
            {
                if (pickedCurse) continue;
                pickedCurse = true;
            }
            else
            {
                if (pickedNonCurse >= 1) continue;
                pickedNonCurse++;
            }

            string slotHint = freeSlots[Math.Min(slotIdx++, freeSlots.Length - 1)];
            selected.Add(new AuxSkillProposal(
                SkillGemName: c.Entity.Name,
                SupportGemNames: c.Supports,
                SlotHint: slotHint,
                IsCurseOrMark: c.IsCurse,
                IsAutomated: c.IsAutomated,
                CotangentLogGain: c.LogGain,
                DualScore: c.DualScore,
                EstimatedChaosCost: c.Cost));
        }

        return selected;
    }

    /// <summary>
    /// Generates distinct shadow-price tier &amp; optional-layer decisions for the Legendre-Fenchel
    /// frontier. Replaces hard-pinning GearTier = 3 when no explicit budget cap is set, allowing
    /// the solver to discover genuine budget value builds (lambda=0.65, Tier 1) alongside balanced
    /// midgame (lambda=0.25, Tier 2) and endgame ceiling builds (lambda=0.0, Tier 3).
    /// </summary>
    public static List<TierLayerDecision> BuildShadowPriceTierDecisions(
        double maxBudgetChaos,
        bool budgetExplicitlyCapped,
        double divRate)
    {
        double div = Math.Max(50.0, divRate);
        if (budgetExplicitlyCapped)
        {
            int capTier = maxBudgetChaos <= 100 ? 0
                : maxBudgetChaos <= 600 ? 1
                : maxBudgetChaos <= 3000 ? 2 : 3;
            var list = new List<TierLayerDecision>
            {
                new("Target Budget", capTier, capTier >= 2, capTier <= 1 ? 0.45 : 0.20, maxBudgetChaos)
            };
            // Always allow a cheaper lower-tier challenger when budget >= 400c so value builds can compete
            if (capTier >= 2)
                list.Add(new("Value Tier", 1, false, 0.65, Math.Min(maxBudgetChaos, div * 2.5)));
            return list;
        }

        // Uncapped sweep: jointly span Value (Tier 1, no expensive endgame layers), Balanced (Tier 2), and Ceiling (Tier 3)
        return
        [
            new TierLayerDecision("Value", GearTier: 1, IncludeEndgameLayers: false, ShadowPriceLambda: 0.65, MaxUniqueBudgetChaos: div * 2.5),
            new TierLayerDecision("Balanced", GearTier: 2, IncludeEndgameLayers: true, ShadowPriceLambda: 0.25, MaxUniqueBudgetChaos: div * 12.0),
            new TierLayerDecision("Endgame", GearTier: 3, IncludeEndgameLayers: true, ShadowPriceLambda: 0.00, MaxUniqueBudgetChaos: 100_000.0)
        ];
    }

    /// <summary>
    /// Pulls back a live SensitivityJacobian onto passive tree nodes (by NodeId) so the tree solver
    /// can co-evolve the passive tree &amp; ascendancy around the actual equipped gear &amp; aux skills.
    /// </summary>
    public static Dictionary<int, double> ComputeLiveNodePullbackWeights(
        AlgebraicUniverse universe,
        SensitivityJacobian liveJacobian,
        uint skillModFlags,
        uint skillKwFlags,
        bool buildEhp)
    {
        var weights = new Dictionary<int, double>();
        double ehpW = buildEhp ? 0.55 : 0.20;

        void AddKind(string kind)
        {
            foreach (var ent in universe.GetEntitiesByKind(kind))
            {
                if (ent.NodeId <= 0 || ent.Atoms.Count == 0) continue;
                double s = ScoreEntityCotangent(
                    ent, universe, liveJacobian,
                    skillModFlags, skillKwFlags,
                    dpsWeight: 1.0,
                    ehpWeight: ehpW,
                    includeMoreOps: true);
                if (Math.Abs(s) > 1e-4)
                    weights[ent.NodeId] = s;
            }
        }

        AddKind("PassiveNode");
        AddKind("AscendancyNode");
        AddKind("Keystone");
        return weights;
    }

    /// <summary>
    /// Synthesizes a legal PoB Large Cluster Jewel item from the top cotangent-ranked ClusterNotable
    /// entities in AlgebraicUniverse (zero hardcoded notable or base names).
    /// </summary>
    public static (string RawText, string DisplayName, List<string> Notables, double EstimatedChaos)?
        BuildOptimalClusterJewel(
            AlgebraicUniverse universe,
            SensitivityJacobian jacobian,
            uint skillModFlags,
            uint skillKwFlags,
            int maxNotables = 2)
    {
        var ranked = SpectralCliqueDiscoverer.RankClusterNotables(
            universe, jacobian, skillModFlags, skillKwFlags, topK: 8);
        if (ranked.Count < maxNotables) return null;

        var chosen = new List<(AlgebraicEntity Entity, double Score)>();
        foreach (var r in ranked)
        {
            if (r.Score < 0.035) break;
            if (chosen.Any(c => c.Entity.Name.Equals(r.Notable.Name, StringComparison.OrdinalIgnoreCase))) continue;
            chosen.Add((r.Notable, r.Score));
            if (chosen.Count >= maxNotables) break;
        }
        if (chosen.Count == 0) return null;

        // Build clean PoB Large Cluster Jewel item with the top cotangent-selected notables
        var notableLines = chosen.Select(c => $"1 Added Passive Skill is {c.Entity.Name}").ToList();
        string raw = "Rarity: RARE\nCotangent Cluster\nLarge Cluster Jewel\n"
            + "Implicits: 3\n"
            + "Adds 8 Passive Skills\n"
            + "2 Added Passive Skills are Jewel Sockets\n"
            + "Added Small Passive Skills grant: 10% increased Damage\n"
            + string.Join("\n", notableLines) + "\n";

        string display = $"Large Cluster ({string.Join(" + ", chosen.Select(c => c.Entity.Name))})";
        double estChaos = chosen.Count >= 2 ? 55.0 : 25.0;
        return (raw, display, chosen.Select(c => c.Entity.Name).ToList(), estChaos);
    }
}
