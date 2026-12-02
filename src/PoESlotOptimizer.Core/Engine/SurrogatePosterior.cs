using System.Collections.Concurrent;
using PoESlotOptimizer.Core.Models;

namespace PoESlotOptimizer.Core.Engine;

/// <summary>
/// Shared Empirical-Bayes Surrogate Posterior over PoB-vs-Matrix log-residuals:
///   log F_hat(x | S) = log f_matrix(x; A, B*S) + sum_{k in x} Delta_k +/- beta * sigma(x)
///
/// Unifies all three solver regimes (Global Frontier, Guided Plan, Local Trust-Region Optimizer):
///   - E-step PoB evaluations update per-unique, per-support, and per-regime log-residuals Delta_k
///     and shrink epistemic uncertainty sigma_k.
///   - Positive PoB surprises (custom triggers, unmodeled mods) automatically get exploited on the
///     next M-step round; bait uniques that flop in PoB self-eliminate without hard-coded blacklists.
///   - UCB acquisition (beta > 0) allocates targeted exploration budget to high-uncertainty items.
/// </summary>
public sealed class SurrogatePosterior
{
    public sealed record ResidualEntry(
        string Key,
        double SumLogResidual,
        double SumSqLogResidual,
        int Observations);

    // Prior shrinkage pseudo-count (smooths noisy single-point residuals, converges quickly by n >= 3)
    private const double PriorStrength = 2.0;
    private const double MinLogDelta = -1.10; // ~0.33x floor
    private const double MaxLogDelta = +0.75; // ~2.12x ceiling
    private const double DefaultPriorSigma = 0.14;
    private const double ComplexItemPriorSigma = 0.30;

    private readonly ConcurrentDictionary<string, ResidualEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Minimum observations required before applying a non-zero residual delta (1 for in-skill EM Round 2,
    /// 2 for cross-run persistent priors so single-run noise never causes deterministic drift).
    /// </summary>
    public int MinObservationsForDelta { get; set; } = 1;

    public int EntryCount => _entries.Count;

    public static string UniqueKey(string uniqueName) => $"U:{uniqueName}";
    public static string SupportKey(string supportName) => $"S:{supportName}";
    public static string RegimeKey(string regime) => $"R:{regime}";

    /// <summary>
    /// Creates an immutable point-in-time copy of the posterior so parallel M-steps are
    /// 100% deterministic within each EM round.
    /// </summary>
    public SurrogatePosterior Snapshot(int? overrideMinObservations = null)
    {
        var copy = new SurrogatePosterior { MinObservationsForDelta = overrideMinObservations ?? MinObservationsForDelta };
        foreach (var kv in _entries)
            copy._entries[kv.Key] = kv.Value;
        return copy;
    }

    public void MergeObservations(IEnumerable<(string Key, double LogResidual)> observations)
    {
        foreach (var (key, logResid) in observations)
            RecordObservation(key, logResid);
    }

    public void LoadEntries(IEnumerable<ResidualEntry> entries)
    {
        foreach (var e in entries)
        {
            if (e.Observations > 0 && !string.IsNullOrWhiteSpace(e.Key))
                _entries[e.Key] = e;
        }
    }

    public List<ResidualEntry> ExportEntries() =>
        _entries.Values
            .OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public void Clear() => _entries.Clear();

    /// <summary>
    /// Posterior mean log-residual Delta_k for a single feature key (0.0 if unseen or below MinObservationsForDelta).
    /// </summary>
    public double GetLogDelta(string key)
    {
        if (!_entries.TryGetValue(key, out var e) || e.Observations < MinObservationsForDelta)
            return 0.0;
        double mean = e.SumLogResidual / (e.Observations + PriorStrength);
        return Math.Clamp(mean, MinLogDelta, MaxLogDelta);
    }

    /// <summary>
    /// Posterior epistemic uncertainty sigma_k for UCB acquisition (higher for unseen or complex items).
    /// Holds steady at the structural prior until MinObservationsForDelta observations accumulate so
    /// single-skill back-and-forth runs stay 100% cache-deterministic while multi-skill sweeps adapt cleanly.
    /// </summary>
    public double GetUncertainty(string key, bool isComplexModItem = false)
    {
        double priorSig = isComplexModItem ? ComplexItemPriorSigma : DefaultPriorSigma;
        if (!_entries.TryGetValue(key, out var e) || e.Observations < MinObservationsForDelta)
            return priorSig;

        double shrunkPrior = priorSig / Math.Sqrt(1.0 + e.Observations);
        double mean = e.SumLogResidual / e.Observations;
        double empVar = Math.Max(0.0, e.SumSqLogResidual / e.Observations - mean * mean);
        double empSe = Math.Sqrt(empVar / (e.Observations + 2.0));
        return Math.Clamp(shrunkPrior + empSe, 0.02, 0.45);
    }

    /// <summary>
    /// Calibrated + UCB multiplicative factor for a single unique item during fast M-step screening.
    /// When beta == 0: pure calibrated exploitation. When beta > 0: UCB exploration bonus.
    /// </summary>
    public double GetUniqueAcquisitionMultiplier(
        string uniqueName,
        double ucbBeta = 0.0,
        bool isComplexModItem = false)
    {
        string k = UniqueKey(uniqueName);
        double logDelta = GetLogDelta(k);
        double bonus = ucbBeta > 0.0 ? ucbBeta * GetUncertainty(k, isComplexModItem) : 0.0;
        double totalLog = Math.Clamp(logDelta + bonus, -1.20, 1.05);
        return Math.Exp(totalLog);
    }

    /// <summary>
    /// Computes the calibrated + UCB acquisition score for a full build shell:
    ///   F_acq(x; beta) = matrixDps * exp(sum(Delta_k) + beta * sqrt(sum(sigma_k^2)))
    /// </summary>
    public double ComputeBuildAcquisitionScore(
        double matrixDps,
        IEnumerable<string> uniqueNames,
        IEnumerable<string>? supportNames = null,
        string? regime = null,
        double ucbBeta = 0.0,
        ModFeatureDomain? domain = null)
    {
        if (matrixDps <= 0.0) return 0.0;

        double sumDelta = 0.0;
        double sumSigmaSq = 0.0;

        foreach (var u in uniqueNames)
        {
            string k = UniqueKey(u);
            sumDelta += GetLogDelta(k);
            if (ucbBeta > 0.0)
            {
                bool complex = domain is not null
                    && domain.UniqueExtraSupports.TryGetValue(u, out var es)
                    && es.Count > 0;
                double sig = GetUncertainty(k, complex);
                sumSigmaSq += sig * sig;
            }
        }

        if (supportNames is not null)
        {
            foreach (var s in supportNames)
            {
                string k = SupportKey(s);
                sumDelta += GetLogDelta(k) * 0.5; // supports are already well-modeled by PoB ModList
                if (ucbBeta > 0.0)
                {
                    double sig = GetUncertainty(k, isComplexModItem: false) * 0.5;
                    sumSigmaSq += sig * sig;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(regime))
        {
            string rk = RegimeKey(regime);
            sumDelta += GetLogDelta(rk) * 0.35;
        }

        double ucbTerm = ucbBeta > 0.0 ? ucbBeta * Math.Sqrt(sumSigmaSq) : 0.0;
        double clampedLog = Math.Clamp(sumDelta + ucbTerm, -1.45, 1.15);
        return matrixDps * Math.Exp(clampedLog);
    }

    /// <summary>
    /// Scale-invariant Difference-in-Differences E-step update:
    ///   r_true = [log(PoB(x) / PoB(x_ref))] - [log(RawMatrix(x) / RawMatrix(x_ref))]
    /// Cancels out the entire skill/tree/aura/ascendancy scale constant C_skill identically to zero,
    /// isolating ONLY the true PoB-vs-Matrix discrepancy of the equipped uniques &amp; regime!
    /// Returns the list of (FeatureKey, LogResidual) pairs recorded so callers can merge deterministically.
    /// </summary>
    public List<(string Key, double LogResidual)> ObserveRelativeBuildGain(
        IReadOnlyCollection<string> uniqueNames,
        string? regime,
        double rawMatrixDps,
        double actualPoBDps,
        double refRawMatrixDps,
        double refActualPoBDps)
    {
        var recorded = new List<(string Key, double LogResidual)>();
        if (rawMatrixDps <= 1.0 || refRawMatrixDps <= 1.0 || refActualPoBDps <= 1.0)
            return recorded;

        double predLogGain = Math.Log(rawMatrixDps / refRawMatrixDps);
        double actualLogGain = actualPoBDps <= 1.0
            ? -2.4
            : Math.Log(actualPoBDps / refActualPoBDps);
        double logResid = Math.Clamp(actualLogGain - predLogGain, -2.2, 1.4);

        if (uniqueNames.Count > 0)
        {
            // Difference-in-Differences (cand vs 0-unique ref) cancels out skill & base-regime scale;
            // assign credit cleanly to the equipped uniques that actually differed!
            double share = logResid / Math.Sqrt(uniqueNames.Count);
            foreach (var u in uniqueNames)
            {
                string uk = UniqueKey(u);
                RecordObservation(uk, share);
                recorded.Add((uk, share));
            }
        }
        else if (!string.IsNullOrWhiteSpace(regime))
        {
            string rk = RegimeKey(regime);
            RecordObservation(rk, logResid * 0.45);
            recorded.Add((rk, logResid * 0.45));
        }
        return recorded;
    }

    /// <summary>
    /// Within-skill centered log-residual update when no 0-unique baseline is present (e.g. guided plans
    /// with pinned uniques): subtracts the skill's mean log(PoB / RawMatrix) scale constant C_skill.
    /// </summary>
    public List<(string Key, double LogResidual)> ObserveCenteredBuildResidual(
        IReadOnlyCollection<string> uniqueNames,
        string? regime,
        double rawMatrixDps,
        double actualPoBDps,
        double skillMeanLogScale)
    {
        var recorded = new List<(string Key, double LogResidual)>();
        if (rawMatrixDps <= 1.0) return recorded;

        double rawScale = actualPoBDps <= 1.0 ? skillMeanLogScale - 2.2 : Math.Log(actualPoBDps / rawMatrixDps);
        double logResid = Math.Clamp(rawScale - skillMeanLogScale, -2.2, 1.4);

        if (!string.IsNullOrWhiteSpace(regime))
        {
            string rk = RegimeKey(regime);
            RecordObservation(rk, logResid * 0.45);
            recorded.Add((rk, logResid * 0.45));
        }

        if (uniqueNames.Count > 0)
        {
            double share = logResid / Math.Sqrt(uniqueNames.Count);
            foreach (var u in uniqueNames)
            {
                string uk = UniqueKey(u);
                RecordObservation(uk, share);
                recorded.Add((uk, share));
            }
        }
        return recorded;
    }

    /// <summary>
    /// Legacy direct build observation helper (kept for compatibility; prefer ObserveRelativeBuildGain).
    /// </summary>
    public void ObserveBuildEvaluation(
        IReadOnlyCollection<string> uniqueNames,
        IReadOnlyCollection<string>? supportNames,
        string? regime,
        double matrixPredictedDps,
        double actualPoBDps)
    {
        if (matrixPredictedDps <= 1.0) return;

        // If PoB returned ~0 DPS on a non-zero matrix prediction, strongly penalize (-2.4 log ratio)
        double rawLogResid = actualPoBDps <= 1.0
            ? -2.4
            : Math.Clamp(Math.Log(actualPoBDps / matrixPredictedDps), -2.4, 1.6);

        if (!string.IsNullOrWhiteSpace(regime))
            RecordObservation(RegimeKey(regime), rawLogResid * 0.5);

        if (uniqueNames.Count > 0)
        {
            // Credit assignment proportional to 1 / sqrt(k) so multi-unique builds stay stable
            double share = rawLogResid / Math.Sqrt(uniqueNames.Count);
            foreach (var u in uniqueNames)
                RecordObservation(UniqueKey(u), share);
        }
        else if (supportNames is { Count: > 0 })
        {
            double share = rawLogResid / Math.Sqrt(supportNames.Count);
            foreach (var s in supportNames)
                RecordObservation(SupportKey(s), share * 0.5);
        }
    }

    /// <summary>
    /// Exact unconfounded single-item E-step update (e.g. from Stage 2b Leave-One-Out or
    /// Build Optimizer 1-slot unique swaps) where we know the EXACT PoB marginal multiplier
    /// of a single unique vs what the matrix predicted!
    /// </summary>
    public void ObserveSingleUniqueMarginal(
        string uniqueName,
        double matrixMarginalRatio,
        double actualPoBMarginalRatio)
    {
        if (string.IsNullOrWhiteSpace(uniqueName) || matrixMarginalRatio <= 0.05) return;
        double clampedActual = Math.Max(0.05, actualPoBMarginalRatio);
        double logResid = Math.Clamp(Math.Log(clampedActual / matrixMarginalRatio), -2.2, 1.4);
        RecordObservation(UniqueKey(uniqueName), logResid);
    }

    /// <summary>
    /// Exact single-support E-step update (e.g. from Build Optimizer 1-gem support swaps).
    /// </summary>
    public void ObserveSingleSupportMarginal(
        string supportName,
        double matrixMarginalRatio,
        double actualPoBMarginalRatio)
    {
        if (string.IsNullOrWhiteSpace(supportName) || matrixMarginalRatio <= 0.05) return;
        double clampedActual = Math.Max(0.05, actualPoBMarginalRatio);
        double logResid = Math.Clamp(Math.Log(clampedActual / matrixMarginalRatio), -1.8, 1.2);
        RecordObservation(SupportKey(supportName), logResid);
    }

    private void RecordObservation(string key, double logResidual)
    {
        _entries.AddOrUpdate(
            key,
            k => new ResidualEntry(k, logResidual, logResidual * logResidual, 1),
            (_, prev) =>
            {
                // Cap effective sample size at 40 (exponential forgetting window) so patch meta shifts stay responsive
                if (prev.Observations >= 40)
                {
                    double decay = 39.0 / 40.0;
                    return new ResidualEntry(
                        prev.Key,
                        prev.SumLogResidual * decay + logResidual,
                        prev.SumSqLogResidual * decay + logResidual * logResidual,
                        40);
                }
                return new ResidualEntry(
                    prev.Key,
                    prev.SumLogResidual + logResidual,
                    prev.SumSqLogResidual + logResidual * logResidual,
                    prev.Observations + 1);
            });
    }
}
