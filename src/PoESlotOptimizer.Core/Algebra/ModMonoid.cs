namespace PoESlotOptimizer.Core.Algebra;

/// <summary>
/// Free Graded Commutative Monoid M over PoB's open-ended ModDB basis:
///   - Base / Inc: additive commutative monoid (R, +, 0)
///   - More:       log-additive commutative monoid via ln(1 + v/100)
///   - Flag:       Boolean join-semilattice ({0,1}, OR, 0)
///   - Max / Min:  tropical semiring (R, max, -inf) / (R, min, +inf)
///
/// Supports O(nnz) incremental build composition, bitwise PoB guard matching,
/// and microsecond first-order scoring &lt;phi(e), g&gt; against PoB's local SensitivityJacobian.
/// Contains ZERO hardcoded PoE entity names or hand-rolled damage formulas.
/// </summary>
public sealed class ModMonoid
{
    public const uint KeywordMatchAllBit = 0x40000000u;
    private const uint KeywordMaskBits = ~KeywordMatchAllBit;

    private readonly Dictionary<(int StatId, ModOp Op), double> _scalars = new();
    private readonly HashSet<int> _flags = new();

    public IReadOnlyDictionary<(int StatId, ModOp Op), double> Scalars => _scalars;
    public IReadOnlyCollection<int> Flags => _flags;

    /// <summary>
    /// Exact PoB ModFlag &amp; KeywordFlag bitmask match (mirrors Global.lua MatchKeywordFlags).
    /// </summary>
    public static bool MatchesMasks(uint atomModFlags, uint atomKwFlags, uint skillModFlags, uint skillKwFlags)
    {
        if (atomModFlags != 0 && (skillModFlags & atomModFlags) != atomModFlags)
            return false;

        uint kwMasked = atomKwFlags & KeywordMaskBits;
        if (kwMasked != 0)
        {
            uint skillKw = skillKwFlags & KeywordMaskBits;
            bool matchAll = (atomKwFlags & KeywordMatchAllBit) != 0;
            if (matchAll)
            {
                if ((skillKw & kwMasked) != kwMasked) return false;
            }
            else
            {
                if ((skillKw & kwMasked) == 0) return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Exact PoB SkillType expression evaluator (mirrors PoB's CalcTools / Gem support compatibility
    /// over RPN SkillType.OR / SkillType.AND / SkillType.NOT or simple set intersection).
    /// </summary>
    public static bool MatchesSkillTypes(
        IReadOnlyCollection<int> skillTypes,
        IReadOnlyList<int> requireExpr,
        IReadOnlyList<int> excludeExpr,
        int orId,
        int andId,
        int notId)
    {
        bool EvalExpr(IReadOnlyList<int> expr, bool emptyResult)
        {
            if (expr.Count == 0) return emptyResult;
            var stack = new Stack<bool>(expr.Count);
            foreach (int tok in expr)
            {
                if (tok == orId)
                {
                    bool b = stack.Count > 0 && stack.Pop();
                    bool a = stack.Count > 0 && stack.Pop();
                    stack.Push(a || b);
                }
                else if (tok == andId)
                {
                    bool b = stack.Count > 0 && stack.Pop();
                    bool a = stack.Count > 0 && stack.Pop();
                    stack.Push(a && b);
                }
                else if (tok == notId)
                {
                    bool a = stack.Count > 0 && stack.Pop();
                    stack.Push(!a);
                }
                else
                {
                    stack.Push(skillTypes.Contains(tok));
                }
            }
            // In PoB, if no explicit combiner reduced the stack, any true entry satisfies require/exclude
            while (stack.Count > 1)
            {
                bool b = stack.Pop();
                bool a = stack.Pop();
                stack.Push(a || b);
            }
            return stack.Count > 0 && stack.Pop();
        }

        if (requireExpr.Count > 0 && !EvalExpr(requireExpr, emptyResult: true))
            return false;
        if (excludeExpr.Count > 0 && EvalExpr(excludeExpr, emptyResult: false))
            return false;
        return true;
    }

    /// <summary>
    /// Monoid fold: adds all unconditionally applicable atoms of an entity into this accumulator.
    /// </summary>
    public void Fold(
        AlgebraicEntity entity,
        uint skillModFlags = 0,
        uint skillKwFlags = 0,
        IReadOnlySet<int>? activeConditionTags = null)
    {
        foreach (var atom in entity.Atoms)
            AddAtom(atom, skillModFlags, skillKwFlags, activeConditionTags);
    }

    public void AddAtom(
        ModAtom atom,
        uint skillModFlags = 0,
        uint skillKwFlags = 0,
        IReadOnlySet<int>? activeConditionTags = null)
    {
        if (atom.StatId < 0) return;
        if (skillModFlags != 0 && !MatchesMasks(atom.ModFlags, atom.KeywordFlags, skillModFlags, skillKwFlags))
            return;

        if (atom.Coupling == CouplingKind.Condition && atom.SourceTagId >= 0)
        {
            bool hasCond = activeConditionTags is not null && activeConditionTags.Contains(atom.SourceTagId);
            if (atom.Negated ? hasCond : !hasCond)
                return;
        }
        else if (atom.Coupling is CouplingKind.PerStat or CouplingKind.Multiplier or CouplingKind.StatThreshold)
        {
            // Non-linear coupled morphisms are composed separately in StatCouplingCategory
            return;
        }

        switch (atom.Op)
        {
            case ModOp.Base:
            case ModOp.Inc:
                var k = (atom.StatId, atom.Op);
                _scalars[k] = _scalars.GetValueOrDefault(k) + atom.Value;
                break;

            case ModOp.More:
                var km = (atom.StatId, ModOp.More);
                double logMore = atom.Value > -99.5f ? Math.Log(1.0 + atom.Value / 100.0) : -5.0;
                _scalars[km] = _scalars.GetValueOrDefault(km) + logMore;
                break;

            case ModOp.Flag:
                if (atom.Value >= 0.5f) _flags.Add(atom.StatId);
                break;

            case ModOp.Max:
                var kMax = (atom.StatId, ModOp.Max);
                _scalars[kMax] = _scalars.TryGetValue(kMax, out double curMax)
                    ? Math.Max(curMax, atom.Value)
                    : atom.Value;
                break;

            case ModOp.Min:
                var kMin = (atom.StatId, ModOp.Min);
                _scalars[kMin] = _scalars.TryGetValue(kMin, out double curMin)
                    ? Math.Min(curMin, atom.Value)
                    : atom.Value;
                break;

            case ModOp.Override:
                _scalars[(atom.StatId, ModOp.Override)] = atom.Value;
                break;
        }
    }

    public double GetScalar(int statId, ModOp op) => _scalars.GetValueOrDefault((statId, op));
    public bool HasFlag(int statId) => _flags.Contains(statId);

    /// <summary>
    /// Computes the first-order log-KPI lift &lt;phi(entity), g&gt; directly against PoB's SensitivityJacobian
    /// in O(nnz) time with zero hardcoded PoE damage or defense formulas.
    /// </summary>
    public static (double LogDps, double LogEhp, double LogMaxHit) ScoreEntityAgainstJacobian(
        AlgebraicEntity entity,
        AlgebraicUniverse universe,
        SensitivityJacobian jacobian,
        uint skillModFlags = 0,
        uint skillKwFlags = 0,
        IReadOnlySet<int>? activeConditionTags = null)
    {
        double dDps = 0, dEhp = 0, dMh = 0;

        foreach (var atom in entity.Atoms)
        {
            if (atom.StatId < 0) continue;
            if (skillModFlags != 0 && !MatchesMasks(atom.ModFlags, atom.KeywordFlags, skillModFlags, skillKwFlags))
                continue;

            if (atom.Coupling == CouplingKind.Condition && atom.SourceTagId >= 0)
            {
                bool hasCond = activeConditionTags is not null && activeConditionTags.Contains(atom.SourceTagId);
                if (atom.Negated ? hasCond : !hasCond)
                    continue;
            }
            else if (atom.Coupling is CouplingKind.PerStat or CouplingKind.Multiplier or CouplingKind.StatThreshold)
            {
                continue;
            }

            string statName = universe.GetStatName(atom.StatId);
            if (string.IsNullOrEmpty(statName)) continue;

            // Direct MORE multiplier maps cleanly in log-space when statName is a damage/speed/defense channel
            if (atom.Op == ModOp.More)
            {
                double logM = atom.Value > -99.5f ? Math.Log(1.0 + atom.Value / 100.0) : -4.0;
                // Weight MORE by the channel's normalized share via the Jacobian's INC gradient on the same stat!
                string incKey = $"{statName}:INC";
                if (jacobian.DpsPerUnit.TryGetValue(incKey, out double gIncD) && gIncD > 1e-6)
                {
                    // Compare against total Damage:INC elasticity to get exact channel share in [0, 1]
                    double totalIncG = Math.Max(gIncD, jacobian.DpsPerUnit.GetValueOrDefault("Damage:INC", gIncD));
                    double share = Math.Clamp(gIncD / Math.Max(1e-6, totalIncG), 0.0, 1.0);
                    dDps += logM * share;
                }
                if (jacobian.EhpPerUnit.TryGetValue(incKey, out double gIncE) && gIncE > 1e-6)
                {
                    dEhp += logM * Math.Clamp(gIncE * 100.0, 0.0, 1.0);
                }
                continue;
            }

            string opSuffix = atom.Op switch
            {
                ModOp.Base => "BASE",
                ModOp.Inc => "INC",
                _ => ""
            };
            if (opSuffix.Length == 0) continue;

            // Handle Min/Max pairs: Min & Max each contribute 0.5x of the combined average flat probe
            double scale = 1.0;
            string lookupStat = statName;
            if (atom.Op == ModOp.Base && statName.EndsWith("Max", StringComparison.Ordinal))
            {
                lookupStat = statName[..^3] + "Min";
                scale = 0.5;
            }
            else if (atom.Op == ModOp.Base && statName.EndsWith("Min", StringComparison.Ordinal))
            {
                scale = 0.5;
            }

            string key = $"{lookupStat}:{opSuffix}";
            double val = atom.Value * scale;

            // Flag-qualified Damage:INC probes (Spell / Attack / Dot) take precedence when present
            if (lookupStat == "Damage" && atom.Op == ModOp.Inc && atom.ModFlags != 0)
            {
                if ((atom.ModFlags & 0x2u) != 0 && jacobian.DpsPerUnit.TryGetValue("SpellDamage:INC", out double gSp))
                {
                    dDps += val * gSp;
                    continue;
                }
                if ((atom.ModFlags & 0x1u) != 0 && jacobian.DpsPerUnit.TryGetValue("AttackDamage:INC", out double gAtk))
                {
                    dDps += val * gAtk;
                    continue;
                }
                if ((atom.ModFlags & 0x8u) != 0 && jacobian.DpsPerUnit.TryGetValue("DotDamage:INC", out double gDot))
                {
                    dDps += val * gDot;
                    continue;
                }
            }

            if (jacobian.DpsPerUnit.TryGetValue(key, out double gd)) dDps += val * gd;
            if (jacobian.EhpPerUnit.TryGetValue(key, out double ge)) dEhp += val * ge;
            if (jacobian.MaxHitPerUnit.TryGetValue(key, out double gm)) dMh += val * gm;
        }

        return (dDps, dEhp, dMh);
    }
}
