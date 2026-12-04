using PoESlotOptimizer.Core.Models;

namespace PoESlotOptimizer.Core.Algebra;

/// <summary>
/// Phase 4 of the Dynamic Game-Agnostic Functor Engine:
/// Legendre-Fenchel Economic Dual / Shadow-Price Frontier Solver.
///
/// Instead of evaluating one fixed synthetic budget bucket per skill, scalarizes live
/// market prices p(e) directly in the natural log-utility x log-cost metric space:
///   J_lambda(x) = ln(U(x)) - lambda * ln(p(x) + p_0)
///
/// Sweeping shadow prices lambda in { 0.65 (value/starter), 0.25 (balanced), 0.0 (ceiling) }
/// traces the true economic Pareto hull dynamically from live market prices (poe.ninja or any
/// other game economy API) with zero hardcoded currency tier walls.
///
/// Contains ZERO hardcoded game entity names.
/// </summary>
public static class EconomicFrontierSolver
{
    public readonly record struct ShadowPriceRegime(string Label, double Lambda, double BaseCostOffset);

    /// <summary>
    /// Standard 3-point Legendre-Fenchel shadow-price schedule spanning:
    ///   - Value (lambda = 0.65): steep cost elasticity -> league-starter / high DPS-per-currency gems &amp; uniques
    ///   - Balanced (lambda = 0.25): mid-endgame sweet spot -> strong upgrades without mirror-tier bloat
    ///   - Ceiling (lambda = 0.00): pure utility maximization -> uncapped multi-unique &amp; chase-item cores
    /// </summary>
    public static readonly ShadowPriceRegime[] DefaultShadowPrices =
    [
        new("Value", 0.65, 25.0),
        new("Balanced", 0.25, 40.0),
        new("Ceiling", 0.00, 40.0)
    ];

    /// <summary>
    /// Computes the Legendre-Fenchel dual objective in natural log-utility x log-cost space:
    ///   score(U, C; lambda) = ln(max(1, U)) - lambda * ln(max(1, C + p_0))
    /// </summary>
    public static double ComputeDualScore(double utility, double totalCostChaos, double lambda, double baseCostOffset = 40.0)
    {
        if (utility <= 1.0) return double.NegativeInfinity;
        double logU = Math.Log(utility);
        if (lambda <= 0.0) return logU;
        double logC = Math.Log(Math.Max(1.0, totalCostChaos + baseCostOffset));
        return logU - lambda * logC;
    }

    /// <summary>
    /// Selects the winning candidate for each shadow price lambda in DefaultShadowPrices from a
    /// pre-screened pool of (Utility, Cost) shells, returning only the DISTINCT frontier-spanning
    /// indices so Stage-2 simulator verification never wastes calls on duplicate shells.
    /// </summary>
    public static List<(int Index, ShadowPriceRegime Regime)> SelectDistinctShadowPriceWinners<T>(
        IReadOnlyList<T> candidates,
        Func<T, double> getUtility,
        Func<T, double> getCost,
        double maxBudgetChaos,
        IReadOnlyList<ShadowPriceRegime>? schedule = null)
    {
        var regimes = schedule ?? DefaultShadowPrices;
        var picked = new List<(int Index, ShadowPriceRegime Regime)>(regimes.Count);
        var seenIdx = new HashSet<int>();

        foreach (var reg in regimes)
        {
            int bestIdx = -1;
            double bestDual = double.NegativeInfinity;
            for (int i = 0; i < candidates.Count; i++)
            {
                double cost = getCost(candidates[i]);
                if (cost > maxBudgetChaos) continue;
                double util = getUtility(candidates[i]);
                double dual = ComputeDualScore(util, cost, reg.Lambda, reg.BaseCostOffset);
                if (dual > bestDual)
                {
                    bestDual = dual;
                    bestIdx = i;
                }
            }
            if (bestIdx >= 0 && seenIdx.Add(bestIdx))
                picked.Add((bestIdx, reg));
        }

        return picked;
    }
}
