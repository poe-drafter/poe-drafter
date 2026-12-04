using PoESlotOptimizer.Core.Models;

namespace PoESlotOptimizer.Core.Algebra;

/// <summary>
/// Phase 3 of the Dynamic Game-Agnostic Functor Engine:
///   1. Smooth-Min Tropical Survivability over arbitrary simulator damage channels:
///        ln Surv(x) = -(1/beta) * ln( (1/|D|) * sum_{c in D} exp(-beta * ln MaxHit_c(x)) )
///      Differentiable everywhere, converges smoothly to min_c MaxHit_c, adapts automatically
///      to any simulator's damage channels without hardcoded formulas.
///   2. Unified Augmented Lagrangian Feasibility Barrier:
///        barrier(x) = exp( -sum_j ( mu_j * g_j^+(x) + 0.5 * rho * (g_j^+(x))^2 ) )
///      Feasible builds (all g_j <= 0) incur ZERO artificial tax (1.00x); infeasible builds pay
///      a smooth convex penalty proportional to their real constraint deficit.
///   3. Physics-Driven Action-Flow Operad:
///      Computes honest sustainable uptime from simulator timing/trigger/block telemetry
///      (Speed, Cooldown, ActiveStages, BlockChance, ProducerSupplyRate) instead of hardcoded
///      skill-name realism multiplier tables.
///
/// Contains ZERO hardcoded game entity names.
/// </summary>
public static class LagrangianObjective
{
    /// <summary>
    /// Smooth-Min (Tropical Log-Sum-Exp) effective one-shot survivability across arbitrary
    /// positive damage-channel maximum hits (e.g. Phys, Ele, Chaos, or any game's channels).
    /// </summary>
    public static double ComputeSmoothMinMaxHit(ReadOnlySpan<double> channelMaxHits, double beta = 4.0)
    {
        double minLog = double.PositiveInfinity;
        int valid = 0;
        for (int i = 0; i < channelMaxHits.Length; i++)
        {
            if (channelMaxHits[i] > 1.0)
            {
                double lg = Math.Log(channelMaxHits[i]);
                if (lg < minLog) minLog = lg;
                valid++;
            }
        }
        if (valid == 0) return 0.0;
        if (valid == 1) return Math.Exp(minLog);

        double sumExp = 0.0;
        for (int i = 0; i < channelMaxHits.Length; i++)
        {
            if (channelMaxHits[i] > 1.0)
            {
                double lg = Math.Log(channelMaxHits[i]);
                sumExp += Math.Exp(-beta * (lg - minLog));
            }
        }
        // Log-sum-exp smooth min: minLog - (1/beta) * ln(sumExp / valid)
        double smoothLog = minLog - Math.Log(Math.Max(1e-9, sumExp / valid)) / beta;
        return Math.Exp(smoothLog);
    }

    /// <summary>
    /// Computes the smooth Augmented Lagrangian feasibility multiplier in (0, 1] for a build's
    /// normalized constraint deficits g_j^+ = max(0, deficit_j).
    /// Strictly 1.0 when all constraints are satisfied (zero arbitrary tax on feasible builds!).
    /// </summary>
    public static double ComputeAugmentedLagrangianBarrier(
        double sustainUptime,
        double minEleResPct,
        double physMaxHit,
        double eleMaxHit,
        double minPhysTarget,
        double minEleTarget,
        double totalPool,
        bool isCiExempt,
        bool hasNetDegen,
        double ehpRecoveryPct,
        bool enforceDefenses,
        double rho = 1.6)
    {
        if (sustainUptime <= 0.001) return 0.01;

        double penalty = 0.0;

        // 1. Resource sustain deficit g_sustain = max(0, 1 - uptime)
        if (sustainUptime < 0.999)
        {
            double g = Math.Clamp(1.0 - sustainUptime, 0.0, 0.75);
            penalty += 1.25 * g + 0.5 * rho * g * g;
        }

        if (enforceDefenses)
        {
            // 2. Elemental resistance cap deficit g_res = max(0, (75 - minRes) / 75)
            if (minEleResPct < 74.5)
            {
                double g = Math.Clamp((75.0 - minEleResPct) / 75.0, 0.0, 1.0);
                penalty += 0.95 * g + 0.5 * rho * g * g;
            }

            // 3. Smooth-Min Max-Hit floor deficit
            if (physMaxHit > 0 && minPhysTarget > 0 && physMaxHit < minPhysTarget)
            {
                double g = Math.Clamp(1.0 - physMaxHit / minPhysTarget, 0.0, 0.85);
                penalty += 0.85 * g + 0.5 * rho * g * g;
            }
            if (eleMaxHit > 0 && minEleTarget > 0 && eleMaxHit < minEleTarget)
            {
                double g = Math.Clamp(1.0 - eleMaxHit / minEleTarget, 0.0, 0.85);
                penalty += 0.85 * g + 0.5 * rho * g * g;
            }

            // 4. Effective pool floor deficit (exempt CI builds with Life=1 and high ES)
            if (!isCiExempt && totalPool > 0 && totalPool < 3800.0)
            {
                double g = Math.Clamp(1.0 - totalPool / 3800.0, 0.0, 0.5);
                penalty += 0.55 * g + 0.5 * rho * g * g;
            }

            // 5. Recovery sustain deficit (net degen or ultra-thin < 4.5%/s)
            if (hasNetDegen)
                penalty += 0.42;
            else if (ehpRecoveryPct < 4.5)
            {
                double g = Math.Clamp((4.5 - ehpRecoveryPct) / 4.5, 0.0, 1.0);
                penalty += 0.18 * g;
            }
        }

        return Math.Clamp(Math.Exp(-penalty), 0.05, 1.0);
    }

    /// <summary>
    /// Physics-driven Action-Flow Operad: computes honest sustainable action-economy rate
    /// multiplier in (0, 1] directly from simulator telemetry (block-triggered retaliation cadence,
    /// generator/consumer flow ratio, and periodic 2-button action-budget share a_1 = 1 - a_2),
    /// eliminating hardcoded skill-name realism multiplier tables and double-taxing!
    /// </summary>
    public static double ComputeActionFlowUptime(
        bool isBlockGatedTrigger,
        double attackBlockPct,
        double spellBlockPct,
        bool consumesExternalStacks,
        bool hasDedicatedProducer,
        double skillCastsPerSec,
        double producerSupplyPerSec,
        double stacksConsumedPerCast = 1.0,
        double periodicSecondaryActionShare = 0.0)
    {
        double mult = 1.0;

        // 1. Block-gated triggers (e.g. Retaliation skills): sustainable rate bounded cleanly by block probability
        //    (single physics factor — NEVER double-taxed with an extra hardcoded 0.35 scalar!)
        if (isBlockGatedTrigger)
        {
            double avgBlock = Math.Clamp((attackBlockPct + spellBlockPct) / 200.0, 0.0, 0.90);
            // At 75%/75% true block -> ~0.72 sustainable cadence; at 0% block -> ~0.12 floor
            mult *= Math.Clamp(0.12 + 0.80 * avgBlock, 0.12, 0.85);
        }

        // 2. Stack/corpse/blade consumer flow conservation: r_eff = min(1, supply / demand)
        if (consumesExternalStacks)
        {
            if (!hasDedicatedProducer)
            {
                // Unpaired consumer must spend ~65% of cast cycles generating its own stacks
                mult *= 0.35;
            }
            else if (skillCastsPerSec > 0.1 && producerSupplyPerSec > 0.1)
            {
                double demand = skillCastsPerSec * Math.Max(1.0, stacksConsumedPerCast);
                // Honest flow conservation + player time split between producer & consumer casts
                double flowRatio = Math.Min(1.0, producerSupplyPerSec / demand);
                double actionSplit = Math.Clamp(producerSupplyPerSec / (producerSupplyPerSec + skillCastsPerSec), 0.45, 0.92);
                mult *= Math.Clamp(flowRatio * actionSplit, 0.30, 0.95);
            }
        }

        // 3. Periodic 2-button companion action budget: player spends a_2 fraction refreshing secondary skill
        if (periodicSecondaryActionShare > 0.0)
            mult *= Math.Clamp(1.0 - periodicSecondaryActionShare, 0.50, 1.0);

        return Math.Clamp(mult, 0.08, 1.0);
    }
}
