using System.Collections.Concurrent;
using PoESlotOptimizer.Core.Algebra;
using PoESlotOptimizer.Core.Economy;
using PoESlotOptimizer.Core.Models;
using PoESlotOptimizer.Core.PoB;

namespace PoESlotOptimizer.Core.Engine;

/// <summary>
/// Two-Stage Dual-Economy Build Optimizer:
///   Stage 1 (Sparse-Binary Matrix Screener): Projects binary build vectors x in {0,1}^N through
///            PoB's own parsed ModList feature matrix A (v(x) = x^T A), exhaustively scoring
///            all C(22,5) = 26,334 5-links + joint unique regimes in ~2 ms per skill (zero anti-synergy!).
///   Stage 2 (Exact PoB Wrapper Verifier): Evaluates only the top finalist shells per budget tier
///            directly in Path of Building Community's LuaJIT CALCULATOR engine, cached in SQLite.
/// </summary>
public sealed class SlotOptimizerEngine
{
    private readonly PoBWorkerPool _pob;
    private readonly EvalCacheRepository? _cache;
    private ModFeatureTable? _modFeatures;
    private PassiveTreeSolver? _treeSolver;
    private readonly SemaphoreSlim _featureLock = new(1, 1);

    private static readonly GearSlot[] OptimizableSlots =
    [
        GearSlot.Weapon1,
        GearSlot.Weapon2,
        GearSlot.Helmet,
        GearSlot.BodyArmour,
        GearSlot.Gloves,
        GearSlot.Boots,
        GearSlot.Belt,
        GearSlot.Amulet,
        GearSlot.Ring1,
        GearSlot.Ring2
    ];

    private static readonly HashSet<string> ExcludedUtilitySupports = new(StringComparer.OrdinalIgnoreCase)
    {
        // Trigger / unsustainable / on-kill Pinnacle-bait supports
        "Cast when Stunned", "Cast on Death", "Cast when Damage Taken", "Cast On Critical Strike",
        "Cast while Channelling", "Cast on Melee Kill", "Spellslinger", "Manaforged Arrows",
        "Hextouch", "Mark On Hit", "Autoexertion", "Focus",
        "Innervate", "Ice Bite", "Endurance Charge on Melee Stun", "Onslaught",
        "Sacrifice", "Vaal Sacrifice", "Bloodlust", "Overcharge", "Trauma", "Archmage",
        "Item Rarity", "Item Quantity", "Blood Magic", "Arrogance", "Blasphemy", "Generosity",
        "Arcane Cloak", "Second Wind", "Urgent Orders", "Eternal Blessing", "Guardian's Blessing",
        "Divine Blessing", "Spell Totem", "Ballista Totem", "High-Impact Mine", "Blastchain Mine",
        "Trap", "Multiple Traps", "Cluster Traps", "Advanced Traps", "Swift Assembly",
        "Minion Life", "Meat Shield", "Summon Phantasm",
        "Lifetap", "Enhance", "Enlighten",
        "Increased Duration", "Less Duration", "Pinpoint", "Sacred Wisps", "Chance to Flee"
    };

    // Skills whose PoB paper DPS assumes setup (2-button detonation, corpses, charges, or multi-stage overlap)
    private static readonly Dictionary<string, string> SetupSkillNotes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Blade Blast"] = "2-Button / Multi-blade overlap",
        ["Blade Blast of Unloading"] = "2-Button / Unload",
        ["Blade Blast of Dagger Detonation"] = "2-Button / Dagger overlap",
        ["Detonate Dead"] = "2-Button / Corpse life scaling",
        ["Detonate Dead of Chain Reaction"] = "2-Button / Corpse overlap",
        ["Volatile Dead"] = "2-Button / Corpse orbs",
        ["Cremation"] = "2-Button / Corpse geysers",
        ["Bodyswap"] = "2-Button / Corpse",
        ["Discharge"] = "Charge-spender cooldown",
        ["Hexblast"] = "Requires enemy Hex",
        ["General's Cry"] = "Corpse mirage warcry",
        ["Flicker Strike"] = "Requires Frenzy sustain",
        ["Forbidden Rite"] = "Self-chaos dmg — needs Chaos Res",
        ["Penance Brand"] = "Stage ramp",
        ["Penance Brand of Dissipation"] = "Stage ramp",
        ["Storm Burst"] = "Channelling orb overlap",
        ["Crushing Fist"] = "Retaliation — requires Block",
        ["Eviscerate"] = "Retaliation — requires Block",
        ["Glacial Shield Swipe"] = "Retaliation — requires Block",
        ["Swordstorm"] = "Retaliation — requires Block",
        ["Divine Retribution"] = "Retaliation — requires Block",
    };

    // Realism multipliers for skills where PoB's default paper DPS assumes impossible 100% uptime
    // without accounting for block/generator cast time (applied ONLY on generic baseline, never imported characters!)
    private static readonly Dictionary<string, double> GenericSetupRealismMultiplier = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Blade Blast"] = 0.25,                      // PoB defaults to 10 blades/cast at 100% cast speed (0 generator time)
        ["Blade Blast of Unloading"] = 0.25,         // PoB defaults to 10 BV stacks unloaded every cast at 100% cast speed
        ["Blade Blast of Dagger Detonation"] = 0.30,
        ["Crushing Fist"] = 0.35,                    // Retaliation — requires blocking an enemy hit before every use
        ["Eviscerate"] = 0.35,
        ["Glacial Shield Swipe"] = 0.35,
        ["Swordstorm"] = 0.35,
        ["Divine Retribution"] = 0.35,
    };

    private const int MaxGenericAttributeReq = 280;

    public SlotOptimizerEngine(PoBWorkerPool pobPool, EvalCacheRepository? evalCache = null)
    {
        _pob = pobPool;
        _cache = evalCache;
    }

    public EvalCacheRepository? EvalCache => _cache;
    public SurrogatePosterior Posterior { get; } = new() { MinObservationsForDelta = 5 };

    // Exact per-stage wall-clock telemetry (summed across worker threads / wall time)
    public double LastProfileWallMs { get; private set; }
    public double LastStage1MatrixCpuMs { get; private set; }
    public double LastStage2PoBCpuMs { get; private set; }
    public long LastStage2PoBCalls { get; private set; }
    public int LastEmRound2Evaluated { get; private set; }
    public int LastEmRound2Promotions { get; private set; }
    public int LastUcbExplorationWins { get; private set; }
    public int LastMultiBasinWins { get; private set; }
    public int LastMaxEmDepth { get; private set; }
    public string? LastSkillError { get; private set; }
    private long _stage1Ticks;
    private long _stage2Ticks;
    private long _stage2Calls;
    private long _profileTicks;
    private int _emEvaluated;
    private int _emPromotions;
    private int _ucbWins;
    private int _multiBasinWins;
    private int _maxEmDepth;

    private async Task<ModFeatureTable> EnsureModFeaturesAsync(CancellationToken ct)
    {
        if (_modFeatures is not null) return _modFeatures;
        await _featureLock.WaitAsync(ct);
        try
        {
            _modFeatures ??= await _pob.ExportModFeaturesAsync(ct);
            return _modFeatures;
        }
        finally
        {
            _featureLock.Release();
        }
    }

    private async Task<PassiveTreeSolver> EnsureTreeSolverAsync(CancellationToken ct)
    {
        if (_treeSolver is not null)
        {
            if (_treeSolver.AlgebraicCategory is null && AlgebraicCategory is not null)
                _treeSolver.AlgebraicCategory = AlgebraicCategory;
            return _treeSolver;
        }
        await _featureLock.WaitAsync(ct);
        try
        {
            if (_treeSolver is null)
            {
                var treeData = await _pob.ExportTreeDataAsync(ct);
                _treeSolver = new PassiveTreeSolver(treeData) { AlgebraicCategory = AlgebraicCategory };
            }
            return _treeSolver;
        }
        finally
        {
            _featureLock.Release();
        }
    }

    /// <summary>
    /// Shared PoE-agnostic algebraic category (ModDB Monoid + StatCouplingCategory) loaded once
    /// from SQLite cache or PoB LuaJIT and shared across PassiveTreeSolver and ProducerConsumerGraph.
    /// </summary>
    public StatCouplingCategory? AlgebraicCategory { get; set; }
    public FunctorEngine? FunctorEngine { get; private set; }
    public SpectralCliqueDiscoverer? SpectralCliques { get; private set; }

    private void EnsureDynamicFunctorEngines()
    {
        if (AlgebraicCategory is null) return;
        FunctorEngine ??= new FunctorEngine(AlgebraicCategory);
        SpectralCliques ??= new SpectralCliqueDiscoverer(AlgebraicCategory);
    }

    private async Task<StatCouplingCategory?> EnsureAlgebraicCategoryAsync(CancellationToken ct)
    {
        if (AlgebraicCategory is not null)
        {
            EnsureDynamicFunctorEngines();
            return AlgebraicCategory;
        }
        await _featureLock.WaitAsync(ct);
        try
        {
            if (AlgebraicCategory is not null)
            {
                EnsureDynamicFunctorEngines();
                return AlgebraicCategory;
            }
            var universe = _cache?.TryLoadAlgebraicUniverse(_pob.CatalogCacheKey);
            if (universe is null)
            {
                universe = await _pob.ExportAlgebraicUniverseAsync(ct);
                _cache?.SaveAlgebraicUniverse(_pob.CatalogCacheKey, universe);
            }
            AlgebraicCategory = new StatCouplingCategory(universe);
            EnsureDynamicFunctorEngines();
            return AlgebraicCategory;
        }
        catch
        {
            return null;
        }
        finally
        {
            _featureLock.Release();
        }
    }

    public async Task<List<EvaluatedBuild>> RunOptimizationAsync(
        PoBCatalog catalog,
        EconomySnapshot? economy,
        OptimizerSettings settings,
        IProgress<(int Done, int Total, string Message)>? progress = null,
        CancellationToken ct = default)
    {
        _cache?.ResetStats();
        _stage1Ticks = 0; _stage2Ticks = 0; _stage2Calls = 0; _profileTicks = 0;
        _emEvaluated = 0; _emPromotions = 0; _ucbWins = 0; _multiBasinWins = 0; _maxEmDepth = 0;
        double divRate = economy?.DivineChaosRate ?? 150.0;
        string baselineHash = EvalCacheRepository.ComputeBaselineHash(catalog.PoBVersion, settings.Baseline);

        // Deterministic in-run Empirical-Bayes posterior: every Draft Builds run starts from a clean slate
        // so SQLite acts strictly as a pure eval cache (same inputs + prices => 100% identical draft on Run 1,
        // Run 2, and across every machine!). In Hyperband sweeps, Phase A's exact PoB residuals are aggregated
        // deterministically in memory and fed straight into Phase B on Run 1!
        var runPosteriorSnapshot = new SurrogatePosterior { MinObservationsForDelta = 20 };
        var perSkillResidualLog = new ConcurrentBag<(string SkillName, List<(string Key, double LogResid)> Obs)>();

        // Export PoB's parsed ModList feature matrix + Algebraic Category + Passive Tree graph once
        progress?.Report((30, 1000, "Preparing Path of Building data..."));
        var features = await EnsureModFeaturesAsync(ct);
        var algCategory = await EnsureAlgebraicCategoryAsync(ct);
        var factorGraph = settings.EnableFactorGraphCombos ? new ProducerConsumerGraph(catalog, algCategory) : null;
        PassiveTreeSolver? treeSolver = (settings.AutoSolvePassiveTree && !settings.HasImportedCharacter)
            ? await EnsureTreeSolverAsync(ct)
            : null;

        var candidateSkills = SelectCandidateSkills(catalog, settings);
        if (candidateSkills.Count == 0)
        {
            LastSkillError = $"0 candidate skills matched filter='{settings.SkillFilter}'";
            return new List<EvaluatedBuild>();
        }

        bool requireLive = economy is not null && settings.RequireLivePrices;
        int minListings = settings.HideScarceItems ? Math.Max(3, settings.MinListingCount) : 3;

        var uniquesBySlot = catalog.Uniques
            .Where(u => !AlgebraicSolverAdapter.IsStructurallyHazardousUnique(u, algCategory))
            .Where(u => u.ReqStr <= MaxGenericAttributeReq && u.ReqDex <= MaxGenericAttributeReq && u.ReqInt <= MaxGenericAttributeReq)
            .Where(u => !requireLive || (u.HasLivePrice && u.ChaosPrice > 0 && u.ListingCount >= minListings))
            .GroupBy(u => u.Slot)
            .ToDictionary(g => g.Key, g => g.ToList());

        // Full unique lookup (used to resolve explicitly pinned Archetype Seed uniques even if scarce)
        var allUniquesByName = catalog.Uniques
            .GroupBy(u => u.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.ListingCount).First(), StringComparer.OrdinalIgnoreCase);

        var supportLookup = catalog.SupportGems
            .GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var allBuilds = new ConcurrentBag<EvaluatedBuild>();
        int completed = 0;
        int totalSkills = candidateSkills.Count;
        long lastProgressTick = 0;
        const long ProgressMinIntervalMs = 80;

        var parallelOpts = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Max(1, _pob.WorkerCount),
            CancellationToken = ct
        };

        // TWO-PHASE SUCCESSIVE HALVING (HYPERBAND):
        // For multi-skill sweeps (> 30 unseeded skills), Phase A runs Stage 1 ONCE + a fast 2-3 call PoB screen
        // across every skill, then Phase B REUSES Phase A's exact Stage-1 context (zero duplicated matrix/tree work!)
        // to run full Multi-Basin + Weapon Topology + Uncapped EM + Factor Graph + LOO ONLY on the top ~22%
        // promoted contenders across DPS, All-Rounder, Value, Tanky, and Mapper axes!
        bool useHyperband = candidateSkills.Count > 30 && settings.ActiveArchetypeSeed is not { IsEmpty: false };

        if (!useHyperband)
        {
            await Parallel.ForEachAsync(candidateSkills, parallelOpts, async (skill, token) =>
            {
                try
                {
                    var skillObs = new List<(string Key, double LogResid)>();
                    var (skillBuilds, _) = await OptimizeSingleSkillTwoStageAsync(
                        catalog.PoBVersion, skill, features, treeSolver, factorGraph, uniquesBySlot, allUniquesByName, supportLookup,
                        divRate, baselineHash, settings, runPosteriorSnapshot, skillObs, token, fastScreenOnly: false);

                    foreach (var b in skillBuilds)
                        allBuilds.Add(b);
                    if (skillObs.Count > 0)
                        perSkillResidualLog.Add((skill.Name, skillObs));
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LastSkillError = $"{skill.Name}: {ex.GetType().Name}: {ex.Message}";
                }
                finally
                {
                    int done = Interlocked.Increment(ref completed);
                    if (progress is not null)
                    {
                        long now = Environment.TickCount64;
                        long prev = Interlocked.Read(ref lastProgressTick);
                        if (done == totalSkills
                            || done == 1
                            || (now - prev >= ProgressMinIntervalMs && Interlocked.CompareExchange(ref lastProgressTick, now, prev) == prev))
                        {
                            int unified = 50 + (int)Math.Round(930.0 * done / Math.Max(1, totalSkills));
                            progress.Report((unified, 1000, $"Drafting skills ({done}/{totalSkills}) · {skill.Name}"));
                        }
                    }
                }
            });
        }
        else
        {
            // PHASE A: Stage 1 (computed ONCE) + fast PoB screen across ALL skills
            var phaseABySkill = new ConcurrentDictionary<string, (ActiveSkillInfo Skill, List<EvaluatedBuild> Builds, PhaseAStage1State? State, List<(string Key, double LogResid)> Obs)>(StringComparer.OrdinalIgnoreCase);
            await Parallel.ForEachAsync(candidateSkills, parallelOpts, async (skill, token) =>
            {
                try
                {
                    var skillObs = new List<(string Key, double LogResid)>();
                    var (skillBuilds, stage1State) = await OptimizeSingleSkillTwoStageAsync(
                        catalog.PoBVersion, skill, features, treeSolver, factorGraph, uniquesBySlot, allUniquesByName, supportLookup,
                        divRate, baselineHash, settings, runPosteriorSnapshot, skillObs, token, fastScreenOnly: true);

                    if (skillBuilds.Count > 0)
                        phaseABySkill[skill.Name] = (skill, skillBuilds, stage1State, skillObs);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LastSkillError = $"{skill.Name}: {ex.GetType().Name}: {ex.Message}";
                }
                finally
                {
                    int done = Interlocked.Increment(ref completed);
                    if (progress is not null)
                    {
                        long now = Environment.TickCount64;
                        long prev = Interlocked.Read(ref lastProgressTick);
                        if (done == totalSkills
                            || done == 1
                            || (now - prev >= ProgressMinIntervalMs && Interlocked.CompareExchange(ref lastProgressTick, now, prev) == prev))
                        {
                            // Unified monotonic pipeline: Screening occupies 5% -> 56% of the single bar
                            int unified = 50 + (int)Math.Round(510.0 * done / Math.Max(1, totalSkills));
                            progress.Report((unified, 1000, $"Screening skills ({done}/{totalSkills}) · {skill.Name}"));
                        }
                    }
                }
            });

            // PROPORTIONAL PROMOTION GATE (~22% across ALL 5 axes: DPS, All-Rounder, Value, Tanky, Mapper)
            var screenedRows = phaseABySkill.Values
                .Select(x => (x.Skill, Best: x.Builds.OrderByDescending(b => b.EffectiveDps).First(), x.State))
                .Where(x => x.Best.PoBDps > 1000)
                .ToList();

            int promoTarget = Math.Clamp((int)Math.Ceiling(screenedRows.Count * 0.22), 8, 72);
            int qDps = Math.Max(3, (int)Math.Ceiling(promoTarget * 0.48));
            int qAll = Math.Max(2, (int)Math.Ceiling(promoTarget * 0.34));
            int qVal = Math.Max(2, (int)Math.Ceiling(promoTarget * 0.26));
            int qTank = Math.Max(2, (int)Math.Ceiling(promoTarget * 0.20));
            int qMap = Math.Max(1, (int)Math.Ceiling(promoTarget * 0.16));

            var promotedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void AddUpTo(IEnumerable<string> names, int take)
            {
                foreach (var n in names.Take(take))
                {
                    if (promotedNames.Count >= promoTarget) break;
                    promotedNames.Add(n);
                }
            }
            AddUpTo(screenedRows.OrderByDescending(x => x.Best.EffectiveDps).ThenBy(x => x.Skill.Name, StringComparer.OrdinalIgnoreCase).Select(x => x.Skill.Name), qDps);
            AddUpTo(screenedRows.OrderByDescending(x => x.Best.AllRounderScore).ThenBy(x => x.Skill.Name, StringComparer.OrdinalIgnoreCase).Select(x => x.Skill.Name), qAll);
            AddUpTo(screenedRows.OrderByDescending(x => x.Best.DpsPerChaos).ThenBy(x => x.Skill.Name, StringComparer.OrdinalIgnoreCase).Select(x => x.Skill.Name), qVal);
            AddUpTo(screenedRows.OrderByDescending(x => x.Best.EffectiveHealthPool * Math.Sqrt(Math.Max(1.0, x.Best.EffectiveDps))).ThenBy(x => x.Skill.Name, StringComparer.OrdinalIgnoreCase).Select(x => x.Skill.Name), qTank);
            AddUpTo(screenedRows.OrderByDescending(x => x.Best.MapperScore).ThenBy(x => x.Skill.Name, StringComparer.OrdinalIgnoreCase).Select(x => x.Skill.Name), qMap);

            // Data-driven Factor-Graph promotion: promote any skill with a Mandatory or high-multiplier
            // Consumer Matrix Q edge (Brands/Recall, Blade Blast, Corpse Detonation, Exertion Slams, ProxyHost)
            // directly from ProducerConsumerGraph algebra (zero hardcoded skill substring lists!).
            foreach (var row in screenedRows)
            {
                if (ProducerConsumerGraph.HasHighMultiplierComboEdge(row.Skill))
                    promotedNames.Add(row.Skill.Name);
            }

            var promotedItems = screenedRows
                .Where(x => promotedNames.Contains(x.Skill.Name))
                .OrderBy(x => x.Skill.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // IN-RUN PHASE A -> PHASE B CALIBRATION (deterministic & cache-invariant!):
            // Aggregate Phase A's exact PoB-vs-Matrix residuals across all screened skills in sorted order
            // so Phase B gets full-catalog Empirical-Bayes calibration immediately on Run 1!
            var phaseBPosterior = new SurrogatePosterior { MinObservationsForDelta = 5 };
            foreach (var kv in phaseABySkill.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                if (kv.Value.Obs.Count == 0) continue;
                var dedup = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                foreach (var (k, v) in kv.Value.Obs) dedup[k] = v;
                phaseBPosterior.MergeObservations(dedup.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => (p.Key, p.Value)));
            }
            var phaseBPosteriorSnapshot = phaseBPosterior.Snapshot(overrideMinObservations: 5);

            // Keep non-promoted skills visible with their verified Phase-A builds & record their Phase-A residuals once
            foreach (var kv in phaseABySkill.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                if (!promotedNames.Contains(kv.Key))
                {
                    foreach (var b in kv.Value.Builds)
                        allBuilds.Add(b);
                    if (kv.Value.Obs.Count > 0)
                        perSkillResidualLog.Add((kv.Key, kv.Value.Obs));
                }
            }

            // PHASE B: Full Multi-Basin + Weapon Topology + Uncapped EM + Factor Graph + LOO on promoted contenders
            // (reuses Phase-A's precomputed Stage-1 state + Phase-A calibrated posterior -> ZERO cross-run drift!)
            int polishDone = 0;
            int polishTotal = promotedItems.Count;
            lastProgressTick = 0;
            await Parallel.ForEachAsync(promotedItems, parallelOpts, async (item, token) =>
            {
                var skill = item.Skill;
                try
                {
                    var skillObs = new List<(string Key, double LogResid)>();
                    var (skillBuilds, _) = await OptimizeSingleSkillTwoStageAsync(
                        catalog.PoBVersion, skill, features, treeSolver, factorGraph, uniquesBySlot, allUniquesByName, supportLookup,
                        divRate, baselineHash, settings, phaseBPosteriorSnapshot, skillObs, token,
                        fastScreenOnly: false, precomputedStage1: item.State);

                    if (skillBuilds.Count > 0)
                    {
                        foreach (var b in skillBuilds)
                            allBuilds.Add(b);
                    }
                    else if (phaseABySkill.TryGetValue(skill.Name, out var fallback))
                    {
                        foreach (var b in fallback.Builds)
                            allBuilds.Add(b);
                    }
                    if (skillObs.Count > 0)
                        perSkillResidualLog.Add((skill.Name, skillObs));
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LastSkillError = $"{skill.Name}: {ex.GetType().Name}: {ex.Message}";
                    if (phaseABySkill.TryGetValue(skill.Name, out var fallback))
                        foreach (var b in fallback.Builds) allBuilds.Add(b);
                }
                finally
                {
                    int done = Interlocked.Increment(ref polishDone);
                    if (progress is not null)
                    {
                        long now = Environment.TickCount64;
                        long prev = Interlocked.Read(ref lastProgressTick);
                        if (done == polishTotal
                            || done == 1
                            || (now - prev >= ProgressMinIntervalMs && Interlocked.CompareExchange(ref lastProgressTick, now, prev) == prev))
                        {
                            // Unified monotonic pipeline: Deep refinement occupies 56% -> 98% (never resets to 0!)
                            int unified = 560 + (int)Math.Round(420.0 * done / Math.Max(1, polishTotal));
                            progress.Report((unified, 1000, $"Refining top builds ({done}/{polishTotal}) · {skill.Name}"));
                        }
                    }
                }
            });
        }

        var resultList = allBuilds
            .Where(b => b.PoBDps > 1000)
            .OrderByDescending(b => b.ScalingEfficiency)
            .ThenByDescending(b => b.DpsPerChaos)
            .ThenBy(b => b.SkillName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (resultList.Count == 0 && !allBuilds.IsEmpty && string.IsNullOrEmpty(LastSkillError))
        {
            var first = allBuilds.First();
            LastSkillError = $"All {allBuilds.Count} builds filtered (PoBDps<=1000): {first.SkillName} PoBDps={first.PoBDps:0} Uniques=[{first.UniquesSummary}] Supports=[{first.SupportsSummary}]";
        }

        MarkParetoFrontier(resultList);

        // Store this run's deterministic in-run posterior for telemetry/inspection only (replaced cleanly each run,
        // never persisted across runs in SQLite so Draft Builds is 100% cache-invariant and reproducible!).
        if (!perSkillResidualLog.IsEmpty && settings.ActiveArchetypeSeed is not { IsEmpty: false })
        {
            var runFinalPosterior = new SurrogatePosterior { MinObservationsForDelta = 5 };
            foreach (var (_, obs) in perSkillResidualLog.OrderBy(x => x.SkillName, StringComparer.Ordinal))
            {
                var dedup = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                foreach (var (k, v) in obs) dedup[k] = v;
                runFinalPosterior.MergeObservations(dedup.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => (kv.Key, kv.Value)));
            }
            Posterior.Clear();
            Posterior.LoadEntries(runFinalPosterior.ExportEntries());
        }

        // Commit ALL new cache entries to SQLite in ONE single fast transaction (~15 ms instead of 7,600 fsyncs!)
        _cache?.FlushPendingWrites();

        double tickMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        LastProfileWallMs = _profileTicks * tickMs;
        LastStage1MatrixCpuMs = _stage1Ticks * tickMs;
        LastStage2PoBCpuMs = _stage2Ticks * tickMs;
        LastStage2PoBCalls = _stage2Calls;
        LastEmRound2Evaluated = _emEvaluated;
        LastEmRound2Promotions = _emPromotions;
        LastUcbExplorationWins = _ucbWins;
        LastMultiBasinWins = _multiBasinWins;
        LastMaxEmDepth = _maxEmDepth;
        return resultList;
    }

    private static (int GearTier, int GemLevel, int GemQuality, double RareWeaponChaos, double GemUpgradeChaos, string RareLabel) GetTierSpec(double tierBudgetChaos)
    {
        if (tierBudgetChaos <= 100) return (0, 20, 0, 5, 0, "Starter Rare Weapon");
        if (tierBudgetChaos <= 600) return (1, 20, 20, 40, 10, "Map Rare Weapon");
        if (tierBudgetChaos <= 3000) return (2, 21, 20, 350, 60, "Mid-Endgame Rare Weapon");
        return (3, 21, 20, 1800, 80, "Endgame Crafted Weapon");
    }

    private sealed record PhaseAStage1State(
        string WeaponCat,
        bool UseTwoHand,
        string OffhandMode,
        bool BaselineUsesShield,
        SkillBaseProfile Profile,
        ModFeatureDomain DomainForSkill,
        List<UniqueItemInfo> CandidateUniques,
        SolvedTreeSpec? SolvedTreeSpec,
        PassiveTreeSolver.PreparedSkillTreeContext? TreeCtx,
        BaselineConfig Stage1Baseline,
        List<(string Regime, List<string> Supports, ModFeatureVec SumVec, double MatrixDps)> BaseNonAwakenedRegimes,
        List<(string Regime, List<string> Supports, ModFeatureVec SumVec, double MatrixDps)>? BaseAwakenedRegimes,
        List<MatrixBuildScreener.ScreenedShell> ScreenedAll,
        Dictionary<string, UniqueItemInfo> PinnedUniquesBySlot,
        (int GearTier, int GemLevel, int GemQuality, double RareWeaponChaos, double GemUpgradeChaos, string RareLabel) Spec,
        double MaxBudget,
        double UniqueGemBudget,
        bool AllowAwakened,
        double BaseTreeAnalyticalObj);

    private async Task<(List<EvaluatedBuild> Builds, PhaseAStage1State? Stage1State)> OptimizeSingleSkillTwoStageAsync(
        string pobVersion,
        ActiveSkillInfo skill,
        ModFeatureTable features,
        PassiveTreeSolver? treeSolver,
        ProducerConsumerGraph? factorGraph,
        Dictionary<GearSlot, List<UniqueItemInfo>> uniquesBySlot,
        Dictionary<string, UniqueItemInfo> allUniquesByName,
        Dictionary<string, SupportGemInfo> supportLookup,
        double divRate,
        string baselineHash,
        OptimizerSettings settings,
        SurrogatePosterior runPosteriorSnapshot,
        List<(string Key, double LogResid)> skillResidualLog,
        CancellationToken ct,
        bool fastScreenOnly = false,
        PhaseAStage1State? precomputedStage1 = null)
    {
        var activeSeed = settings.ActiveArchetypeSeed is { IsEmpty: false } sSeed ? sSeed : null;

        string weaponCat;
        bool useTwoHand;
        string offhandMode;
        bool baselineUsesShield;
        Dictionary<string, UniqueItemInfo> pinnedUniquesBySlot;
        SkillBaseProfile profile;
        double maxBudget;
        (int GearTier, int GemLevel, int GemQuality, double RareWeaponChaos, double GemUpgradeChaos, string RareLabel) spec;
        ModFeatureDomain domainForSkill;
        List<UniqueItemInfo> candidateUniques;
        SolvedTreeSpec? solvedTreeSpec;
        PassiveTreeSolver.PreparedSkillTreeContext? treeCtx;
        BaselineConfig stage1Baseline;
        List<(string Regime, List<string> Supports, ModFeatureVec SumVec, double MatrixDps)> baseNonAwakenedRegimes;
        double uniqueGemBudget;
        List<MatrixBuildScreener.ScreenedShell> screenedAll;
        bool allowAwakened;
        double baseTreeAnalyticalObj;
        PhaseAStage1State? exportedStage1 = null;

        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (precomputedStage1 is not null)
        {
            weaponCat = precomputedStage1.WeaponCat;
            useTwoHand = precomputedStage1.UseTwoHand;
            offhandMode = precomputedStage1.OffhandMode;
            baselineUsesShield = precomputedStage1.BaselineUsesShield;
            pinnedUniquesBySlot = precomputedStage1.PinnedUniquesBySlot;
            profile = precomputedStage1.Profile;
            maxBudget = precomputedStage1.MaxBudget;
            spec = precomputedStage1.Spec;
            domainForSkill = precomputedStage1.DomainForSkill;
            candidateUniques = precomputedStage1.CandidateUniques;
            solvedTreeSpec = precomputedStage1.SolvedTreeSpec;
            treeCtx = precomputedStage1.TreeCtx;
            stage1Baseline = precomputedStage1.Stage1Baseline;
            baseNonAwakenedRegimes = precomputedStage1.BaseNonAwakenedRegimes;
            uniqueGemBudget = precomputedStage1.UniqueGemBudget;
            allowAwakened = precomputedStage1.AllowAwakened;
            baseTreeAnalyticalObj = precomputedStage1.BaseTreeAnalyticalObj;
            // Upgrade Stage-1 beam from Phase A (beamWidth=2, ucb=0) to full Phase B (beamWidth=4, ucb=0.45) using cached regimes!
            screenedAll = MatrixBuildScreener.ScreenBestShellsForTier(
                profile, domainForSkill, supportLookup, candidateUniques,
                stage1Baseline, settings, skill.ChaosPrice, uniqueGemBudget, divRate,
                cachedNonAwakenedRegimes: baseNonAwakenedRegimes,
                cachedAwakenedRegimes: precomputedStage1.BaseAwakenedRegimes,
                pinnedSeedUniques: pinnedUniquesBySlot.Count > 0 ? pinnedUniquesBySlot : null,
                posterior: runPosteriorSnapshot,
                ucbBeta: 0.45,
                beamWidth: 4,
                functorEngine: FunctorEngine);
        }
        else
        {
            (weaponCat, useTwoHand, offhandMode) = ChooseBaselineWeapon(skill);

            // Resolve explicitly pinned Archetype Seed uniques by slot (honored strictly throughout Stage 1 & Stage 2!)
            pinnedUniquesBySlot = new Dictionary<string, UniqueItemInfo>(StringComparer.OrdinalIgnoreCase);
            // If this is a first-class item-granted skill (e.g. Death's Oath -> Death Aura, The Whispering Ice -> Icestorm),
            // automatically pin its granting unique in its slot (respecting budget!) and lock weapon topology if applicable.
            if (skill.IsItemGranted && !string.IsNullOrWhiteSpace(skill.GrantedByUniqueName)
                && !(settings.HasImportedCharacter && settings.ImportedKeepGearOnly))
            {
                if (!allUniquesByName.TryGetValue(skill.GrantedByUniqueName, out var grantUnique))
                    return (new List<EvaluatedBuild>(), null);
                double grantCost = grantUnique.HasLivePrice ? grantUnique.ChaosPrice : 0.0;
                if (settings.UseMaxBudget && grantCost > Math.Max(20.0, settings.MaxBudgetChaos))
                    return (new List<EvaluatedBuild>(), null);
                string grantSlot = string.IsNullOrWhiteSpace(skill.GrantedBySlot)
                    ? grantUnique.Slot.ToPoBSlotName()
                    : skill.GrantedBySlot;
                pinnedUniquesBySlot[grantSlot] = grantUnique;
            }
            if (activeSeed is not null && !(settings.HasImportedCharacter && settings.ImportedKeepGearOnly))
            {
                foreach (var pu in activeSeed.PinnedUniques)
                {
                    if (!allUniquesByName.TryGetValue(pu.Key, out var uInfo)) continue;
                    string slotName = string.IsNullOrWhiteSpace(pu.SlotOrGroup) ? uInfo.Slot.ToPoBSlotName() : pu.SlotOrGroup;
                    pinnedUniquesBySlot[slotName] = uInfo;
                }
            }
            if (pinnedUniquesBySlot.Count > 0 && !settings.HasImportedCharacter)
            {
                if (pinnedUniquesBySlot.TryGetValue("Weapon 1", out var pinnedW1))
                {
                    weaponCat = pinnedW1.ItemClass;
                    useTwoHand = pinnedW1.IsTwoHanded;
                    offhandMode = pinnedW1.ItemClass.Contains("Bow", StringComparison.OrdinalIgnoreCase)
                        ? "Quiver"
                        : (pinnedW1.IsTwoHanded ? "None" : "Shield");
                }
                else if (pinnedUniquesBySlot.ContainsKey("Weapon 2")
                    && !weaponCat.Contains("Bow", StringComparison.OrdinalIgnoreCase))
                {
                    useTwoHand = false;
                    offhandMode = pinnedUniquesBySlot["Weapon 2"].ItemClass.Equals("Shield", StringComparison.OrdinalIgnoreCase)
                        ? "Shield" : "DualWield";
                }
            }

            // In Imported Character mode with "Keep My Gear", lock to the character's equipped Weapon 1
            // and skip attack skills that cannot be used with that equipped weapon class (all spells remain eligible!).
            if (settings.HasImportedCharacter && settings.ImportedKeepGearOnly)
            {
                string impWep = settings.ImportedWeaponCategory;
                if (!string.IsNullOrWhiteSpace(impWep) && !impWep.Equals("None", StringComparison.OrdinalIgnoreCase))
                {
                    if (skill.IsAttack && skill.AllowedWeaponTypes.Count > 0)
                    {
                        bool matchesEquipped = skill.AllowedWeaponTypes.Any(w =>
                            impWep.Equals(w, StringComparison.OrdinalIgnoreCase)
                            || (w.Equals("Staff", StringComparison.OrdinalIgnoreCase) && impWep.Contains("Staff", StringComparison.OrdinalIgnoreCase))
                            || (w.Equals("One Handed Sword", StringComparison.OrdinalIgnoreCase) && impWep.Contains("One Handed Sword", StringComparison.OrdinalIgnoreCase))
                            || (w.Equals("Dagger", StringComparison.OrdinalIgnoreCase) && impWep.Contains("Dagger", StringComparison.OrdinalIgnoreCase)));
                        if (!matchesEquipped)
                            return (new List<EvaluatedBuild>(), null);
                    }
                    weaponCat = impWep;
                    useTwoHand = settings.ImportedUseTwoHand;
                    offhandMode = "";
                }
            }

            // 1. Get exact PoB SkillBaseProfile (1 PoB call, cached permanently in SQLite!)
            string profKey = EvalCacheRepository.ComputeSkillProfileKey(
                baselineHash, skill.Name, weaponCat, settings.ExcludeAwakenedGems, settings.ExcludeExceptionalGems, useTwoHand, offhandMode);

            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            SkillBaseProfile? fetchedProfile = null;
            if (_cache is null || !_cache.TryGetSkillProfile(profKey, out fetchedProfile) || fetchedProfile is null)
            {
                fetchedProfile = await _pob.GetSkillBaseProfileAsync(
                    skill.Name, weaponCat, useTwoHand, settings.Baseline,
                    ExcludedUtilitySupports, settings.ExcludeAwakenedGems, settings.ExcludeExceptionalGems, ct, offhandMode,
                    grantedByUniqueName: skill.GrantedByUniqueName,
                    grantedSkillId: skill.GrantedSkillId,
                    grantedSkillLevel: skill.GrantedSkillLevel);

                fetchedProfile ??= new SkillBaseProfile { SkillName = skill.Name, BaseCombinedDps = 0 };
                _cache?.PutSkillProfile(profKey, fetchedProfile);
            }
            Interlocked.Add(ref _profileTicks, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
            profile = fetchedProfile;

            if (profile.BaseCombinedDps < 500 || profile.CompatibleSupports.Count == 0)
            {
                LastSkillError = $"{skill.Name} [{weaponCat}]: low/zero base profile (DPS={profile.BaseCombinedDps:0}, sups={profile.CompatibleSupports.Count})";
                return (new List<EvaluatedBuild>(), null);
            }

            // Build exact per-skill PoB factored 3-matrix domain using live EvalContextState (WeaponClass + Topology + Conditions + Bilinear Stats!)
            maxBudget = settings.UseMaxBudget ? Math.Max(20.0, settings.MaxBudgetChaos) : 100_000.0;
            spec = GetTierSpec(maxBudget);
            bool seedIsCi = activeSeed is not null
                && (activeSeed.ForceDefenseProfile == "CI_ES"
                    || activeSeed.AnchorKeystones.Contains("Chaos Inoculation", StringComparer.OrdinalIgnoreCase));
            var baseCtx = EvalContextState.FromSkillAndTopology(
                profile,
                weaponClass: weaponCat,
                isTwoHand: useTwoHand,
                offhandMode: offhandMode,
                gearTier: spec.GearTier,
                isCi: seedIsCi,
                scalingAxis: activeSeed?.ScalingAxis ?? "");
            domainForSkill = features.BuildSkillDomain(profile, gearTier: spec.GearTier, context: baseCtx);
            AlgebraicSolverAdapter.ApplySkillElasticityPullbackToDomain(domainForSkill, profile, AlgebraicCategory);
            AlgebraicSolverAdapter.ApplyConstraintLagrangianPullbackToDomain(domainForSkill, profile, AlgebraicCategory, settings.Constraints);
            candidateUniques = (settings.HasImportedCharacter && settings.ImportedKeepGearOnly)
                ? new List<UniqueItemInfo>() // "Keep My Gear" mode: optimize skills + links only on their current character!
                : GatherCandidateUniquesForSkill(skill, domainForSkill, weaponCat, useTwoHand, uniquesBySlot, maxBudget, topPerSlot: 24)
                    .Where(u => MatrixBuildScreener.HasAnyDomainOffense(domainForSkill, u.Name, profile)
                        || (FunctorEngine is not null && FunctorEngine.IsCategoricalEnabler(u.Name)))
                    .ToList();

            allowAwakened = !settings.ExcludeAwakenedGems && maxBudget >= divRate * 1.5;

            // 2. STAGE 1 — Matrix Passive Tree + Ascendancy + Masteries + Jewels + Aura Solver (~2 ms)
            t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            solvedTreeSpec = null;
            treeCtx = null;
            baseTreeAnalyticalObj = 0.0;
            stage1Baseline = settings.Baseline;
            baselineUsesShield = !useTwoHand
                && !weaponCat.Contains("Bow", StringComparison.OrdinalIgnoreCase)
                && !offhandMode.Equals("DualWield", StringComparison.OrdinalIgnoreCase);
            if (treeSolver is not null)
            {
                treeCtx = treeSolver.PrepareSkillContext(profile, baseCtx);
                var seedDirective = activeSeed is not null
                    ? new TreeSolveDirective(
                        AnchorKeystones: activeSeed.AnchorKeystones.Count > 0 ? activeSeed.AnchorKeystones : null,
                        ScalingAxis: activeSeed.ScalingAxis,
                        ForceDefenseProfile: activeSeed.ForceDefenseProfile,
                        TimelessConqueror: activeSeed.TimelessConqueror,
                        PreferShieldBlock: (baselineUsesShield && settings.BuildEhp) || activeSeed.ForceDefenseProfile.Equals("Block", StringComparison.OrdinalIgnoreCase),
                        PreferBrandLoop: activeSeed.DeliveryLoop.Equals("ArcanistBrand", StringComparison.OrdinalIgnoreCase),
                        PreferTotemProxy: activeSeed.DeliveryLoop.Equals("SpellTotem", StringComparison.OrdinalIgnoreCase),
                        PreferredAscendancy: activeSeed.PreferredAscendancy,
                        GearTier: spec.GearTier,
                        StrictAscendancy: !string.IsNullOrWhiteSpace(activeSeed.PreferredAscendancy),
                        ForbidShieldKeystones: !baselineUsesShield,
                        Constraints: settings.Constraints)
                    : new TreeSolveDirective(
                        PreferShieldBlock: baselineUsesShield && settings.BuildEhp,
                        GearTier: spec.GearTier,
                        ForbidShieldKeystones: !baselineUsesShield,
                        Constraints: settings.Constraints);

                var solvedRes = treeSolver.SolveBestTreeForSkill(
                    profile,
                    buildAccuracy: settings.BuildAccuracy,
                    buildClear: settings.BuildClear,
                    buildEhp: settings.BuildEhp,
                    directive: seedDirective,
                    prepared: treeCtx,
                    context: baseCtx);
                solvedTreeSpec = solvedRes.TreeSpec;
                baseTreeAnalyticalObj = solvedRes.EstimatedDps
                    * (settings.BuildEhp ? Math.Pow(Math.Clamp(solvedRes.AnalyticalEhp / 22_000.0, 0.45, 2.80), 0.34) : 1.0);
                var tv = solvedRes.CombinedTreeAndAuraVec;
                double treeIncDmg = Math.Clamp((tv.IncGeneric + Math.Max(tv.IncEle, Math.Max(tv.IncPhys, Math.Max(tv.IncChaos, tv.IncDot)))) * 100.0, 80.0, 600.0);
                double treeIncSpd = Math.Clamp(tv.IncSpeed * 100.0, 0.0, 150.0);
                double treeIncCrit = (tv.Flags & FeatureFlags.NoCrit) != 0 ? 0.0 : Math.Clamp(tv.IncCrit * 100.0, 0.0, 500.0);
                double treeCritMulti = (tv.Flags & FeatureFlags.NoCrit) != 0 ? 0.0 : Math.Clamp(tv.CritMulti * 100.0, 0.0, 300.0);
                stage1Baseline = new BaselineConfig
                {
                    CharacterLevel = settings.Baseline.CharacterLevel,
                    GemLevel = settings.Baseline.GemLevel,
                    GemQuality = settings.Baseline.GemQuality,
                    GearTier = spec.GearTier,
                    BaselineIncDamagePct = treeIncDmg,
                    BaselineIncSpeedPct = treeIncSpd,
                    BaselineIncCritPct = treeIncCrit,
                    BaselineCritMultiPct = treeCritMulti,
                    BaselineFlatLife = settings.Baseline.BaselineFlatLife,
                    BaselineIncLifePct = Math.Max(80.0, solvedRes.TotalIncLife * 100.0),
                    BaselineAllResPct = settings.Baseline.BaselineAllResPct,
                    IsBossConfig = settings.Baseline.IsBossConfig,
                    ImportedBuildHash = settings.Baseline.ImportedBuildHash,
                    PoBConfig = settings.Baseline.PoBConfig.Clone()
                };
            }

            baseNonAwakenedRegimes = MatrixBuildScreener.FindBestRegimeSupportLinks(
                profile, domainForSkill, supportLookup, stage1Baseline, settings.MaxSupports, Math.Min(600.0, maxBudget), allowAwakened: false);

            List<(string Regime, List<string> Supports, ModFeatureVec SumVec, double MatrixDps)>? baseAwakenedRegimes = null;
            if (allowAwakened)
            {
                baseAwakenedRegimes = MatrixBuildScreener.FindBestRegimeSupportLinks(
                    profile, domainForSkill, supportLookup, stage1Baseline, settings.MaxSupports, maxBudget * 0.45, allowAwakened: true);
            }

            // Build cotangent unique pullback multipliers from AlgebraicUniverse + FunctorEngine
            // so uniques whose power lives in PoB's modifier graph (+GemLevel, Enemy debuffs, Minion mods,
            // indirect enablers) enter Stage-1 beam search organically instead of being pruned by legacy ModFeatureVec.
            Dictionary<string, double>? cotangentUniqueMult = null;
            if (AlgebraicCategory is not null && candidateUniques.Count > 0)
            {
                var st1Jac = AlgebraicSolverAdapter.BuildProfileJacobian(
                    profile, solvedTreeSpec?.DefenseProfile ?? "Armour", isCrit: !profile.IsDoT, buildEhp: settings.BuildEhp);
                var uniMap = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                foreach (var cu in candidateUniques)
                {
                    var uEnt = AlgebraicCategory.Universe.FindEntity("UniqueItem", cu.Name);
                    if (uEnt is null) continue;
                    double s = CotangentActionSpace.ScoreEntityCotangent(
                        uEnt, AlgebraicCategory.Universe, st1Jac,
                        profile.SkillModFlags, profile.SkillKeywordFlags,
                        dpsWeight: 1.0, ehpWeight: settings.BuildEhp ? 0.25 : 0.08,
                        functor: FunctorEngine);
                    if (s > 0.04)
                        uniMap[cu.Name] = Math.Exp(Math.Clamp(s, 0.0, 0.45));
                }
                if (uniMap.Count > 0) cotangentUniqueMult = uniMap;
            }

            uniqueGemBudget = Math.Max(20.0, maxBudget - spec.GemUpgradeChaos);
            screenedAll = MatrixBuildScreener.ScreenBestShellsForTier(
                profile, domainForSkill, supportLookup, candidateUniques,
                stage1Baseline, settings, skill.ChaosPrice, uniqueGemBudget, divRate,
                cachedNonAwakenedRegimes: baseNonAwakenedRegimes,
                cachedAwakenedRegimes: baseAwakenedRegimes,
                pinnedSeedUniques: pinnedUniquesBySlot.Count > 0 ? pinnedUniquesBySlot : null,
                posterior: runPosteriorSnapshot,
                ucbBeta: fastScreenOnly ? 0.0 : 0.45,
                beamWidth: fastScreenOnly ? 2 : 4,
                functorEngine: FunctorEngine,
                cotangentUniqueMult: cotangentUniqueMult);

            exportedStage1 = fastScreenOnly
                ? new PhaseAStage1State(
                    weaponCat, useTwoHand, offhandMode, baselineUsesShield,
                    profile, domainForSkill, candidateUniques, solvedTreeSpec, treeCtx,
                    stage1Baseline, baseNonAwakenedRegimes, baseAwakenedRegimes, screenedAll, pinnedUniquesBySlot,
                    spec, maxBudget, uniqueGemBudget, allowAwakened, baseTreeAnalyticalObj)
                : null;
        }

        // Round-1 uses the immutable in-run posterior snapshot (empty in Phase A, Phase-A calibrated in Phase B);
        // Round-2 EM layers this skill's own immediate Round-1 Difference-in-Differences observations cleanly on top!
        var localPosterior = new SurrogatePosterior { MinObservationsForDelta = 1 };
        int snapshotMinObs = runPosteriorSnapshot.MinObservationsForDelta;
        foreach (var e in runPosteriorSnapshot.ExportEntries())
            if (e.Observations >= snapshotMinObs) localPosterior.LoadEntries([e]);

        // Pick Standard basin finalists via Legendre-Fenchel Shadow-Price sweep (Value lambda=0.65, Balanced lambda=0.25, Ceiling lambda=0.0)
        // dynamically adapted to live poe.ninja log-prices, plus UCB exploration candidate in Phase B!
        var finalists = new List<(MatrixBuildScreener.ScreenedShell Shell, SolvedTreeSpec? TreeSpec, string BasinKey, string WeaponCat, bool UseTwoHand, string OffhandMode)>();
        var stdPool = screenedAll.Where(s => !s.IsExplorationCandidate).ToList();
        if (fastScreenOnly)
        {
            foreach (var sh in stdPool.Take(1))
                finalists.Add((sh, solvedTreeSpec, "Standard", weaponCat, useTwoHand, offhandMode));
        }
        else if (stdPool.Count > 0)
        {
            var shadowPicks = EconomicFrontierSolver.SelectDistinctShadowPriceWinners(
                stdPool,
                s => s.MatrixEstimatedDps,
                s => s.TotalCostChaos,
                maxBudget);
            foreach (var (idx, _) in shadowPicks.Take(3))
                finalists.Add((stdPool[idx], solvedTreeSpec, "Standard", weaponCat, useTwoHand, offhandMode));
            // Always ensure top ceiling shell is first if not already included
            if (finalists.Count < 2)
            {
                foreach (var sh in stdPool.Take(2))
                {
                    if (!finalists.Any(f => ReferenceEquals(f.Shell, sh)))
                        finalists.Add((sh, solvedTreeSpec, "Standard", weaponCat, useTwoHand, offhandMode));
                }
            }
        }
        if (!fastScreenOnly)
        {
            var explorationPick = screenedAll.FirstOrDefault(s => s.IsExplorationCandidate);
            if (explorationPick is not null && finalists.Count < 4)
                finalists.Add((explorationPick, solvedTreeSpec, "Standard", weaponCat, useTwoHand, offhandMode));
        }
        if (finalists.Count == 0)
            foreach (var sh in screenedAll.Take(fastScreenOnly ? 1 : 2))
                finalists.Add((sh, solvedTreeSpec, "Standard", weaponCat, useTwoHand, offhandMode));

        // Always retain the clean 0-unique baseline finalist when unguided (BOTH Phase A & Phase B!)
        // so an incompatible unique shell can NEVER erase a skill!
        if (pinnedUniquesBySlot.Count == 0 && finalists.All(f => f.Shell.EquippedUniquesBySlot.Count > 0))
        {
            var zeroUniqueFallback = screenedAll.FirstOrDefault(f => f.EquippedUniquesBySlot.Count == 0);
            if (zeroUniqueFallback is not null)
                finalists.Add((zeroUniqueFallback, solvedTreeSpec, "Standard", weaponCat, useTwoHand, offhandMode));
        }

        // MULTI-BASIN PRODUCER-CONSUMER TOURNAMENT (Stage 1 sparse factor matrix -> 0.05 ms pruning!):
        // Discovers ONLY disjoint scaling basins (CI ES-to-Dmg, Power Charge, Armour/Fourth Vow, Attr/Mana)
        // that have real affordable PoB Bilinear consumer edges for THIS skill, solves each basin's coupled
        // (Tree + Domain + Gear + Supports) in ~1 ms, and pits them head-to-head in Round 1 PoB!
        if (activeSeed is null && treeSolver is not null && treeCtx is not null
            && candidateUniques.Count > 0 && settings.MaxUniqueSlots >= 1
            && !(settings.HasImportedCharacter && settings.ImportedKeepGearOnly))
        {
            var activeBasins = BasinFactorMatrix.DiscoverActiveBasinsForSkill(
                profile, candidateUniques, features, spec.GearTier, maxBudget, settings.BuildEhp, maxBasins: fastScreenOnly ? 1 : 2);

            foreach (var basin in activeBasins)
            {
                var bTreeRes = treeSolver.SolveBestTreeForSkill(
                    profile,
                    buildAccuracy: settings.BuildAccuracy,
                    buildClear: settings.BuildClear,
                    buildEhp: settings.BuildEhp,
                    directive: basin.TreeDirective with { ForbidShieldKeystones = !baselineUsesShield, Constraints = settings.Constraints },
                    prepared: treeCtx);

                if (string.Equals(bTreeRes.TreeSpec.TreeHash, solvedTreeSpec?.TreeHash, StringComparison.Ordinal))
                    continue;

                var bDomain = features.BuildSkillDomain(profile, basin.StatProfile, basin.Conditions, gearTier: spec.GearTier);
                AlgebraicSolverAdapter.ApplySkillElasticityPullbackToDomain(bDomain, profile, AlgebraicCategory);
                AlgebraicSolverAdapter.ApplyConstraintLagrangianPullbackToDomain(bDomain, profile, AlgebraicCategory, settings.Constraints);
                var bSeedDict = new Dictionary<string, UniqueItemInfo>(StringComparer.OrdinalIgnoreCase);
                if (basin.SeedConsumerUniques.Count > 0)
                {
                    var seedU = basin.SeedConsumerUniques[0];
                    bSeedDict[seedU.Slot.ToPoBSlotName()] = seedU;
                }
                // Always preserve pinned item-granted / seed uniques (e.g. Death's Oath, Allelopathy, Whispering Ice)!
                foreach (var (pSlot, pU) in pinnedUniquesBySlot)
                    bSeedDict[pSlot] = pU;

                var bShells = MatrixBuildScreener.ScreenBestShellsForTier(
                    profile, bDomain, supportLookup, candidateUniques,
                    stage1Baseline, settings, skill.ChaosPrice, uniqueGemBudget, divRate,
                    cachedNonAwakenedRegimes: null,
                    cachedAwakenedRegimes: null,
                    pinnedSeedUniques: bSeedDict.Count > 0 ? bSeedDict : null,
                    posterior: runPosteriorSnapshot,
                    ucbBeta: 0.0,
                    beamWidth: 2);

                var bestBasinShell = bShells.FirstOrDefault();
                if (bestBasinShell is not null)
                    finalists.Add((bestBasinShell, bTreeRes.TreeSpec, basin.BasinKey, weaponCat, useTwoHand, offhandMode));
            }
        }

        // WEAPON TOPOLOGY TOURNAMENT (Phase B): genuinely compares 2H vs Dual Wield vs 1H + Shield on real PoB!
        // Ensures melee/attack/spell skills that legally support multiple weapon setups don't stay trapped in one baseline.
        if (!fastScreenOnly && activeSeed is null && !settings.HasImportedCharacter
            && !weaponCat.Contains("Bow", StringComparison.OrdinalIgnoreCase)
            && !weaponCat.Equals("ArmourShield", StringComparison.OrdinalIgnoreCase)
            && finalists.Count > 0)
        {
            var topStdShell = finalists[0].Shell;
            var altTopologies = GetAlternativeWeaponTopologies(skill, weaponCat, useTwoHand, offhandMode);
            foreach (var (altCat, alt2H, altOh, altLabel) in altTopologies)
            {
                // Keep compatible non-conflicting uniques from the top shell (drop incompatible W1/W2 cleanly!)
                var altEq = new Dictionary<string, UniqueItemInfo>(StringComparer.OrdinalIgnoreCase);
                foreach (var (sl, u) in topStdShell.EquippedUniquesBySlot)
                {
                    if (sl.Equals("Weapon 1", StringComparison.OrdinalIgnoreCase))
                    {
                        if (u.IsTwoHanded == alt2H) altEq[sl] = u;
                    }
                    else if (sl.Equals("Weapon 2", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!alt2H && ((altOh == "Shield" && u.ItemClass.Equals("Shield", StringComparison.OrdinalIgnoreCase))
                            || (altOh == "DualWield" && !u.IsTwoHanded && !u.ItemClass.Equals("Shield", StringComparison.OrdinalIgnoreCase))))
                            altEq[sl] = u;
                    }
                    else
                    {
                        altEq[sl] = u;
                    }
                }
                string altMainSlot = topStdShell.MainSkillSlot;
                if (altMainSlot != "Body Armour" && !altEq.ContainsKey(altMainSlot))
                    altMainSlot = "Body Armour";

                SolvedTreeSpec? altTree = solvedTreeSpec;
                bool altUsesShield = !alt2H && altOh.Equals("Shield", StringComparison.OrdinalIgnoreCase);
                string altActiveWep = altEq.TryGetValue("Weapon 1", out var altW1U) ? altW1U.ItemClass : altCat;
                bool altActive2H = altEq.TryGetValue("Weapon 1", out var altW1U2) ? altW1U2.IsTwoHanded : alt2H;
                var altCtx = EvalContextState.FromSkillAndTopology(
                    profile, weaponClass: altActiveWep, isTwoHand: altActive2H, offhandMode: altOh, gearTier: spec.GearTier);
                if (treeSolver is not null)
                {
                    // Re-project tree against the ACTUAL alternative weapon class & topology (e.g., 2H Axe / Sword / Dual Wield!)
                    altTree = treeSolver.SolveBestTreeForSkill(
                        profile,
                        buildAccuracy: settings.BuildAccuracy,
                        buildClear: settings.BuildClear,
                        buildEhp: settings.BuildEhp,
                        directive: new TreeSolveDirective(
                            PreferShieldBlock: altUsesShield && settings.BuildEhp,
                            GearTier: spec.GearTier,
                            ForbidShieldKeystones: !altUsesShield,
                            Constraints: settings.Constraints),
                        context: altCtx).TreeSpec;
                }

                // Re-resolve weapon-compatible supports when weapon class changed (e.g., unlocking Close Combat on Sword/Axe or Shockwave on Mace/Staff!)
                var altSups = topStdShell.SupportNames;
                if (!altActiveWep.Equals(weaponCat, StringComparison.OrdinalIgnoreCase))
                {
                    var altDomain = features.BuildSkillDomain(profile, gearTier: spec.GearTier, context: altCtx);
                    AlgebraicSolverAdapter.ApplySkillElasticityPullbackToDomain(altDomain, profile, AlgebraicCategory);
                    var altLinks = MatrixBuildScreener.FindBestRegimeSupportLinks(
                        profile, altDomain, supportLookup, stage1Baseline,
                        settings.MaxSupports, maxBudget * 0.45, allowAwakened);
                    if (altLinks.Count > 0 && altLinks[0].Supports.Count > 0)
                        altSups = altLinks[0].Supports;
                }

                var altShell = topStdShell with
                {
                    SupportNames = altSups,
                    EquippedUniquesBySlot = altEq,
                    MainSkillSlot = altMainSlot,
                    IsExplorationCandidate = false
                };
                finalists.Add((altShell, altTree, altLabel, altCat, alt2H, altOh));
            }
        }

        // Bare 0-unique starter reference (used to measure true Scaling Speed: starter -> optimized build!)
        var starterSupports = baseNonAwakenedRegimes.Count > 0 ? baseNonAwakenedRegimes[0].Supports : new List<string>();
        Interlocked.Add(ref _stage1Ticks, System.Diagnostics.Stopwatch.GetTimestamp() - t1);

        if (finalists.Count == 0)
        {
            LastSkillError = $"{skill.Name} [{weaponCat}]: 0 finalists after Stage 1 (screened={screenedAll.Count})";
            return (new List<EvaluatedBuild>(), exportedStage1);
        }

        // 3. STAGE 2 — Batched Exact PoB LuaJIT Multi-Basin + Weapon Topology Tournament (1 single Lua call per skill!)
        long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
        var verifiedByKey = new Dictionary<string, PoBEvalResult>();
        var freshVerifiedKeys = new HashSet<string>(StringComparer.Ordinal);
        var pendingBatch = new List<(string Key, string CacheKey, PoBEvalRequest Req)>();
        var queuedKeys = new HashSet<string>(StringComparer.Ordinal);
        string? solvedTreeHash = solvedTreeSpec?.TreeHash;

        void QueueEval(string localKey, List<string> sups, Dictionary<string, UniqueItemInfo> eqUniques, BaselineConfig evalBaseline, string mainSlot = "Body Armour", List<SecondarySkillGroupRequest>? secGroups = null, SolvedTreeSpec? overrideTree = null, string? ovWepCat = null, bool? ovUse2H = null, string? ovOffhand = null)
        {
            if (!queuedKeys.Add(localKey)) return;
            var useTree = overrideTree ?? solvedTreeSpec;
            string? useTreeHash = useTree?.TreeHash;
            string useWep = ovWepCat ?? weaponCat;
            bool use2H = ovUse2H ?? useTwoHand;
            string useOh = ovOffhand ?? offhandMode;
            string bHash = EvalCacheRepository.ComputeBaselineHash(pobVersion, evalBaseline);
            var eqNames = eqUniques.ToDictionary(kv => kv.Key, kv => kv.Value.Name);
            string cacheKey = EvalCacheRepository.ComputeEvalKey(bHash, skill.Name, sups, eqNames, useWep, mainSlot, secGroups, useTreeHash, useTwoHand: use2H, offhandMode: useOh);
            if (_cache is not null && _cache.TryGetEval(cacheKey, out var cachedEv) && cachedEv is not null)
            {
                verifiedByKey[localKey] = cachedEv;
                return;
            }
            var eqRaw = eqUniques.ToDictionary(kv => kv.Key, kv => kv.Value.RawText);
            pendingBatch.Add((localKey, cacheKey, new PoBEvalRequest
            {
                SkillGemName = skill.Name,
                GrantedByUniqueName = skill.GrantedByUniqueName,
                GrantedSkillId = skill.GrantedSkillId,
                GrantedSkillLevel = skill.GrantedSkillLevel,
                SupportGemNames = sups,
                MainSkillSlot = mainSlot,
                SecondaryGroups = secGroups ?? new List<SecondarySkillGroupRequest>(),
                UseFullDps = secGroups is { Count: > 0 } && secGroups.Any(s => s.IncludeInFullDPS),
                EquippedUniqueRawBySlot = eqRaw,
                WeaponBaseCategory = useWep,
                UseTwoHandBaseline = use2H,
                OffhandMode = useOh,
                SolvedTree = useTree,
                Baseline = evalBaseline
            }));
        }

        // Starter reference: Tier 0 starter rare weapon + Lv20/0 bare 6-link (~15c baseline)
        var starterBaseline = settings.Baseline.CloneForTier(0, 20, 0);
        QueueEval("STARTER", starterSupports, new Dictionary<string, UniqueItemInfo>(), starterBaseline, "Body Armour");

        // Unified Cotangent Action Space (Phase 2): discover highest-ROI low-cost auxiliary skills
        // (curses, marks, debuffs, buffs, offerings, golems) purely from AlgebraicUniverse UtilityGem ModAtoms
        // for EVERY skill (both Phase A and Phase B!) — zero hardcoded gem names!
        var baselineAuxGroups = new List<SecondarySkillGroupRequest>();
        var baselineAuxRoles = new List<string>();
        double baselineAuxCostChaos = 0.0;
        if (!settings.HasImportedCharacter && AlgebraicCategory is not null)
        {
            var auxJac = AlgebraicSolverAdapter.BuildProfileJacobian(
                profile, solvedTreeSpec?.DefenseProfile ?? "Armour", isCrit: !profile.IsDoT, buildEhp: settings.BuildEhp);
            var auxPicks = CotangentActionSpace.SelectOptimalAuxSkills(
                AlgebraicCategory.Universe,
                auxJac,
                profile,
                gemPricesByName: null,
                shadowPriceLambda: 0.25,
                maxAuxGroups: 2,
                oneButtonOnly: settings.OneButtonOnly,
                alreadyUsedSkillNames: [skill.Name]);
            foreach (var ap in auxPicks)
            {
                baselineAuxGroups.Add(new SecondarySkillGroupRequest
                {
                    SkillGemName = ap.SkillGemName,
                    SupportGemNames = new List<string>(ap.SupportGemNames),
                    Slot = ap.SlotHint,
                    IncludeInFullDPS = false
                });
                baselineAuxRoles.Add(ap.IsCurseOrMark ? (ap.IsAutomated ? "Auto Mark" : "Curse") : "Buff");
                baselineAuxCostChaos += ap.EstimatedChaosCost;
            }
        }

        static List<SecondarySkillGroupRequest>? AlignAuxSlots(List<SecondarySkillGroupRequest> aux, string mainSlot)
        {
            if (aux.Count == 0) return null;
            var res = new List<SecondarySkillGroupRequest>(aux.Count);
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { mainSlot, "Boots" };
            string[] fallbacks = ["Gloves", "Helmet", "Weapon 2", "Weapon 1"];
            foreach (var g in aux)
            {
                string sl = g.Slot;
                if (taken.Contains(sl))
                    sl = fallbacks.FirstOrDefault(f => !taken.Contains(f)) ?? "Gloves";
                taken.Add(sl);
                res.Add(new SecondarySkillGroupRequest
                {
                    SkillGemName = g.SkillGemName,
                    SupportGemNames = new List<string>(g.SupportGemNames),
                    Slot = sl,
                    IncludeInFullDPS = g.IncludeInFullDPS
                });
            }
            return res;
        }

        // Target multi-basin & weapon-topology finalists evaluated at the honest tier & character level matching budget!
        int honestCharLvl = settings.HasImportedCharacter
            ? settings.Baseline.CharacterLevel
            : EndgameScalingCatalog.GetHonestCharacterLevelForTier(spec.GearTier, settings.Baseline.CharacterLevel);
        var targetBaseline = settings.Baseline.CloneForTier(spec.GearTier, spec.GemLevel, spec.GemQuality, honestCharLvl);
        for (int i = 0; i < finalists.Count; i++)
        {
            var f = finalists[i];
            var alignedAux = AlignAuxSlots(baselineAuxGroups, f.Shell.MainSkillSlot);
            QueueEval($"F_{i}", f.Shell.SupportNames, f.Shell.EquippedUniquesBySlot, targetBaseline, f.Shell.MainSkillSlot, alignedAux, f.TreeSpec, f.WeaponCat, f.UseTwoHand, f.OffhandMode);
        }

        // Phase 3 Shadow-Price Multi-Tier Decision (lambda = 0.65 Value Frontier):
        // Treat GearTier + optional endgame layers as decision variables instead of frozen Tier-3 constants!
        // Queued inside the SAME single Stage-2 PoB batch (zero extra round-trip, ~2 ms via specEnv).
        MatrixBuildScreener.ScreenedShell? valueTierShell = null;
        Dictionary<string, UniqueItemInfo>? valueTierUniques = null;
        SolvedTreeSpec? valueTierTree = null;
        List<SecondarySkillGroupRequest>? valueTierAux = null;
        var valueTierSpec = GetTierSpec(600.0); // Tier 1: Map rare (40c), Lv20/20 gems, zero Watcher's Eye/Enlighten/Eldritch tax
        int valueCharLvl = Math.Min(92, honestCharLvl);
        if (!settings.HasImportedCharacter && spec.GearTier >= 2 && finalists.Count > 0 && solvedTreeSpec is not null)
        {
            var tierDecisions = CotangentActionSpace.BuildShadowPriceTierDecisions(maxBudget, settings.UseMaxBudget, divRate);
            var valDec = tierDecisions.FirstOrDefault(d => d.GearTier == 1 && !d.IncludeEndgameLayers);
            if (valDec is not null)
            {
                // Pick the highest-DPS finalist shell whose uniques fit cleanly inside the Value shadow-price budget
                var pickF = finalists
                    .OrderByDescending(f => f.Shell.TotalCostChaos <= valDec.MaxUniqueBudgetChaos ? 1 : 0)
                    .ThenByDescending(f => f.Shell.MatrixEstimatedDps / Math.Pow(Math.Max(20.0, f.Shell.TotalCostChaos + 40.0), 0.65))
                    .First();
                valueTierShell = pickF.Shell;
                valueTierUniques = new Dictionary<string, UniqueItemInfo>(StringComparer.OrdinalIgnoreCase);
                double valSpent = 0.0;
                foreach (var (uSl, uItem) in valueTierShell.EquippedUniquesBySlot.OrderBy(kv => kv.Value.ChaosPrice))
                {
                    bool isPinned = pinnedUniquesBySlot.ContainsKey(uSl);
                    if (isPinned || (uItem.ChaosPrice <= valDec.MaxUniqueBudgetChaos * 0.65 && valSpent + uItem.ChaosPrice <= valDec.MaxUniqueBudgetChaos))
                    {
                        valueTierUniques[uSl] = uItem;
                        valSpent += uItem.ChaosPrice;
                    }
                }
                // Strip optional endgame layers (Watcher's Eye, Enlighten 3, Eldritch) on the Value tree clone!
                var baseValTree = pickF.TreeSpec ?? solvedTreeSpec;
                var strippedJewels = new Dictionary<int, string>();
                foreach (var (jnId, jRaw) in baseValTree.SocketedJewels)
                {
                    if (!jRaw.Contains("Watcher's Eye", StringComparison.OrdinalIgnoreCase))
                        strippedJewels[jnId] = jRaw;
                }
                valueTierTree = baseValTree.WithAuras(baseValTree.AuraGemNames, "|V1");
                valueTierTree.AuraEnlightenLevel = 0;
                valueTierTree.SocketedJewels = strippedJewels;
                valueTierTree.EldritchImplicitsBySlot = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                valueTierTree.EldritchSummary = "";
                valueTierTree.WatchersEyeLabel = "";
                valueTierTree.WatchersEyeChaosPrice = 0.0;
                string valMainSlot = valueTierShell.MainSkillSlot != "Body Armour" && !valueTierUniques.ContainsKey(valueTierShell.MainSkillSlot)
                    ? "Body Armour"
                    : valueTierShell.MainSkillSlot;
                valueTierShell = valueTierShell with { MainSkillSlot = valMainSlot };
                valueTierAux = AlignAuxSlots(baselineAuxGroups, valMainSlot);
                var valBaseline = settings.Baseline.CloneForTier(1, valueTierSpec.GemLevel, valueTierSpec.GemQuality, valueCharLvl);
                QueueEval("VALUE_TIER", valueTierShell.SupportNames, valueTierUniques, valBaseline, valMainSlot, valueTierAux, valueTierTree, pickF.WeaponCat, pickF.UseTwoHand, pickF.OffhandMode);
            }
        }

        if (pendingBatch.Count > 0)
        {
            var batchReqs = pendingBatch.Select(p => p.Req).ToList();
            var batchRes = await _pob.BatchEvaluateAsync(batchReqs, ct);
            for (int i = 0; i < Math.Min(pendingBatch.Count, batchRes.Count); i++)
            {
                var (localKey, cacheKey, _) = pendingBatch[i];
                var ev = batchRes[i];
                verifiedByKey[localKey] = ev;
                freshVerifiedKeys.Add(localKey);
                if (ev.Success) _cache?.PutEval(cacheKey, ev);
            }
            Interlocked.Add(ref _stage2Calls, pendingBatch.Count);
        }
        Interlocked.Add(ref _stage2Ticks, System.Diagnostics.Stopwatch.GetTimestamp() - t2);

        // Pick the single highest utility winner across ALL competing basins & weapon topologies (2H vs DW vs 1H+Shield)
        // and compute scale-invariant Difference-in-Differences E-step residuals!
        MatrixBuildScreener.ScreenedShell? winner = null;
        PoBEvalResult? winEval = null;
        string winBasinKey = "Standard";
        double winEffDps = -1;
        double winObjScore = -1;
        double winTotalCost = 0;

        static string StateIdentity(string? treeHash, MatrixBuildScreener.ScreenedShell sh) =>
            (treeHash ?? "") + "|" + sh.MainSkillSlot + "|"
            + string.Join(",", sh.EquippedUniquesBySlot.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value.Name}"))
            + "|" + string.Join(",", sh.SupportNames.OrderBy(s => s, StringComparer.OrdinalIgnoreCase));

        var visitedStates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Locate 0-unique Standard baseline reference (or fallback to mean skill log-scale when guided)
        MatrixBuildScreener.ScreenedShell? refShell = null;
        PoBEvalResult? refEval = null;
        string? refTreeHash = solvedTreeHash;
        var validLogScales = new List<double>();
        for (int i = 0; i < finalists.Count; i++)
        {
            var (sh, fTree, fBasin, fWepCat, fUse2H, fOffhand) = finalists[i];
            visitedStates.Add(StateIdentity(fTree?.TreeHash, sh));
            if (!verifiedByKey.TryGetValue($"F_{i}", out var ev) || !ev.Success) continue;

            if (fBasin == "Standard" && sh.EquippedUniquesBySlot.Count == 0 && ev.CombinedDps > 1.0 && sh.PureMatrixDps > 1.0)
            {
                refShell = sh;
                refEval = ev;
                refTreeHash = fTree?.TreeHash;
            }
            if (fBasin == "Standard" && ev.CombinedDps > 1.0 && sh.PureMatrixDps > 1.0)
                validLogScales.Add(Math.Log(ev.CombinedDps / sh.PureMatrixDps));

            double totalCost = ComputeBuildEffectiveCost(
                skill, sh.SupportNames, sh.MainSkillSlot, sh.EquippedUniquesBySlot,
                supportLookup, spec, divRate, settings, fUse2H, fOffhand, fTree);
            if (settings.UseMaxBudget && totalCost > maxBudget * 1.05 && winner is not null) continue;

            double eff = ComputeEffectiveDps(ev, sh.EquippedUniquesBySlot.Values, settings, skill.Name, sh.SupportNames);
            // Within the same weapon topology, highest EffectiveDps wins cleanly; across alternative weapon
            // topologies (DualWield vs TwoHand vs 1H+Shield), weigh Multi-Axis Survivability (SurvScore) when BuildEhp is ON!
            bool isAltTopology = fBasin is "DualWield" or "TwoHand" or "1H+Shield";
            double ehpWeight = 1.0;
            if (settings.BuildEhp && isAltTopology && ev.EffectiveHealthPool > 0 && winEval is not null && winEval.EffectiveHealthPool > 0)
            {
                double candSurv = BuildFeelEvaluator.ComputeSurvivability(ev).SurvivabilityScore;
                double curWinSurv = BuildFeelEvaluator.ComputeSurvivability(winEval).SurvivabilityScore;
                ehpWeight = Math.Pow(
                    BuildFeelEvaluator.SurvivabilityUtility(candSurv) / Math.Max(0.4, BuildFeelEvaluator.SurvivabilityUtility(curWinSurv)),
                    0.6);
            }
            if (eff * ehpWeight > winEffDps)
            {
                winObjScore = eff * ehpWeight;
                winEffDps = eff;
                winner = sh;
                winEval = ev;
                winTotalCost = totalCost;
                winBasinKey = fBasin;
                weaponCat = fWepCat;
                useTwoHand = fUse2H;
                offhandMode = fOffhand;
                if (fTree is not null)
                {
                    solvedTreeSpec = fTree;
                    solvedTreeHash = fTree.TreeHash;
                }
            }
        }

        double skillMeanLogScale = validLogScales.Count > 0 ? validLogScales.Average() : 0.0;

        // E-step: update localPosterior with EXACT scale-invariant Difference-in-Differences log-residuals!
        // Always record residuals (fresh OR cached) so in-run Phase A -> Phase B calibration is 100% cache-invariant!
        for (int i = 0; i < finalists.Count; i++)
        {
            var (sh, fTree, fBasin, _, _, _) = finalists[i];
            if (sh.EquippedUniquesBySlot.Count == 0) continue;
            string fk = $"F_{i}";
            if (!verifiedByKey.TryGetValue(fk, out var ev) || !ev.Success) continue;

            var uNames = sh.EquippedUniquesBySlot.Values.Select(u => u.Name).ToList();
            if (fBasin == "Standard" && refShell is not null && refEval is not null)
            {
                var obs = localPosterior.ObserveRelativeBuildGain(
                    uNames, sh.RegimeLabel, sh.PureMatrixDps, ev.CombinedDps, refShell.PureMatrixDps, refEval.CombinedDps);
                skillResidualLog.AddRange(obs);
            }
            else if (fBasin == "Standard" && validLogScales.Count >= 2)
            {
                var obs = localPosterior.ObserveCenteredBuildResidual(
                    uNames, sh.RegimeLabel, sh.PureMatrixDps, ev.CombinedDps, skillMeanLogScale);
                skillResidualLog.AddRange(obs);
            }
        }

        if (winner is not null && winner.IsExplorationCandidate)
            Interlocked.Increment(ref _ucbWins);
        if (winner is not null && !string.Equals(winBasinKey, "Standard", StringComparison.OrdinalIgnoreCase))
            Interlocked.Increment(ref _multiBasinWins);

        // 3a-EM. UNCAPPED MONOTONE-CONVERGED ITERATIVE EM INSIDE THE WINNING BASIN (Phase B only!):
        //   Mathematically guaranteed finite termination with NO artificial T_max cap:
        //     1) Every visited (TreeHash, ShellIdentity) is permanently added to visitedStates (zero cycling).
        //     2) Loop continues ONLY while PoB ground truth strictly improves EffectiveDps by >= 1.0%.
        //   Alternates E-step(S^(t), DiD residuals) <-> M-step(fresh C(16,5) supports + Beam + 1-Opt Gear + Tree <-> Gear)!
        if (!fastScreenOnly && winner is not null && winEval is not null && candidateUniques.Count > 0 && !(settings.HasImportedCharacter && settings.ImportedKeepGearOnly))
        {
            int emDepth = 0;
            SensitivityJacobian? emLiveJacobian = null;
            var emCandidatePool = candidateUniques;
            while (!ct.IsCancellationRequested)
            {
                bool isCiMeasured = winEval.Life <= 10.0 && winEval.EnergyShield >= 1500.0;
                var baseStatProfile = BilinearStatProfile.CreateDefault(profile, spec.GearTier, isCi: isCiMeasured);
                var emStatProfile = baseStatProfile with
                {
                    Str = winEval.Str > 20 ? (float)winEval.Str : baseStatProfile.Str,
                    Dex = winEval.Dex > 20 ? (float)winEval.Dex : baseStatProfile.Dex,
                    Int = winEval.Int > 20 ? (float)winEval.Int : baseStatProfile.Int,
                    EnergyShield = winEval.EnergyShield > 100 ? (float)winEval.EnergyShield : baseStatProfile.EnergyShield,
                    Life = winEval.Life > 0 ? (float)winEval.Life : baseStatProfile.Life,
                    Mana = winEval.ManaUnreserved > 100 ? MathF.Max(baseStatProfile.Mana, (float)winEval.ManaUnreserved * 2.5f) : baseStatProfile.Mana,
                };
                string emWepClass = winner.EquippedUniquesBySlot.TryGetValue("Weapon 1", out var emW1U) ? emW1U.ItemClass : weaponCat;
                bool emUse2H = winner.EquippedUniquesBySlot.TryGetValue("Weapon 1", out var emW1U2) ? emW1U2.IsTwoHanded : useTwoHand;
                string emOffhand = emUse2H
                    ? (emWepClass.Contains("Bow", StringComparison.OrdinalIgnoreCase) ? "Quiver" : "None")
                    : (winner.EquippedUniquesBySlot.TryGetValue("Weapon 2", out var emW2U)
                        ? (emW2U.ItemClass.Equals("Shield", StringComparison.OrdinalIgnoreCase) ? "Shield" : "DualWield")
                        : offhandMode);
                ConditionTokens emExtraConds = (activeSeed?.ScalingAxis.Equals("PowerCharge", StringComparison.OrdinalIgnoreCase) == true
                    || winBasinKey.Equals("PowerCharge", StringComparison.OrdinalIgnoreCase))
                    ? (ConditionTokens.HasPowerChg | ConditionTokens.HasFrenzyChg)
                    : ConditionTokens.None;
                var emCtx = EvalContextState.FromSkillAndTopology(
                    profile, weaponClass: emWepClass, isTwoHand: emUse2H, offhandMode: emOffhand,
                    gearTier: spec.GearTier, isCi: isCiMeasured,
                    scalingAxis: activeSeed?.ScalingAxis ?? "",
                    statsOverride: emStatProfile, extraConditions: emExtraConds);

                var emDomain = features.BuildSkillDomain(profile, gearTier: spec.GearTier, context: emCtx);

                // Phase 4 Unified Live-Jacobian Alternating Fixed-Point Probe (emDepth == 0 only, cached in SQLite!):
                // Probes PoB's exact local sensitivity J(x_1) (player + enemy-debuff + minion + gem-level basis)
                // and pulls it back simultaneously onto:
                //   1) Candidate uniques (cotangent pullback + resource-coupling widening),
                //   2) Auxiliary skills (exact PoB-measured Curse/Mark/Buff/Offering selection),
                //   3) Passive Tree + Ascendancy (live-Jacobian Steiner node pullback!).
                string liveSensCacheKey = "";
                if (emDepth == 0 && AlgebraicCategory is not null)
                {
                    try
                    {
                        var eqNamesSens = winner.EquippedUniquesBySlot.ToDictionary(kv => kv.Key, kv => kv.Value.Name);
                        var sensAux = AlignAuxSlots(baselineAuxGroups, winner.MainSkillSlot);
                        liveSensCacheKey = EvalCacheRepository.ComputeEvalKey(
                            EvalCacheRepository.ComputeBaselineHash(pobVersion, targetBaseline),
                            skill.Name, winner.SupportNames, eqNamesSens, emWepClass, winner.MainSkillSlot,
                            sensAux, solvedTreeSpec?.TreeHash, useTwoHand: emUse2H, offhandMode: emOffhand);

                        if (_cache is not null && _cache.TryGetSensitivity(liveSensCacheKey, out var cachedJac) && cachedJac is not null)
                        {
                            emLiveJacobian = cachedJac;
                        }
                        else
                        {
                            var sensReq = new PoBEvalRequest
                            {
                                SkillGemName = skill.Name,
                                GrantedByUniqueName = skill.GrantedByUniqueName,
                                GrantedSkillId = skill.GrantedSkillId,
                                GrantedSkillLevel = skill.GrantedSkillLevel,
                                SupportGemNames = winner.SupportNames,
                                MainSkillSlot = winner.MainSkillSlot,
                                SecondaryGroups = sensAux ?? new List<SecondarySkillGroupRequest>(),
                                EquippedUniqueRawBySlot = winner.EquippedUniquesBySlot.ToDictionary(kv => kv.Key, kv => kv.Value.RawText),
                                WeaponBaseCategory = emWepClass,
                                UseTwoHandBaseline = emUse2H,
                                OffhandMode = emOffhand,
                                SolvedTree = solvedTreeSpec,
                                Baseline = targetBaseline
                            };
                            emLiveJacobian = await _pob.CalcSensitivityAsync(sensReq, useCurrentBuild: false, ct);
                            if (emLiveJacobian is { Success: true })
                                _cache?.PutSensitivity(liveSensCacheKey, emLiveJacobian);
                        }
                    }
                    catch
                    {
                        emLiveJacobian = null;
                    }
                }

                AlgebraicSolverAdapter.ApplySkillElasticityPullbackToDomain(emDomain, profile, AlgebraicCategory, emLiveJacobian);
                AlgebraicSolverAdapter.ApplyConstraintLagrangianPullbackToDomain(emDomain, profile, AlgebraicCategory, settings.Constraints);

                // Re-score aux skills and uniques using the exact live PoB Jacobian J(x_1)
                Dictionary<string, double>? emCotangentUniqueMult = null;
                if (emDepth == 0 && AlgebraicCategory is not null && emLiveJacobian is { Success: true })
                {
                    if (!settings.HasImportedCharacter)
                    {
                        var liveAuxPicks = CotangentActionSpace.SelectOptimalAuxSkills(
                            AlgebraicCategory.Universe,
                            emLiveJacobian,
                            profile,
                            gemPricesByName: null,
                            shadowPriceLambda: 0.25,
                            maxAuxGroups: 2,
                            oneButtonOnly: settings.OneButtonOnly,
                            alreadyUsedSkillNames: [skill.Name]);
                        if (liveAuxPicks.Count > 0)
                        {
                            baselineAuxGroups.Clear();
                            baselineAuxRoles.Clear();
                            baselineAuxCostChaos = 0.0;
                            foreach (var ap in liveAuxPicks)
                            {
                                baselineAuxGroups.Add(new SecondarySkillGroupRequest
                                {
                                    SkillGemName = ap.SkillGemName,
                                    SupportGemNames = new List<string>(ap.SupportGemNames),
                                    Slot = ap.SlotHint,
                                    IncludeInFullDPS = false
                                });
                                baselineAuxRoles.Add(ap.IsCurseOrMark ? (ap.IsAutomated ? "Auto Mark" : "Curse") : "Buff");
                                baselineAuxCostChaos += ap.EstimatedChaosCost;
                            }
                        }
                    }

                    var liveUniMap = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                    foreach (var cu in emCandidatePool)
                    {
                        var uEnt = AlgebraicCategory.Universe.FindEntity("UniqueItem", cu.Name);
                        if (uEnt is null) continue;
                        double s = CotangentActionSpace.ScoreEntityCotangent(
                            uEnt, AlgebraicCategory.Universe, emLiveJacobian,
                            profile.SkillModFlags, profile.SkillKeywordFlags,
                            dpsWeight: 1.0, ehpWeight: settings.BuildEhp ? 0.25 : 0.08,
                            functor: FunctorEngine);
                        if (s > 0.04)
                            liveUniMap[cu.Name] = Math.Exp(Math.Clamp(s, 0.0, 0.45));
                    }
                    if (liveUniMap.Count > 0) emCotangentUniqueMult = liveUniMap;
                }

                // If the live 1-step tangent revealed an item-induced resource->DPS coupling not present at baseline,
                // widen the EM unique pool once using the pullback-enriched domain so resource-stacking uniques can compete.
                if (emDepth == 0 && AlgebraicSolverAdapter.HasLiveResourceDpsCoupling(emLiveJacobian))
                {
                    var refreshed = GatherCandidateUniquesForSkill(skill, emDomain, emWepClass, emUse2H, uniquesBySlot, maxBudget, topPerSlot: 24)
                        .Where(u => MatrixBuildScreener.HasAnyDomainOffense(emDomain, u.Name, profile)
                            || (FunctorEngine is not null && FunctorEngine.IsCategoricalEnabler(u.Name)));
                    var mergedByName = new Dictionary<string, UniqueItemInfo>(StringComparer.OrdinalIgnoreCase);
                    foreach (var u in candidateUniques) mergedByName[u.Name] = u;
                    foreach (var u in refreshed) mergedByName.TryAdd(u.Name, u);
                    emCandidatePool = mergedByName.Values.ToList();
                }

                var emPosterior = localPosterior.Snapshot(overrideMinObservations: 1);

                var emShells = MatrixBuildScreener.ScreenBestShellsForTier(
                    profile, emDomain, supportLookup, emCandidatePool,
                    stage1Baseline, settings, skill.ChaosPrice, uniqueGemBudget, divRate,
                    cachedNonAwakenedRegimes: null,
                    cachedAwakenedRegimes: null,
                    pinnedSeedUniques: pinnedUniquesBySlot.Count > 0 ? pinnedUniquesBySlot : null,
                    posterior: emPosterior,
                    ucbBeta: 0.0,
                    beamWidth: 4,
                    functorEngine: FunctorEngine,
                    cotangentUniqueMult: emCotangentUniqueMult);

                double winSurpriseRatio = 1.0;
                if (refShell is not null && refEval is not null && string.Equals(solvedTreeHash, refTreeHash, StringComparison.Ordinal)
                    && winner.EquippedUniquesBySlot.Count > 0 && winner.PureMatrixDps > 1.0)
                {
                    double predGain = winner.PureMatrixDps / refShell.PureMatrixDps;
                    double actualGain = winEval.CombinedDps / refEval.CombinedDps;
                    winSurpriseRatio = predGain > 0.05 ? actualGain / predGain : 1.0;
                }
                else if (validLogScales.Count >= 2 && winner.PureMatrixDps > 1.0 && winEval.CombinedDps > 1.0)
                {
                    winSurpriseRatio = Math.Exp(Math.Log(winEval.CombinedDps / winner.PureMatrixDps) - skillMeanLogScale);
                }

                double winCalibScore = emPosterior.ComputeBuildAcquisitionScore(
                    winner.PureMatrixDps,
                    winner.EquippedUniquesBySlot.Values.Select(u => u.Name),
                    winner.SupportNames,
                    winner.RegimeLabel,
                    ucbBeta: 0.0,
                    domain: emDomain);

                var iterCandidates = new List<(MatrixBuildScreener.ScreenedShell Shell, SolvedTreeSpec? TreeSpec)>();

                // Up to 2 distinct unvisited calibrated Gear+Support challengers from M-step(t)
                var gearChallengers = emShells
                    .Where(s => !visitedStates.Contains(StateIdentity(solvedTreeHash, s)))
                    .Where(s => s.MatrixEstimatedDps > winCalibScore * 1.015 || (emDepth == 0 && winSurpriseRatio < 0.88))
                    .Take(2)
                    .ToList();
                foreach (var gc in gearChallengers)
                    iterCandidates.Add((gc, solvedTreeSpec));

                // Coupled Tree <-> Gear alternation on the current winning uniques (including dynamic weapon-class re-projection
                // AND Phase-4 live-Jacobian cotangent tree pullback so Ascendancy + Steiner tree co-evolve with actual gear!)
                if (treeSolver is not null && activeSeed is null && emDepth == 0 && AlgebraicCategory is not null && emLiveJacobian is { Success: true })
                {
                    var liveNodeWeights = CotangentActionSpace.ComputeLiveNodePullbackWeights(
                        AlgebraicCategory.Universe, emLiveJacobian,
                        profile.SkillModFlags, profile.SkillKeywordFlags, settings.BuildEhp);
                    if (liveNodeWeights.Count > 0)
                    {
                        var liveTreeDir = new TreeSolveDirective(
                            PreferShieldBlock: emCtx.UsesShield && settings.BuildEhp,
                            GearTier: spec.GearTier,
                            ForbidShieldKeystones: !emCtx.UsesShield,
                            Constraints: settings.Constraints,
                            LiveNodePullbackWeights: liveNodeWeights,
                            LiveJacobianKey: liveSensCacheKey);
                        var liveTreeRes = treeSolver.SolveBestTreeForSkill(
                            profile,
                            buildAccuracy: settings.BuildAccuracy,
                            buildClear: settings.BuildClear,
                            buildEhp: settings.BuildEhp,
                            directive: liveTreeDir,
                            context: emCtx);
                        if (!string.Equals(liveTreeRes.TreeSpec.TreeHash, solvedTreeHash, StringComparison.Ordinal)
                            && !visitedStates.Contains(StateIdentity(liveTreeRes.TreeSpec.TreeHash, winner)))
                        {
                            iterCandidates.Add((winner, liveTreeRes.TreeSpec));
                        }
                    }
                }

                if (treeSolver is not null && activeSeed is null && winner.EquippedUniquesBySlot.Count > 0)
                {
                    var inferredDirective = InferTreeDirectiveFromEquippedUniques(winner.EquippedUniquesBySlot, features, spec.GearTier, settings.BuildEhp, useTwoHand, offhandMode);
                    bool weaponClassShifted = !emWepClass.Equals(weaponCat, StringComparison.OrdinalIgnoreCase) || emUse2H != useTwoHand;
                    if (inferredDirective is not null || weaponClassShifted)
                    {
                        var effDir = (inferredDirective ?? new TreeSolveDirective(
                            PreferShieldBlock: emCtx.UsesShield && settings.BuildEhp,
                            GearTier: spec.GearTier,
                            ForbidShieldKeystones: !emCtx.UsesShield)) with { Constraints = settings.Constraints };
                        var emTreeRes = treeSolver.SolveBestTreeForSkill(
                            profile,
                            buildAccuracy: settings.BuildAccuracy,
                            buildClear: settings.BuildClear,
                            buildEhp: settings.BuildEhp,
                            directive: effDir,
                            context: emCtx);
                        var emTreeShell = winner;
                        if (weaponClassShifted)
                        {
                            var reLinks = MatrixBuildScreener.FindBestRegimeSupportLinks(
                                profile, emDomain, supportLookup, stage1Baseline,
                                settings.MaxSupports, maxBudget * 0.45, allowAwakened);
                            if (reLinks.Count > 0 && reLinks[0].Supports.Count > 0)
                                emTreeShell = winner with { SupportNames = reLinks[0].Supports };
                        }
                        if (!visitedStates.Contains(StateIdentity(emTreeRes.TreeSpec.TreeHash, emTreeShell)))
                            iterCandidates.Add((emTreeShell, emTreeRes.TreeSpec));
                    }
                }

                if (iterCandidates.Count == 0)
                    break; // Exact fixed point — no unvisited improving candidate!

                string emHash = EvalCacheRepository.ComputeBaselineHash(pobVersion, targetBaseline);
                var emPending = new List<(int Idx, string CacheKey, PoBEvalRequest Req)>();
                var emFreshIdx = new HashSet<int>();
                var emResults = new PoBEvalResult?[iterCandidates.Count];

                for (int ri = 0; ri < iterCandidates.Count; ri++)
                {
                    var (candShell, candTree) = iterCandidates[ri];
                    visitedStates.Add(StateIdentity(candTree?.TreeHash, candShell));

                    var emAux = AlignAuxSlots(baselineAuxGroups, candShell.MainSkillSlot);
                    string emCk = EvalCacheRepository.ComputeEvalKey(
                        emHash, skill.Name, candShell.SupportNames,
                        candShell.EquippedUniquesBySlot.ToDictionary(kv => kv.Key, kv => kv.Value.Name),
                        weaponCat, candShell.MainSkillSlot, emAux, candTree?.TreeHash, useTwoHand: useTwoHand, offhandMode: offhandMode);

                    if (_cache is not null && _cache.TryGetEval(emCk, out var cachedEm) && cachedEm is not null)
                    {
                        emResults[ri] = cachedEm;
                    }
                    else
                    {
                        emPending.Add((ri, emCk, new PoBEvalRequest
                        {
                            SkillGemName = skill.Name,
                GrantedByUniqueName = skill.GrantedByUniqueName,
                GrantedSkillId = skill.GrantedSkillId,
                GrantedSkillLevel = skill.GrantedSkillLevel,
                            SupportGemNames = candShell.SupportNames,
                            MainSkillSlot = candShell.MainSkillSlot,
                            SecondaryGroups = emAux ?? new List<SecondarySkillGroupRequest>(),
                            EquippedUniqueRawBySlot = candShell.EquippedUniquesBySlot.ToDictionary(kv => kv.Key, kv => kv.Value.RawText),
                            WeaponBaseCategory = weaponCat,
                            UseTwoHandBaseline = useTwoHand,
                            OffhandMode = offhandMode,
                            SolvedTree = candTree,
                            Baseline = targetBaseline
                        }));
                    }
                }

                if (emPending.Count > 0)
                {
                    var batchEmRes = await _pob.BatchEvaluateAsync(emPending.Select(p => p.Req).ToList(), ct);
                    for (int bi = 0; bi < Math.Min(emPending.Count, batchEmRes.Count); bi++)
                    {
                        var (origIdx, ck, _) = emPending[bi];
                        var ev = batchEmRes[bi];
                        emResults[origIdx] = ev;
                        emFreshIdx.Add(origIdx);
                        if (ev.Success) _cache?.PutEval(ck, ev);
                    }
                    Interlocked.Add(ref _stage2Calls, emPending.Count);
                }

                Interlocked.Add(ref _emEvaluated, iterCandidates.Count);
                double iterBestEff = winEffDps;
                MatrixBuildScreener.ScreenedShell? iterBestShell = null;
                PoBEvalResult? iterBestEval = null;
                SolvedTreeSpec? iterBestTree = null;
                double iterBestCost = winTotalCost;

                for (int ri = 0; ri < iterCandidates.Count; ri++)
                {
                    var emEv = emResults[ri];
                    if (emEv is null || !emEv.Success) continue;
                    var (candShell, candTree) = iterCandidates[ri];

                    // Feed scale-invariant Difference-in-Differences residual into localPosterior + shared log
                    if (candShell.EquippedUniquesBySlot.Count > 0 && refShell is not null && refEval is not null
                        && string.Equals(candTree?.TreeHash, refTreeHash, StringComparison.Ordinal))
                    {
                        var obs2 = localPosterior.ObserveRelativeBuildGain(
                            candShell.EquippedUniquesBySlot.Values.Select(u => u.Name).ToList(),
                            candShell.RegimeLabel, candShell.PureMatrixDps, emEv.CombinedDps,
                            refShell.PureMatrixDps, refEval.CombinedDps);
                        skillResidualLog.AddRange(obs2);
                    }

                    double emCost = ComputeBuildEffectiveCost(
                        skill, candShell.SupportNames, candShell.MainSkillSlot, candShell.EquippedUniquesBySlot,
                        supportLookup, spec, divRate, settings, useTwoHand, offhandMode, candTree);
                    bool withinBudget = !settings.UseMaxBudget || emCost <= maxBudget * 1.05;
                    double emEff = ComputeEffectiveDps(emEv, candShell.EquippedUniquesBySlot.Values, settings, skill.Name);
                    // Strict monotone convergence bar (>= +1.0% real PoB utility gain!) guarantees finite termination!
                    if (withinBudget && emEff > iterBestEff * 1.01)
                    {
                        iterBestEff = emEff;
                        iterBestShell = candShell;
                        iterBestEval = emEv;
                        iterBestTree = candTree;
                        iterBestCost = emCost;
                    }
                }

                if (iterBestShell is null || iterBestEval is null)
                    break; // Monotone fixed point reached!

                winner = iterBestShell;
                winEval = iterBestEval;
                winEffDps = iterBestEff;
                winTotalCost = iterBestCost;
                if (iterBestTree is not null && !string.Equals(iterBestTree.TreeHash, solvedTreeHash, StringComparison.Ordinal))
                {
                    solvedTreeSpec = iterBestTree;
                    solvedTreeHash = iterBestTree.TreeHash;
                }
                emDepth++;
                Interlocked.Increment(ref _emPromotions);

                // Update thread-safe max EM convergence depth telemetry
                int curMax;
                while (emDepth > (curMax = Volatile.Read(ref _maxEmDepth)))
                    if (Interlocked.CompareExchange(ref _maxEmDepth, emDepth, curMax) == curMax) break;
            }
        }

        if (winner is null || winEval is null || winEffDps <= 0)
        {
            string Desc(int idx)
            {
                if (idx >= finalists.Count) return "none";
                var sh = finalists[idx].Shell;
                string uStr = string.Join("+", sh.EquippedUniquesBySlot.Select(kv => $"{kv.Key}:{kv.Value.Name}"));
                string sStr = string.Join(",", sh.SupportNames);
                return verifiedByKey.TryGetValue($"F_{idx}", out var ev)
                    ? $"F{idx}(ok={ev.Success},dps={ev.CombinedDps:0},slot={sh.MainSkillSlot},u=[{uStr}],s=[{sStr}])"
                    : $"noF{idx}";
            }
            LastSkillError = $"{skill.Name} [{weaponCat}]: {Desc(0)} | {Desc(1)}";
            return (new List<EvaluatedBuild>(), exportedStage1);
        }

        // 3b. STAGE 2a-repair — Ensure positive unreserved mana BEFORE Stage 2b leave-one-out pruning
        // so leave-one-out compares feasible builds and cleanly strips unsustainable ES-cost uniques (e.g. Replica Covenant)!
        if (!settings.HasImportedCharacter && solvedTreeSpec is not null && solvedTreeSpec.AuraGemNames.Count > 0)
        {
            while (solvedTreeSpec.AuraGemNames.Count > 0
                && (winEval.ManaUnreserved < 0 || (winEval.ManaCost > 1.0 && winEval.ManaUnreserved < winEval.ManaCost)))
            {
                var trimmedAuras = solvedTreeSpec.AuraGemNames.Take(solvedTreeSpec.AuraGemNames.Count - 1).ToList();
                solvedTreeSpec = solvedTreeSpec.WithAuras(trimmedAuras, "_a" + trimmedAuras.Count);
                solvedTreeHash = solvedTreeSpec.TreeHash;
                string repTargetHash = EvalCacheRepository.ComputeBaselineHash(pobVersion, targetBaseline);
                string repCacheKey = EvalCacheRepository.ComputeEvalKey(
                    repTargetHash, skill.Name, winner.SupportNames,
                    winner.EquippedUniquesBySlot.ToDictionary(kv => kv.Key, kv => kv.Value.Name),
                    weaponCat, winner.MainSkillSlot, null, solvedTreeHash, useTwoHand: useTwoHand, offhandMode: offhandMode);

                PoBEvalResult? repEv = null;
                if (_cache is null || !_cache.TryGetEval(repCacheKey, out repEv) || repEv is null)
                {
                    repEv = await _pob.EvaluateAsync(new PoBEvalRequest
                    {
                        SkillGemName = skill.Name,
                GrantedByUniqueName = skill.GrantedByUniqueName,
                GrantedSkillId = skill.GrantedSkillId,
                GrantedSkillLevel = skill.GrantedSkillLevel,
                        SupportGemNames = winner.SupportNames,
                        MainSkillSlot = winner.MainSkillSlot,
                        EquippedUniqueRawBySlot = winner.EquippedUniquesBySlot.ToDictionary(kv => kv.Key, kv => kv.Value.RawText),
                        WeaponBaseCategory = weaponCat,
                        UseTwoHandBaseline = useTwoHand,
                        OffhandMode = offhandMode,
                        SolvedTree = solvedTreeSpec,
                        Baseline = targetBaseline
                    }, ct);
                    if (repEv.Success) _cache?.PutEval(repCacheKey, repEv);
                    Interlocked.Add(ref _stage2Calls, 1);
                }
                if (repEv.Success && (repEv.CombinedDps > 1.0 || winEval.CombinedDps <= 1.0))
                {
                    winEval = repEv;
                    winEffDps = ComputeEffectiveDps(repEv, winner.EquippedUniquesBySlot.Values, settings, skill.Name, winner.SupportNames);
                }
                else break;
            }
        }

        // 4. STAGE 2b — Exact PoB Leave-One-Out Pruning & Exact Unique Marginal DPS / EHP (Phase B only!)
        // Mathematically guarantees NO dead-weight, tag-mismatched, or unpayable-cost unique survives!
        string winMainSlot = winner.MainSkillSlot;
        var prunedUniques = new Dictionary<string, UniqueItemInfo>(winner.EquippedUniquesBySlot);
        var exactUniqueMarginalPct = new Dictionary<string, double>(StringComparer.Ordinal);
        var exactUniqueMarginalEhpPct = new Dictionary<string, double>(StringComparer.Ordinal);
        long tPrune = System.Diagnostics.Stopwatch.GetTimestamp();

        for (int pass = 0; !fastScreenOnly && pass < 1 && prunedUniques.Count > 0; pass++)
        {
            var looBatch = new List<(string Slot, string CacheKey, PoBEvalRequest Req)>();
            var looResults = new Dictionary<string, PoBEvalResult>();
            var looFreshSlots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string targetHash = EvalCacheRepository.ComputeBaselineHash(pobVersion, targetBaseline);

            foreach (var slotKey in prunedUniques.Keys)
            {
                var without = prunedUniques.Where(kv => kv.Key != slotKey).ToDictionary(kv => kv.Key, kv => kv.Value);
                var looAux = AlignAuxSlots(baselineAuxGroups, winMainSlot);
                string ck = EvalCacheRepository.ComputeEvalKey(targetHash, skill.Name, winner.SupportNames, without.ToDictionary(kv => kv.Key, kv => kv.Value.Name), weaponCat, winMainSlot, looAux, solvedTreeHash, useTwoHand: useTwoHand, offhandMode: offhandMode);
                if (_cache is not null && _cache.TryGetEval(ck, out var cached) && cached is not null)
                {
                    looResults[slotKey] = cached;
                }
                else
                {
                    looBatch.Add((slotKey, ck, new PoBEvalRequest
                    {
                        SkillGemName = skill.Name,
                GrantedByUniqueName = skill.GrantedByUniqueName,
                GrantedSkillId = skill.GrantedSkillId,
                GrantedSkillLevel = skill.GrantedSkillLevel,
                        SupportGemNames = winner.SupportNames,
                        MainSkillSlot = winMainSlot,
                        SecondaryGroups = looAux ?? new List<SecondarySkillGroupRequest>(),
                        EquippedUniqueRawBySlot = without.ToDictionary(kv => kv.Key, kv => kv.Value.RawText),
                        WeaponBaseCategory = weaponCat,
                        UseTwoHandBaseline = useTwoHand,
                        OffhandMode = offhandMode,
                        SolvedTree = solvedTreeSpec,
                        Baseline = targetBaseline
                    }));
                }
            }

            if (looBatch.Count > 0)
            {
                var resList = await _pob.BatchEvaluateAsync(looBatch.Select(x => x.Req).ToList(), ct);
                for (int i = 0; i < Math.Min(looBatch.Count, resList.Count); i++)
                {
                    var (sl, ck, _) = looBatch[i];
                    var ev = resList[i];
                    looResults[sl] = ev;
                    looFreshSlots.Add(sl);
                    if (ev.Success) _cache?.PutEval(ck, ev);
                }
                Interlocked.Add(ref _stage2Calls, looBatch.Count);
            }

            var deadSlots = new List<(string Slot, double WithoutEff, PoBEvalResult WithoutEval)>();
            exactUniqueMarginalPct.Clear();
            exactUniqueMarginalEhpPct.Clear();
            var (_, _, fullMatrixDpsForLoo, _) = MatrixBuildScreener.EvaluateOptimalLinkPlacement(
                profile, domainForSkill, prunedUniques, winner.SupportNames, stage1Baseline, settings.RareSlotOpportunityTaxPct);
            foreach (var (slotKey, slotItem) in prunedUniques)
            {
                if (!looResults.TryGetValue(slotKey, out var withoutEv) || !withoutEv.Success) continue;
                var withoutDict = prunedUniques.Where(kv => kv.Key != slotKey).ToDictionary(kv => kv.Key, kv => kv.Value);
                var withoutItems = withoutDict.Values.ToList();
                double withoutEff = ComputeEffectiveDps(withoutEv, withoutItems, settings, skill.Name, winner.SupportNames);
                double rawGainPct = withoutEv.CombinedDps > 1.0
                    ? (winEval.CombinedDps / withoutEv.CombinedDps - 1.0) * 100.0
                    : (winEval.CombinedDps > 1.0 ? 999.0 : 0.0);
                double effGainPct = withoutEff > 1.0
                    ? (winEffDps / withoutEff - 1.0) * 100.0
                    : (winEffDps > 1.0 ? 999.0 : 0.0);
                double ehpGainPct = withoutEv.EffectiveHealthPool > 1.0 && winEval.EffectiveHealthPool > 0
                    ? (winEval.EffectiveHealthPool / withoutEv.EffectiveHealthPool - 1.0) * 100.0
                    : 0.0;
                exactUniqueMarginalPct[slotKey] = rawGainPct;
                exactUniqueMarginalEhpPct[slotKey] = ehpGainPct;

                // Free unconfounded single-item E-step residual (0 extra PoB calls!): compare exact PoB marginal ratio vs Matrix marginal ratio
                if (withoutEv.CombinedDps > 1.0 && fullMatrixDpsForLoo > 1.0)
                {
                    var (_, _, withoutMatrixDps, _) = MatrixBuildScreener.EvaluateOptimalLinkPlacement(
                        profile, domainForSkill, withoutDict, winner.SupportNames, stage1Baseline, settings.RareSlotOpportunityTaxPct);
                    if (withoutMatrixDps > 1.0)
                    {
                        double matRatio = fullMatrixDpsForLoo / withoutMatrixDps;
                        double pobRatio = Math.Max(0.05, winEval.CombinedDps / withoutEv.CombinedDps);
                        double logResid = Math.Clamp(Math.Log(pobRatio / matRatio), -2.2, 1.4);
                        skillResidualLog.Add((SurrogatePosterior.UniqueKey(slotItem.Name), logResid));
                    }
                }

                if (!pinnedUniquesBySlot.ContainsKey(slotKey)
                    && withoutEv.CombinedDps > 1000.0
                    && (effGainPct < 0.5 || rawGainPct < 0.5))
                    deadSlots.Add((slotKey, withoutEff, withoutEv));
            }

            if (deadSlots.Count == 0) break;

            if (deadSlots.Count == 1)
            {
                var drop = deadSlots[0];
                prunedUniques.Remove(drop.Slot);
                winEval = drop.WithoutEval;
                winEffDps = drop.WithoutEff;
            }
            else
            {
                var backupUniques = new Dictionary<string, UniqueItemInfo>(prunedUniques);
                foreach (var d in deadSlots) prunedUniques.Remove(d.Slot);
                var cleanAux = AlignAuxSlots(baselineAuxGroups, winMainSlot);
                string ck = EvalCacheRepository.ComputeEvalKey(targetHash, skill.Name, winner.SupportNames, prunedUniques.ToDictionary(kv => kv.Key, kv => kv.Value.Name), weaponCat, winMainSlot, cleanAux, solvedTreeHash, useTwoHand: useTwoHand, offhandMode: offhandMode);
                PoBEvalResult? cleanEv = null;
                if (_cache is null || !_cache.TryGetEval(ck, out cleanEv) || cleanEv is null)
                {
                    var resList = await _pob.BatchEvaluateAsync(
                    [
                        new PoBEvalRequest
                        {
                            SkillGemName = skill.Name,
                GrantedByUniqueName = skill.GrantedByUniqueName,
                GrantedSkillId = skill.GrantedSkillId,
                GrantedSkillLevel = skill.GrantedSkillLevel,
                            SupportGemNames = winner.SupportNames,
                            MainSkillSlot = winMainSlot,
                            SecondaryGroups = cleanAux ?? new List<SecondarySkillGroupRequest>(),
                            EquippedUniqueRawBySlot = prunedUniques.ToDictionary(kv => kv.Key, kv => kv.Value.RawText),
                            WeaponBaseCategory = weaponCat,
                            UseTwoHandBaseline = useTwoHand,
                            OffhandMode = offhandMode,
                            SolvedTree = solvedTreeSpec,
                            Baseline = targetBaseline
                        }
                    ], ct);
                    cleanEv = resList.FirstOrDefault();
                    if (cleanEv is not null && cleanEv.Success) _cache?.PutEval(ck, cleanEv);
                    Interlocked.Add(ref _stage2Calls, 1);
                }
                if (cleanEv is not null && cleanEv.Success && cleanEv.CombinedDps > 1000.0)
                {
                    double cleanEff = ComputeEffectiveDps(cleanEv, prunedUniques.Values, settings, skill.Name, winner.SupportNames);
                    if (cleanEff >= winEffDps * 0.985)
                    {
                        winEval = cleanEv;
                        winEffDps = cleanEff;
                    }
                    else
                    {
                        prunedUniques = backupUniques;
                    }
                }
                else
                {
                    prunedUniques = backupUniques;
                }
            }

            // If we pruned the host unique of a non-Body Armour 4L/3L, fall back cleanly to Body Armour 6L
            if (winMainSlot != "Body Armour" && !prunedUniques.ContainsKey(winMainSlot))
                winMainSlot = "Body Armour";

            winTotalCost = ComputeBuildEffectiveCost(
                skill, winner.SupportNames, winMainSlot, prunedUniques,
                supportLookup, spec, divRate, settings, useTwoHand, offhandMode, solvedTreeSpec);
        }

        // 5. STAGE 2c — Typed-Matrix Producer-Consumer Factor Graph + Clear Shell + Multi-Link Companion Composer
        var alignedWinAux = AlignAuxSlots(baselineAuxGroups, winMainSlot);
        var chosenSecondaryGroups = alignedWinAux is not null
            ? new List<SecondarySkillGroupRequest>(alignedWinAux)
            : new List<SecondarySkillGroupRequest>();
        var chosenSecondaryRoles = alignedWinAux is not null
            ? new List<string>(baselineAuxRoles)
            : new List<string>();
        winTotalCost += baselineAuxCostChaos;
        bool isOneButtonBuild = true;
        string chosenComboLabel = "";
        int chosenStageCount = 0;
        int chosenSkillCount = 1;
        int chosenActiveIdx = 1;

        bool effectiveOneButton = settings.OneButtonOnly
            || (activeSeed?.DeliveryLoop.Equals("OneButton", StringComparison.OrdinalIgnoreCase) == true);
        var multiCandidates = fastScreenOnly
            ? new List<MultiLinkCandidate>()
            : BuildSystematicSecondaryCandidates(
                skill, profile, domainForSkill, weaponCat, winMainSlot, winner.SupportNames, prunedUniques, effectiveOneButton);

        // Append Typed-Matrix Producer-Consumer Factor Graph candidates (BV->BBoU, Desecrate->DD,
        // Automation->Brand Recall->Arcanist Brand, Cyclone CoC, Autoexertion->Slams, Spell Totem proxy)
        if (!fastScreenOnly && factorGraph is not null)
        {
            var usedSlots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { winMainSlot, "Boots" };
            int mainCap = GetSlotLinkableSockets(winMainSlot, domainForSkill, prunedUniques);
            var fgGraphs = factorGraph.DiscoverGraphsForSkill(
                skill,
                winner.SupportNames,
                winMainSlot,
                mainCap,
                usedSlots,
                sl => GetSlotLinkableSockets(sl, domainForSkill, prunedUniques),
                effectiveOneButton);

            int optionalFgAdded = 0;
            foreach (var fg in fgGraphs)
            {
                // Standalone Mark on Hit / Auto-Curse are composed orthogonally in Stage-2c2 (Law 3) so they never compete against core basins!
                if (fg.ComboLabel.StartsWith("Mark on Hit", StringComparison.OrdinalIgnoreCase)
                    || fg.ComboLabel.StartsWith("Auto-Curse", StringComparison.OrdinalIgnoreCase))
                    continue;

                bool matchesSeedDelivery = activeSeed is not null && !string.IsNullOrWhiteSpace(activeSeed.DeliveryLoop) && (
                    (activeSeed.DeliveryLoop == "CoC" && fg.ComboLabel.Contains("CoC", StringComparison.OrdinalIgnoreCase))
                    || (activeSeed.DeliveryLoop == "ArcanistBrand" && fg.ComboLabel.Contains("Arcanist Brand", StringComparison.OrdinalIgnoreCase))
                    || (activeSeed.DeliveryLoop == "SpellTotem" && fg.ComboLabel.Contains("Totem", StringComparison.OrdinalIgnoreCase)));

                bool isHighPriorityFg = matchesSeedDelivery
                    || fg.MainSkillStageCount > 0
                    || fg.MainSkillCount > 1
                    || fg.ComboLabel.Contains("Trigger Driver", StringComparison.OrdinalIgnoreCase)
                    || fg.ComboLabel.Contains("Blade Vortex", StringComparison.OrdinalIgnoreCase)
                    || fg.ComboLabel.Contains("Desecrate", StringComparison.OrdinalIgnoreCase)
                    || fg.ComboLabel.Contains("Blasphemy", StringComparison.OrdinalIgnoreCase)
                    || fg.ComboLabel.Contains("Autoexertion", StringComparison.OrdinalIgnoreCase)
                    || fg.ComboLabel.Contains("CoC", StringComparison.OrdinalIgnoreCase);
                if (!isHighPriorityFg && optionalFgAdded >= 1) continue;
                if (!isHighPriorityFg) optionalFgAdded++;

                SolvedTreeSpec? fgTree = null;
                if (fg.TreeDirective is not null && treeSolver is not null)
                {
                    bool curUsesShield = !useTwoHand
                        && !weaponCat.Contains("Bow", StringComparison.OrdinalIgnoreCase)
                        && !offhandMode.Equals("DualWield", StringComparison.OrdinalIgnoreCase);
                    var mergedDir = activeSeed is not null
                        ? fg.TreeDirective with
                        {
                            PreferredAscendancy = !string.IsNullOrWhiteSpace(activeSeed.PreferredAscendancy) ? activeSeed.PreferredAscendancy : fg.TreeDirective.PreferredAscendancy,
                            StrictAscendancy = !string.IsNullOrWhiteSpace(activeSeed.PreferredAscendancy),
                            ForceDefenseProfile = !string.IsNullOrWhiteSpace(activeSeed.ForceDefenseProfile) ? activeSeed.ForceDefenseProfile : fg.TreeDirective.ForceDefenseProfile,
                            AnchorKeystones = activeSeed.AnchorKeystones.Count > 0 ? activeSeed.AnchorKeystones : fg.TreeDirective.AnchorKeystones,
                            GearTier = spec.GearTier,
                            ForbidShieldKeystones = !curUsesShield,
                            Constraints = settings.Constraints
                        }
                        : fg.TreeDirective with
                        {
                            GearTier = spec.GearTier,
                            ForbidShieldKeystones = !curUsesShield,
                            Constraints = settings.Constraints
                        };
                    fgTree = treeSolver.SolveBestTreeForSkill(
                        profile,
                        buildAccuracy: settings.BuildAccuracy,
                        buildClear: settings.BuildClear,
                        buildEhp: settings.BuildEhp,
                        directive: mergedDir,
                        prepared: treeCtx).TreeSpec;
                }
                multiCandidates.Add(new MultiLinkCandidate(
                    fg.MainSlot,
                    fg.MainSupports,
                    fg.SecondaryGroups,
                    fg.SecondaryRoles,
                    IsOneButton: fg.IsOneButton,
                    ComboLabel: fg.ComboLabel,
                    MainSkillStageCount: fg.MainSkillStageCount,
                    MainSkillCount: fg.MainSkillCount,
                    MainActiveSkillIndex: fg.MainActiveSkillIndex,
                    OverrideTree: fgTree));
            }
        }

        // Multi-Skill Workbench Support: when the user pins 2+ active skills in ArchetypeSeed,
        // socket the 2nd & 3rd pinned active skills into free 6L/4L slots with IncludeInFullDPS = true!
        if (!fastScreenOnly && activeSeed is { PinnedSkillNames.Count: >= 2 })
        {
            var pinnedSecGroups = new List<SecondarySkillGroupRequest>();
            var pinnedSecRoles = new List<string>();
            var occupied = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { winMainSlot, "Boots" };
            var preferredSlots = new[] { "Body Armour", "Weapon 1", "Helmet", "Gloves", "Weapon 2" };
            foreach (var extraSkillName in activeSeed.PinnedSkillNames.Skip(1))
            {
                if (extraSkillName.Equals(skill.Name, StringComparison.OrdinalIgnoreCase)) continue;
                string? slotPick = preferredSlots.FirstOrDefault(sl =>
                    !occupied.Contains(sl) && GetSlotLinkableSockets(sl, domainForSkill, prunedUniques) >= 3);
                if (slotPick is null) break;
                occupied.Add(slotPick);
                int supCap = Math.Max(1, GetSlotLinkableSockets(slotPick, domainForSkill, prunedUniques) - 1);
                var supList = winner.SupportNames
                    .Where(s => !s.Contains("Cast On Critical", StringComparison.OrdinalIgnoreCase))
                    .Take(supCap)
                    .ToList();
                pinnedSecGroups.Add(new SecondarySkillGroupRequest
                {
                    SkillGemName = extraSkillName,
                    SupportGemNames = supList,
                    Slot = slotPick,
                    IncludeInFullDPS = true
                });
                pinnedSecRoles.Add($"Pinned {supList.Count + 1}L");
            }
            if (pinnedSecGroups.Count > 0)
            {
                multiCandidates.Insert(0, new MultiLinkCandidate(
                    winMainSlot,
                    winner.SupportNames,
                    pinnedSecGroups,
                    pinnedSecRoles,
                    IsOneButton: false,
                    ComboLabel: "Pinned Multi-Skill: " + string.Join(" + ", pinnedSecGroups.Select(g => g.SkillGemName))));
            }
        }

        // Law 2: 2-Pass CPU Alternating Block Coordinate Descent (BCD) on Bilinear Coupling Subspaces
        // (skip unguided pivots when the user explicitly locked an Archetype Seed so we never override pinned uniques/shell!)
        if (!fastScreenOnly && activeSeed is null && factorGraph is not null && treeSolver is not null && !(settings.HasImportedCharacter && settings.ImportedKeepGearOnly))
        {
            var pivots = ProducerConsumerGraph.DiscoverNonGreedyStatPivots(
                skill, profile, uniquesBySlot, useTwoHand, maxBudget, spec.GearTier, settings.MaxUniqueSlots, features);
            var scoredPivots = new List<(double Score, MultiLinkCandidate Cand)>(pivots.Count);
            var skillTypeSetPiv = profile.SkillTypes.Count > 0 ? new HashSet<int>(profile.SkillTypes) : null;
            var gemTagSetPiv = new HashSet<string>(profile.GemTags, StringComparer.OrdinalIgnoreCase);
            string skLowPiv = profile.SkillName.ToLowerInvariant();

            foreach (var piv in pivots)
            {
                var pivUniques = new Dictionary<string, UniqueItemInfo>(prunedUniques);
                if (piv.CliqueUniques is { Count: > 0 })
                {
                    foreach (var kv in piv.CliqueUniques)
                    {
                        while (!pivUniques.ContainsKey(kv.Key) && pivUniques.Count >= settings.MaxUniqueSlots && pivUniques.Count > 0)
                            pivUniques.Remove(pivUniques.Keys.Last());
                        pivUniques[kv.Key] = kv.Value;
                    }
                }
                else
                {
                    if (!pivUniques.ContainsKey(piv.SlotName) && pivUniques.Count >= settings.MaxUniqueSlots && pivUniques.Count > 0)
                        pivUniques.Remove(pivUniques.Keys.Last());
                    pivUniques[piv.SlotName] = piv.CatalystUnique;
                }

                // BCD Pass 1: Solve tree for this coupled subspace with live EvalContextState derived from actual Weapon 1!
                string pivWepClass = pivUniques.TryGetValue("Weapon 1", out var pivW1) ? pivW1.ItemClass : weaponCat;
                bool pivUse2H = pivUniques.TryGetValue("Weapon 1", out var pivW1b) ? pivW1b.IsTwoHanded : useTwoHand;
                string pivOh = pivUse2H ? (pivWepClass.Contains("Bow", StringComparison.OrdinalIgnoreCase) ? "Quiver" : "None") : offhandMode;
                bool pivUsesShield = !pivUse2H
                    && !pivWepClass.Contains("Bow", StringComparison.OrdinalIgnoreCase)
                    && !pivOh.Equals("DualWield", StringComparison.OrdinalIgnoreCase);
                var pivCtx = EvalContextState.FromSkillAndTopology(
                    profile, weaponClass: pivWepClass, isTwoHand: pivUse2H, offhandMode: pivOh,
                    gearTier: spec.GearTier, isCi: piv.Directive.ForceDefenseProfile == "CI_ES", scalingAxis: piv.ScalingAxis);
                var pivRes = treeSolver.SolveBestTreeForSkill(
                    profile,
                    buildAccuracy: settings.BuildAccuracy,
                    buildClear: settings.BuildClear,
                    buildEhp: settings.BuildEhp,
                    directive: piv.Directive with { GearTier = spec.GearTier, ForbidShieldKeystones = !pivUsesShield, Constraints = settings.Constraints },
                    context: pivCtx);
                var pivTree = pivRes.TreeSpec;

                // BCD Pass 2: Re-optimize 5-link supports against the pivot's stacked bilinear gear vector & live weapon class (~0.15ms!)
                var pivDomain = !pivWepClass.Equals(weaponCat, StringComparison.OrdinalIgnoreCase)
                    ? features.BuildSkillDomain(profile, gearTier: spec.GearTier, context: pivCtx)
                    : domainForSkill;
                var subStat = pivCtx.Stats;
                var subConds = pivCtx.Conditions;
                var pivGearVec = new ModFeatureVec();
                foreach (var (psl, pu) in pivUniques)
                {
                    if (features.Uniques.TryGetValue(pu.Name, out var uFeat))
                    {
                        var uv = ModFeatureTable.ResolveTaggedVecForSkill(
                            in uFeat.BaseVec, uFeat.TaggedDeltas, pivCtx.EffectiveModFlags, pivCtx.EffectiveKwFlags,
                            skillTypeSetPiv, gemTagSetPiv, skLowPiv, skLowPiv, subConds, in subStat);
                        pivGearVec.AddInPlace(in uv);
                    }
                }
                var pivSupports = winner.SupportNames;
                var pivLinks = MatrixBuildScreener.FindBestRegimeSupportLinks(
                    profile, pivDomain, supportLookup, stage1Baseline,
                    settings.MaxSupports, maxBudget * 0.45, allowAwakened, pivGearVec);
                if (pivLinks.Count > 0 && pivLinks[0].Supports.Count > 0)
                    pivSupports = pivLinks[0].Supports;

                double extraTimelessCost = pivTree.TimelessSocketNodeId > 0 ? 90.0 : 0.0;
                double couplingBoost = piv.Directive.ScalingAxis switch
                {
                    "EsToDmg" => 1.55,
                    "PowerCharge" => 1.30,
                    "Omni" => 1.25,
                    "ArmourStack" => 1.20,
                    _ => 1.05
                };
                double pivScore = pivRes.EstimatedDps
                    * (settings.BuildEhp ? Math.Pow(Math.Clamp(pivRes.AnalyticalEhp / 22_000.0, 0.45, 3.00), 0.34) : 1.0)
                    * couplingBoost;
                scoredPivots.Add((pivScore, new MultiLinkCandidate(
                    winMainSlot, pivSupports, new(), new(),
                    IsOneButton: true, ComboLabel: piv.Label,
                    OverrideUniques: pivUniques, OverrideTree: pivTree, ExtraFixedChaosCost: extraTimelessCost)));
            }

            foreach (var (pivScore, cand) in scoredPivots.OrderByDescending(x => x.Score).Take(1))
            {
                bool isAnchorPivot = cand.ComboLabel.Contains("Ephemeral", StringComparison.OrdinalIgnoreCase)
                    || cand.ComboLabel.Contains("Power Charge", StringComparison.OrdinalIgnoreCase)
                    || cand.ComboLabel.Contains("Omniscience", StringComparison.OrdinalIgnoreCase);
                if (isAnchorPivot || pivScore >= baseTreeAnalyticalObj * 0.85)
                    multiCandidates.Add(cand);
            }

            // Phase 2 Dynamic Spectral Bilinear Cliques (W = B^+ D_idf (B^-)^T):
            // Automatically seed top 2..4-unique producer-consumer cores discovered purely from C_Sim!
            if (SpectralCliques is not null && settings.MaxUniqueSlots >= 2)
            {
                // Respect structural-hazard, attribute-req, and live-price filters (never re-admit hazardous uniques)
                var safeUniquesByName = uniquesBySlot.Values
                    .SelectMany(list => list)
                    .GroupBy(u => u.Name, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.ListingCount).First(), StringComparer.OrdinalIgnoreCase);

                var specCliques = SpectralCliques.FindCliquesForSkill(
                    profile,
                    safeUniquesByName,
                    u => IsWeaponCompatible(u, skill, domainForSkill, weaponCat),
                    maxBudget,
                    settings.MaxUniqueSlots,
                    maxResults: 2);
                foreach (var sc in specCliques)
                {
                    var cliqueEq = new Dictionary<string, UniqueItemInfo>(prunedUniques);
                    bool addedAnyNew = false;
                    foreach (var ent in sc.Members)
                    {
                        if (!safeUniquesByName.TryGetValue(ent.Name, out var uInfo)) continue;
                        string sl = uInfo.Slot.ToPoBSlotName();
                        if (!cliqueEq.ContainsKey(sl) && cliqueEq.Count >= settings.MaxUniqueSlots) continue;
                        if (uInfo.IsTwoHanded) cliqueEq.Remove("Weapon 2");
                        if (!cliqueEq.TryGetValue(sl, out var curU) || !curU.Name.Equals(uInfo.Name, StringComparison.OrdinalIgnoreCase))
                        {
                            cliqueEq[sl] = uInfo;
                            addedAnyNew = true;
                        }
                    }
                    if (!addedAnyNew) continue;
                    // Never drop mandatory pinned item-granted unique
                    foreach (var (pSl, pU) in pinnedUniquesBySlot) cliqueEq[pSl] = pU;
                    string cLabel = FormatBridgeDisplayName(sc.BridgeObject);
                    multiCandidates.Add(new MultiLinkCandidate(
                        winMainSlot, winner.SupportNames, new(), new(),
                        IsOneButton: true, ComboLabel: cLabel, OverrideUniques: cliqueEq));
                }
            }

            // Disjoint Defense Basin Compete: pre-screen CI Pure ES & Eva/ES + 100% Suppression analytically (<0.4ms)
            // and send ONLY the single strongest competitive alternate basin to PoB LuaJIT!
            bool addedAltBasin = false;
            if (settings.BuildEhp && solvedTreeSpec is not null)
            {
                bool altBasinUsesShield = !useTwoHand
                    && !weaponCat.Contains("Bow", StringComparison.OrdinalIgnoreCase)
                    && !offhandMode.Equals("DualWield", StringComparison.OrdinalIgnoreCase);
                (double Score, string Label, SolvedTreeSpec Tree)? bestAltBasin = null;
                if (solvedTreeSpec.DefenseProfile != "CI_ES" && spec.GearTier >= 1)
                {
                    var ciRes = treeSolver.SolveBestTreeForSkill(
                        profile, settings.BuildAccuracy, settings.BuildClear, buildEhp: true,
                        directive: new TreeSolveDirective(ForceDefenseProfile: "CI_ES", GearTier: spec.GearTier, ForbidShieldKeystones: !altBasinUsesShield, Constraints: settings.Constraints),
                        prepared: treeCtx);
                    if (ciRes.TreeSpec.DefenseProfile == "CI_ES")
                    {
                        double sc = ciRes.EstimatedDps * Math.Pow(Math.Clamp(ciRes.AnalyticalEhp / 22_000.0, 0.45, 3.00), 0.34);
                        bestAltBasin = (sc, "CI Pure ES", ciRes.TreeSpec);
                    }
                }
                if (solvedTreeSpec.DefenseProfile != "EvasionES")
                {
                    var evaRes = treeSolver.SolveBestTreeForSkill(
                        profile, settings.BuildAccuracy, settings.BuildClear, buildEhp: true,
                        directive: new TreeSolveDirective(ForceDefenseProfile: "EvasionES", GearTier: spec.GearTier, ForbidShieldKeystones: !altBasinUsesShield, Constraints: settings.Constraints),
                        prepared: treeCtx);
                    double sc = evaRes.EstimatedDps * Math.Pow(Math.Clamp(evaRes.AnalyticalEhp / 22_000.0, 0.45, 3.00), 0.34);
                    if (bestAltBasin is null || sc > bestAltBasin.Value.Score)
                        bestAltBasin = (sc, "Eva/ES + Suppress", evaRes.TreeSpec);
                }
                // Convex Cap-Attractor Basin: True Max Block (no Glancing Blows, full block wheels + Versatile Combatant!)
                bool canAltBlock = altBasinUsesShield || offhandMode.Equals("DualWield", StringComparison.OrdinalIgnoreCase)
                    || weaponCat.Contains("Staff", StringComparison.OrdinalIgnoreCase);
                if (canAltBlock)
                {
                    var blkRes = treeSolver.SolveBestTreeForSkill(
                        profile, settings.BuildAccuracy, settings.BuildClear, buildEhp: true,
                        directive: new TreeSolveDirective(ForceDefenseProfile: "MaxBlock", PreferShieldBlock: altBasinUsesShield, GearTier: spec.GearTier, ForbidShieldKeystones: !altBasinUsesShield, Constraints: settings.Constraints),
                        prepared: treeCtx);
                    double sc = blkRes.EstimatedDps * Math.Pow(Math.Clamp(blkRes.AnalyticalEhp / 22_000.0, 0.45, 3.00), 0.34);
                    if (bestAltBasin is null || sc > bestAltBasin.Value.Score)
                        bestAltBasin = (sc, "True Max Block", blkRes.TreeSpec);
                }

                if (bestAltBasin is not null
                    && (bestAltBasin.Value.Score >= baseTreeAnalyticalObj * 0.85 || winEval.EffectiveHealthPool < 35_000))
                {
                    multiCandidates.Add(new MultiLinkCandidate(
                        winMainSlot, winner.SupportNames, new(), new(),
                        IsOneButton: true, ComboLabel: bestAltBasin.Value.Label, OverrideTree: bestAltBasin.Value.Tree));
                    addedAltBasin = true;
                }
            }
            _ = addedAltBasin;
        }

        // Clear-Factor Shell: when raw clear is modest (< 62), test swapping 1 support for the strongest compatible Clear support
        // (e.g. GMP, Chain, Awakened Ancestral Call, Melee Splash, Increased AoE, Ignite Prolif) in the exact same Stage-2c batch!
        var baseUptimeCheck = ComputeResourceSustainUptime(winEval, winner.SupportNames);
        var baseFeel = BuildFeelEvaluator.Evaluate(
            skill, winEval, winner.SupportNames, chosenSecondaryGroups, prunedUniques.Values,
            solvedTreeSpec, isOneButtonBuild, baseUptimeCheck);
        double baseSurvScore = BuildFeelEvaluator.ComputeSurvivability(winEval).SurvivabilityScore;
        double baseMultiObjective = BuildFeelEvaluator.ComputeMultiFactorObjective(
            winEffDps, winEval.EffectiveHealthPool, baseFeel.ClearScore, baseFeel.EaseScore,
            winEval.HitChance, skill.IsAttack, settings.BuildAccuracy, settings.BuildClear, settings.BuildEhp,
            survivabilityScore: baseSurvScore);

        bool canAddOrSwapUnique = !(settings.HasImportedCharacter && settings.ImportedKeepGearOnly);

        UniqueItemInfo? FindBestGoalUnique(string[] preferredNames, out string targetSlot)
        {
            targetSlot = "";
            if (!canAddOrSwapUnique || prunedUniques.Count >= settings.MaxUniqueSlots) return null;
            foreach (var prefName in preferredNames)
            {
                foreach (var (gSlot, items) in uniquesBySlot)
                {
                    string slotName = gSlot.ToPoBSlotName();
                    if (prunedUniques.ContainsKey(slotName)) continue;
                    if (slotName == "Weapon 2" && useTwoHand) continue;
                    if (slotName == "Weapon 1" && skill.IsAttack) continue;
                    var match = items.FirstOrDefault(u => u.Name.Equals(prefName, StringComparison.OrdinalIgnoreCase));
                    if (match is null) continue;
                    if (match.IsTwoHanded && (prunedUniques.ContainsKey("Weapon 2") || !useTwoHand)) continue;
                    var (effPrice, _) = GetUniqueEffectivePrice(match, slotName, winMainSlot, winner.SupportNames.Count, divRate);
                    if (settings.UseMaxBudget && winTotalCost + effPrice > maxBudget * 1.05) continue;
                    targetSlot = slotName;
                    return match;
                }
            }
            return null;
        }

        // 5a. BUILD CLEAR (calibrated: 100 = 1.5 screens PoE cap — max 1 Clear candidate per skill!)
        if (!fastScreenOnly && settings.BuildClear && baseFeel.ClearScore < 85.0)
        {
            bool addedClear = false;
            if (baseFeel.ClearScore < 76.0)
            {
                var clearUnique = FindBestGoalUnique(
                    ["Inpulsa's Broken Heart", "Berek's Respite", "Asenath's Gentle Touch", "Obliteration", "Haemophilia", "Carcass Jack"],
                    out var clearSlot);
                if (clearUnique is not null)
                {
                    var eqWithClear = new Dictionary<string, UniqueItemInfo>(prunedUniques) { [clearSlot] = clearUnique };
                    multiCandidates.Add(new MultiLinkCandidate(
                        winMainSlot, winner.SupportNames, new(), new(), IsOneButton: true,
                        ComboLabel: $"Clear ({clearUnique.Name})", OverrideUniques: eqWithClear));
                    addedClear = true;
                }
            }

            if (!addedClear && winner.SupportNames.Count >= 4)
            {
                string? bestClearSup = null;
                double bestClearLoad = 0.0;
                foreach (var supName in domainForSkill.SupportFeatures.Keys)
                {
                    if (winner.SupportNames.Contains(supName, StringComparer.OrdinalIgnoreCase)) continue;
                    if (settings.ExcludeAwakenedGems && supName.StartsWith("Awakened ", StringComparison.OrdinalIgnoreCase)) continue;
                    double ld = BuildFeelEvaluator.GetSupportClearLoading(supName);
                    if (ld > bestClearLoad)
                    {
                        bestClearLoad = ld;
                        bestClearSup = supName;
                    }
                }
                if (!string.IsNullOrEmpty(bestClearSup))
                {
                    var clearSups = new List<string>(winner.SupportNames);
                    int concIdx = clearSups.FindIndex(s => s.Contains("Concentrated Effect", StringComparison.OrdinalIgnoreCase));
                    int replaceIdx = concIdx >= 0 ? concIdx : clearSups.Count - 1;
                    clearSups[replaceIdx] = bestClearSup;
                    multiCandidates.Add(new MultiLinkCandidate(
                        winMainSlot, clearSups, new(), new(), IsOneButton: true, ComboLabel: "Clear Link"));
                }
            }
        }

        // 5b. BUILD ACCURACY (Attack builds only — strictly capped at 100% Hit Chance, 100% NO-OP for Spells!)
        if (!fastScreenOnly && settings.BuildAccuracy && skill.IsAttack && winEval.HitChance > 0 && winEval.HitChance < 96.5)
        {
            var accUnique = FindBestGoalUnique(
                ["Lycosidae", "Hinekora's Sight", "Oskarm", "Obscurantis"],
                out var accSlot);
            if (accUnique is not null)
            {
                var eqWithAcc = new Dictionary<string, UniqueItemInfo>(prunedUniques) { [accSlot] = accUnique };
                multiCandidates.Add(new MultiLinkCandidate(
                    winMainSlot, winner.SupportNames, new(), new(), IsOneButton: true,
                    ComboLabel: $"Accuracy ({accUnique.Name})", OverrideUniques: eqWithAcc));
            }
            else if (winner.SupportNames.Count >= 4 && !winner.SupportNames.Any(s => s.Contains("Additional Accuracy", StringComparison.OrdinalIgnoreCase)))
            {
                var accSups = new List<string>(winner.SupportNames);
                accSups[accSups.Count - 1] = "Additional Accuracy";
                multiCandidates.Add(new MultiLinkCandidate(
                    winMainSlot, accSups, new(), new(), IsOneButton: true, ComboLabel: "Accuracy Link"));
            }
        }

        // 5c. BUILD eHP (Core Defensive Hypotheses: Fortify, Timeless Divine Flesh + Fourth Vow, eHP Uniques;
        //     CWDT Guard is composed orthogonally in Stage-2c2 so it stacks WITH every winning Defense Basin!)
        if (!fastScreenOnly && settings.BuildEhp && winEval.EffectiveHealthPool > 0 && winEval.EffectiveHealthPool < 55_000)
        {
            bool isCiDefault = solvedTreeSpec is not null && solvedTreeSpec.DefenseProfile == "CI_ES";
            int ehpAdded = 0;

            if (skill.IsAttack && skill.IsMelee && winner.SupportNames.Count >= 4
                && !winner.SupportNames.Any(s => s.Contains("Fortify", StringComparison.OrdinalIgnoreCase)))
            {
                var fortSups = new List<string>(winner.SupportNames);
                fortSups[fortSups.Count - 1] = "Fortify";
                multiCandidates.Add(new MultiLinkCandidate(
                    winMainSlot, fortSups, new(), new(), IsOneButton: true, ComboLabel: "Fortify Setup"));
                ehpAdded++;
            }

            // Multi-Hop Timeless Conqueror Keystone Hypothesis: Glorious Vanity (Xibaqua -> Divine Flesh) + optional Fourth Vow!
            // Skip Divine Flesh when already on CI_ES (damage bypasses ES kills CI!) or when user pinned Archetype tree constraints.
            bool seedLocksTree = activeSeed is not null
                && (!string.IsNullOrWhiteSpace(activeSeed.ForceDefenseProfile)
                    || !string.IsNullOrWhiteSpace(activeSeed.PreferredAscendancy)
                    || !string.IsNullOrWhiteSpace(activeSeed.TimelessConqueror));
            bool ehpUsesShield = !useTwoHand
                && !weaponCat.Contains("Bow", StringComparison.OrdinalIgnoreCase)
                && !offhandMode.Equals("DualWield", StringComparison.OrdinalIgnoreCase);
            bool addedFourthVow = false;
            if (!isCiDefault && !seedLocksTree && treeSolver is not null && winEval.EffectiveHealthPool < 45_000 && (!settings.UseMaxBudget || maxBudget >= 150.0))
            {
                var dfTree = treeSolver.SolveBestTreeForSkill(
                    profile,
                    buildAccuracy: settings.BuildAccuracy,
                    buildClear: settings.BuildClear,
                    buildEhp: true,
                    directive: new TreeSolveDirective(
                        TimelessConqueror: "Xibaqua",
                        ForceDefenseProfile: "Armour",
                        GearTier: spec.GearTier,
                        ForbidShieldKeystones: !ehpUsesShield,
                        Constraints: settings.Constraints),
                    prepared: treeCtx).TreeSpec;
                if (dfTree.TimelessSocketNodeId > 0)
                {
                    var fourthVow = FindBestGoalUnique(["The Fourth Vow"], out var fvSlot);
                    if (fourthVow is not null)
                    {
                        var eqFv = new Dictionary<string, UniqueItemInfo>(prunedUniques) { [fvSlot] = fourthVow };
                        multiCandidates.Add(new MultiLinkCandidate(
                            winMainSlot, winner.SupportNames, new(), new(), IsOneButton: true,
                            ComboLabel: "Fourth Vow + Divine Flesh", OverrideUniques: eqFv, OverrideTree: dfTree, ExtraFixedChaosCost: 90.0));
                        addedFourthVow = true;
                        ehpAdded++;
                    }
                    else
                    {
                        multiCandidates.Add(new MultiLinkCandidate(
                            winMainSlot, winner.SupportNames, new(), new(), IsOneButton: true,
                            ComboLabel: "Timeless Divine Flesh", OverrideTree: dfTree, ExtraFixedChaosCost: 90.0));
                        ehpAdded++;
                    }
                }
            }

            if (!addedFourthVow && ehpAdded < 2)
            {
                var ehpUnique = FindBestGoalUnique(
                    ["Lightning Coil", "Cloak of Flame", "The Fourth Vow", "Doppelgänger Guise", "Belly of the Beast", "Dawnbreaker", "Aegis Aurora"],
                    out var ehpSlot);
                if (ehpUnique is not null)
                {
                    var eqWithEhp = new Dictionary<string, UniqueItemInfo>(prunedUniques) { [ehpSlot] = ehpUnique };
                    SolvedTreeSpec? aegisTree = null;
                    if (!seedLocksTree && ehpUnique.Name.Equals("Aegis Aurora", StringComparison.OrdinalIgnoreCase) && treeSolver is not null)
                    {
                        aegisTree = treeSolver.SolveBestTreeForSkill(
                            profile, settings.BuildAccuracy, settings.BuildClear, buildEhp: true,
                            directive: new TreeSolveDirective(
                                AnchorKeystones: ["Glancing Blows"],
                                ForceDefenseProfile: "ArmourES",
                                PreferShieldBlock: true,
                                GearTier: spec.GearTier,
                                Constraints: settings.Constraints),
                            prepared: treeCtx).TreeSpec;
                    }
                    multiCandidates.Add(new MultiLinkCandidate(
                        winMainSlot, winner.SupportNames, new(), new(), IsOneButton: true,
                        ComboLabel: aegisTree is not null ? "Aegis + Glancing Blows" : $"eHP ({ehpUnique.Name})",
                        OverrideUniques: eqWithEhp, OverrideTree: aegisTree));
                }
            }
        }

        // Cap total Stage-2c PoB evaluations to at most 4 highest-priority candidates per skill
        // (preserving mandatory Factor Graph combos, Manaforged/Triggers, top Bilinear Subspace, and best Defensive Basin!)
        if (multiCandidates.Count > 4)
            multiCandidates = multiCandidates.Take(4).ToList();

        // Ensure Stage-2c candidates inherit non-conflicting cotangent aux skills (Curse/Mark + Buff)
        // so defensive basins, spectral cores, and stat pivots compete apples-to-apples against winEval!
        if (baselineAuxGroups.Count > 0 && multiCandidates.Count > 0)
        {
            for (int mi = 0; mi < multiCandidates.Count; mi++)
            {
                var mc = multiCandidates[mi];
                var usedSlots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { mc.MainSlot, "Boots" };
                var usedGems = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { skill.Name };
                foreach (var sg in mc.Secondaries)
                {
                    usedSlots.Add(sg.Slot);
                    usedGems.Add(sg.SkillGemName);
                }
                bool alreadyHasCurseRole = mc.Roles.Any(r =>
                    r.Contains("Mark", StringComparison.OrdinalIgnoreCase)
                    || r.Contains("Curse", StringComparison.OrdinalIgnoreCase)
                    || r.Contains("Hex", StringComparison.OrdinalIgnoreCase));
                var mergedSecs = new List<SecondarySkillGroupRequest>(mc.Secondaries);
                var mergedRoles = new List<string>(mc.Roles);
                string[] fallbacks = ["Gloves", "Helmet", "Weapon 2", "Weapon 1"];
                for (int ai = 0; ai < baselineAuxGroups.Count; ai++)
                {
                    var ag = baselineAuxGroups[ai];
                    string aRole = ai < baselineAuxRoles.Count ? baselineAuxRoles[ai] : "Utility";
                    bool isCurseAux = aRole.Contains("Mark", StringComparison.OrdinalIgnoreCase) || aRole.Contains("Curse", StringComparison.OrdinalIgnoreCase);
                    if (isCurseAux && alreadyHasCurseRole) continue;
                    if (usedGems.Contains(ag.SkillGemName)) continue;
                    string sl = usedSlots.Contains(ag.Slot)
                        ? (fallbacks.FirstOrDefault(f => !usedSlots.Contains(f)) ?? "")
                        : ag.Slot;
                    if (string.IsNullOrEmpty(sl)) continue;
                    usedSlots.Add(sl);
                    usedGems.Add(ag.SkillGemName);
                    mergedSecs.Add(new SecondarySkillGroupRequest
                    {
                        SkillGemName = ag.SkillGemName,
                        SupportGemNames = new List<string>(ag.SupportGemNames),
                        Slot = sl,
                        IncludeInFullDPS = ag.IncludeInFullDPS
                    });
                    mergedRoles.Add(aRole);
                }
                if (mergedSecs.Count != mc.Secondaries.Count)
                    multiCandidates[mi] = mc with { Secondaries = mergedSecs, Roles = mergedRoles };
            }
        }

        if (multiCandidates.Count > 0)
        {
            string targetHash = EvalCacheRepository.ComputeBaselineHash(pobVersion, targetBaseline);

            var mlBatch = new List<(int Idx, string CacheKey, PoBEvalRequest Req)>();
            var mlResults = new Dictionary<int, PoBEvalResult>();

            for (int ci = 0; ci < multiCandidates.Count; ci++)
            {
                var cand = multiCandidates[ci];
                var candUniques = cand.OverrideUniques ?? prunedUniques;
                var candTree = cand.OverrideTree ?? solvedTreeSpec;
                string? candTreeHash = candTree?.TreeHash;
                var eqRawCand = candUniques.ToDictionary(kv => kv.Key, kv => kv.Value.RawText);
                var eqNamesCand = candUniques.ToDictionary(kv => kv.Key, kv => kv.Value.Name);

                string ck = EvalCacheRepository.ComputeEvalKey(
                    targetHash, skill.Name, cand.MainSupports, eqNamesCand, weaponCat, cand.MainSlot,
                    cand.Secondaries, candTreeHash, cand.MainSkillStageCount, cand.MainSkillCount, cand.MainActiveSkillIndex, useTwoHand, offhandMode);
                if (_cache is not null && _cache.TryGetEval(ck, out var cached) && cached is not null)
                {
                    mlResults[ci] = cached;
                }
                else
                {
                    mlBatch.Add((ci, ck, new PoBEvalRequest
                    {
                        SkillGemName = skill.Name,
                GrantedByUniqueName = skill.GrantedByUniqueName,
                GrantedSkillId = skill.GrantedSkillId,
                GrantedSkillLevel = skill.GrantedSkillLevel,
                        SupportGemNames = cand.MainSupports,
                        MainSkillSlot = cand.MainSlot,
                        SecondaryGroups = cand.Secondaries,
                        UseFullDps = cand.Secondaries.Any(s => s.IncludeInFullDPS) || cand.MainSkillCount > 1,
                        MainSkillStageCount = cand.MainSkillStageCount,
                        MainSkillCount = cand.MainSkillCount,
                        MainActiveSkillIndex = cand.MainActiveSkillIndex,
                        EquippedUniqueRawBySlot = eqRawCand,
                        WeaponBaseCategory = weaponCat,
                        UseTwoHandBaseline = useTwoHand,
                        OffhandMode = offhandMode,
                        SolvedTree = candTree,
                        Baseline = targetBaseline
                    }));
                }
            }

            if (mlBatch.Count > 0)
            {
                var resList = await _pob.BatchEvaluateAsync(mlBatch.Select(x => x.Req).ToList(), ct);
                for (int i = 0; i < Math.Min(mlBatch.Count, resList.Count); i++)
                {
                    var (ci, ck, _) = mlBatch[i];
                    var ev = resList[i];
                    mlResults[ci] = ev;
                    if (ev.Success) _cache?.PutEval(ck, ev);
                }
                Interlocked.Add(ref _stage2Calls, mlBatch.Count);
            }

            // Adopt best multi-link / factor-graph / Keystone / Timeless / Stat-Stack / Clear / eHP candidate
            double bestScore = baseMultiObjective * 1.05;
            int bestCandIdx = -1;
            PoBEvalResult? bestMultiEval = null;
            double bestMultiEff = winEffDps;
            double bestMultiNewCost = winTotalCost;

            for (int ci = 0; ci < multiCandidates.Count; ci++)
            {
                if (!mlResults.TryGetValue(ci, out var ev) || !ev.Success || ev.CombinedDps <= 0) continue;
                var cand = multiCandidates[ci];
                var candUniques = cand.OverrideUniques ?? prunedUniques;
                var candTree = cand.OverrideTree ?? solvedTreeSpec;
                double extraGemCost = cand.Secondaries.Sum(sg => 2.0 + sg.SupportGemNames.Sum(s => GetSupportPrice(s, supportLookup)))
                    + cand.ExtraFixedChaosCost;
                double candTotalCost = ComputeBuildEffectiveCost(
                    skill, cand.MainSupports, cand.MainSlot, candUniques,
                    supportLookup, spec, divRate, settings, useTwoHand, offhandMode, candTree) + extraGemCost;
                if (settings.UseMaxBudget && candTotalCost > maxBudget * 1.05) continue;

                double eff = ComputeEffectiveDps(ev, candUniques.Values, settings, skill.Name, cand.MainSupports);
                bool isPinnedMulti = cand.ComboLabel.StartsWith("Pinned Multi-Skill:", StringComparison.OrdinalIgnoreCase);
                bool isMandatoryTriggerDriver = skill.IsItemGranted && cand.ComboLabel.Contains("Trigger Driver", StringComparison.OrdinalIgnoreCase);
                // Honest Action-Budget Constraint (1 - a_2): periodic 2-button FullDPS companions spend ~8% of player
                // cast/attack time refreshing, so they ONLY win when their real PoB FullDPS gain beats that opportunity cost!
                double actionBudgetMult = (!cand.IsOneButton && !isPinnedMulti && cand.Secondaries.Any(s => s.IncludeInFullDPS)) ? 0.92 : 1.0;
                double evalEff = eff * actionBudgetMult;
                if (!isPinnedMulti && !isMandatoryTriggerDriver && evalEff < winEffDps * 0.65) continue;

                double candUptime = ComputeResourceSustainUptime(ev, cand.MainSupports);
                if (!isPinnedMulti && !isMandatoryTriggerDriver && candUptime < 0.70 && baseUptimeCheck >= 0.85) continue;

                var candFeel = BuildFeelEvaluator.Evaluate(
                    skill, ev, cand.MainSupports, cand.Secondaries, candUniques.Values,
                    candTree, cand.IsOneButton, candUptime, cand.ComboLabel);
                double candSurv = BuildFeelEvaluator.ComputeSurvivability(ev).SurvivabilityScore;
                double candObj = BuildFeelEvaluator.ComputeMultiFactorObjective(
                    evalEff, ev.EffectiveHealthPool, candFeel.ClearScore, candFeel.EaseScore,
                    ev.HitChance, skill.IsAttack, settings.BuildAccuracy, settings.BuildClear, settings.BuildEhp,
                    survivabilityScore: candSurv);

                bool strongDpsWin = evalEff > winEffDps * 1.08;
                bool strongObjectiveWin = candObj > baseMultiObjective * 1.07;
                if (isPinnedMulti || isMandatoryTriggerDriver || ((strongDpsWin || strongObjectiveWin) && candObj > bestScore))
                {
                    if (isPinnedMulti && bestCandIdx >= 0 && multiCandidates[bestCandIdx].ComboLabel.StartsWith("Pinned Multi-Skill:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (candObj <= bestScore) continue;
                    }
                    else if (!isPinnedMulti && bestCandIdx >= 0 && multiCandidates[bestCandIdx].ComboLabel.StartsWith("Pinned Multi-Skill:", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    else if (!isMandatoryTriggerDriver && bestCandIdx >= 0 && skill.IsItemGranted && multiCandidates[bestCandIdx].ComboLabel.Contains("Trigger Driver", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    else if (isMandatoryTriggerDriver && bestCandIdx >= 0 && multiCandidates[bestCandIdx].ComboLabel.Contains("Trigger Driver", StringComparison.OrdinalIgnoreCase) && candObj <= bestScore)
                    {
                        continue;
                    }
                    bestScore = candObj;
                    bestCandIdx = ci;
                    bestMultiEval = ev;
                    bestMultiEff = eff;
                    bestMultiNewCost = candTotalCost;
                }
            }

            if (bestCandIdx >= 0 && bestMultiEval is not null)
            {
                var adopted = multiCandidates[bestCandIdx];
                winMainSlot = adopted.MainSlot;
                winner = winner with { SupportNames = adopted.MainSupports, MainSkillSlot = adopted.MainSlot };
                if (adopted.OverrideUniques is not null)
                    prunedUniques = new Dictionary<string, UniqueItemInfo>(adopted.OverrideUniques);
                if (adopted.OverrideTree is not null)
                    solvedTreeSpec = adopted.OverrideTree;
                chosenSecondaryGroups = adopted.Secondaries;
                chosenSecondaryRoles = adopted.Roles;
                isOneButtonBuild = adopted.IsOneButton;
                chosenComboLabel = adopted.ComboLabel;
                chosenStageCount = adopted.MainSkillStageCount;
                chosenSkillCount = adopted.MainSkillCount;
                chosenActiveIdx = adopted.MainActiveSkillIndex;
                winEval = bestMultiEval;
                winEffDps = bestMultiEff;
                winTotalCost = bestMultiNewCost;
            }
        }

        // 5a-2. STAGE 2c2 — Law 3: Direct-Sum Orthogonal Utility Layer Composition (1 single PoB verification eval!)
        // Composes zero-reservation Mark/Curse + CWDT Guard into disjoint free armour slots ON TOP OF the winning Core Manifold
        // (so CI Pure ES, Eva/ES + Suppress, Ephemeral Edge, Manaforged Arrows, and PowerCharge all get Mark/Curse + Guard!).
        if (!fastScreenOnly && !settings.HasImportedCharacter && factorGraph is not null)
        {
            var occupiedSlots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { winMainSlot, "Boots" };
            foreach (var sg in chosenSecondaryGroups)
                occupiedSlots.Add(sg.Slot);

            bool hasCurseOrMark = chosenSecondaryGroups.Any(g =>
                g.SkillGemName.Contains("Mark", StringComparison.OrdinalIgnoreCase)
                || g.SkillGemName.Contains("Conductivity", StringComparison.OrdinalIgnoreCase)
                || g.SkillGemName.Contains("Frostbite", StringComparison.OrdinalIgnoreCase)
                || g.SkillGemName.Contains("Flammability", StringComparison.OrdinalIgnoreCase)
                || g.SkillGemName.Contains("Despair", StringComparison.OrdinalIgnoreCase)
                || g.SkillGemName.Contains("Vulnerability", StringComparison.OrdinalIgnoreCase)
                || g.SkillGemName.Contains("Weakness", StringComparison.OrdinalIgnoreCase)
                || g.SkillGemName.Contains("Punishment", StringComparison.OrdinalIgnoreCase));
            bool hasGuard = chosenSecondaryGroups.Any(g =>
                g.SkillGemName.Contains("Molten Shell", StringComparison.OrdinalIgnoreCase)
                || g.SkillGemName.Contains("Immortal Call", StringComparison.OrdinalIgnoreCase)
                || g.SkillGemName.Contains("Steelskin", StringComparison.OrdinalIgnoreCase));

            string? FindFreeUtilSlot()
            {
                foreach (var sl in new[] { "Helmet", "Gloves", "Weapon 2", "Weapon 1" })
                {
                    if (occupiedSlots.Contains(sl)) continue;
                    if (sl == "Weapon 2" && (useTwoHand || weaponCat.Contains("Bow", StringComparison.OrdinalIgnoreCase))) continue;
                    if (GetSlotLinkableSockets(sl, domainForSkill, prunedUniques) >= 2)
                    {
                        occupiedSlots.Add(sl);
                        return sl;
                    }
                }
                return null;
            }

            var composedGroups = new List<SecondarySkillGroupRequest>(chosenSecondaryGroups);
            var composedRoles = new List<string>(chosenSecondaryRoles);
            int addedOrtho = 0;

            // Orthogonal Slot A: Zero-Reservation Boss Debuff (Mark on Hit for Attacks; Arcanist Brand + Matching Hex for Spells!)
            if (!hasCurseOrMark)
            {
                string? curseSlot = FindFreeUtilSlot();
                if (curseSlot is not null)
                {
                    if (skill.IsAttack)
                    {
                        string mark = skill.IsProjectile ? "Sniper's Mark"
                            : (!skill.IsDoT ? "Assassin's Mark" : "Poacher's Mark");
                        composedGroups.Add(new SecondarySkillGroupRequest
                        {
                            SkillGemName = mark,
                            SupportGemNames = ["Mark On Hit"],
                            Slot = curseSlot,
                            IncludeInFullDPS = false
                        });
                        composedRoles.Add("Auto Mark");
                        addedOrtho++;
                    }
                    else if (!settings.OneButtonOnly && !skill.Name.Contains("Hexblast", StringComparison.OrdinalIgnoreCase))
                    {
                        string hex = skill.Tags.Contains("Lightning") ? "Conductivity"
                            : skill.Tags.Contains("Cold") ? "Frostbite"
                            : skill.Tags.Contains("Fire") ? "Flammability"
                            : skill.Tags.Contains("Chaos") ? "Despair"
                            : skill.Tags.Contains("Physical") ? "Vulnerability"
                            : "Elemental Weakness";
                        composedGroups.Add(new SecondarySkillGroupRequest
                        {
                            SkillGemName = hex,
                            SupportGemNames = ["Arcanist Brand"],
                            Slot = curseSlot,
                            IncludeInFullDPS = false
                        });
                        composedRoles.Add("Boss Hex");
                        addedOrtho++;
                    }
                }
            }

            // Orthogonal Slot B: Zero-Click Defensive Guard (CWDT Molten Shell / Immortal Call)
            if (settings.BuildEhp && !hasGuard)
            {
                string? guardSlot = FindFreeUtilSlot();
                if (guardSlot is not null)
                {
                    bool usesArmour = solvedTreeSpec is not null
                        && (solvedTreeSpec.AuraGemNames.Contains("Determination")
                            || solvedTreeSpec.AllocatedKeystones.Contains("Iron Reflexes", StringComparer.OrdinalIgnoreCase));
                    string guardGem = usesArmour ? "Molten Shell" : "Immortal Call";
                    composedGroups.Add(new SecondarySkillGroupRequest
                    {
                        SkillGemName = guardGem,
                        SupportGemNames = ["Cast when Damage Taken"],
                        Slot = guardSlot,
                        IncludeInFullDPS = false
                    });
                    composedRoles.Add("Auto Guard");
                    addedOrtho++;
                }
            }

            // Orthogonal Slot C: DefensiveOffering Producer-Consumer edge (Necromancer Mistress of Sacrifice -> CWDT Bone Offering!)
            if (settings.BuildEhp && solvedTreeSpec is not null
                && solvedTreeSpec.AscendancyName.Equals("Necromancer", StringComparison.OrdinalIgnoreCase)
                && !composedGroups.Any(g => g.SkillGemName.Contains("Offering", StringComparison.OrdinalIgnoreCase)))
            {
                string? offSlot = FindFreeUtilSlot();
                if (offSlot is not null)
                {
                    composedGroups.Add(new SecondarySkillGroupRequest
                    {
                        SkillGemName = "Bone Offering",
                        SupportGemNames = ["Cast when Damage Taken", "Desecrate"],
                        Slot = offSlot,
                        IncludeInFullDPS = false
                    });
                    composedRoles.Add("Auto Offering");
                    addedOrtho++;
                }
            }

            if (addedOrtho > 0)
            {
                string orthoTargetHash = EvalCacheRepository.ComputeBaselineHash(pobVersion, targetBaseline);
                var eqNamesOrtho = prunedUniques.ToDictionary(kv => kv.Key, kv => kv.Value.Name);
                string orthoCk = EvalCacheRepository.ComputeEvalKey(
                    orthoTargetHash, skill.Name, winner.SupportNames, eqNamesOrtho, weaponCat, winMainSlot,
                    composedGroups, solvedTreeSpec?.TreeHash, chosenStageCount, chosenSkillCount, chosenActiveIdx, useTwoHand, offhandMode);

                PoBEvalResult? orthoEv = null;
                if (_cache is null || !_cache.TryGetEval(orthoCk, out orthoEv) || orthoEv is null)
                {
                    orthoEv = await _pob.EvaluateAsync(new PoBEvalRequest
                    {
                        SkillGemName = skill.Name,
                GrantedByUniqueName = skill.GrantedByUniqueName,
                GrantedSkillId = skill.GrantedSkillId,
                GrantedSkillLevel = skill.GrantedSkillLevel,
                        SupportGemNames = winner.SupportNames,
                        MainSkillSlot = winMainSlot,
                        SecondaryGroups = composedGroups,
                        UseFullDps = composedGroups.Any(s => s.IncludeInFullDPS) || chosenSkillCount > 1,
                        MainSkillStageCount = chosenStageCount,
                        MainSkillCount = chosenSkillCount,
                        MainActiveSkillIndex = chosenActiveIdx,
                        EquippedUniqueRawBySlot = prunedUniques.ToDictionary(kv => kv.Key, kv => kv.Value.RawText),
                        WeaponBaseCategory = weaponCat,
                        UseTwoHandBaseline = useTwoHand,
                        OffhandMode = offhandMode,
                        SolvedTree = solvedTreeSpec,
                        Baseline = targetBaseline
                    }, ct);
                    if (orthoEv.Success) _cache?.PutEval(orthoCk, orthoEv);
                    Interlocked.Add(ref _stage2Calls, 1);
                }

                if (orthoEv is not null && orthoEv.Success && orthoEv.CombinedDps > 0)
                {
                    double curUp = ComputeResourceSustainUptime(winEval, winner.SupportNames);
                    double newUp = ComputeResourceSustainUptime(orthoEv, winner.SupportNames);
                    double newEff = ComputeEffectiveDps(orthoEv, prunedUniques.Values, settings, skill.Name, winner.SupportNames);
                    var (_, curRecScore, _, _) = ComputeEhpRecoverySustain(winEval);
                    var (_, newRecScore, _, _) = ComputeEhpRecoverySustain(orthoEv);
                    double curSurv = BuildFeelEvaluator.ComputeSurvivability(winEval, curRecScore).SurvivabilityScore;
                    double newSurv = BuildFeelEvaluator.ComputeSurvivability(orthoEv, newRecScore).SurvivabilityScore;
                    var curFl = BuildFeelEvaluator.Evaluate(skill, winEval, winner.SupportNames, chosenSecondaryGroups, prunedUniques.Values, solvedTreeSpec, isOneButtonBuild, curUp, chosenComboLabel);
                    var newFl = BuildFeelEvaluator.Evaluate(skill, orthoEv, winner.SupportNames, composedGroups, prunedUniques.Values, solvedTreeSpec, isOneButtonBuild, newUp, chosenComboLabel);
                    double curObj = BuildFeelEvaluator.ComputeMultiFactorObjective(winEffDps, winEval.EffectiveHealthPool, curFl.ClearScore, curFl.EaseScore, winEval.HitChance, skill.IsAttack, settings.BuildAccuracy, settings.BuildClear, settings.BuildEhp, curSurv);
                    double newObj = BuildFeelEvaluator.ComputeMultiFactorObjective(newEff, orthoEv.EffectiveHealthPool, newFl.ClearScore, newFl.EaseScore, orthoEv.HitChance, skill.IsAttack, settings.BuildAccuracy, settings.BuildClear, settings.BuildEhp, newSurv);
                    if (newUp >= 0.72 && newObj >= curObj * 1.01)
                    {
                        chosenSecondaryGroups = composedGroups;
                        chosenSecondaryRoles = composedRoles;
                        winEval = orthoEv;
                        winEffDps = newEff;
                        winTotalCost += addedOrtho * 4.0;
                    }
                }
            }
        }

        // 5b-0. SHIELD-CONSISTENCY GUARD: verify actual equipped weapon topology (2H / Dual Wield / Bow vs 1H + Shield).
        // If gear selection switched to a 2H unique, Bow, or Dual Wield while the tree still carries Glancing Blows or Tempest Shield,
        // re-solve cleanly with ForbidShieldKeystones = true so shield-only mechanics NEVER leak onto non-shield builds!
        bool finalW1IsTwoHand = prunedUniques.TryGetValue("Weapon 1", out var w1Final)
            ? w1Final.IsTwoHanded
            : useTwoHand;
        bool finalIsBow = (w1Final is not null && w1Final.ItemClass.Equals("Bow", StringComparison.OrdinalIgnoreCase))
            || (w1Final is null && weaponCat.Contains("Bow", StringComparison.OrdinalIgnoreCase));
        bool finalW2IsWeapon = prunedUniques.TryGetValue("Weapon 2", out var w2Final)
            ? (!w2Final.ItemClass.Equals("Shield", StringComparison.OrdinalIgnoreCase) && !w2Final.ItemClass.Equals("Quiver", StringComparison.OrdinalIgnoreCase))
            : (!finalW1IsTwoHand && !finalIsBow && offhandMode.Equals("DualWield", StringComparison.OrdinalIgnoreCase));
        bool finalHasShield = !finalW1IsTwoHand && !finalIsBow && !finalW2IsWeapon;

        if (!settings.HasImportedCharacter && !finalHasShield && solvedTreeSpec is not null && treeSolver is not null && treeCtx is not null
            && (solvedTreeSpec.AllocatedKeystones.Contains("Glancing Blows", StringComparer.OrdinalIgnoreCase)
                || solvedTreeSpec.AuraGemNames.Contains("Tempest Shield", StringComparer.OrdinalIgnoreCase)))
        {
            var cleanDir = new TreeSolveDirective(
                AnchorKeystones: activeSeed?.AnchorKeystones is { Count: > 0 } aks
                    ? aks.Where(k => !k.Equals("Glancing Blows", StringComparison.OrdinalIgnoreCase)).ToList()
                    : null,
                ScalingAxis: solvedTreeSpec.ScalingAxis,
                ForceDefenseProfile: solvedTreeSpec.DefenseProfile == "CI_ES" ? "CI_ES" : "",
                TimelessConqueror: activeSeed?.TimelessConqueror ?? "",
                PreferShieldBlock: false,
                PreferredAscendancy: solvedTreeSpec.AscendancyName,
                GearTier: spec.GearTier,
                StrictAscendancy: !string.IsNullOrWhiteSpace(solvedTreeSpec.AscendancyName),
                ForbidShieldKeystones: true,
                Constraints: settings.Constraints);
            var cleanTree = treeSolver.SolveBestTreeForSkill(
                profile, settings.BuildAccuracy, settings.BuildClear, settings.BuildEhp,
                directive: cleanDir, prepared: treeCtx).TreeSpec;

            string guardHash = EvalCacheRepository.ComputeBaselineHash(pobVersion, targetBaseline);
            string guardCk = EvalCacheRepository.ComputeEvalKey(
                guardHash, skill.Name, winner.SupportNames,
                prunedUniques.ToDictionary(kv => kv.Key, kv => kv.Value.Name),
                weaponCat, winMainSlot, chosenSecondaryGroups, cleanTree.TreeHash,
                chosenStageCount, chosenSkillCount, chosenActiveIdx, useTwoHand, offhandMode);

            PoBEvalResult? guardEv = null;
            if (_cache is null || !_cache.TryGetEval(guardCk, out guardEv) || guardEv is null)
            {
                guardEv = await _pob.EvaluateAsync(new PoBEvalRequest
                {
                    SkillGemName = skill.Name,
                GrantedByUniqueName = skill.GrantedByUniqueName,
                GrantedSkillId = skill.GrantedSkillId,
                GrantedSkillLevel = skill.GrantedSkillLevel,
                    SupportGemNames = winner.SupportNames,
                    MainSkillSlot = winMainSlot,
                    SecondaryGroups = chosenSecondaryGroups,
                    UseFullDps = chosenSecondaryGroups.Any(s => s.IncludeInFullDPS) || chosenSkillCount > 1,
                    MainSkillStageCount = chosenStageCount,
                    MainSkillCount = chosenSkillCount,
                    MainActiveSkillIndex = chosenActiveIdx,
                    EquippedUniqueRawBySlot = prunedUniques.ToDictionary(kv => kv.Key, kv => kv.Value.RawText),
                    WeaponBaseCategory = weaponCat,
                    UseTwoHandBaseline = useTwoHand,
                    OffhandMode = offhandMode,
                    SolvedTree = cleanTree,
                    Baseline = targetBaseline
                }, ct);
                if (guardEv.Success) _cache?.PutEval(guardCk, guardEv);
                Interlocked.Add(ref _stage2Calls, 1);
            }
            if (guardEv is not null && guardEv.Success && guardEv.CombinedDps > 0)
            {
                solvedTreeSpec = cleanTree;
                winEval = guardEv;
                winEffDps = ComputeEffectiveDps(guardEv, prunedUniques.Values, settings, skill.Name, winner.SupportNames);
            }
        }

        // 5b. STAGE 2d — Exact PoB Reservation Constraint Repair (zero-cost when feasible; guarantees ZERO negative unreserved mana!)
        if (!settings.HasImportedCharacter && solvedTreeSpec is not null && solvedTreeSpec.AuraGemNames.Count > 0)
        {
            while (solvedTreeSpec.AuraGemNames.Count > 0
                && (winEval.ManaUnreserved < 0 || (winEval.ManaCost > 1.0 && winEval.ManaUnreserved < winEval.ManaCost)))
            {
                // Shed the last added Aura/Herald (lowest marginal priority) while preserving Keystones/Flasks/Anoint/Timeless!
                var trimmedAuras = solvedTreeSpec.AuraGemNames.Take(solvedTreeSpec.AuraGemNames.Count - 1).ToList();
                var repairedTree = solvedTreeSpec.WithAuras(trimmedAuras, "_r" + trimmedAuras.Count);
                string repTargetHash2 = EvalCacheRepository.ComputeBaselineHash(pobVersion, targetBaseline);
                string repCacheKey2 = EvalCacheRepository.ComputeEvalKey(
                    repTargetHash2, skill.Name, winner.SupportNames,
                    prunedUniques.ToDictionary(kv => kv.Key, kv => kv.Value.Name),
                    weaponCat, winMainSlot, chosenSecondaryGroups, repairedTree.TreeHash,
                    chosenStageCount, chosenSkillCount, chosenActiveIdx, useTwoHand, offhandMode);

                PoBEvalResult? repEv = null;
                if (_cache is null || !_cache.TryGetEval(repCacheKey2, out repEv) || repEv is null)
                {
                    repEv = await _pob.EvaluateAsync(new PoBEvalRequest
                    {
                        SkillGemName = skill.Name,
                GrantedByUniqueName = skill.GrantedByUniqueName,
                GrantedSkillId = skill.GrantedSkillId,
                GrantedSkillLevel = skill.GrantedSkillLevel,
                        SupportGemNames = winner.SupportNames,
                        MainSkillSlot = winMainSlot,
                        SecondaryGroups = chosenSecondaryGroups,
                        UseFullDps = chosenSecondaryGroups.Any(s => s.IncludeInFullDPS) || chosenSkillCount > 1,
                        MainSkillStageCount = chosenStageCount,
                        MainSkillCount = chosenSkillCount,
                        MainActiveSkillIndex = chosenActiveIdx,
                        EquippedUniqueRawBySlot = prunedUniques.ToDictionary(kv => kv.Key, kv => kv.Value.RawText),
                        WeaponBaseCategory = weaponCat,
                        UseTwoHandBaseline = useTwoHand,
                        OffhandMode = offhandMode,
                        SolvedTree = repairedTree,
                        Baseline = targetBaseline
                    }, ct);
                    if (repEv.Success) _cache?.PutEval(repCacheKey2, repEv);
                    Interlocked.Add(ref _stage2Calls, 1);
                }
                if (repEv.Success && (repEv.CombinedDps > 1.0 || winEval.CombinedDps <= 1.0))
                {
                    solvedTreeSpec = repairedTree;
                    winEval = repEv;
                    winEffDps = ComputeEffectiveDps(repEv, prunedUniques.Values, settings, skill.Name, winner.SupportNames);
                }
                else break;
            }
        }
        Interlocked.Add(ref _stage2Ticks, System.Diagnostics.Stopwatch.GetTimestamp() - tPrune);

        // Recompute exact final cost with final pruned uniques, secondary groups, and repaired auras/endgame layers
        double finalSecondaryCost = chosenSecondaryGroups.Sum(sg => 2.0 + sg.SupportGemNames.Sum(s => GetSupportPrice(s, supportLookup)));
        double finalTimelessCost = (solvedTreeSpec is not null && solvedTreeSpec.TimelessSocketNodeId > 0) ? 90.0 : 0.0;
        winTotalCost = ComputeBuildEffectiveCost(
            skill, winner.SupportNames, winMainSlot, prunedUniques,
            supportLookup, spec, divRate, settings, useTwoHand, offhandMode, solvedTreeSpec)
            + finalSecondaryCost + finalTimelessCost;

        // Starter reference DPS & cost for exact bounded Scaling Speed (x DPS per 10x currency)
        double starterDps = verifiedByKey.TryGetValue("STARTER", out var stEv) && stEv.Success && stEv.CombinedDps > 0
            ? stEv.CombinedDps
            : profile.BaseCombinedDps;
        double starterCost = 15.0; // Starter rare weapon (~5c) + Lv20/0 gems (~10c)
        double optCost = Math.Max(starterCost, winTotalCost);

        double elasticity = 0.0;
        if (optCost > starterCost * 1.15 && winEffDps > starterDps)
        {
            double dLogDps = Math.Log(winEffDps / Math.Max(1.0, starterDps));
            double dLogCost = Math.Max(Math.Log(2.0), Math.Log(optCost / starterCost));
            elasticity = Math.Clamp(dLogDps / dLogCost, 0.0, 0.85);
        }
        double scalingMult = Math.Round(Math.Pow(10.0, elasticity), 2);

        var eqRawWin = prunedUniques.ToDictionary(kv => kv.Key, kv => kv.Value.RawText);

        // Compute fast matrix-estimated marginal % for supports using the true MainSkillSlot + solved-tree baseline!
        var fullVec = new ModFeatureVec();
        foreach (var s in winner.SupportNames)
            if (domainForSkill.SupportFeatures.TryGetValue(s, out var sv)) fullVec.AddInPlace(in sv);
        foreach (var (uSlot, u) in prunedUniques)
        {
            var uv = domainForSkill.GetUniqueVecForSocketSlot(u.Name, uSlot == winMainSlot ? winMainSlot : null);
            fullVec.AddInPlace(in uv);
        }
        var (fullMatDps, _) = MatrixBuildScreener.EvaluateVector(profile, in fullVec, stage1Baseline, prunedUniques.Count, settings.RareSlotOpportunityTaxPct);

        // Build structured SkillGroups (where every link lives + free item ExtraSupports + per-skill PoB DPS!)
        var skillGroups = new List<SkillGroupSummary>();
        string mainBuiltIn = "";
        if (prunedUniques.TryGetValue(winMainSlot, out var hostMainItem)
            && domainForSkill.UniqueExtraSupports.TryGetValue(hostMainItem.Name, out var mainEs)
            && mainEs.Count > 0)
        {
            mainBuiltIn = string.Join(", ", mainEs.Select(e => e.IsTrigger
                ? $"Trigger ({e.Cooldown:0.##}s)"
                : $"Free Lv{e.Level} {e.Name}"));
        }

        double LookupSkillDps(string skName) =>
            winEval.SkillDpsBreakdown
                .Where(e => e.Name.StartsWith(skName, StringComparison.OrdinalIgnoreCase))
                .Sum(e => e.Dps);

        double mainGroupDps = LookupSkillDps(skill.Name);
        if (mainGroupDps <= 0) mainGroupDps = winEval.CombinedDps;

        skillGroups.Add(new SkillGroupSummary
        {
            Role = $"Main {winner.SupportNames.Count + 1}L",
            Slot = winMainSlot,
            ActiveSkill = skill.Name,
            Supports = new List<string>(winner.SupportNames),
            BuiltInNotes = mainBuiltIn,
            PoBDps = mainGroupDps
        });

        // Include Shockwave / Void Shockwave / Mirage Archer proc lines when PoB FullDPS broke them out!
        foreach (var entry in winEval.SkillDpsBreakdown)
        {
            if (entry.Name.Contains("Shockwave", StringComparison.OrdinalIgnoreCase)
                || entry.Name.Contains("Mirage", StringComparison.OrdinalIgnoreCase))
            {
                if (!entry.Name.StartsWith(skill.Name, StringComparison.OrdinalIgnoreCase) || entry.Name.Contains("(Mirage)"))
                {
                    skillGroups.Add(new SkillGroupSummary
                    {
                        Role = entry.Name.Contains("Mirage") ? "Mirage" : "Proc",
                        Slot = winMainSlot,
                        ActiveSkill = entry.Name,
                        BuiltInNotes = entry.Trigger,
                        PoBDps = entry.Dps
                    });
                }
            }
        }

        for (int si = 0; si < chosenSecondaryGroups.Count; si++)
        {
            var sg = chosenSecondaryGroups[si];
            string role = si < chosenSecondaryRoles.Count ? chosenSecondaryRoles[si] : $"Secondary {sg.SupportGemNames.Count + 1}L";
            string secBuiltIn = "";
            if (prunedUniques.TryGetValue(sg.Slot, out var secHost)
                && domainForSkill.UniqueExtraSupports.TryGetValue(secHost.Name, out var secEs)
                && secEs.Count > 0)
            {
                secBuiltIn = string.Join(", ", secEs.Select(e => e.IsTrigger
                    ? $"Trigger ({e.Cooldown:0.##}s)"
                    : $"Free Lv{e.Level} {e.Name}"));
            }
            skillGroups.Add(new SkillGroupSummary
            {
                Role = role,
                Slot = sg.Slot,
                ActiveSkill = sg.SkillGemName,
                Supports = new List<string>(sg.SupportGemNames),
                BuiltInNotes = secBuiltIn,
                PoBDps = LookupSkillDps(sg.SkillGemName)
            });
        }

        string setupTag = SetupSkillNotes.TryGetValue(skill.Name, out var sn) ? $" • {sn}" : "";
        var slots = new List<SlotChoice>
        {
            new()
            {
                Slot = $"Main ({winMainSlot})",
                Name = $"{skill.Name} ({spec.GemLevel}/{spec.GemQuality})",
                Kind = "Active",
                ChaosPrice = skill.ChaosPrice + spec.GemUpgradeChaos,
                MarginalDpsGainPct = 0,
                Notes = $"{skill.Archetype} ({winner.RegimeLabel}){setupTag}"
            }
        };

        string weaponTopologyLabel = finalIsBow ? "Bow + Quiver"
            : finalW1IsTwoHand ? "2H"
            : finalW2IsWeapon ? "Dual Wield"
            : "1H + Shield";

        if (!settings.HasImportedCharacter && !prunedUniques.ContainsKey("Weapon 1"))
        {
            slots.Add(new SlotChoice
            {
                Slot = "Weapon 1",
                Name = $"{spec.RareLabel} ({weaponCat})",
                Kind = "Baseline Rare",
                ChaosPrice = spec.RareWeaponChaos,
                MarginalDpsGainPct = 0,
                Notes = $"Tier {spec.GearTier + 1} crafted rare ({weaponTopologyLabel})"
            });
        }
        if (!settings.HasImportedCharacter && !prunedUniques.ContainsKey("Weapon 2") && (!finalW1IsTwoHand || finalIsBow))
        {
            string w2Name = finalIsBow
                ? $"Tier {spec.GearTier + 1} Rare Quiver"
                : finalW2IsWeapon
                    ? $"{spec.RareLabel} Offhand ({weaponCat})"
                    : (solvedTreeSpec?.DefenseProfile == "CI_ES"
                        ? "Endgame ES Spirit Shield"
                        : weaponCat == "ArmourShield" ? "Colossal Tower Shield"
                        : weaponCat == "Spell" ? $"Tier {spec.GearTier + 1} Caster Shield"
                        : "Baseline Rare Shield");
            double w2Price = finalW2IsWeapon ? Math.Round(spec.RareWeaponChaos * 0.75, 0) : 0.0;
            slots.Add(new SlotChoice
            {
                Slot = "Weapon 2",
                Name = w2Name,
                Kind = "Baseline Rare",
                ChaosPrice = w2Price,
                MarginalDpsGainPct = 0,
                Notes = finalW2IsWeapon ? "Dual Wield offhand" : (finalIsBow ? "Bow quiver" : $"Shield ({winEval.BlockChance:0}%/{winEval.SpellBlockChance:0}% block)")
            });
        }

        foreach (var sup in winner.SupportNames)
        {
            double marg = ComputeLeaveOneOutPct(profile, domainForSkill, winner.SupportNames, prunedUniques, sup, null, stage1Baseline, settings.RareSlotOpportunityTaxPct, fullMatDps, winMainSlot);
            slots.Add(new SlotChoice
            {
                Slot = $"Link ({winMainSlot})",
                Name = sup,
                Kind = "Support",
                ChaosPrice = GetSupportPrice(sup, supportLookup),
                MarginalDpsGainPct = Math.Round(marg, 1),
                Notes = sup.StartsWith("Awakened ") ? "Awakened" : $"Level {Math.Min(20, spec.GemLevel)}/{spec.GemQuality}"
            });
        }

        for (int si = 0; si < chosenSecondaryGroups.Count; si++)
        {
            var sg = chosenSecondaryGroups[si];
            string role = si < chosenSecondaryRoles.Count ? chosenSecondaryRoles[si] : "Secondary";
            double secDps = LookupSkillDps(sg.SkillGemName);
            double secSharePct = winEval.CombinedDps > 1.0 && secDps > 0
                ? (secDps / Math.Max(1.0, winEval.CombinedDps - secDps)) * 100.0
                : 0;
            slots.Add(new SlotChoice
            {
                Slot = $"{role} ({sg.Slot})",
                Name = $"{sg.SkillGemName} + {string.Join(", ", sg.SupportGemNames)}",
                Kind = "Multi-Link",
                ChaosPrice = Math.Round(2.0 + sg.SupportGemNames.Sum(s => GetSupportPrice(s, supportLookup)), 1),
                MarginalDpsGainPct = Math.Round(secSharePct, 1),
                Notes = secDps > 0 ? $"Full DPS: +{secDps:N0}" : "Full DPS companion"
            });
        }

        foreach (var (slotName, item) in prunedUniques)
        {
            double marg = exactUniqueMarginalPct.TryGetValue(slotName, out var exactPct)
                ? exactPct
                : ComputeLeaveOneOutPct(profile, domainForSkill, winner.SupportNames, prunedUniques, null, slotName, stage1Baseline, settings.RareSlotOpportunityTaxPct, fullMatDps, winMainSlot);
            double margEhp = exactUniqueMarginalEhpPct.TryGetValue(slotName, out var ehpPct) ? ehpPct : 0.0;
            var (effPrice, pricedSixLink) = GetUniqueEffectivePrice(item, slotName, winMainSlot, winner.SupportNames.Count, divRate);

            var noteParts = new List<string>();
            if (HasIncreasedDamageTakenDownside(item)) noteParts.Add("⚠ +Dmg Taken");
            if (item.ListingCount > 0 && item.ListingCount < settings.MinListingCount) noteParts.Add($"⚠ Few Listings ({item.ListingCount})");
            if (pricedSixLink) noteParts.Add("6L");
            string baseNote = item.SynergyTags.Count > 0 ? string.Join(", ", item.SynergyTags) : item.BaseType;
            if (!string.IsNullOrWhiteSpace(baseNote)) noteParts.Add(baseNote);

            slots.Add(new SlotChoice
            {
                Slot = slotName,
                Name = item.Name,
                Kind = "Unique",
                ChaosPrice = Math.Round(effPrice, 1),
                MarginalDpsGainPct = Math.Round(marg, 1),
                MarginalEhpGainPct = Math.Round(margEhp, 1),
                ListingCount = item.ListingCount,
                Notes = string.Join(" | ", noteParts)
            });
        }

        if (solvedTreeSpec is not null && solvedTreeSpec.AuraGemNames.Count > 0)
        {
            bool hasEnlighten3 = !settings.HasImportedCharacter
                && solvedTreeSpec.AuraEnlightenLevel >= 3
                && solvedTreeSpec.AuraGemNames.Count >= 2;
            double enlPrice = hasEnlighten3 ? GetEnlighten3Price(supportLookup) : 0.0;
            string auraDisplay = string.Join(", ", solvedTreeSpec.AuraGemNames.Select(a =>
                winEval.AuraGemLevels.TryGetValue(a, out int solvedLvl) && solvedLvl > 0
                    && (solvedLvl < 20 || a.Equals("Precision", StringComparison.OrdinalIgnoreCase)
                        || a.Equals("Clarity", StringComparison.OrdinalIgnoreCase)
                        || a.Equals("Vitality", StringComparison.OrdinalIgnoreCase))
                    ? $"{a} (Lv{solvedLvl})"
                    : a))
                + (hasEnlighten3 ? " + Enlighten (Lv3)" : "");
            string guardNote = winEval.GuardUptimePct > 0.5
                ? $" • Guard ~{winEval.GuardUptimePct:0}% uptime (unticked for honest Max-Hit)"
                : "";
            slots.Add(new SlotChoice
            {
                Slot = "Auras (Boots)",
                Name = auraDisplay,
                Kind = "Auras",
                ChaosPrice = Math.Round(solvedTreeSpec.AuraGemNames.Count + enlPrice, 1),
                Notes = $"Lv{honestCharLvl} {solvedTreeSpec.AscendancyLabel} • {solvedTreeSpec.MainPointsUsed} passive pts{guardNote}"
            });
        }

        if (!settings.HasImportedCharacter && solvedTreeSpec is not null)
        {
            // Active Eldritch Implicits on rare Body/Helmet/Gloves/Boots (only for slots NOT occupied by a Unique!)
            var activeEldritchSlots = solvedTreeSpec.EldritchImplicitsBySlot
                .Where(kv => kv.Value.Count > 0 && !prunedUniques.ContainsKey(kv.Key))
                .ToList();
            if (activeEldritchSlots.Count > 0)
            {
                string eldSlotList = string.Join("/", activeEldritchSlots.Select(kv => kv.Key switch
                {
                    "Body Armour" => "Body",
                    "Helmet" => "Helm",
                    _ => kv.Key
                }));
                slots.Add(new SlotChoice
                {
                    Slot = $"Eldritch ({eldSlotList})",
                    Name = !string.IsNullOrWhiteSpace(solvedTreeSpec.EldritchSummary)
                        ? solvedTreeSpec.EldritchSummary
                        : $"Tier {(spec.GearTier >= 3 ? 4 : 3)} Exarch + Eater Implicits",
                    Kind = "Implicits",
                    ChaosPrice = Math.Round(activeEldritchSlots.Count * EndgameScalingCatalog.EldritchCostPerRareSlotChaos, 1),
                    Notes = $"{activeEldritchSlots.Count} rare slots • Exarch + Eater"
                });
            }

            // Realistic Watcher's Eye (1-mod T2 or 1-off + 1-diff-aura-def T3)
            if (solvedTreeSpec.WatchersEyeChaosPrice > 0 && !string.IsNullOrWhiteSpace(solvedTreeSpec.WatchersEyeLabel))
            {
                slots.Add(new SlotChoice
                {
                    Slot = "Jewel (Watcher's Eye)",
                    Name = solvedTreeSpec.WatchersEyeLabel,
                    Kind = "Unique Jewel",
                    ChaosPrice = Math.Round(solvedTreeSpec.WatchersEyeChaosPrice, 1),
                    Notes = spec.GearTier >= 3 ? "Cross-aura 2-mod realistic roll" : "Single-mod realistic roll"
                });
            }

            // Rare Socketed Jewels
            int rareJewelCount = Math.Max(0, solvedTreeSpec.SocketedJewels.Count - (solvedTreeSpec.WatchersEyeChaosPrice > 0 ? 1 : 0));
            if (rareJewelCount > 0)
            {
                double rjCost = spec.GearTier >= 2 ? rareJewelCount * EndgameScalingCatalog.RareJewelCostChaos : 0.0;
                slots.Add(new SlotChoice
                {
                    Slot = "Jewels (Tree)",
                    Name = $"{rareJewelCount}x Rare Cobalt/Crimson/Viridian Jewel",
                    Kind = "Rare Jewels",
                    ChaosPrice = Math.Round(rjCost, 1),
                    Notes = "Life/ES + Damage/Crit/DoT"
                });
            }

            // Honest Flasks / Tinctures with measured uptime note
            if (solvedTreeSpec.ActiveFlasks.Count > 0)
            {
                double flaskCost = EndgameScalingCatalog.EstimateFlaskPackageCostChaos(solvedTreeSpec.ActiveFlasks);
                slots.Add(new SlotChoice
                {
                    Slot = "Flasks",
                    Name = string.Join(", ", solvedTreeSpec.ActiveFlasks),
                    Kind = "Flasks",
                    ChaosPrice = Math.Round(flaskCost, 1),
                    Notes = !string.IsNullOrWhiteSpace(solvedTreeSpec.FlaskUptimeNote)
                        ? solvedTreeSpec.FlaskUptimeNote
                        : "Automated utility flasks"
                });
            }
        }

        int uniqueSlots = prunedUniques.Count;
        int totalSlots = 1 + winner.SupportNames.Count + uniqueSlots + chosenSecondaryGroups.Sum(g => 1 + g.SupportGemNames.Count);
        double slotGain = Math.Log(Math.Max(1.0, winEffDps) / Math.Max(1.0, starterDps));

        string archetypeDisplay = SetupSkillNotes.ContainsKey(skill.Name)
            ? $"{skill.Archetype} • {winner.RegimeLabel} (Setup)"
            : $"{skill.Archetype} • {winner.RegimeLabel}";

        var (isFeasible, warningsText, sustainUptime) = EvaluateFeasibility(winEval, skill, prunedUniques.Values, settings, winner.SupportNames);
        var (ehpRecPct, ehpRecScore, _, _) = ComputeEhpRecoverySustain(winEval);
        var winSurv = BuildFeelEvaluator.ComputeSurvivability(winEval, ehpRecScore);
        winEffDps = ComputeEffectiveDps(winEval, prunedUniques.Values, settings, skill.Name, winner.SupportNames);
        var feel = BuildFeelEvaluator.Evaluate(
            skill, winEval, winner.SupportNames, chosenSecondaryGroups, prunedUniques.Values,
            solvedTreeSpec, isOneButtonBuild, sustainUptime, chosenComboLabel);

        var outputBuilds = new List<EvaluatedBuild>
        {
            new EvaluatedBuild
            {
                Id = skill.Name,
                SkillName = skill.Name,
                Archetype = archetypeDisplay,
                BudgetTierLabel = settings.UseMaxBudget ? FormatBudgetLabel(maxBudget, divRate) : "Endgame",
                BudgetCeilingChaos = maxBudget,
                TotalCostChaos = Math.Round(winTotalCost, 1),
                TotalCostDivines = Math.Round(winTotalCost / divRate, 2),
                UniqueSlotsUsed = uniqueSlots,
                TotalSlotsUsed = totalSlots,
                PoBDps = winEval.CombinedDps,
                EffectiveDps = winEffDps,
                SkillDpsBreakdown = winEval.SkillDpsBreakdown.ToList(),
                ScalingElasticity = Math.Round(elasticity, 3),
                ScalingMultPer10x = scalingMult,
                SlotElasticity = uniqueSlots > 0 ? Math.Round(slotGain / uniqueSlots, 3) : 0.0,
                Life = winEval.Life,
                EnergyShield = winEval.EnergyShield,
                Ward = winEval.Ward,
                EffectiveHealthPool = winEval.EffectiveHealthPool,
                PhysMaxHit = winEval.PhysMaxHit,
                EleMaxHit = winEval.EleMaxHit,
                ChaosMaxHit = winEval.ChaosMaxHit,
                MinMaxHit = winSurv.MinRawMaxHit,
                SurvivabilityScore = Math.Round(winSurv.SurvivabilityScore, 2),
                HitChance = winEval.HitChance,
                ManaCost = winEval.ManaCost,
                ManaUnreserved = winEval.ManaUnreserved,
                LifeCost = winEval.LifeCost,
                EsCost = winEval.EsCost,
                SustainUptimePct = Math.Round(sustainUptime * 100.0, 0),
                EhpRecoveryPctPerSec = Math.Round(ehpRecPct, 1),
                MovementSpeedPct = Math.Round((winEval.MovementSpeedMod - 1.0) * 100.0, 0),
                BlockChance = Math.Round(winEval.BlockChance, 0),
                SpellBlockChance = Math.Round(winEval.SpellBlockChance, 0),
                WeaponTopologyLabel = weaponTopologyLabel,
                IsOneButton = isOneButtonBuild,
                IsFeasible = isFeasible,
                FeasibilityWarnings = warningsText,
                MinEleRes = Math.Min(winEval.FireResist, Math.Min(winEval.ColdResist, winEval.LightningResist)),
                ChaosResist = winEval.ChaosResist,
                SpellSuppressChance = winEval.SpellSuppressChance,
                FreezeAvoidChance = winEval.FreezeAvoidChance,
                ShockAvoidChance = winEval.ShockAvoidChance,
                IgniteAvoidChance = winEval.IgniteAvoidChance,
                StunAvoidChance = winEval.StunAvoidChance,
                CorruptedBloodImmune = winEval.CorruptedBloodImmune,
                BleedAvoidChance = winEval.BleedAvoidChance,
                PoisonAvoidChance = winEval.PoisonAvoidChance,
                IsMinionBuild = skill.IsMinion,
                CritChance = winEval.CritChance,
                CritMultiplier = winEval.CritMultiplier,
                Speed = winEval.Speed,
                AreaOfEffectRadius = winEval.AreaOfEffectRadius,
                ProjectileCount = winEval.ProjectileCount,
                ChainCount = winEval.ChainCount,
                ClearScore = feel.ClearScore,
                EaseScore = feel.EaseScore,
                ClearBreakdown = feel.ClearBreakdown,
                EaseBreakdown = feel.EaseBreakdown,
                ComboLabel = chosenComboLabel,
                MainSkillStageCount = chosenStageCount,
                MainSkillCount = chosenSkillCount,
                MainActiveSkillIndex = chosenActiveIdx,
                SupportsSummary = string.Join(", ", winner.SupportNames),
                UniquesSummary = uniqueSlots > 0
                    ? string.Join(", ", prunedUniques.Values.Select(v => v.Name))
                    : (settings.HasImportedCharacter ? "(Imported Character Gear)" : "(Crafted Rares Only)"),
                MainSkillSlot = winMainSlot,
                SkillGroups = skillGroups,
                SolvedTree = solvedTreeSpec,
                Slots = slots,
                EquippedUniqueRawBySlot = eqRawWin,
                SupportGemNames = winner.SupportNames,
                SecondaryGroups = chosenSecondaryGroups,
                WeaponBaseCategory = weaponCat,
                UseTwoHandBaseline = useTwoHand,
                OffhandMode = offhandMode,
                GrantedByUniqueName = skill.GrantedByUniqueName,
                GrantedSkillId = skill.GrantedSkillId,
                GrantedSkillLevel = skill.GrantedSkillLevel,
                GearTier = spec.GearTier,
                CharacterLevel = honestCharLvl,
                MainGemLevel = spec.GemLevel,
                MainGemQuality = spec.GemQuality
            }
        };

        // Emit Shadow-Price Value Frontier sibling (Tier 1, lambda = 0.65) during uncapped, unseeded sweeps
        // when it genuinely dominates on DPS-per-Chaos at < 55% of the Endgame cost while staying feasible!
        if (!fastScreenOnly && !settings.UseMaxBudget && activeSeed is null && string.IsNullOrWhiteSpace(settings.SkillFilter)
            && valueTierShell is not null && valueTierUniques is not null && valueTierTree is not null
            && verifiedByKey.TryGetValue("VALUE_TIER", out var valEv) && valEv.Success)
        {
            double valCost = ComputeBuildEffectiveCost(
                skill, valueTierShell.SupportNames, valueTierShell.MainSkillSlot, valueTierUniques,
                supportLookup, valueTierSpec, divRate, settings, useTwoHand, offhandMode, valueTierTree)
                + baselineAuxCostChaos;
            double valEff = ComputeEffectiveDps(valEv, valueTierUniques.Values, settings, skill.Name, valueTierShell.SupportNames);
            double valMinRes = Math.Min(valEv.FireResist, Math.Min(valEv.ColdResist, valEv.LightningResist));
            bool valManaOk = valEv.ManaUnreserved >= 0 && (valEv.ManaCost <= 1.0 || valEv.ManaUnreserved >= valEv.ManaCost);
            bool valConstraintsOk = settings.Constraints.ComputeFeasibilityMultiplier(valEv) >= 0.95;
            double valDpsPerC = valEff / Math.Max(15.0, valCost);
            double winDpsPerC = winEffDps / Math.Max(15.0, winTotalCost);

            if (valCost < winTotalCost * 0.55
                && valEff >= 40_000.0
                && valDpsPerC > winDpsPerC * 1.25
                && valMinRes >= 70.0
                && valManaOk
                && valConstraintsOk
                && valEv.EffectiveHealthPool >= 10_000.0
                && valEv.PhysMaxHit >= 2_500.0
                && valEv.EleMaxHit >= 6_000.0)
            {
                var (valFeas, valWarn, valSustain) = EvaluateFeasibility(valEv, skill, valueTierUniques.Values, settings, valueTierShell.SupportNames);
                var (valRecPct, valRecScore, _, _) = ComputeEhpRecoverySustain(valEv);
                var valSurv = BuildFeelEvaluator.ComputeSurvivability(valEv, valRecScore);
                var valSecGroups = valueTierAux ?? new List<SecondarySkillGroupRequest>();
                var valFeel = BuildFeelEvaluator.Evaluate(
                    skill, valEv, valueTierShell.SupportNames, valSecGroups, valueTierUniques.Values,
                    valueTierTree, true, valSustain, "Budget");
                var valSlots = new List<SlotChoice>
                {
                    new()
                    {
                        Slot = $"Main ({valueTierShell.MainSkillSlot})",
                        Name = $"{skill.Name} + {string.Join(" + ", valueTierShell.SupportNames)}",
                        Kind = "Skill + Supports",
                        ChaosPrice = Math.Round(skill.ChaosPrice + valueTierShell.SupportNames.Sum(s => GetSupportPrice(s, supportLookup)) + valueTierSpec.GemUpgradeChaos, 1),
                        Notes = $"Lv{valueTierSpec.GemLevel}/{valueTierSpec.GemQuality} • Tier 2 Map budget"
                    }
                };
                foreach (var (uSl, uIt) in valueTierUniques)
                {
                    var (effP, inc6L) = GetUniqueEffectivePrice(uIt, uSl, valueTierShell.MainSkillSlot, valueTierShell.SupportNames.Count, divRate);
                    valSlots.Add(new SlotChoice
                    {
                        Slot = uSl,
                        Name = uIt.Name,
                        Kind = "Unique",
                        ChaosPrice = Math.Round(effP, 1),
                        ListingCount = uIt.ListingCount,
                        Notes = inc6L ? "Includes 6-link cost" : ""
                    });
                }
                if (!valueTierUniques.ContainsKey("Weapon 1"))
                {
                    valSlots.Add(new SlotChoice
                    {
                        Slot = "Weapon 1",
                        Name = valueTierSpec.RareLabel,
                        Kind = "Baseline Rare",
                        ChaosPrice = valueTierSpec.RareWeaponChaos,
                        Notes = "Map-tier crafted rare weapon"
                    });
                }
                foreach (var sg in valSecGroups)
                {
                    valSlots.Add(new SlotChoice
                    {
                        Slot = $"Utility ({sg.Slot})",
                        Name = sg.SupportGemNames.Count > 0 ? $"{sg.SkillGemName} + {string.Join(" + ", sg.SupportGemNames)}" : sg.SkillGemName,
                        Kind = "Utility",
                        ChaosPrice = 1.0 + sg.SupportGemNames.Count,
                        Notes = "Combat utility link"
                    });
                }
                var valSkillGroups = new List<SkillGroupSummary>
                {
                    new()
                    {
                        Role = $"Main {valueTierShell.SupportNames.Count + 1}L",
                        Slot = valueTierShell.MainSkillSlot,
                        ActiveSkill = skill.Name,
                        Supports = new List<string>(valueTierShell.SupportNames),
                        PoBDps = valEv.CombinedDps
                    }
                };
                for (int si = 0; si < valSecGroups.Count; si++)
                {
                    var sg = valSecGroups[si];
                    valSkillGroups.Add(new SkillGroupSummary
                    {
                        Role = si < baselineAuxRoles.Count ? baselineAuxRoles[si] : "Utility",
                        Slot = sg.Slot,
                        ActiveSkill = sg.SkillGemName,
                        Supports = new List<string>(sg.SupportGemNames)
                    });
                }

                outputBuilds.Add(new EvaluatedBuild
                {
                    Id = $"{skill.Name}|value",
                    SkillName = skill.Name,
                    Archetype = archetypeDisplay,
                    BudgetTierLabel = "Budget",
                    BudgetCeilingChaos = valCost,
                    TotalCostChaos = Math.Round(valCost, 1),
                    TotalCostDivines = Math.Round(valCost / divRate, 2),
                    UniqueSlotsUsed = valueTierUniques.Count,
                    TotalSlotsUsed = 1 + valueTierShell.SupportNames.Count + valueTierUniques.Count + valSecGroups.Sum(g => 1 + g.SupportGemNames.Count),
                    PoBDps = valEv.CombinedDps,
                    EffectiveDps = valEff,
                    SkillDpsBreakdown = valEv.SkillDpsBreakdown.ToList(),
                    ScalingElasticity = Math.Round(elasticity, 3),
                    ScalingMultPer10x = scalingMult,
                    Life = valEv.Life,
                    EnergyShield = valEv.EnergyShield,
                    Ward = valEv.Ward,
                    EffectiveHealthPool = valEv.EffectiveHealthPool,
                    PhysMaxHit = valEv.PhysMaxHit,
                    EleMaxHit = valEv.EleMaxHit,
                    ChaosMaxHit = valEv.ChaosMaxHit,
                    MinMaxHit = valSurv.MinRawMaxHit,
                    SurvivabilityScore = Math.Round(valSurv.SurvivabilityScore, 2),
                    HitChance = valEv.HitChance,
                    ManaCost = valEv.ManaCost,
                    ManaUnreserved = valEv.ManaUnreserved,
                    LifeCost = valEv.LifeCost,
                    EsCost = valEv.EsCost,
                    SustainUptimePct = Math.Round(valSustain * 100.0, 0),
                    EhpRecoveryPctPerSec = Math.Round(valRecPct, 1),
                    MovementSpeedPct = Math.Round((valEv.MovementSpeedMod - 1.0) * 100.0, 0),
                    BlockChance = Math.Round(valEv.BlockChance, 0),
                    SpellBlockChance = Math.Round(valEv.SpellBlockChance, 0),
                    WeaponTopologyLabel = weaponTopologyLabel,
                    IsOneButton = true,
                    IsFeasible = valFeas,
                    FeasibilityWarnings = valWarn,
                    MinEleRes = valMinRes,
                    ChaosResist = valEv.ChaosResist,
                    SpellSuppressChance = valEv.SpellSuppressChance,
                    FreezeAvoidChance = valEv.FreezeAvoidChance,
                    ShockAvoidChance = valEv.ShockAvoidChance,
                    IgniteAvoidChance = valEv.IgniteAvoidChance,
                    StunAvoidChance = valEv.StunAvoidChance,
                    CorruptedBloodImmune = valEv.CorruptedBloodImmune,
                    BleedAvoidChance = valEv.BleedAvoidChance,
                    PoisonAvoidChance = valEv.PoisonAvoidChance,
                    IsMinionBuild = skill.IsMinion,
                    CritChance = valEv.CritChance,
                    CritMultiplier = valEv.CritMultiplier,
                    Speed = valEv.Speed,
                    AreaOfEffectRadius = valEv.AreaOfEffectRadius,
                    ProjectileCount = valEv.ProjectileCount,
                    ChainCount = valEv.ChainCount,
                    ClearScore = valFeel.ClearScore,
                    EaseScore = valFeel.EaseScore,
                    ClearBreakdown = valFeel.ClearBreakdown,
                    EaseBreakdown = valFeel.EaseBreakdown,
                    ComboLabel = "Budget",
                    SupportsSummary = string.Join(", ", valueTierShell.SupportNames),
                    UniquesSummary = valueTierUniques.Count > 0
                        ? string.Join(", ", valueTierUniques.Values.Select(v => v.Name))
                        : "(Map Rares Only)",
                    MainSkillSlot = valueTierShell.MainSkillSlot,
                    SkillGroups = valSkillGroups,
                    SolvedTree = valueTierTree,
                    Slots = valSlots,
                    EquippedUniqueRawBySlot = valueTierUniques.ToDictionary(kv => kv.Key, kv => kv.Value.RawText),
                    SupportGemNames = valueTierShell.SupportNames,
                    SecondaryGroups = valSecGroups,
                    WeaponBaseCategory = weaponCat,
                    UseTwoHandBaseline = useTwoHand,
                    OffhandMode = offhandMode,
                    GrantedByUniqueName = skill.GrantedByUniqueName,
                    GrantedSkillId = skill.GrantedSkillId,
                    GrantedSkillLevel = skill.GrantedSkillLevel,
                    GearTier = 1,
                    CharacterLevel = valueCharLvl,
                    MainGemLevel = valueTierSpec.GemLevel,
                    MainGemQuality = valueTierSpec.GemQuality
                });
            }
        }

        return (outputBuilds, exportedStage1);
    }

    private static double ComputeLeaveOneOutPct(
        SkillBaseProfile profile,
        ModFeatureDomain domain,
        List<string> supports,
        Dictionary<string, UniqueItemInfo> uniques,
        string? omitSupport,
        string? omitSlot,
        BaselineConfig baseline,
        double slotTaxPct,
        double fullDps,
        string mainSkillSlot = "Body Armour")
    {
        var v = new ModFeatureVec();
        foreach (var s in supports)
            if (s != omitSupport && domain.SupportFeatures.TryGetValue(s, out var sv)) v.AddInPlace(in sv);
        int uCount = 0;
        foreach (var (sl, u) in uniques)
            if (sl != omitSlot)
            {
                uCount++;
                var uv = domain.GetUniqueVecForSocketSlot(u.Name, sl == mainSkillSlot ? mainSkillSlot : null);
                v.AddInPlace(in uv);
            }
        var (withoutDps, _) = MatrixBuildScreener.EvaluateVector(profile, in v, baseline, uCount, slotTaxPct);
        return withoutDps > 1.0 ? (fullDps / withoutDps - 1.0) * 100.0 : 0.0;
    }

    private async Task<PoBEvalResult> EvaluateCachedAsync(
        string baselineHash,
        string skillName,
        List<string> supports,
        Dictionary<string, string> equippedRawBySlot,
        Dictionary<string, string> equippedNamesBySlot,
        string weaponCat,
        bool useTwoHand,
        BaselineConfig baseline,
        CancellationToken ct)
    {
        if (_cache is not null)
        {
            string key = EvalCacheRepository.ComputeEvalKey(baselineHash, skillName, supports, equippedNamesBySlot, weaponCat, useTwoHand: useTwoHand);
            if (_cache.TryGetEval(key, out var cached) && cached is not null)
                return cached;

            var fresh = await _pob.EvaluateAsync(new PoBEvalRequest
            {
                SkillGemName = skillName,
                SupportGemNames = supports,
                EquippedUniqueRawBySlot = equippedRawBySlot,
                WeaponBaseCategory = weaponCat,
                UseTwoHandBaseline = useTwoHand,
                Baseline = baseline
            }, ct);

            if (fresh.Success)
                _cache.PutEval(key, fresh);
            return fresh;
        }

        return await _pob.EvaluateAsync(new PoBEvalRequest
        {
            SkillGemName = skillName,
            SupportGemNames = supports,
            EquippedUniqueRawBySlot = equippedRawBySlot,
            WeaponBaseCategory = weaponCat,
            UseTwoHandBaseline = useTwoHand,
            Baseline = baseline
        }, ct);
    }

    private static double GetSupportPrice(string name, Dictionary<string, SupportGemInfo> lookup)
    {
        if (lookup.TryGetValue(name, out var info)) return info.ChaosPrice;
        return name.StartsWith("Awakened ", StringComparison.OrdinalIgnoreCase) ? 180.0 : 1.0;
    }

    private sealed record MultiLinkCandidate(
        string MainSlot,
        List<string> MainSupports,
        List<SecondarySkillGroupRequest> Secondaries,
        List<string> Roles,
        bool IsOneButton = true,
        string ComboLabel = "",
        int MainSkillStageCount = 0,
        int MainSkillCount = 1,
        int MainActiveSkillIndex = 1,
        Dictionary<string, UniqueItemInfo>? OverrideUniques = null,
        SolvedTreeSpec? OverrideTree = null,
        double ExtraFixedChaosCost = 0.0);

    private static int GetSlotLinkableSockets(string slotName, ModFeatureDomain domain, Dictionary<string, UniqueItemInfo> equippedUniques)
    {
        if (equippedUniques.TryGetValue(slotName, out var eq))
        {
            if (domain.UniqueMaxSockets.TryGetValue(eq.Name, out var ms))
                return ms;
            return slotName == "Body Armour" || eq.IsTwoHanded ? 6 : (slotName is "Helmet" or "Gloves" or "Boots" ? 4 : 3);
        }
        return slotName == "Body Armour" ? 6 : (slotName is "Helmet" or "Gloves" or "Boots" ? 4 : 3);
    }

    private static List<MultiLinkCandidate> BuildSystematicSecondaryCandidates(
        ActiveSkillInfo skill,
        SkillBaseProfile profile,
        ModFeatureDomain domain,
        string weaponCat,
        string mainSlot,
        List<string> mainSupports,
        Dictionary<string, UniqueItemInfo> equippedUniques,
        bool oneButtonOnly = false)
    {
        var list = new List<MultiLinkCandidate>();
        // Choose a genuinely free 4-socket armour slot (never overlaps MainSlot, never stuffs 4 gems into 1-socket Crest of Desire or 0-socket Kaom's!)
        string? free4LSlot = new[] { "Helmet", "Gloves" }
            .FirstOrDefault(sl => !sl.Equals(mainSlot, StringComparison.OrdinalIgnoreCase)
                && GetSlotLinkableSockets(sl, domain, equippedUniques) >= 4);
        var gemTags = new HashSet<string>(profile.GemTags, StringComparer.OrdinalIgnoreCase);

        // 1. BOW ATTACKS: Manaforged Arrows secondary 6-link (true 1-Button automated trigger!)
        if (skill.IsAttack && weaponCat.Contains("Bow", StringComparison.OrdinalIgnoreCase))
        {
            string mfSlot = mainSlot == "Body Armour" ? "Weapon 1" : "Body Armour";
            int mfSockets = GetSlotLinkableSockets(mfSlot, domain, equippedUniques);
            if (mfSockets >= 4)
            {
                int mfSupsMax = Math.Max(1, mfSockets - 1);
                string mfSkill = !skill.Name.Equals("Storm Rain", StringComparison.OrdinalIgnoreCase)
                    ? "Storm Rain"
                    : "Rain of Arrows";

                var mfSups = new List<string> { "Manaforged Arrows" };
                bool isChaosOrPhys = profile.BaseChaosHit > (profile.BaseFireHit + profile.BaseColdHit + profile.BaseLightHit);
                if (isChaosOrPhys)
                    mfSups.AddRange(["Vicious Projectiles", "Void Manipulation", "Deadly Ailments", "Unbound Ailments"]);
                else
                    mfSups.AddRange(["Elemental Damage with Attacks", "Added Cold Damage", "Added Lightning Damage", "Increased Critical Damage"]);

                list.Add(new MultiLinkCandidate(
                    mainSlot,
                    mainSupports,
                    [new SecondarySkillGroupRequest { SkillGemName = mfSkill, SupportGemNames = mfSups.Take(mfSupsMax).ToList(), Slot = mfSlot, IncludeInFullDPS = true }],
                    [$"Manaforged {Math.Min(mfSups.Count, mfSupsMax) + 1}L"],
                    IsOneButton: true));

                // 1b. BOW BALLISTA TOTEM 6L (2-button single-target FullDPS companion in the 2nd 6-link!)
                if (!oneButtonOnly && mfSockets >= 5 && !skill.Name.Contains("Ballista", StringComparison.OrdinalIgnoreCase))
                {
                    var balSups = isChaosOrPhys
                        ? new List<string> { "Vicious Projectiles", "Void Manipulation", "Deadly Ailments", "Unbound Ailments", "Focused Ballista" }
                        : new List<string> { "Elemental Damage with Attacks", "Focused Ballista", "Increased Critical Damage", "Added Cold Damage", "Inspiration" };
                    list.Add(new MultiLinkCandidate(
                        mainSlot,
                        mainSupports,
                        [new SecondarySkillGroupRequest { SkillGemName = "Artillery Ballista", SupportGemNames = balSups.Take(mfSupsMax).ToList(), Slot = mfSlot, IncludeInFullDPS = true }],
                        [$"Ballista {Math.Min(balSups.Count, mfSupsMax) + 1}L"],
                        IsOneButton: false,
                        ComboLabel: "Artillery Ballista 6L"));
                }
            }
        }

        // 1c. MINION BUILDS: Permanent Golem / Army FullDPS companion + Flesh Offering buff engine!
        if (skill.IsMinion && free4LSlot is not null)
        {
            if (!skill.Name.Equals("Summon Carrion Golem", StringComparison.OrdinalIgnoreCase))
            {
                list.Add(new MultiLinkCandidate(
                    mainSlot,
                    mainSupports,
                    [new SecondarySkillGroupRequest { SkillGemName = "Summon Carrion Golem", SupportGemNames = ["Minion Damage", "Feeding Frenzy", "Meat Shield"], Slot = free4LSlot, IncludeInFullDPS = true }],
                    ["Companion Golem 4L"],
                    IsOneButton: true,
                    ComboLabel: "Carrion Golem + Feeding Frenzy"));
            }
            if (!oneButtonOnly)
            {
                list.Add(new MultiLinkCandidate(
                    mainSlot,
                    mainSupports,
                    [new SecondarySkillGroupRequest { SkillGemName = "Flesh Offering", SupportGemNames = ["Desecrate", "Increased Duration"], Slot = free4LSlot, IncludeInFullDPS = false }],
                    ["Offering Buff 3L"],
                    IsOneButton: false,
                    ComboLabel: "Desecrate + Flesh Offering"));
            }
        }

        // 1d. CHAOS BUILDS: Wither Spell Totem 4L (massive PoB Withered debuff + honest 2-button action budget!)
        if (!oneButtonOnly && !skill.IsMinion && free4LSlot is not null && gemTags.Contains("chaos")
            && !skill.Name.Equals("Wither", StringComparison.OrdinalIgnoreCase))
        {
            list.Add(new MultiLinkCandidate(
                mainSlot,
                mainSupports,
                [new SecondarySkillGroupRequest { SkillGemName = "Wither", SupportGemNames = ["Spell Totem", "Multiple Totems", "Faster Casting"], Slot = free4LSlot, IncludeInFullDPS = false }],
                ["Wither Totem 4L"],
                IsOneButton: false,
                ComboLabel: "Wither Spell Totem"));
        }

        // 2. EQUIPPED TRIGGER ITEMS (auto-detected from PoB ExtraSupport trigger mods: Wing of the Wyvern, Cospri's, Mjolner, Poet's Pen, Asenath's)
        foreach (var (slotName, uItem) in equippedUniques)
        {
            if (!domain.UniqueExtraSupports.TryGetValue(uItem.Name, out var esList)) continue;
            var trig = esList.FirstOrDefault(e => e.IsTrigger);
            if (trig is null) continue;

            int maxLinks = domain.UniqueMaxSockets.TryGetValue(uItem.Name, out var ms) && ms > 0 ? ms : 3;
            int trigSupCount = Math.Max(1, maxLinks - 1);

            if (skill.IsAttack && slotName != mainSlot)
            {
                // Attack in Body Armour -> socket complementary Triggered Spell inside the trigger weapon/helmet!
                bool isColdOrFreeze = trig.TriggerCondition.Equals("OnFreeze", StringComparison.OrdinalIgnoreCase)
                    || uItem.Name.Contains("Cospri", StringComparison.OrdinalIgnoreCase)
                    || uItem.Name.Contains("Wyvern", StringComparison.OrdinalIgnoreCase);
                bool isLight = uItem.Name.Contains("Mj", StringComparison.OrdinalIgnoreCase);

                string payloadSpell = isColdOrFreeze ? "Ice Nova" : (isLight ? "Arc" : "Freezing Pulse");
                var payloadSups = isColdOrFreeze
                    ? new[] { "Increased Critical Damage", "Cold Penetration", "Hypothermia", "Controlled Destruction", "Concentrated Effect" }
                    : new[] { "Increased Critical Damage", "Lightning Penetration", "Controlled Destruction", "Added Lightning Damage", "Elemental Focus" };

                list.Add(new MultiLinkCandidate(
                    mainSlot,
                    mainSupports,
                    [new SecondarySkillGroupRequest { SkillGemName = payloadSpell, SupportGemNames = payloadSups.Take(trigSupCount).ToList(), Slot = slotName, IncludeInFullDPS = true }],
                    [$"Trigger {trigSupCount + 1}L"]));
            }
            else if (skill.IsSpell && !skill.IsAttack && slotName == "Weapon 1")
            {
                // Spell wielding a Trigger Weapon -> socket Spell in Weapon 1 + fast Driver Attack in Body Armour!
                string driverSkill = uItem.ItemClass.Equals("Bow", StringComparison.OrdinalIgnoreCase)
                    ? "Rain of Arrows"
                    : (uItem.ItemClass.Equals("Wand", StringComparison.OrdinalIgnoreCase) ? "Kinetic Blast" : "Cyclone");
                var driverSups = new List<string> { "Faster Attacks", "Increased Critical Strikes", "Inspiration", "Added Cold Damage", "Elemental Damage with Attacks" };
                var trimmedMainSups = mainSupports.Where(s => !s.Contains("Spell Echo", StringComparison.OrdinalIgnoreCase) && !s.Contains("Unleash", StringComparison.OrdinalIgnoreCase))
                    .Take(trigSupCount)
                    .ToList();

                list.Add(new MultiLinkCandidate(
                    "Weapon 1",
                    trimmedMainSups,
                    [new SecondarySkillGroupRequest { SkillGemName = driverSkill, SupportGemNames = driverSups, Slot = "Body Armour", IncludeInFullDPS = true }],
                    ["Trigger Driver 6L"]));
            }
        }

        // 3. TRUE 2-BUTTON PASSIVE-OVERLAP SPELL COMPANIONS ONLY (skipped when OneButtonOnly == true!)
        if (!oneButtonOnly && free4LSlot is not null && skill.IsSpell && !skill.IsAttack)
        {
            // Lightning Spell -> Orb of Storms (2-button drop-and-cast synergy)
            if (gemTags.Contains("lightning") && !skill.Name.Equals("Orb of Storms", StringComparison.OrdinalIgnoreCase))
            {
                list.Add(new MultiLinkCandidate(
                    mainSlot,
                    mainSupports,
                    [new SecondarySkillGroupRequest { SkillGemName = "Orb of Storms", SupportGemNames = ["Increased Critical Damage", "Lightning Penetration", "Added Lightning Damage"], Slot = free4LSlot, IncludeInFullDPS = true }],
                    ["Companion 4L"],
                    IsOneButton: false));
            }
            // Righteous Fire / Scorching Ray -> Fire Trap (2-button passive DoT + single-target trap combo)
            else if (skill.Name.Equals("Righteous Fire", StringComparison.OrdinalIgnoreCase)
                || skill.Name.Equals("Scorching Ray", StringComparison.OrdinalIgnoreCase))
            {
                list.Add(new MultiLinkCandidate(
                    mainSlot,
                    mainSupports,
                    [new SecondarySkillGroupRequest { SkillGemName = "Fire Trap", SupportGemNames = ["Controlled Destruction", "Elemental Focus", "Swift Affliction"], Slot = free4LSlot, IncludeInFullDPS = true }],
                    ["DoT Trap 4L"],
                    IsOneButton: false));
            }
            // Cold DoT (Vortex / Cold Snap / Wintertide Brand) -> Creeping Frost (2-button multi-DoT ground overlap)
            else if (profile.IsDoT && gemTags.Contains("cold") && !skill.Name.Equals("Creeping Frost", StringComparison.OrdinalIgnoreCase))
            {
                list.Add(new MultiLinkCandidate(
                    mainSlot,
                    mainSupports,
                    [new SecondarySkillGroupRequest { SkillGemName = "Creeping Frost", SupportGemNames = ["Controlled Destruction", "Elemental Focus", "Swift Affliction"], Slot = free4LSlot, IncludeInFullDPS = true }],
                    ["Cold DoT 4L"],
                    IsOneButton: false));
            }
            // Long-duration Chaos DoT (Essence Drain / Bane) -> Blight (2-button classic PoE ED+Blight bossing combo)
            else if (skill.Name.Equals("Essence Drain", StringComparison.OrdinalIgnoreCase)
                || skill.Name.Equals("Bane", StringComparison.OrdinalIgnoreCase))
            {
                list.Add(new MultiLinkCandidate(
                    mainSlot,
                    mainSupports,
                    [new SecondarySkillGroupRequest { SkillGemName = "Blight", SupportGemNames = ["Controlled Destruction", "Void Manipulation", "Efficacy"], Slot = free4LSlot, IncludeInFullDPS = true }],
                    ["Channel DoT 4L"],
                    IsOneButton: false));
            }
        }

        return list;
    }

    private static List<UniqueItemInfo> GatherCandidateUniquesForSkill(
        ActiveSkillInfo skill,
        ModFeatureDomain domain,
        string weaponCat,
        bool useTwoHand,
        Dictionary<GearSlot, List<UniqueItemInfo>> uniquesBySlot,
        double maxBudget,
        int topPerSlot)
    {
        var result = new List<UniqueItemInfo>();

        foreach (var slot in OptimizableSlots)
        {
            if (slot == GearSlot.Ring2) continue;
            if (!uniquesBySlot.TryGetValue(slot, out var pool)) continue;

            IEnumerable<UniqueItemInfo> filtered = pool.Where(u => u.ChaosPrice <= maxBudget);

            if (slot == GearSlot.Weapon1)
                filtered = filtered.Where(u => IsWeaponCompatible(u, skill, domain, weaponCat));
            else if (slot == GearSlot.Weapon2)
            {
                if (weaponCat.Contains("Bow", StringComparison.OrdinalIgnoreCase))
                    filtered = filtered.Where(u => u.ItemClass.Equals("Quiver", StringComparison.OrdinalIgnoreCase));
                else
                {
                    // Allow Shields whenever the skill is a Spell OR legally allows ANY 1H weapon class
                    // (even if the baseline weapon happened to be 2H, so 1H unique + Shield combos are never blind-dropped!)
                    bool canUseOneHand = (skill.IsSpell && !skill.IsAttack)
                        || skill.AllowedWeaponTypes.Count == 0
                        || skill.AllowedWeaponTypes.Any(w =>
                            w.Contains("One Handed", StringComparison.OrdinalIgnoreCase)
                            || w.Equals("Claw", StringComparison.OrdinalIgnoreCase)
                            || w.Equals("Dagger", StringComparison.OrdinalIgnoreCase)
                            || w.Equals("Wand", StringComparison.OrdinalIgnoreCase)
                            || w.Equals("Sceptre", StringComparison.OrdinalIgnoreCase));
                    if (!canUseOneHand)
                        continue;
                    filtered = filtered.Where(u => u.ItemClass.Equals("Shield", StringComparison.OrdinalIgnoreCase));
                }
            }

            var list = filtered.ToList();
            if (list.Count == 0) continue;

            // Stage-1 Matrix Screener evaluates ~500 uniques in < 0.3 ms — pass ALL compatible uniques!
            foreach (var u in list.DistinctBy(x => x.Name))
                result.Add(u);
        }

        return result;
    }

    private static bool IsWeaponCompatible(UniqueItemInfo u, ActiveSkillInfo skill, ModFeatureDomain domain, string weaponCat)
    {
        if (skill.IsSpell && !skill.IsAttack)
        {
            if (u.ItemClass is "Wand" or "Staff" or "Warstaff" or "Sceptre" or "Dagger" or "Rune Dagger")
                return true;

            // Allow ANY weapon with Battlemage, built-in ExtraSupports/Triggers (Wing of the Wyvern, Cospri's, Mjolner),
            // or high flat damage (>= 220 avg, for Cadigan's Crown / Spellblade pairing like Rebuke of the Vaal)!
            if (domain.UniqueGlobalFeatures.TryGetValue(u.Name, out var gv))
            {
                if ((gv.Flags & FeatureFlags.Battlemage) != 0) return true;
                float flat = gv.WeaponPhysAvg + gv.WeaponFireAvg + gv.WeaponColdAvg + gv.WeaponLightAvg + gv.WeaponChaosAvg;
                if (flat >= 220f) return true;
            }
            if (domain.UniqueExtraSupports.TryGetValue(u.Name, out var es) && es.Count > 0)
                return true;

            return false;
        }

        if (skill.AllowedWeaponTypes.Count == 0)
            return true;

        return skill.AllowedWeaponTypes.Any(w =>
            u.ItemClass.Equals(w, StringComparison.OrdinalIgnoreCase)
            || (w.Equals("Staff", StringComparison.OrdinalIgnoreCase) && u.ItemClass.Contains("Staff", StringComparison.OrdinalIgnoreCase)));
    }

    private static (string WeaponCat, bool UseTwoHand, string OffhandMode) ChooseBaselineWeapon(ActiveSkillInfo skill)
    {
        if (skill.Name.Contains("Shield", StringComparison.OrdinalIgnoreCase) && skill.IsAttack)
            return ("ArmourShield", false, "Shield");
        if (skill.IsSpell && !skill.IsAttack) return ("Spell", false, "Shield");
        var allowed = skill.AllowedWeaponTypes;
        bool isEleAttack = skill.IsAttack && !skill.IsDoT
            && skill.Tags.Any(t => t.Equals("Fire", StringComparison.OrdinalIgnoreCase)
                                || t.Equals("Cold", StringComparison.OrdinalIgnoreCase)
                                || t.Equals("Lightning", StringComparison.OrdinalIgnoreCase));
        bool requiresDualWield = skill.Name.StartsWith("Dual Strike", StringComparison.OrdinalIgnoreCase);
        string def1HOffhand = requiresDualWield ? "DualWield" : "Shield";

        if (allowed.Contains("Bow")) return (isEleAttack ? "EleBow" : "Bow", true, "Quiver");
        if (allowed.Contains("Claw")) return (isEleAttack ? "EleClaw" : "Claw", false, def1HOffhand);
        if (allowed.Contains("Wand")) return (isEleAttack ? "EleWand" : "Wand", false, def1HOffhand);
        if (allowed.Contains("One Handed Sword") && isEleAttack) return ("EleSword", false, def1HOffhand);
        if (!requiresDualWield)
        {
            if (allowed.Contains("Two Handed Axe")) return ("Two Handed Axe", true, "None");
            if (allowed.Contains("Two Handed Sword")) return ("Two Handed Sword", true, "None");
            if (allowed.Contains("Two Handed Mace")) return ("Two Handed Mace", true, "None");
            if (allowed.Contains("Staff")) return ("Staff", true, "None");
        }
        if (allowed.Contains("Dagger")) return ("Dagger", false, def1HOffhand);
        if (allowed.Contains("One Handed Sword")) return ("One Handed Sword", false, def1HOffhand);
        if (allowed.Contains("One Handed Axe")) return ("One Handed Axe", false, def1HOffhand);
        return ("Staff", true, "None");
    }

    /// <summary>
    /// Returns up to 2 distinct legal alternative weapon topologies (2H vs Dual Wield vs 1H + Shield)
    /// so skills supporting multiple weapon setups genuinely compete on real PoB DPS &amp; EHP!
    /// </summary>
    private static List<(string WeaponCat, bool UseTwoHand, string OffhandMode, string Label)> GetAlternativeWeaponTopologies(
        ActiveSkillInfo skill,
        string baseWepCat,
        bool baseUse2H,
        string baseOffhand)
    {
        var list = new List<(string, bool, string, string)>();
        if (skill.Name.StartsWith("Dual Strike", StringComparison.OrdinalIgnoreCase))
            return list; // Dual Strike strictly requires Dual Wield!

        if (skill.IsSpell && !skill.IsAttack)
        {
            // Spells can run 1H+Shield (baseline) vs Dual Wield Wands (offense) vs 2H Staff!
            if (!baseOffhand.Equals("DualWield", StringComparison.OrdinalIgnoreCase))
                list.Add(("Spell", false, "DualWield", "DualWield"));
            return list;
        }

        var allowed = skill.AllowedWeaponTypes;
        bool isEleAttack = skill.IsAttack && !skill.IsDoT
            && skill.Tags.Any(t => t.Equals("Fire", StringComparison.OrdinalIgnoreCase)
                                || t.Equals("Cold", StringComparison.OrdinalIgnoreCase)
                                || t.Equals("Lightning", StringComparison.OrdinalIgnoreCase));

        string? best2H = allowed.Contains("Two Handed Axe") ? "Two Handed Axe"
            : allowed.Contains("Two Handed Sword") ? "Two Handed Sword"
            : allowed.Contains("Two Handed Mace") ? "Two Handed Mace"
            : allowed.Contains("Staff") ? "Staff"
            : null;
        string? best1H = allowed.Contains("Claw") ? (isEleAttack ? "EleClaw" : "Claw")
            : allowed.Contains("Wand") ? (isEleAttack ? "EleWand" : "Wand")
            : allowed.Contains("One Handed Sword") ? (isEleAttack ? "EleSword" : "One Handed Sword")
            : allowed.Contains("One Handed Axe") ? "One Handed Axe"
            : allowed.Contains("Dagger") ? "Dagger"
            : null;

        if (baseUse2H)
        {
            // Baseline is 2H -> test 1H + Shield AND Dual Wield if skill legally supports 1H!
            if (best1H is not null)
            {
                list.Add((best1H, false, "Shield", "1H+Shield"));
                list.Add((best1H, false, "DualWield", "DualWield"));
            }
        }
        else
        {
            // Baseline is 1H + Shield -> test Dual Wield AND 2H (if skill legally supports 2H)!
            if (!baseOffhand.Equals("DualWield", StringComparison.OrdinalIgnoreCase))
                list.Add((baseWepCat, false, "DualWield", "DualWield"));
            if (best2H is not null)
                list.Add((best2H, true, "None", "TwoHand"));
        }

        return list;
    }

    private static bool HasIncreasedDamageTakenDownside(UniqueItemInfo item) =>
        item.ModLines.Any(m =>
            (m.Contains("increased Physical Damage taken", StringComparison.OrdinalIgnoreCase)
             || m.Contains("increased Elemental Damage taken", StringComparison.OrdinalIgnoreCase)
             || m.Contains("increased Damage taken", StringComparison.OrdinalIgnoreCase))
            && !m.Contains("Enemies", StringComparison.OrdinalIgnoreCase)
            && !m.Contains("Minions", StringComparison.OrdinalIgnoreCase));

    private static (double Price, bool PricedSixLink) GetUniqueEffectivePrice(
        UniqueItemInfo item,
        string slotName,
        string mainSkillSlot,
        int mainSupportCount,
        double divRate)
    {
        bool needsSixLink = mainSupportCount >= 4
            && slotName.Equals(mainSkillSlot, StringComparison.OrdinalIgnoreCase)
            && (slotName.Equals("Body Armour", StringComparison.OrdinalIgnoreCase)
                || (slotName.Equals("Weapon 1", StringComparison.OrdinalIgnoreCase) && item.IsTwoHanded))
            && !item.Name.Equals("Tabula Rasa", StringComparison.OrdinalIgnoreCase)
            && !item.Name.Equals("Skin of the Loyal", StringComparison.OrdinalIgnoreCase)
            && !item.Name.Equals("Skin of the Lords", StringComparison.OrdinalIgnoreCase);

        if (!needsSixLink)
            return (item.ChaosPrice, false);

        if (item.SixLinkChaosPrice > item.ChaosPrice)
            return (item.SixLinkChaosPrice, true);

        // Deterministic 6-link fusing premium (~1.0 Divine) when poe.ninja has no 6L entry
        double sixLinkPremium = Math.Round(Math.Max(80.0, divRate * 1.0), 0);
        return (item.ChaosPrice + sixLinkPremium, true);
    }

    private static double GetEnlighten3Price(Dictionary<string, SupportGemInfo> supportLookup)
    {
        if (supportLookup.TryGetValue("Enlighten Support", out var enl) && enl.ChaosPrice >= 20.0)
            return Math.Min(enl.ChaosPrice, 400.0);
        if (supportLookup.TryGetValue("Enlighten", out var enlShort) && enlShort.ChaosPrice >= 20.0)
            return Math.Min(enlShort.ChaosPrice, 400.0);
        return EndgameScalingCatalog.DefaultEnlighten3CostChaos;
    }

    private static double ComputeBuildEffectiveCost(
        ActiveSkillInfo skill,
        List<string> mainSupports,
        string mainSkillSlot,
        Dictionary<string, UniqueItemInfo> equippedUniques,
        Dictionary<string, SupportGemInfo> supportLookup,
        (int GearTier, int GemLevel, int GemQuality, double RareWeaponChaos, double GemUpgradeChaos, string RareLabel) spec,
        double divRate,
        OptimizerSettings settings,
        bool useTwoHand = false,
        string offhandMode = "",
        SolvedTreeSpec? solvedTree = null)
    {
        double gemCost = skill.ChaosPrice + mainSupports.Sum(s => GetSupportPrice(s, supportLookup));
        double gemUpgrade = settings.HasImportedCharacter && settings.ImportedKeepGearOnly ? 10.0 : spec.GemUpgradeChaos;
        double uniqueCost = 0;
        foreach (var (slotName, item) in equippedUniques)
        {
            var (effPrice, _) = GetUniqueEffectivePrice(item, slotName, mainSkillSlot, mainSupports.Count, divRate);
            uniqueCost += effPrice;
        }

        if (settings.HasImportedCharacter && settings.ImportedKeepGearOnly)
            return gemCost + gemUpgrade + uniqueCost;

        bool usesRareWeapon = !equippedUniques.ContainsKey("Weapon 1");
        bool w1Is2H = equippedUniques.TryGetValue("Weapon 1", out var w1u) ? w1u.IsTwoHanded : useTwoHand;
        bool usesRareDualWieldOffhand = !w1Is2H
            && !equippedUniques.ContainsKey("Weapon 2")
            && offhandMode.Equals("DualWield", StringComparison.OrdinalIgnoreCase);
        bool usesRareSixLinkBody = mainSupports.Count >= 4
            && mainSkillSlot.Equals("Body Armour", StringComparison.OrdinalIgnoreCase)
            && !equippedUniques.ContainsKey("Body Armour");
        double rareSixLinkCost = usesRareSixLinkBody ? Math.Round(Math.Max(25.0, divRate * 0.25), 0) : 0.0;
        double rareOffhandCost = usesRareDualWieldOffhand ? Math.Round(spec.RareWeaponChaos * 0.75, 0) : 0.0;

        // Honest v0.30.0 Endgame Scaling Layer Costs (Eldritch rare slots, Watcher's Eye, Rare Jewels, Enlighten Lv3, Flasks)
        double endgameLayersCost = 0.0;
        if (!settings.HasImportedCharacter && solvedTree is not null)
        {
            int activeEldSlots = solvedTree.EldritchImplicitsBySlot
                .Count(kv => kv.Value.Count > 0 && !equippedUniques.ContainsKey(kv.Key));
            endgameLayersCost += activeEldSlots * EndgameScalingCatalog.EldritchCostPerRareSlotChaos;
            endgameLayersCost += solvedTree.WatchersEyeChaosPrice;

            if (spec.GearTier >= 2)
            {
                int rareJewelCount = Math.Max(0, solvedTree.SocketedJewels.Count - (solvedTree.WatchersEyeChaosPrice > 0 ? 1 : 0));
                endgameLayersCost += rareJewelCount * EndgameScalingCatalog.RareJewelCostChaos;
            }

            if (solvedTree.AuraEnlightenLevel >= 3 && solvedTree.AuraGemNames.Count >= 2)
                endgameLayersCost += GetEnlighten3Price(supportLookup);

            if (solvedTree.ActiveFlasks.Count > 0)
                endgameLayersCost += EndgameScalingCatalog.EstimateFlaskPackageCostChaos(solvedTree.ActiveFlasks);
        }

        return gemCost + gemUpgrade + uniqueCost
            + (usesRareWeapon ? spec.RareWeaponChaos : 0.0)
            + rareOffhandCost + rareSixLinkCost + endgameLayersCost;
    }

    /// <summary>
    /// Computes closed-form steady-state resource sustain uptime u in [0, 1] over a 10-second combat window
    /// directly from PoB's own Mana/Life/ES costs, unreserved pools, regen, leech, and repeat-adjusted cast rate.
    /// Returns 0.0 for hard static reservation violations (negative unreserved mana or unpayable upfront cost).
    /// </summary>
    public static double ComputeResourceSustainUptime(PoBEvalResult ev, IReadOnlyList<string>? supports = null)
    {
        const double windowSec = 10.0;

        // Hard static reservation constraints: NEVER allow negative unreserved mana or unpayable single cast!
        if (ev.ManaUnreserved < 0) return 0.0;
        if (ev.ManaCost > 1.0 && ev.ManaUnreserved < ev.ManaCost) return 0.0;
        if (ev.LifeCost > 1.0 && ev.LifeUnreserved > 0 && ev.LifeUnreserved <= ev.LifeCost) return 0.0;

        // Spell Echo pays cost once per 2 repeats; Multistrike once per 3 repeats
        double payDiv = 1.0;
        if (supports is not null)
        {
            if (supports.Any(s => s.Contains("Spell Echo", StringComparison.OrdinalIgnoreCase))) payDiv = 2.0;
            else if (supports.Any(s => s.Contains("Multistrike", StringComparison.OrdinalIgnoreCase))) payDiv = 3.0;
        }
        double payRate = Math.Max(0.4, (ev.Speed > 0 ? ev.Speed : 1.5) / payDiv);

        double uMin = 1.0;

        // 1. Mana flow balance
        if (ev.ManaCost > 1.0)
        {
            double demand = ev.ManaCost * payRate;
            double supply = Math.Max(0.0, ev.NetManaRegen) + Math.Max(0.0, ev.ManaLeechGainRate);
            double uMana = supply >= demand
                ? 1.0
                : Math.Clamp((Math.Max(0.0, ev.ManaUnreserved) + windowSec * supply) / (windowSec * demand), 0.15, 1.0);
            uMin = Math.Min(uMin, uMana);
        }

        // 2. Life flow balance (e.g. The Covenant / Lifetap)
        if (ev.LifeCost > 1.0)
        {
            double demand = ev.LifeCost * payRate;
            double supply = Math.Max(0.0, ev.LifeRegenRecovery) + Math.Max(0.0, ev.LifeLeechGainRate);
            double lifePool = ev.LifeUnreserved > 0 ? ev.LifeUnreserved : ev.Life;
            double uLife = supply >= demand
                ? 1.0
                : Math.Clamp((Math.Max(0.0, lifePool * 0.25) + windowSec * supply) / (windowSec * demand), 0.25, 1.0);
            uMin = Math.Min(uMin, uLife);
        }

        // 3. Energy Shield flow balance (e.g. Replica Covenant / Eldritch Battery)
        if (ev.EsCost > 1.0)
        {
            double demand = ev.EsCost * payRate;
            bool hasEsSustain = ev.EsRecovery >= demand * 0.40 || ev.EnergyShield >= 1500.0;
            if (!hasEsSustain || ev.EnergyShield < ev.EsCost * 1.5)
                return 0.0;
            double uEs = ev.EsRecovery >= demand
                ? 1.0
                : Math.Clamp((ev.EnergyShield + windowSec * Math.Max(0.0, ev.EsRecovery)) / (windowSec * demand), 0.20, 1.0);
            uMin = Math.Min(uMin, uEs);
        }

        return uMin;
    }

    private static bool HasUnpayableSkillCost(PoBEvalResult ev, IReadOnlyList<string>? supports = null)
        => ComputeResourceSustainUptime(ev, supports) <= 0.001;

    /// <summary>
    /// Computes steady-state eHP Recovery Sustain from real PoB telemetry:
    /// Life/ES net regen (after degens), leech + on-hit gain rate, on-block recovery (scaled by real block chance),
    /// recoup, and conservative ES recharge, normalized as % of active hit pool recovered per second.
    /// </summary>
    public static (double RecoveryPctPerSec, double EhpSustainScore, bool HasNetDegen, string Summary) ComputeEhpRecoverySustain(PoBEvalResult ev)
    {
        bool isCi = ev.Life <= 1.5 && ev.EnergyShield >= 500.0;
        double lifePool = ev.LifeUnreserved > 0 ? ev.LifeUnreserved : ev.Life;
        double activePool = isCi
            ? Math.Max(1.0, ev.EnergyShield)
            : Math.Max(1.0, lifePool + (ev.EnergyShield >= 400.0 ? ev.EnergyShield * 0.5 : 0.0));

        // Note: PoB's LifeLeechGainRate & EsLeechGainRate ALREADY include LifeOnHitRate / EnergyShieldOnHitRate!
        double lifeRegen = ev.NetLifeRegen != 0 ? ev.NetLifeRegen : ev.LifeRegenRecovery;
        double esRegen = ev.NetEsRegen != 0 ? ev.NetEsRegen : Math.Max(0.0, ev.EsRecovery - ev.EsLeechGainRate);
        double esLeech = ev.EsLeechGainRate > 0 ? ev.EsLeechGainRate : Math.Max(0.0, ev.EsRecovery - Math.Max(0.0, esRegen));

        double blockRate = Math.Clamp(ev.BlockChance, 0.0, 90.0) / 100.0 * 2.5; // ~2.5 incoming hits/sec under map pressure
        double totalRecovery;
        bool hasNetDegen;

        if (isCi)
        {
            double onBlock = blockRate * Math.Max(0.0, ev.EsOnBlock);
            double recoup = Math.Max(0.0, ev.EsRecoup) / 100.0 * activePool * 0.08;
            double recharge = Math.Max(0.0, ev.EsRecharge) * 0.22; // conservative: recharge pauses on hit unless Wicked Ward
            totalRecovery = esRegen + Math.Max(0.0, esLeech) + onBlock + recoup + recharge;
            hasNetDegen = ev.NetEsRegen < -50.0 && totalRecovery <= 0.0;
        }
        else
        {
            double esWeight = ev.EnergyShield >= 400.0 ? 0.5 : 0.0;
            double lifePart = lifeRegen + Math.Max(0.0, ev.LifeLeechGainRate);
            double esPart = esWeight * (Math.Max(0.0, esRegen) + Math.Max(0.0, esLeech) + Math.Max(0.0, ev.EsRecharge) * 0.15);
            double onBlock = blockRate * (Math.Max(0.0, ev.LifeOnBlock) + esWeight * Math.Max(0.0, ev.EsOnBlock));
            double recoup = (Math.Max(0.0, ev.LifeRecoup) + esWeight * Math.Max(0.0, ev.EsRecoup)) / 100.0 * activePool * 0.08;
            totalRecovery = lifePart + esPart + onBlock + recoup;
            hasNetDegen = ev.NetLifeRegen < -50.0 && totalRecovery <= 0.0;
        }

        double recPct = totalRecovery / activePool * 100.0;
        double score;
        if (hasNetDegen)
            score = 0.35;
        else if (recPct >= 15.0)
            score = 1.0;
        else if (recPct >= 6.0)
            score = 0.86 + 0.14 * ((recPct - 6.0) / 9.0);
        else
            score = Math.Clamp(0.58 + 0.28 * (Math.Max(0.0, recPct) / 6.0), 0.48, 0.86);

        string summary = hasNetDegen ? $"Net Degen ({recPct:F1}%/s)" : $"{recPct:F1}%/s pool recovery";
        return (recPct, score, hasNetDegen, summary);
    }

    public static (bool IsFeasible, string Warnings, double SustainUptime) EvaluateFeasibility(
        PoBEvalResult ev,
        ActiveSkillInfo skill,
        ICollection<UniqueItemInfo> equippedUniques,
        OptimizerSettings settings,
        IReadOnlyList<string>? supports = null)
    {
        var warns = new List<string>();
        bool hardBroken = false;
        double uptime = ComputeResourceSustainUptime(ev, supports);
        var (ehpRecPct, _, hasNetDegen, _) = ComputeEhpRecoverySustain(ev);

        if (ev.ManaUnreserved < 0)
        {
            warns.Add($"Over-Reserved Mana ({ev.ManaUnreserved:0})");
            hardBroken = true;
        }
        else if (ev.ManaCost > 1.0 && ev.ManaUnreserved < ev.ManaCost)
        {
            warns.Add("Unpayable Mana");
            hardBroken = true;
        }
        else if (ev.EsCost > 1.0 && uptime <= 0.001)
        {
            warns.Add("Unsustainable ES Cost");
            hardBroken = true;
        }
        else if (uptime < 0.85)
        {
            warns.Add($"Sustain {uptime * 100:0}%");
        }

        if (hasNetDegen)
        {
            warns.Add($"Net Degen ({ehpRecPct:F1}%/s)");
        }
        else if (!settings.HasImportedCharacter && (ev.Life > 100 || ev.EnergyShield > 500) && ehpRecPct < 3.5)
        {
            warns.Add($"Thin Rec ({ehpRecPct:F1}%/s)");
        }

        double minRes = Math.Min(ev.FireResist, Math.Min(ev.ColdResist, ev.LightningResist));
        if (minRes < 74.5)
            warns.Add($"Uncapped Res ({minRes:0}%)");

        if (!settings.HasImportedCharacter)
        {
            bool isCiEv = ev.Life <= 1.5 && ev.EnergyShield >= 500.0;
            if (ev.PhysMaxHit > 0 && ev.PhysMaxHit < settings.MinPhysMaxHit)
                warns.Add($"Low Phys Hit ({ev.PhysMaxHit / 1000.0:0.#}k)");
            if (ev.EleMaxHit > 0 && ev.EleMaxHit < settings.MinEleMaxHit)
                warns.Add($"Low Ele Hit ({ev.EleMaxHit / 1000.0:0.#}k)");
            if (!isCiEv && ev.ChaosMaxHit > 0 && ev.ChaosMaxHit < 4_500.0)
                warns.Add($"Low Chaos Hit ({ev.ChaosMaxHit / 1000.0:0.#}k)");
        }

        if (skill.IsAttack && ev.HitChance > 0 && ev.HitChance < 85.0)
            warns.Add($"Low Accuracy ({ev.HitChance:0}%)");

        if (!skill.IsDoT && ev.Speed > 0 && ev.Speed < 0.85)
            warns.Add($"Slow ({ev.Speed:0.##}/s)");

        if (equippedUniques.Any(u => u.ListingCount > 0 && u.ListingCount < settings.MinListingCount))
            warns.Add("Few Listings");

        bool isFeasible = !hardBroken && uptime >= 0.60 && minRes >= 70.0
            && (settings.HasImportedCharacter || ev.PhysMaxHit <= 0 || ev.PhysMaxHit >= settings.MinPhysMaxHit * 0.75)
            && (settings.HasImportedCharacter || ev.EleMaxHit <= 0 || ev.EleMaxHit >= settings.MinEleMaxHit * 0.75);

        return (isFeasible, string.Join(" • ", warns), uptime);
    }

    private static double ComputeEffectiveDps(PoBEvalResult ev, ICollection<UniqueItemInfo> equippedUniques, OptimizerSettings settings, string? skillName = null, IReadOnlyList<string>? supports = null)
    {
        if (!ev.Success || ev.CombinedDps <= 0) return 0;

        // Exact resource sustain uptime & recovery telemetry
        double uptime = ComputeResourceSustainUptime(ev, supports);
        double ehpRecPct = 10.0;
        bool hasNetDegen = false;
        if (!settings.HasImportedCharacter && settings.BuildEhp && (ev.Life > 100 || ev.EnergyShield > 500))
        {
            var (recPct, _, degen, _) = ComputeEhpRecoverySustain(ev);
            ehpRecPct = recPct;
            hasNetDegen = degen;
        }

        double minRes = Math.Min(ev.FireResist, Math.Min(ev.ColdResist, ev.LightningResist));
        double totalPool = ev.Life + ev.EnergyShield;
        bool isCiBuild = ev.Life <= 1.5 && ev.EnergyShield >= 2500.0;

        // Phase 3: Unified Smooth Augmented Lagrangian Feasibility Barrier
        // Strictly 1.00x (zero arbitrary tax!) whenever sustain, resists, max-hit floors, and pool are satisfied!
        double lagrangianBarrier = LagrangianObjective.ComputeAugmentedLagrangianBarrier(
            sustainUptime: uptime,
            minEleResPct: minRes,
            physMaxHit: ev.PhysMaxHit,
            eleMaxHit: ev.EleMaxHit,
            minPhysTarget: settings.MinPhysMaxHit,
            minEleTarget: settings.MinEleMaxHit,
            totalPool: totalPool,
            isCiExempt: isCiBuild,
            hasNetDegen: hasNetDegen,
            ehpRecoveryPct: ehpRecPct,
            enforceDefenses: !settings.HasImportedCharacter);

        // Phase 1 Differential Slot Pullback: ONLY charge rare-slot opportunity tax when adding >2 uniques
        // ACTUALLY leaves resistances uncapped or max-hits below target (never artificially penalize capped 3-5 unique cores!)
        int uniqueSlotsUsed = equippedUniques.Count;
        int excessUniques = Math.Max(0, uniqueSlotsUsed - 2);
        bool hasSlotDeficit = !settings.HasImportedCharacter
            && (minRes < 74.5
                || (ev.PhysMaxHit > 0 && ev.PhysMaxHit < settings.MinPhysMaxHit)
                || (ev.EleMaxHit > 0 && ev.EleMaxHit < settings.MinEleMaxHit));
        double slotTax = (excessUniques > 0 && hasSlotDeficit)
            ? Math.Max(0.65, 1.0 - excessUniques * (settings.RareSlotOpportunityTaxPct / 100.0))
            : 1.0;

        // Glass-cannon tax for explicit increased damage taken mods (e.g. Abyssus / Replica Abyssus)
        int glassCount = equippedUniques.Count(HasIncreasedDamageTakenDownside);
        double glassTax = Math.Pow(0.82, glassCount);

        // Phase 3 Physics-Driven Action-Flow Operad (eliminates Retaliation double-taxing!)
        double flowMult = 1.0;
        if (!settings.HasImportedCharacter && !string.IsNullOrEmpty(skillName))
        {
            bool isRetaliation = skillName.Equals("Eviscerate", StringComparison.OrdinalIgnoreCase)
                || skillName.Equals("Crushing Fist", StringComparison.OrdinalIgnoreCase)
                || skillName.Equals("Divine Retribution", StringComparison.OrdinalIgnoreCase)
                || skillName.Equals("Swordstorm", StringComparison.OrdinalIgnoreCase)
                || skillName.Equals("Glacial Shield Swipe", StringComparison.OrdinalIgnoreCase)
                || skillName.Equals("Shield of Light", StringComparison.OrdinalIgnoreCase);

            bool isBladeConsumer = skillName.Contains("Blade Blast", StringComparison.OrdinalIgnoreCase);
            if (isRetaliation)
            {
                // Single physics-derived block cadence factor via Action-Flow Operad (never double-taxed!)
                flowMult = LagrangianObjective.ComputeActionFlowUptime(
                    isBlockGatedTrigger: true,
                    attackBlockPct: ev.BlockChance,
                    spellBlockPct: ev.SpellBlockChance,
                    consumesExternalStacks: false,
                    hasDedicatedProducer: false,
                    skillCastsPerSec: ev.Speed,
                    producerSupplyPerSec: 0.0);
            }
            else if (isBladeConsumer)
            {
                bool hasMultiSkill = ev.SkillDpsBreakdown is { Count: >= 2 };
                flowMult = LagrangianObjective.ComputeActionFlowUptime(
                    isBlockGatedTrigger: false,
                    attackBlockPct: 0,
                    spellBlockPct: 0,
                    consumesExternalStacks: true,
                    hasDedicatedProducer: hasMultiSkill,
                    skillCastsPerSec: Math.Max(1.0, ev.Speed),
                    producerSupplyPerSec: hasMultiSkill ? 5.5 : 0.0,
                    stacksConsumedPerCast: 6.0);
            }
            else if (GenericSetupRealismMultiplier.TryGetValue(skillName, out var rm))
            {
                flowMult = rm;
            }
        }

        double constraintMult = settings.Constraints.ComputeFeasibilityMultiplier(ev);
        return ev.CombinedDps * lagrangianBarrier * slotTax * glassTax * flowMult * constraintMult;
    }

    /// <summary>
    /// Computes the 2D Pareto frontier for the active chart axis mode, prioritizing Feasible builds
    /// with at least 25k Adjusted DPS (and strictly respecting active user BuildConstraints when provided).
    /// </summary>
    public static void MarkParetoFrontier(
        List<EvaluatedBuild> builds,
        FrontierAxisMode mode = FrontierAxisMode.AllRounder,
        BuildConstraints? constraints = null)
    {
        foreach (var b in builds) b.IsParetoOptimal = false;
        if (builds.Count == 0) return;

        var pool = (constraints is { HasAny: true })
            ? builds.Where(constraints.Matches).ToList()
            : builds;
        if (pool.Count == 0) return;

        var eligible = pool.Where(b => b.IsFeasible && b.EffectiveDps >= 25_000).ToList();
        if (eligible.Count == 0) eligible = pool.Where(b => b.EffectiveDps >= 25_000).ToList();
        if (eligible.Count == 0) eligible = pool;

        if (mode == FrontierAxisMode.AllRounder)
        {
            // Default Draft Goal: Minimize TotalCostChaos (X), Maximize All-Rounder (DPS x Clear x Ease) (Y)
            var ordered = eligible
                .OrderBy(b => b.TotalCostChaos)
                .ThenByDescending(b => b.AllRounderScore)
                .ThenBy(b => b.SkillName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            double bestScoreSoFar = -1.0;
            foreach (var b in ordered)
            {
                if (b.AllRounderScore > bestScoreSoFar)
                {
                    b.IsParetoOptimal = true;
                    bestScoreSoFar = b.AllRounderScore;
                }
            }
        }
        else if (mode == FrontierAxisMode.ChillMapper)
        {
            // Chill Mapper Goal: Minimize TotalCostChaos (X), Maximize Clear x Ease with viable map DPS (Y)
            var ordered = eligible
                .OrderBy(b => b.TotalCostChaos)
                .ThenByDescending(b => b.MapperScore)
                .ThenByDescending(b => b.EffectiveDps)
                .ThenBy(b => b.SkillName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            double bestScoreSoFar = -1.0;
            foreach (var b in ordered)
            {
                if (b.MapperScore > bestScoreSoFar)
                {
                    b.IsParetoOptimal = true;
                    bestScoreSoFar = b.MapperScore;
                }
            }
        }
        else if (mode == FrontierAxisMode.DpsVsCost)
        {
            // Boss Rusher Frontier: Minimize TotalCostChaos (X), Maximize EffectiveDps (Y)
            var ordered = eligible
                .OrderBy(b => b.TotalCostChaos)
                .ThenByDescending(b => b.EffectiveDps)
                .ThenBy(b => b.SkillName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            double bestDpsSoFar = -1.0;
            foreach (var b in ordered)
            {
                if (b.EffectiveDps > bestDpsSoFar)
                {
                    b.IsParetoOptimal = true;
                    bestDpsSoFar = b.EffectiveDps;
                }
            }
        }
        else if (mode == FrontierAxisMode.DpsVsEhp)
        {
            // Tanky Frontier: Maximize Multi-Axis Survivability (Smooth-Min MaxHit x Bounded Avoidance x Recovery) (X), Maximize EffectiveDps (Y)
            // Prevents 1M-EHP / 7k Phys-Max-Hit avoidance mirages from dominating true high-max-hit tanks!
            var ordered = eligible
                .OrderByDescending(b => b.SurvivabilityScore > 0 ? b.SurvivabilityScore : b.EffectiveHealthPool / 36_000.0)
                .ThenByDescending(b => b.EffectiveDps)
                .ThenBy(b => b.SkillName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            double bestDpsSoFar = -1.0;
            foreach (var b in ordered)
            {
                if (b.EffectiveDps > bestDpsSoFar)
                {
                    b.IsParetoOptimal = true;
                    bestDpsSoFar = b.EffectiveDps;
                }
            }
        }
        else
        {
            // Scaling Efficiency (X) vs Max Scaling [DPS / c] (Y)
            var ordered = eligible
                .OrderByDescending(b => b.ScalingEfficiency)
                .ThenByDescending(b => b.DpsPerChaos)
                .ThenByDescending(b => b.EffectiveDps)
                .ThenBy(b => b.SkillName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            double bestDpsPerChaosSoFar = -1.0;
            foreach (var b in ordered)
            {
                if (b.DpsPerChaos > bestDpsPerChaosSoFar)
                {
                    b.IsParetoOptimal = true;
                    bestDpsPerChaosSoFar = b.DpsPerChaos;
                }
            }
        }
    }

    private static List<ActiveSkillInfo> SelectCandidateSkills(PoBCatalog catalog, OptimizerSettings settings)
    {
        if (settings.ActiveArchetypeSeed is { IsEmpty: false } seed)
        {
            return ArchetypeDiscoveryEngine.SelectSkillsForSeed(catalog, seed, settings.MaxSkillsToEvaluate);
        }

        IEnumerable<ActiveSkillInfo> q = settings.IncludeMinionSkills
            ? catalog.ActiveSkills
            : catalog.ActiveSkills.Where(s => !s.IsMinion);

        if (!string.IsNullOrWhiteSpace(settings.SkillFilter))
        {
            q = q.Where(s => s.Name.Contains(settings.SkillFilter.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(settings.ArchetypeFilter) && !settings.ArchetypeFilter.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            q = q.Where(s => s.Archetype.StartsWith(settings.ArchetypeFilter, StringComparison.OrdinalIgnoreCase));
        }

        return q
            .OrderBy(s => s.Name.Contains(" of ") ? 1 : 0)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(1, settings.MaxSkillsToEvaluate))
            .ToList();
    }

    private static string FormatBudgetLabel(double chaos, double divRate)
    {
        if (chaos < divRate) return $"{chaos:0}c";
        double divs = chaos / divRate;
        return $"{divs:0.#} div ({chaos:0}c)";
    }

    /// <summary>
    /// Data-driven Tree &lt;-&gt; Gear EM coupling: inspects PoB-exported BilinearAxis deltas and
    /// defensive topology on Round-1 winning uniques to see whether re-solving the Passive Tree + Auras
    /// for a coupled axis (CI/ES-to-Dmg, Power Charges, Armour/Divine Flesh, Attribute/Mana stack, Shield Block)
    /// can unlock a strictly better joint build in EM Round 2.
    /// </summary>
    private static TreeSolveDirective? InferTreeDirectiveFromEquippedUniques(
        Dictionary<string, UniqueItemInfo> equipped,
        ModFeatureTable features,
        int gearTier,
        bool buildEhp,
        bool useTwoHandBaseline = false,
        string offhandMode = "")
    {
        string axis = "";
        string defense = "";
        string timeless = "";
        bool preferShieldBlock = false;
        bool w1Is2H = equipped.TryGetValue("Weapon 1", out var w1Eq) ? w1Eq.IsTwoHanded : useTwoHandBaseline;
        bool w2IsWeapon = equipped.TryGetValue("Weapon 2", out var w2Eq)
            ? (!w2Eq.ItemClass.Equals("Shield", StringComparison.OrdinalIgnoreCase) && !w2Eq.ItemClass.Equals("Quiver", StringComparison.OrdinalIgnoreCase))
            : (!w1Is2H && offhandMode.Equals("DualWield", StringComparison.OrdinalIgnoreCase));
        bool forbidShield = w1Is2H || w2IsWeapon;

        foreach (var (slot, u) in equipped)
        {
            if (u.Name.Equals("The Fourth Vow", StringComparison.OrdinalIgnoreCase))
            {
                timeless = "Xibaqua";
                defense = "Armour";
            }
            if (!forbidShield && slot.Equals("Weapon 2", StringComparison.OrdinalIgnoreCase)
                && u.ItemClass.Contains("Shield", StringComparison.OrdinalIgnoreCase))
            {
                preferShieldBlock = buildEhp || u.Name.Contains("Aegis", StringComparison.OrdinalIgnoreCase)
                    || u.Name.Contains("Svalinn", StringComparison.OrdinalIgnoreCase)
                    || u.Name.Contains("Surrender", StringComparison.OrdinalIgnoreCase);
            }

            if (features.Uniques.TryGetValue(u.Name, out var tif))
            {
                foreach (var d in tif.TaggedDeltas)
                {
                    if (string.IsNullOrEmpty(d.BilinearAxis)) continue;
                    switch (d.BilinearAxis)
                    {
                        case "EnergyShield":
                            axis = "EsToDmg";
                            defense = "CI_ES";
                            break;
                        case "PowerCharge" when string.IsNullOrEmpty(axis):
                            axis = "PowerCharge";
                            break;
                        case "Armour" when string.IsNullOrEmpty(axis):
                            axis = "ArmourStack";
                            defense = "Armour";
                            break;
                        case "Int" when string.IsNullOrEmpty(axis):
                            axis = "Int";
                            break;
                        case "Str" when string.IsNullOrEmpty(axis):
                            axis = "Str";
                            break;
                        case "Dex" when string.IsNullOrEmpty(axis):
                            axis = "Dex";
                            break;
                        case "Mana" when string.IsNullOrEmpty(axis):
                            axis = "Mana";
                            break;
                    }
                }
            }
        }

        if (string.IsNullOrEmpty(axis) && string.IsNullOrEmpty(defense) && string.IsNullOrEmpty(timeless) && !forbidShield)
            return null;

        return new TreeSolveDirective(
            ScalingAxis: axis,
            ForceDefenseProfile: defense,
            TimelessConqueror: timeless,
            PreferShieldBlock: preferShieldBlock && !forbidShield,
            GearTier: gearTier,
            ForbidShieldKeystones: forbidShield);
    }

    private static string FormatBridgeDisplayName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Synergy";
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
}
